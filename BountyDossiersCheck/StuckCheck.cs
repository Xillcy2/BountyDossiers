using System.Collections;
using System.Reflection;
using BountyDossiers.Core;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace BountyDossiersCheck;

/// <summary>
/// The live run's quickload never finished: the game's own loading step kept saying it was not ready. The same save here, without our mod and with it
/// (its hooks too): whether that step gets ready, and if not, what it waits for. Reads the save; writes nothing.
/// </summary>
static class StuckCheck
{
    internal static void Run(string save)
    {
        Lab.Setup(seen: false);
        foreach (bool background in (bool[])[false, true])
        foreach (var (what, hooks, mod) in new[] { ("without our mod", false, false), ("with our hooks, without our system", true, false), ("with our mod", true, true) })
        {
            string name = $"{what}, {(background ? "built in the background as the game does" : "built in step")}";
            Lab.Lock(hooks);
            using var b = Lab.MakeWorld(save, 1, background ? 4 : 1, mod: mod, background: background);
            var w = b.World;
            var me = Enumerable.Range(0, w.Characters.HighWater).Where(i => w.Characters.Previous[i].Alive && w.Characters.Cold(i) is { IsPlayer: true }).ToList();
            if (me.Count == 0) { Say.Check(false, $"14 {name}: INVALID: nobody of the player's is in this save"); return; }
            var at = w.Characters.Previous[me[0]].Position;
            int steps = 0;
            bool ready = false;
            if (mod)
            {
                // What the game gives the mod from its part of the save, before the world starts.
                string file = Directory.EnumerateFiles(Path.Combine(save, "meitou-mods"), "*", SearchOption.AllDirectories).Single(f => Path.GetFileName(f).Contains("BountyDossiers"));
                b.Mod!.Read(new MemoryStream(Ours(file)));
                b.Mod!.Ready(w, true);
                var leads = Lab.Catalog.Names.Keys.Where(t => b.Mod.Of(t).Lead?.Places.Any(p => p.Radius > 0) == true).Order(StringComparer.Ordinal).ToList();
                var dead = leads.Where(t => b.Mod.Look(w, t) is { Why: ClosedWhy.Dead }).ToList();
                var shown = b.Mod.OnMap.Select(c => c.Target).Distinct().Order(StringComparer.Ordinal).ToList();
                Say.Check(dead.Count == 1 && shown.Count == leads.Count - 1 && leads.Except(dead).SequenceEqual(shown),
                    $"14 {name}: the live game's own save, loaded and before any step: {leads.Count} rumours with circles ({Lab.Names(leads)}), dead {Lab.Names(dead)}, on the map {Lab.Names(shown)}");
            }

            for (; steps < (background ? 4000 : 400) && !ready; steps++)
            {
                ready = w.PreparePopulation(at);
                if (background && !ready) Thread.Sleep(10);
            }

            Console.WriteLine($"14 {name}: {(ready ? "ready" : "NOT ready")} after {steps} steps at {at}; known people {(mod ? b.Mod!.OnMap.Select(c => c.Target).Distinct().Count().ToString() : "-")}");
            if (!ready) Waiting(b);
        }

        Lab.Lock(true);
        Say.Check(true, "14 (a diagnosis: read the lines above)");
    }

    /// <summary>The mod's own bytes, out of the game's file (<c>ModSaveFile</c>: MTMD, its format, how many systems, and for each its name, length and data).</summary>
    static byte[] Ours(string file)
    {
        using var r = new BinaryReader(File.OpenRead(file));
        if (new string(r.ReadChars(4)) != "MTMD" || r.ReadInt32() != 1 || r.ReadInt32() != 1 || r.ReadString() != "dossiers") throw new InvalidOperationException("INVALID: not the file that was expected");
        return r.ReadBytes(r.ReadInt32()) is { Length: > 4 } data ? data : throw new InvalidOperationException("INVALID: no data");
    }

    static void Waiting(Lab.Bench b)
    {
        object pop = b.Population;
        var wanted = Lab.Pop.GetMethods(Lab.Any).FirstOrDefault(m => m.Name == "Wanted" && m.GetParameters().Length == 2);
        foreach (var p in b.World.Platoons.All.Where(p => p.State == PlatoonState.Activating))
            Console.WriteLine($"   squad {p.Id} {p.TemplateId}, faction {b.Data.Factions[p.Faction].Name}, origin {p.Origin}, unmade {p.Unmade}, saved {p.Saved is not null}, stored {p.Stored is not null}, wanted {wanted?.Invoke(pop, [b.World, p])}, at {p.Position}");
        var active = (IEnumerable)Lab.Pop.GetField("_active", Lab.Any)!.GetValue(pop)!;
        var zones = active.Cast<object>().ToHashSet();
        foreach (var site in b.Data.Sites.Where(s => zones.Contains(s.Zone)))
        {
            object state = b.StateOf(site.Index);
            object? status = state.GetType().GetField("Status", Lab.Any)?.GetValue(state) ?? state.GetType().GetProperty("Status", Lab.Any)?.GetValue(state);
            if (status?.ToString() != "Loaded") Console.WriteLine($"   town {site.Town.Name} ({site.Index}): {status}");
        }
    }
}
