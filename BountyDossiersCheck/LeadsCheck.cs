using System.Collections;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace BountyDossiersCheck;

/// <summary>Step 6 (bounty-dossier/m1/rules.md). Each part runs in its own process.</summary>
static class LeadsCheck
{
    static MethodInfo M(string name) => Lab.Pop.GetMethods(Lab.Any).Single(m => m.Name == name);

    #region 6.1 Towns

    internal static void Towns(string? save, ulong seed)
    {
        Lab.Setup(seen: false);
        string title = save is null ? $"world {seed}" : "save copy";
        using var b = Lab.MakeWorld(save, seed);
        var (world, pop, data) = (b.World, b.Population, b.Data);
        if (save is null) Say.Check(Lab.Leads.Towns(world, pop, data) is null, $"6.1 {title}: before the pools are ready nobody is named");
        b.EnsurePools();
        ulong before = world.StateHash();
        var named = Lab.Leads.Towns(world, pop, data)!;
        Say.Check(world.StateHash() == before, $"6.1 {title}: the state hash is unchanged");

        var holding = Leads.Holding(world);
        var pools = Members.Pools(pop, data)!;
        var actual = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        var why = new SortedDictionary<string, int>(StringComparer.Ordinal);
        int agree = 0, closedNamed = 0;
        foreach (var site in data.Sites)
        {
            var plan = Lab.Predict(b, site);
            string? closed = Leads.Closed(pop, pools, site, holding);
            if (closed == plan.Cold) agree++;
            if (closed is not null)
            {
                why[closed] = why.GetValueOrDefault(closed) + 1;
                closedNamed += named.Values.Count(v => v.Contains(site.Index));
            }

            foreach (var p in plan.People) (actual.TryGetValue(p.Record, out var set) ? set : actual[p.Record] = []).Add(site.Index);
        }

        Say.Check(agree == data.Sites.Count && closedNamed == 0,
            $"6.1 {title}: the state of {agree} of {data.Sites.Count} towns agrees with the game's planner; not counted: {string.Join(", ", why.Select(w => $"{w.Key} {w.Value}"))}; leads in them {closedNamed}");
        var asked = named.Where(n => !world.Uniques.IsClaimed(n.Key)).ToList();
        var wrong = asked.Where(n => !actual.TryGetValue(n.Key, out var a) || !n.Value.Any(a.Contains)).Select(n => n.Key).ToList();
        var missed = actual.Where(a => !named.TryGetValue(a.Key, out var n) || !n.Any(a.Value.Contains)).Select(a => a.Key).ToList();
        Say.Check(asked.Count >= 200 && asked.Count - wrong.Count >= asked.Count * 0.95 && missed.Count <= actual.Count * 0.01,
            $"6.1 {title}: {asked.Count - wrong.Count} of {asked.Count} named are right (95%), wrong: {Lab.Names(wrong)}; missed {missed.Count} of {actual.Count} (1%) {Lab.Names(missed)}");
        int pairs = asked.Sum(n => n.Value.Count), rightPairs = asked.Sum(n => n.Value.Count(t => actual.TryGetValue(n.Key, out var a) && a.Contains(t)));
        int realPairs = actual.Sum(a => a.Value.Count), missedPairs = actual.Sum(a => a.Value.Count(t => named.GetValueOrDefault(a.Key)?.Contains(t) != true));
        Console.WriteLine($"6.1 {title} INFO, town by town: {rightPairs} of {pairs} named towns are right; {missedPairs} of {realPairs} real ones are missed (the rule counts people)");
        int Home(string id) => named.GetValueOrDefault(id)?.Count ?? 0;
        var free = Lab.Catalog.Targets.Where(t => !world.Uniques.IsClaimed(t)).ToList();
        Console.WriteLine($"6.1 {title}: not made {free.Count}: in 1-4 towns {free.Count(t => Home(t) is >= 1 and <= 4)}, more than 4 {free.Count(t => Home(t) > 4)}; "
            + $"already in the world {Lab.Catalog.Targets.Count - free.Count}");

        // 6.5b: squads the save lists that the game has not made yet.
        var unmade = world.Platoons.All.Where(p => p.Unmade).ToList();
        var could = Lab.Catalog.Targets.Where(t => Lab.Leads.UnmadeCouldMake(world, t)).ToList();
        Console.WriteLine($"6.5b {title}: {unmade.Count} squads never made; targets one could make: {could.Count} ({Lab.Names(could)}), of those not claimed {could.Count(t => !world.Uniques.IsClaimed(t))}");
    }

    /// <summary>A town whose other version is in place.</summary>
    internal static void Override()
    {
        Lab.Setup(seen: false);
        var withTarget = Lab.Who.SquadsOf.Values.SelectMany(s => s).ToHashSet(StringComparer.Ordinal);
        var cases = new List<(int Site, string Version)>();
        foreach (var site in Lab.Base.Sites)
            foreach (var link in Lab.Db.Find(site.Record.Id)!.GetReferences("override town"))
            {
                if (cases.Any(c => c.Site == site.Index) || Lab.Db.Find(link.TargetStringId) is not { Type: FcsRecordType.Town } record) continue;
                var version = TownData.From(record);
                var faction = version.Faction is { } f && Lab.Base.FactionIndex(f) is >= 0 and var fi ? Lab.Base.Factions[fi] : null;
                if (ResidentHomes.Entries(version, faction).Concat(PopulationSystem.BarEntries(version, faction)).Any(l => withTarget.Contains(l.Id)))
                    cases.Add((site.Index, record.StringId));
            }

        var apply = M("ApplyVersion");
        int done = 0, named = 0, right = 0, made = 0, missed = 0, closed = 0;
        Console.WriteLine($"towns whose other version lists a target: {cases.Count}");
        foreach (var (index, version) in cases)
        {
            if (done >= 6) break;
            using var b = Lab.MakeWorld(null, 615);
            b.EnsurePools();
            var site = b.Data.Sites[index];
            HashSet<string>? mine = null, game = null;
            string? why = null;
            var error = b.Run(w =>
            {
                apply.Invoke(b.Population, [w, site, TownData.From(Lab.Db.Find(version)!), false]);
                object state = b.StateOf(index);
                state.GetType().GetField("Repopulate", Lab.Any)!.SetValue(state, false);
                var plan = Lab.Predict(b, site);
                why = plan.Cold;
                game = [.. plan.People.Select(p => p.Record)];
                mine = [.. Lab.Leads.Towns(w, b.Population, b.Data)!.Where(n => n.Value.Contains(index)).Select(n => n.Key)];
            });
            if (error is not null || mine is null) { Say.Check(false, $"6.1 override {site.Record.Name}: {error?.Message ?? "did not run"}"); continue; }
            if (site.Replacement?.Id != version) { Say.Check(false, $"6.1 override {site.Record.Name}: the version is not in place"); continue; }
            if (why is not null) { closed++; Console.WriteLine($"  {site.Record.Name}: not usable ({why})"); continue; }
            done++;
            named += mine.Count; right += mine.Count(game!.Contains); made += game!.Count; missed += game.Count(g => !mine.Contains(g));
            Console.WriteLine($"  {site.Record.Name} as '{Lab.Db.Find(version)!.Name}': named {mine.Count}, right {mine.Count(game.Contains)}, game makes {game.Count}");
        }

        Say.Check(done >= Math.Min(3, cases.Count - closed) && done > 0 && made > 0 && missed == 0 && right >= named * 0.95,
            $"6.1 override applied: {done} towns ({cases.Count} possible), {right} of {named} leads right, {missed} of {made} missed");
    }

    #endregion

    #region 6.2 Time

    internal static void Time(string? save)
    {
        Lab.Setup(seen: false);
        using var b = Lab.MakeWorld(save, save is null ? 616UL : 1, mod: true);
        b.EnsurePools();
        M("EnsureWild").Invoke(b.Population, [b.World]);
        var times = new List<(double Ms, string Id)>();
        var states = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var watch = new Stopwatch();
        var error = b.Run(w =>
        {
            foreach (string id in Lab.Catalog.Targets.Order(StringComparer.Ordinal))
            {
                watch.Restart();
                var now = b.Mod!.Look(w, id);
                times.Add((watch.Elapsed.TotalMilliseconds, id));
                string state = now.Why == ClosedWhy.None ? now.Standing.ToString() : $"{now.Standing} {now.Why}";
                states[state] = states.GetValueOrDefault(state) + 1;
            }
        });
        string title = save is null ? "new world" : "save copy";
        var sorted = times.Select(t => t.Ms).Order().ToList();
        double p95 = sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
        Console.WriteLine($"6.2 {title}: where the targets stand: {string.Join(", ", states.Select(s => $"{s.Key} {s.Value}"))}");
        Say.Check(error is null && times.Count == Lab.Catalog.Targets.Count && p95 <= 50 && sorted[^1] <= 200,
            $"6.2 {title}: {times.Count} targets, first {times[0].Ms:F1} ms, median {sorted[sorted.Count / 2]:F1}, 95% {p95:F1} (50), most {sorted[^1]:F1} (200, {Lab.Names([times.MaxBy(t => t.Ms).Id])})");
    }

    #endregion

    #region 6.3 and 6.4 Roaming

    internal static void Roaming()
    {
        Lab.Setup(seen: false);
        using var b = Lab.MakeWorld(null, 621);
        var (world, pop, data) = (b.World, b.Population, b.Data);
        b.EnsurePools();
        Say.Check(pop.WildSites.Count == 0 && Lab.Catalog.Targets.Any(t => Lab.Leads.Roams(world, pop, data, t) is null),
            "6.4 before the wild is laid out, someone who could roam cannot be told");
        M("EnsureWild").Invoke(pop, [world]);

        // 6.3.
        int must = 0, always = 0, may = 0, without = 0;
        var missing = new List<string>();
        foreach (string id in Lab.Who.SquadsOf.Keys.Order(StringComparer.Ordinal))
            foreach (string squad in Lab.Who.SquadsOf[id])
            {
                var template = SquadTemplate.From(Lab.Db.Find(squad)!);
                if (!template.WorldState.All(w => IWorldStates.Passes(pop.States, Lab.Db, w.Id, w.V0))) continue;
                bool sure = Lab.Leads.MustInclude(template, id, pop.States);
                int got = 0, built = 0;
                for (ulong key = 1; key <= 40; key++)
                {
                    if (Lab.BuildOne.Invoke(pop, [template, -1, null, key * 1_000_003, 622UL, Vector2.Zero, 0, null, -1, null, world.Tick]) is not { } one) continue;
                    built++;
                    if (((IEnumerable)Lab.Get(one, "Members")!).Cast<object>().Any(m => ((MemberPlan)Lab.Get(m, "Plan")!).RecordId == id)) got++;
                }

                if (sure)
                {
                    must++;
                    if (got == 40 && built == 40) always++;
                    else missing.Add($"{Lab.Names([id])} in {Lab.Db.Find(squad)!.Name}: {got} of {built}");
                }
                else
                {
                    may++;
                    if (got < built) without++;
                }
            }

        foreach (string m in missing.Take(8)) Console.WriteLine("  " + m);
        Say.Check(must >= 5 && always == must, $"6.3 must include: {always} of {must} squads had the target in all 40 (at least 5 squads)");
        Say.Check(may == 0 || without > 0, $"6.3 control: {without} of {may} squads that need not include the target were made without them at least once");

        // 6.4.
        var zones = Members.Side(pop, world);
        var sectors = pop.WildSites.Where(s => s.Kind == WildKind.Sector).ToList();
        var buildSector = M("BuildSector");
        object share = M("WorldShareOf").Invoke(pop, [world])!;
        List<object> Make(WildSite site, ulong seed) => ((IEnumerable)Lab.Get(buildSector.Invoke(pop,
            [site, 0L, seed, world.Walkability, null, Array.Empty<Vector2>(), zones, null, share, -1, int.MaxValue, null, world.Tick])!, "Squads")!).Cast<object>().ToList();
        bool Spawns(WildSite s) => PopulationSystem.HomelessCount(data.Biomes!.Groups[s.Group], pop.Settings.PopulationMultiplier) >= 1
            && data.Biomes.Groups[s.Group].HomelessSpawns.Any(e => e.V0 > 0);
        var closed = sectors.Where(s => Spawns(s) && !Leads.SectorSends(pop, data, s, zones)).ToList();
        var open = sectors.Where(s => Spawns(s) && Leads.SectorSends(pop, data, s, zones)).ToList();
        int madeInClosed = closed.Sum(s => ((ulong[])[623, 624, 625]).Sum(seed => Make(s, seed).Count));
        int openThatMade = open.Where((_, i) => i % Math.Max(1, open.Count / 60) == 0).Count(s => Make(s, 623).Count > 0);
        Say.Check((closed.Count >= 20 || closed.Count == sectors.Count(s => Spawns(s)) - open.Count) && closed.Count > 0 && madeInClosed == 0,
            $"6.4 {closed.Count} sectors that cannot send squads made {madeInClosed} over 3 seeds (at least 20 sectors, or all there are)");
        Say.Check(openThatMade > 0, $"6.4 control: of a sample of the {open.Count} other sectors, {openThatMade} made squads");

        var roamers = new Dictionary<string, HashSet<int>>(StringComparer.Ordinal);
        foreach (string id in Lab.Catalog.Targets.Order(StringComparer.Ordinal))
            if (Lab.Leads.Roams(world, pop, data, id) is { Count: > 0 } regions)
                roamers[id] = [.. regions.Select(r => Enumerable.Range(0, data.Biomes!.Groups.Count).First(g => data.Biomes.Groups[g].Id == r.Id))];
        var seen = new HashSet<string>(StringComparer.Ordinal);
        int withoutThem = 0, squadsMade = 0;
        for (ulong seed = 631; seed <= 670 && seen.Count < roamers.Count; seed++)
            foreach (var s in open)
            {
                var here = roamers.Where(r => !seen.Contains(r.Key) && r.Value.Contains(s.Group)).Select(r => r.Key).ToList();
                if (here.Count == 0) continue;
                foreach (object squad in Make(s, seed))
                {
                    string template = ((SquadPlan)Lab.Get(squad, "Plan")!).Template.Id;
                    foreach (string id in here.Where(id => Lab.Leads.WildSquads(data.Biomes!.Groups[s.Group], id, pop.States).Contains(template)))
                    {
                        squadsMade++;
                        if (((IEnumerable)Lab.Get(squad, "Members")!).Cast<object>().Any(m => ((MemberPlan)Lab.Get(m, "Plan")!).RecordId == id)) seen.Add(id);
                        else withoutThem++;
                    }
                }
            }

        Console.WriteLine($"6.4 targets that can roam: {roamers.Count} ({Lab.Names(roamers.Keys)}); made by the game: {Lab.Names(seen)}; not made in 40 seeds: {Lab.Names(roamers.Keys.Except(seen))}");
        Say.Check(withoutThem == 0 && squadsMade > 0, $"6.4 every squad of those kinds that the game made had its target ({squadsMade} squads, {withoutThem} without)");
        if (seen.Count < 3) Say.Check(false, $"6.4 NOT TESTED: the game made {seen.Count} roaming targets (3 needed)");
        else Say.Check(true, $"6.4 the game made {seen.Count} of the {roamers.Count} targets in a region the mod names (3 needed)");
    }

    #endregion

    #region 6.5 The four places, and 6.6 closed

    /// <summary>Makes the towns that hold targets, and gives each one back with the squad and the town it is in.</summary>
    static List<(CharacterId Id, string Record, Squad Squad)> MakeTargets(Lab.Bench b, World w, int most)
    {
        var made = new List<(CharacterId, string, Squad)>();
        foreach (var site in b.Data.Sites)
        {
            if (made.Count >= most) break;
            if (Lab.Predict(b, site).People.Count == 0) continue;
            var squads = w.Squads.All.Select(s => s.Id).ToHashSet();
            Lab.LoadTown.Invoke(b.Population, [w, site, b.StateOf(site.Index)]);
            foreach (var squad in w.Squads.All.Where(s => !squads.Contains(s.Id)))
                foreach (var id in squad.Members)
                    if (w.Characters.Cold(id.Slot) is { } c && Lab.Catalog.Targets.Contains(c.RecordId)) made.Add((id, c.RecordId, squad));
        }

        return made;
    }

    static Vector2 Flat(Vector3 v) => new(v.X, v.Z);

    internal static void Places(string saveCopy)
    {
        Lab.Setup(seen: false);
        using (var b = Lab.MakeWorld(null, 641, mod: true))
        {
            b.EnsurePools();
            M("EnsureWild").Invoke(b.Population, [b.World]);
            var error = b.Run(w =>
            {
                Found? Find(string id) => People.Find(w, b.Population, b.Data, id);
                var made = MakeTargets(b, w, 12).Where(m => w.Uniques.Find(m.Record)?.Handle == m.Id).DistinctBy(m => m.Record).ToList();
                Say.Check(made.Count >= 8, $"6.5 set-up: {made.Count} targets made by the game (at least 8)");

                string nobody = Lab.Catalog.Targets.First(t => made.All(m => m.Record != t) && !w.Uniques.IsClaimed(t));
                Say.Check(Find(nobody) is null, "6.5 someone who does not exist is found nowhere");

                // In the world.
                int world = made.Count(m => Find(m.Record) is { In: KeptIn.World, Dead: false, Caged: false, Yours: false } f && f.Id == m.Id
                    && f.At == Flat(w.Characters.Next[m.Id.Slot].Position) && f.Cold == w.Characters.Cold(m.Id.Slot));
                Say.Check(world == made.Count, $"6.5 in the world: {world} of {made.Count} found, with their place");

                // Stored: out of the world in a squad that has travelled. The game then puts them back.
                var (id, record, squad) = made[0];
                var cold = w.Characters.Cold(id.Slot)!;
                var at = w.Characters.Next[id.Slot].Position;
                var site = b.Data.Sites[squad.Town];
                var travelled = new Vector2(350, -220);
                var platoon = new Platoon { Id = w.Platoons.NextId(), Origin = site.Index, TemplateId = squad.TemplateId, Faction = squad.Faction, Key = 77 };
                platoon.Stored = new StoredSquad { Name = "test", Pinned = false, Anchor = Flat(at) };
                platoon.Position = Flat(at) + travelled;
                platoon.Stored.Members.Add(new StoredMember(cold, at, 0, true));
                w.Characters.Next[id.Slot].Alive = false;   // out of the world
                w.Platoons.Add(platoon);
                var stored = Find(record);
                var back = (Squad)M("SpawnStored").Invoke(b.Population, [w, platoon, platoon.Stored])!;
                var placed = Flat(w.Characters.Next[back.Members[0].Slot].Position);
                Say.Check(stored is { In: KeptIn.Stored } && Vector2.Distance(stored.At, placed) <= 1 && Vector2.Distance(Flat(at), placed) > 100,
                    $"6.5 stored: found {stored?.In}, {(stored is null ? -1 : Vector2.Distance(stored.At, placed)):F2} units from where the game puts them (1), after their squad travelled {travelled.Length():F0}");
                Say.Check(Find(record) is { In: KeptIn.World }, "6.5 stored: back in the world, they are found there");

                // Stored and asleep in a bed the game knows: back in the bed, however far the squad has travelled.
                (id, record, squad) = made[3];
                cold = w.Characters.Cold(id.Slot)!;
                var bed = ((IDictionary)typeof(FixtureRegistry).GetField("_byId", Lab.Any)!.GetValue(w.Fixtures)!).Values.Cast<Fixture>()
                    .First(f => f.Kind == FixtureKind.Bed && f.Occupant.IsNone);
                (cold.InSomething, cold.InWhat) = (HeldState.Bed, bed.Id);
                typeof(FixtureRegistry).GetMethod("Bind", Lab.Any, [typeof(World)])!.Invoke(w.Fixtures, [w]);   // the game lays them down
                at = w.Characters.Next[id.Slot].Position;
                var sleeping = new Platoon { Id = w.Platoons.NextId(), Origin = squad.Town, TemplateId = squad.TemplateId, Faction = squad.Faction, Key = 78 };
                sleeping.Stored = new StoredSquad { Name = "asleep", Pinned = false, Anchor = Flat(at) };
                sleeping.Position = Flat(at) + travelled;
                sleeping.Stored.Members.Add(new StoredMember(cold, at, 0, true));
                w.Characters.Next[id.Slot].Alive = false;
                w.Platoons.Add(sleeping);
                var asleep = Find(record);
                back = (Squad)M("SpawnStored").Invoke(b.Population, [w, sleeping, sleeping.Stored])!;
                placed = Flat(w.Characters.Next[back.Members[0].Slot].Position);
                Say.Check(asleep is { In: KeptIn.Stored } && Vector2.Distance(asleep.At, placed) <= 1 && Vector2.Distance(sleeping.Position, placed) > 200,
                    $"6.5 stored and asleep: found {asleep?.In}, {(asleep is null ? -1 : Vector2.Distance(asleep.At, placed)):F2} units from where the game puts them (1), "
                    + $"{Vector2.Distance(sleeping.Position, placed):F0} from their squad");

                // Left behind in the wild.
                (id, record, squad) = made[1];
                cold = w.Characters.Cold(id.Slot)!;
                at = w.Characters.Next[id.Slot].Position;
                var keptType = Lab.Pop.GetNestedType("KeptWild", Lab.Any)!;
                var keptField = Lab.Pop.GetField("_keptWild", Lab.Any)!;
                var keptStored = new StoredSquad { Name = "test wild", Pinned = false, Anchor = Flat(at) };
                keptStored.Members.Add(new StoredMember(cold, at, 0, true));
                w.Characters.Next[id.Slot].Alive = false;
                var wild = b.Population.WildSites.First(s => s.Kind == WildKind.Sector);
                object kept = Activator.CreateInstance(keptType, Lab.Any, null, [keptStored, squad.TemplateId, squad.Faction, 0L, 1, Flat(at), 300f], null)!;
                var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(keptType))!;
                list.Add(kept);
                ((IDictionary)keptField.GetValue(b.Population)!)[wild.Index] = list;
                var found = Find(record);
                object wildState = ((Array)Lab.Pop.GetField("_wildStates", Lab.Any)!.GetValue(b.Population)!).GetValue(wild.Index)!;
                M("SpawnKeptWild").Invoke(b.Population, [w, wild.Index, wildState]);
                var again = Find(record);
                Say.Check(found is { In: KeptIn.Wild } && again is { In: KeptIn.World } && Vector2.Distance(found.At, again.At) <= 1,
                    $"6.5 left in the wild: found {found?.In}, {(found is null || again is null ? -1 : Vector2.Distance(found.At, again.At)):F2} units from where the game puts them (1)");

                // In two places: the game's own link wins, then a living person before a body.
                (id, record, squad) = made[2];
                cold = w.Characters.Cold(id.Slot)!;
                var twin = new CharacterCold { RecordId = record, Name = "twin", Faction = cold.Faction };
                var hot = w.Characters.Next[id.Slot];
                hot.Position += new Vector3(5000, 0, 0);
                var twinId = w.Characters.Spawn(hot, twin, w.Tick);
                bool linked = Find(record)?.Id == id;
                w.Uniques.Bind(record, twinId);
                bool relinked = Find(record)?.Id == twinId;
                w.Uniques.Left(twinId);   // no link, as after a load for a recruit
                cold.Medical!.Kill();
                var living = Find(record);
                Say.Check(linked && relinked && living is { Dead: false } && living.Id == twinId,
                    $"6.5 in two places: the linked one wins ({linked}, {relinked}); without a link, the living one before the body ({living?.Id == twinId})");
                w.Uniques.Bind(record, id);
                var body = Find(record);
                Say.Check(body is { Dead: true } && body.Id == id, "6.5 the game's own link wins even when it is a body (the rule; run 1 to 4 of this check wrongly wanted the living one)");
            });
            Say.Check(error is null, "6.5 the new-world step ran");
        }

        // Known only from the save: 6.5 Saved.
        using var s = Lab.MakeWorld(saveCopy, 1, mod: true);
        var saving = typeof(World).Assembly.GetType("Meitou.Simulation.Saving.SavedCharacters")!;
        var prepare = saving.GetMethods(Lab.Any).Single(m => m.Name == "Prepare");
        var spawn = saving.GetMethods(Lab.Any).Single(m => m.Name == "Spawn" && m.GetParameters().Length == 8);
        object assembly = Lab.Pop.GetField("_assembly", Lab.Any)!.GetValue(s.Population)!;
        int offscreen = 0, right = 0, states = 0, gone = 0, backAgain = 0, remade = 0;
        float furthest = 0;
        var failed = s.Run(w =>
        {
            foreach (var p in w.Platoons.All.Where(p => p.Saved is not null && p.State == PlatoonState.Unloaded).ToList())
            {
                var targets = p.Saved!.Members.Where(m => !m.Gone && !m.Dead && Lab.Catalog.Targets.Contains(m.Source.RecordId)).ToList();
                if (targets.Count == 0) continue;

                p.Position += new Vector2(250, 130);   // the squad has travelled
                var before = targets.ToDictionary(m => m, m => People.Find(w, s.Population, s.Data, m.Source.RecordId), ReferenceEqualityComparer.Instance as IEqualityComparer<SavedMember>);
                p.Regenerate = true;
                if (targets.All(m => People.Find(w, s.Population, s.Data, m.Source.RecordId) is { Remade: true })) remade++;
                p.Regenerate = false;
                object built = prepare.Invoke(null, [p.Saved, s.Data, w.Saved!.Appearances, w.Saved])!;
                spawn.Invoke(null, [w, p, p.Saved, built, s.Data, assembly, p.Position, 300f]);
                foreach (var m in targets)
                {
                    offscreen++;
                    if (before[m] is not { In: KeptIn.Saved, NeverLoaded: true } was || !w.Characters.TryResolveNext(m.Live, out int slot)) { gone++; continue; }
                    var cold = w.Characters.Cold(slot)!;
                    float away = Vector2.Distance(was.At, Flat(w.Characters.Next[slot].Position));
                    furthest = Math.Max(furthest, away);
                    if (away <= 1) right++;
                    else Console.WriteLine($"  {cold.Name}: {away:F1} units away; held {cold.InSomething} in {cold.InWhat}; squad pinned {p.Pinned}, wild {p.Wild}; "
                        + $"saved at {Flat(m.Source.Position)}, the mod says {was.At}, the game put them at {Flat(w.Characters.Next[slot].Position)}");
                    bool sameLedger = was.Ledger(w, s.Data, out var ledger)
                        && Text(ledger) == Text(cold.Bounties);
                    if (was.Dead == (cold.Medical is { Dead: true }) && was.Caged == cold.IsImprisoned && was.Yours == cold.IsPlayer && sameLedger) states++;
                    else Console.WriteLine($"  {cold.Name}: dead {was.Dead}/{cold.Medical?.Dead}, caged {was.Caged}/{cold.IsImprisoned}, yours {was.Yours}/{cold.IsPlayer}, bounties {Text(ledger)} / {Text(cold.Bounties)}");
                    if (People.Find(w, s.Population, s.Data, m.Source.RecordId) is { In: KeptIn.World } now && now.Id == m.Live) backAgain++;
                }
            }
        });

        static string Text(BountyLedger? l) => l is null ? "none" : string.Join(",", l.Entries.Select(e => $"{e.Faction}:{e.Amount}:{e.Claimed}:{e.RaisedTick}"));
        Say.Check(failed is null && offscreen >= 5 && gone == 0 && right == offscreen,
            $"6.5 only in the save: {right} of {offscreen} targets found within 1 unit of where the game puts them after their squad travelled (furthest {furthest:F2}; not found {gone})");
        Say.Check(failed is null && offscreen > 0 && states == offscreen, $"6.5 only in the save: dead, caged, yours and bounties as the game then has them for {states} of {offscreen}");
        Say.Check(failed is null && offscreen > 0 && backAgain == offscreen && remade > 0,
            $"6.5 only in the save: once back, found in the world {backAgain} of {offscreen}; a squad to be made again is marked ({remade} squads)");
    }

    internal static void Closed()
    {
        Lab.Setup(seen: false);
        using var b = Lab.MakeWorld(null, 642, mod: true);
        b.EnsurePools();
        M("EnsureWild").Invoke(b.Population, [b.World]);
        var error = b.Run(w =>
        {
            w.Player.Faction = b.Data.PlayerFaction;
            (Standing, ClosedWhy) Look(string id) => (b.Mod!.Look(w, id).Standing, b.Mod.Look(w, id).Why);
            var made = MakeTargets(b, w, 30).Where(m => w.Uniques.Find(m.Record)?.Handle == m.Id).DistinctBy(m => m.Record)
                .Where(m => b.Mod!.Look(w, m.Record).Standing == Standing.Seen).ToList();
            Say.Check(made.Count >= 8, $"6.6 set-up: {made.Count} targets made, with a bounty (at least 8)");

            CharacterCold Cold(int i) => w.Characters.Cold(made[i].Id.Slot)!;
            void Is(int i, (Standing, ClosedWhy) want, string what) => Say.Check(Look(made[i].Record) == want, $"6.6 {what}: {Look(made[i].Record)}");

            Is(0, (Standing.Seen, ClosedWhy.None), "in the world with a bounty");
            Cold(0).Medical!.Kill();
            Is(0, (Standing.Closed, ClosedWhy.Dead), "dead");
            Cold(1).InSomething = HeldState.Imprisoned;
            Is(1, (Standing.Closed, ClosedWhy.Caged), "in a cage");
            Cold(1).InSomething = HeldState.None;
            w.Uniques.Captured(made[1].Record, true);
            Is(1, (Standing.Seen, ClosedWhy.None), "carried: the game marks them imprisoned, but they are in no cage");
            w.Uniques.Freed(made[1].Record);
            Is(1, (Standing.Seen, ClosedWhy.None), "freed");
            Cold(2).IsPlayer = true;
            Is(2, (Standing.Closed, ClosedWhy.Yours), "recruited");
            Cold(2).IsPlayer = false;
            foreach (var e in Cold(3).Bounties!.Entries) (e.Amount, e.RaisedTick) = (5000, w.Tick - (long)(0.04 * 5000 / (w.TickSeconds * 11.0 / 1200.0)) - 10);
            Is(3, (Standing.NoBounty, ClosedWhy.None), "a bounty of 5,000 that has run out, before the game removes it");
            Say.Check(b.Mod!.Look(w, made[3].Record).Reward?.Now == BountyNow.None, "6.6 and it reads 'no active bounty', not 'claimed'");
            foreach (var e in Cold(3).Bounties!.Entries) e.RaisedTick += 20;
            Is(3, (Standing.Seen, ClosedWhy.None), "the same bounty just before it runs out");
            foreach (var e in Cold(4).Bounties!.Entries) e.Claimed = true;
            Is(4, (Standing.NoBounty, ClosedWhy.None), "a claimed bounty");
            Say.Check(b.Mod.Look(w, made[4].Record).Reward?.Now == BountyNow.Claimed, "6.6 and it reads 'already claimed'");
            w.Characters.Next[made[5].Id.Slot].Alive = false;
            Is(5, (Standing.Cold, ClosedWhy.None), "claimed, but gone from every place");
            w.Uniques.Captured(made[5].Record, false);
            Is(5, (Standing.Closed, ClosedWhy.Caged), "claimed and gone, marked imprisoned");
            w.Uniques.Died(made[5].Record, false);
            Is(5, (Standing.Closed, ClosedWhy.Dead), "claimed and gone, marked dead");

            // Not made: starting as a prisoner is no reason to close a poster while a town can make them.
            string home = Lab.Catalog.Targets.Order(StringComparer.Ordinal).First(t => b.Mod.Look(w, t).Standing == Standing.Home);
            w.Uniques.Captured(home, false);
            Say.Check(!w.Uniques.IsClaimed(home) && Look(home) == (Standing.Home, ClosedWhy.None), $"6.6 not made but marked imprisoned, with a town: {Look(home)}");
            string cold = Lab.Catalog.Targets.Order(StringComparer.Ordinal).First(t => b.Mod.Look(w, t) is { Standing: Standing.Cold, Found: null, Facts.Claimed: false });
            w.Uniques.Captured(cold, false);
            Say.Check(Look(cold) == (Standing.Closed, ClosedWhy.Caged), $"6.6 not made, marked imprisoned, with no lead: {Look(cold)}");
        });
        Say.Check(error is null, "6.6 the step ran");
    }

    #endregion

    #region 6.7 Strength

    internal static void Strength()
    {
        Lab.Setup(seen: false);
        int people = 0, inside = 0, sameWeapons = 0, ranged = 0;
        var problems = new List<string>();
        foreach (ulong seed in (ulong[])[601, 602])
        {
            using var b = Lab.MakeWorld(null, seed);
            b.EnsurePools();
            var error = b.Run(w =>
            {
                foreach (var (id, record, _) in MakeTargets(b, w, int.MaxValue))
                {
                    if (!Lab.Who.Covered(record) || w.Characters.Cold(id.Slot) is not { Stats: { } stats, Race: { } race } cold) continue;
                    var locked = Likeness.Roll(b.Data, Lab.Who, record)!;
                    var look = Likeness.Rebuild(b.Data, record, locked.Look)!;
                    var expected = Fight.Expected(b.Data, Lab.Db.Find(record)!, look, [b.Data.Bodies.Race(look.Race)], 0, 0)!;
                    var real = Fight.Real(new Found(KeptIn.World, id, default, false, false, false, false, false, cold, null, null).Parts(b.Data)!, 0, 0)!;
                    people++;
                    if (expected.Stats.Any(x => x.High > x.Low)) ranged++;
                    bool all = true;
                    for (int i = 0; i < Fight.Six.Length; i++)
                        if (real.Stats[i].Low < expected.Stats[i].Low - 0.01f || real.Stats[i].Low > expected.Stats[i].High + 0.01f)
                        {
                            all = false;
                            problems.Add($"{cold.Name}: {Fighters.Names[i]} {real.Stats[i].Low} is not in {expected.Stats[i].Low} to {expected.Stats[i].High}");
                        }

                    if (all) inside++;
                    if (real.Weapons.SequenceEqual(expected.Weapons)) sameWeapons++;
                    else problems.Add($"{cold.Name}: weapons {string.Join("/", real.Weapons)}, expected {string.Join("/", expected.Weapons)}");
                }
            });
            Say.Check(error is null, $"6.7 world {seed}: the step ran");
        }

        foreach (string p in problems.Take(10)) Console.WriteLine("  " + p);
        Say.Check(people >= 300 && inside == people, $"6.7 strength: all six stats inside the range for {inside} of {people} people the game made (at least 300; {ranged} have a real range)");
        Say.Check(people > 0 && sameWeapons == people, $"6.7 weapons: the ones in the locked look are the ones they have for {sameWeapons} of {people}");
        Say.Check(ranged > 0 && ranged < people, $"6.7 control: some ranges are real ({ranged}) and some are a single number ({people - ranged})");
    }

    #endregion
}
