using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using System.Text;
using BountyDossiers.Core;
using BountyDossiers.Game;
using HarmonyLib;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Construction;
using Meitou.Data.Save;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace BountyDossiersCheck;

/// <summary>Runs a piece of code in a serial step of the world, as the game's own town loading runs.</summary>
sealed class StepSystem : ITickSystem
{
    internal Action<World>? Next;

    public void SlowWorld(World world)
    {
        var run = Next;
        Next = null;
        run?.Invoke(world);
    }
}

/// <summary>What the game itself planned for a town and made from that plan, seen by postfixes on its own methods.</summary>
static class Seen
{
    internal static readonly List<object> Plans = [];
    internal static readonly List<(object Plan, object Built, Squad Squad)> Made = [];
    internal static bool On;

    internal static void Reset(bool on) { Plans.Clear(); Made.Clear(); On = on; }

    public static void TownBuilt(object __result)
    {
        if (!On) return;
        foreach (object squad in (IEnumerable)Lab.Get(__result, "Squads")!) Plans.Add(Lab.Get(squad, "Plan")!);
    }

    public static void SquadMade(object built, Squad __result)
    {
        if (On) Made.Add((Lab.Get(built, "Plan")!, built, __result));
    }
}

/// <summary>
/// Real worlds without the game's window (M0's test bench, on the shipped mod's own code). Both hooks go in first, before anything is made, as in the
/// mod; the tables are then filled as <c>Initialize</c> does.
/// </summary>
static class Lab
{
    internal const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    internal static readonly Type Pop = typeof(PopulationSystem);
    internal static readonly MethodInfo BuildTown = Pop.GetMethod("BuildTown", Any)!, LoadTown = Pop.GetMethods(Any).Single(m => m.Name == "Load"
        && m.GetParameters() is { Length: 3 } p && p[0].ParameterType == typeof(World) && p[1].ParameterType == typeof(TownSite)),
        EnsurePoolsMethod = Pop.GetMethod("EnsurePools", Any)!, HoldsSquads = Pop.GetMethod("HoldsSquads", Any, [typeof(World), typeof(int)])!,

        SpawnSquad = Pop.GetMethods(Any).Single(m => m.Name == "SpawnSquad" && m.GetParameters() is { Length: > 4 } p && p[1].Name == "built"),
        BuildOne = Pop.GetMethod("BuildOne", Any)!;
    internal static readonly FieldInfo States = Pop.GetField("_states", Any)!;

    internal static GameInstall Install = null!;
    internal static GameDatabase Db = null!;
    internal static Catalog Catalog = null!;
    internal static Identities Who = null!;
    internal static PopulationData Base = null!;
    internal static Leads Leads = null!;
    static LoadOrder s_order = null!;
    static Func<float, float, float> s_height = null!;

    internal static object? Get(object of, string name) => of.GetType().GetProperty(name, Any)!.GetValue(of);

    internal static void Setup(bool seen = true)
    {
        var harmony = new Harmony("bountydossiers.lab");
        foreach (var hook in BountyDossiers.Hooks.All.Where(h => h.Name is BountyDossiers.Hooks.ColourLock or BountyDossiers.Hooks.LookLock))
            harmony.Patch(hook.Find()!, hook.Prefix, hook.Postfix);
        if (seen)
        {
            harmony.Patch(BuildTown, postfix: new HarmonyMethod(typeof(Seen), nameof(Seen.TownBuilt)));
            harmony.Patch(SpawnSquad, postfix: new HarmonyMethod(typeof(Seen), nameof(Seen.SquadMade)));
        }

        Install = GameInstall.Locate() ?? throw new DirectoryNotFoundException("Kenshi folder not found");
        s_order = LoadOrder.FromInstall(Install);
        Db = GameDatabase.Load(s_order);
        var map = TerrainHeightmap.Open(Install);
        var gate = new Lock();
        s_height = (x, z) => { lock (gate) return map.HeightAt(x, z); };
        Catalog = Catalog.Build(Db);
        Base = FreshData();
        Leads = new Leads(Base, Catalog.Targets);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Who = Identities.Build(Base, Catalog.Targets, Install.Root);
        Console.WriteLine($"identities: {Who.All.Count} of {Catalog.Targets.Count} targets ({watch.Elapsed.TotalMilliseconds:F0} ms, once); covered "
            + $"{Who.All.Keys.Count(Who.Covered)}; not covered: {string.Join(", ", Who.NotCovered.GroupBy(n => n.Value).Select(g => $"{g.Key} {g.Count()}"))}");
        Lock(true);
    }

    /// <summary>The look hook on (as the mod sets it) or off.</summary>
    internal static void Lock(bool on) => LookLock.TurnOn(Db, Base.PlayerFaction, Who, on ? [BountyDossiers.Hooks.ColourLock, BountyDossiers.Hooks.LookLock] : []);

    internal static PopulationData FreshData()
    {
        var levels = WorldLevelData.Load(Install, s_order, includeInteriors: true);
        var layouts = new BuildingLayouts(Db, levels.Interiors);
        levels.ApplyBuildingSwaps(Db, layouts);
        ResidentRuins.Apply(Db, levels, layouts);
        var buildings = TownBuildings.Build(Db, levels, layouts, (x, z) => s_height((float)x, (float)z));
        var biomes = BiomeMap.Create(Db, WeatherAreas.Load(Install));
        return PopulationData.Create(Db, levels.Towns().ToList(), new GeneratedAppearances(Db, Install.Root), biomes: biomes, buildings: buildings,
            roads: levels.Roads(), townZones: levels.TownZones(), level: levels.Level);
    }

    internal sealed record Bench(World World, PopulationSystem Population, StepSystem Step, PopulationData Data, DossierSystem? Mod) : IDisposable
    {
        public void Dispose() => World.Dispose();

        /// <summary>Runs one serial step and hands back its error instead of losing it.</summary>
        internal Exception? Run(Action<World> work)
        {
            Exception? error = new InvalidOperationException("the step did not run");
            Step.Next = w =>
            {
                try { work(w); error = null; }
                catch (Exception e) { error = e.GetBaseException(); }
            };
            World.RunTick();
            if (error is not null) Console.WriteLine($"ERROR {error}");
            return error;
        }

        internal void EnsurePools() => EnsurePoolsMethod.Invoke(Population, [World]);
        internal object StateOf(int site) => ((Array)States.GetValue(Population)!).GetValue(site)!;
    }

    /// <summary>Whether the mod's click handlers are in the worlds made next (off: a control).</summary>
    internal static bool Clicks = true;

    /// <summary>Another mod's system in the worlds made next, after ours (null: none).</summary>
    internal static Func<SystemBuildContext, ITickSystem>? Other;

    internal static Bench MakeWorld(string? save, ulong seed, int threads = 1, bool mod = false, PopulationData? data = null, Action<SaveGame>? edit = null, bool background = false)
    {
        data ??= FreshData();
        var walk = new OpenGroundWalkability(s_height);
        var step = new StepSystem();
        DossierSystem? made = null;
        var options = new StandardSystemOptions
        {
            SynchronousPaths = true, Population = new PopulationSettings { Background = background },
            Extensions = mod ? new SimulationExtensions { Systems = { new SystemFactory("BountyDossiers", "dossiers", SystemAnchor.End,
                b => made = new DossierSystem(b, Catalog, Who, Leads)) } } : null,

        };
        if (mod && Other is { } add) options.Extensions!.Systems.Add(new SystemFactory("QuestLog", "tracker", SystemAnchor.End, add));
        if (mod && Clicks)
            PosterClicks.Register(Catalog.Posters.Values, (id, use) => options.Extensions!.ItemUses.Add(id, use));
        var systems = StandardSystems.Build(data, walk, options).Systems;
        var world = new World(new WorldSettings { Seed = seed, Threads = threads, PublishSnapshots = false }, walk, [.. systems, step]);
        if (save is not null)
        {
            var game = SaveGame.Load(SaveFolder.Open(save));
            edit?.Invoke(game);   // in memory only
            SaveLoader.Load(world, game, data, new SaveLoadOptions { Appearances = data.Appearances });
        }

        return new Bench(world, systems.OfType<PopulationSystem>().Single(), step, data, made);
    }

    internal sealed record Person(string Record, string Template, string? Faction, bool Bar);
    internal sealed record Plan(string? Cold, List<Person> People);

    /// <summary>The referee for the town lists: the game's own planner, asked about one town. Null <c>Cold</c>: the people it puts there.</summary>
    internal static Plan Predict(Bench b, TownSite site)
    {
        var (world, pop, data) = (b.World, b.Population, b.Data);
        if (Members.Pools(pop, data) is not { } pools) return new Plan("pools not ready", []);
        if (pools[site.Index] is { Started: true }) return new Plan("already made", []);
        if ((bool)HoldsSquads.Invoke(pop, [world, site.Index])!) return new Plan("holds squads", []);

        var (status, repopulate) = Members.StateOf(pop, site.Index);
        if (status != SiteStatus.Unloaded) return new Plan("loaded or loading", []);
        if (repopulate) return new Plan("new version's people not made yet", []);
        if (Members.VersionWaiting(pop, site)) return new Plan("new version waiting", []);

        // As PopulationSystem.Load asks it since Meitou 0.28 (seats: the player faction is the one that plays the town's site).
        object built = BuildTown.Invoke(pop, [site, 0L, world.Seed, world.Walkability, false,
            data.PlayerOwnedIn(world, site.Index), data.ResidentAdmit(site.Index, data.PlayerFactionAt(world, site.Index)), null, world.Tick])!;
        var people = new List<Person>();
        foreach (object squad in (IEnumerable)Get(built, "Squads")!)
        {
            var plan = (SquadPlan)Get(squad, "Plan")!;
            int faction = (int)Get(squad, "Faction")!;
            string? factionId = (uint)faction < (uint)data.Factions.Count ? data.Factions[faction].Id : null;
            foreach (object member in (IEnumerable)Get(squad, "Members")!)
            {
                string record = ((MemberPlan)Get(member, "Plan")!).RecordId;
                if (Catalog.Targets.Contains(record) && !world.Uniques.IsClaimed(record))
                    people.Add(new Person(record, plan.Template.Id, factionId, Get(squad, "Home") is null));
            }
        }

        return new Plan(null, people);
    }

    internal static string Names(IEnumerable<string> ids) => string.Join(", ", ids.Select(i => Db.Find(i)?.Name ?? i));

    internal static string FirstDifferences(string a, string b)
    {
        string[] x = a.Split('\n'), y = b.Split('\n');
        var only = x.Except(y).Take(3).Select(l => "first " + l).Concat(y.Except(x).Take(3).Select(l => "second " + l));
        string text = $"{x.Except(y).Count()}/{y.Except(x).Count()} lines differ: {string.Join(" | ", only)}";
        if (x.Except(y).Any() || y.Except(x).Any()) return text.Length > 420 ? text[..420] : text;
        return a == b ? "the same" : "the same lines, in another order";
    }
}
