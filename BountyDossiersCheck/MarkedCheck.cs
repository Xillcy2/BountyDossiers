using System.Numerics;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Saving;

namespace BountyDossiersCheck;

/// <summary>
/// Squads the game has marked to be made again (m2/rules-offline.md, step 1). Since Meitou 0.25.0 (#1744) a load brings them in with the save's own
/// people, still marked. The game marks them here, never the check, and its own load step brings them in.
/// </summary>
static class MarkedCheck
{
    static Vector3 Ground(Vector2 at) => new(at.X, 0, at.Y);

    /// <summary>The game's load step, as behind its loading screen. Whether it got ready.</summary>
    internal static bool Load(Lab.Bench b, Vector2 at)
    {
        for (int i = 0; i < 400; i++)
            if (b.World.PreparePopulation(Ground(at))) return true;
        return false;
    }

    /// <summary>The targets known only from the save, with their squads.</summary>
    static List<(Platoon Squad, SavedMember Member, string Record)> OffScreen(Lab.Bench b) =>
    [
        .. from p in b.World.Platoons.All.ToList()
           where p is { Saved: not null, State: PlatoonState.Unloaded }
           from m in p.Saved!.Members
           where !m.Gone && !m.Dead && Lab.Catalog.Targets.Contains(m.Source.RecordId)
               && m.Source.Medical?.Bools.GetValueOrDefault("dead") != true
           select (p, m, m.Source.RecordId),
    ];

    static bool InWorld(World w, SavedMember m, out int slot)
    {
        // Between ticks the current table is the one IsAlive reads, not Next.
        slot = m.Live.Slot;
        return !m.Live.IsNone && w.Characters.IsAlive(m.Live);
    }

    internal static void Run(string saveCopy, bool measure)
    {
        Lab.Setup(seen: false);
        List<(int Squad, string Record, Vector2 At, bool Town)> all;
        using (var b = Lab.MakeWorld(saveCopy, 1))
            all = [.. OffScreen(b).Select(t => (t.Squad.Id, t.Record, t.Squad.Position, t.Squad.Pinned && t.Squad.Origin >= 0))];
        Console.WriteLine($"targets known only from the save: {all.Count}, {all.Count(t => t.Town)} of them in a town's own squad");

        // 1.1 How common it is, with nothing changed.
        int came = 0, marked = 0, squads = 0, markedSquads = 0, notReady = 0;
        foreach (var t in measure ? all : all[..1])
        {
            using var b = Lab.MakeWorld(saveCopy, 1);
            var member = OffScreen(b).First(x => x.Squad.Id == t.Squad && x.Record == t.Record).Member;
            if (!Load(b, t.At)) { notReady++; continue; }
            var loaded = b.World.Platoons.All.Where(p => p is { State: PlatoonState.Loaded, Saved: not null }).ToList();
            squads += loaded.Count;
            markedSquads += loaded.Count(p => p.Regenerate);
            if (!InWorld(b.World, member, out _)) { Console.WriteLine($"  {Lab.Names([t.Record])}: not in the world after the load step ({Why(b, t.Squad, t.At)})"); continue; }
            came++;
            if (b.World.Platoons.Find(t.Squad) is { Regenerate: true }) { marked++; Console.WriteLine($"  {Lab.Names([t.Record])}: in the world, squad MARKED"); }
        }

        Console.WriteLine($"1.1 (measured) after a load at each of them: {came} of {(measure ? all.Count : 1)} targets in the world, {marked} in a marked squad; "
            + $"{markedSquads} of {squads} save squads that came in are marked (counted once per load); load step not ready {notReady}");
        Say.Check(notReady == 0 && came > 0, $"1.1 set-up: the load step brought targets in ({came}, not ready {notReady})");

        // 1.2 to 1.4: real losses in one squad.
        bool done = false;
        foreach (var t in all.Where(t => t.Town))
        {
            using var b = Lab.MakeWorld(saveCopy, 1, mod: true);
            if (Losses(b, t.Squad, t.Record) is not { } member || !Load(b, t.At)) continue;
            var squad = b.World.Platoons.Find(t.Squad)!;
            if (!InWorld(b.World, member, out int slot) || squad is not { Regenerate: true, State: PlatoonState.Loaded }) continue;

            done = true;
            string name = Lab.Names([t.Record]);
            Say.Check(b.World.Characters.Cold(slot)!.RecordId == t.Record, $"1.2 {name}: the save's own person is in the world, and the GAME marked the squad");
            Report(b, t.Record, name);
            Control(saveCopy, t.Squad, t.Record, t.At, name);
            StillRefused(saveCopy, t.Squad, t.Record, name);
            break;
        }

        Say.Check(done, "1.2 set-up: a target of the save came in with a squad the game marked (else INVALID)");
    }

    static string Why(Lab.Bench b, int id, Vector2 at)
    {
        var active = (System.Collections.IEnumerable)Lab.Pop.GetField("_active", Lab.Any)!.GetValue(b.Population)!;
        return b.World.Platoons.Find(id) is not { } p ? "its squad is gone"
            : $"squad {p.State}, at {p.Position} (loaded at {at}), home {p.Origin}, pinned {p.Pinned}, marked {p.Regenerate}, replaced home {p.ReplacedHome}; "
                + $"its zone {Meitou.Data.World.WorldLayout.ZoneOf(p.Position.X, p.Position.Y)}, active {string.Join(" ", active.Cast<object>().Take(30))}";
    }

    /// <summary>The squad has lost all but one, as the game counts a save's squad.</summary>
    static SavedMember? Losses(Lab.Bench b, int squad, string record)
    {
        var found = OffScreen(b).FirstOrDefault(x => x.Squad.Id == squad && x.Record == record);
        if (found.Member is null) return null;
        found.Squad.Saved!.Source.Record.Ints["char count"] = 1;
        return found.Member;
    }

    static void Report(Lab.Bench b, string record, string name)
    {
        var poster = Lab.Catalog.Posters.Values.FirstOrDefault(p => p.Target == record);
        string text = "";
        bool allowed = false;
        var error = b.Run(w =>
        {
            var now = b.Mod!.Look(w, record);
            allowed = now is { Standing: Standing.Seen, Found.In: KeptIn.World, CanUpdate: true } && b.Mod.CanFill(w, record, Part.Strength)
                && b.Mod.CanFill(w, record, Part.Likeness);
            text = $"{now.Standing}, found {now.Found?.In}, made again later {now.Found?.Remade}, location {(Standings.Sells(now.Standing) ? "for sale" : "not for sale")}, "
                + $"strength {(b.Mod.CanFill(w, record, Part.Strength) ? "for sale" : "REFUSED")}, likeness {(b.Mod.CanFill(w, record, Part.Likeness) ? "for sale" : "REFUSED")}, "
                + $"picture update {(now.CanUpdate ? "allowed" : "REFUSED")}";
        });
        Say.Check(error is null && text.Length > 0, $"1.3 (written down) {name} ({(poster is null ? "no poster" : poster.Name)}), standing in the world: {text}");
        Say.Check(error is null && allowed, $"1.5 {name}, in the world with their squad marked: strength, likeness and the picture update are all allowed (owner's answer E)");
    }

    /// <summary>1.5's other half: the game marks the squad while it is still out of the world.</summary>
    static void StillRefused(string saveCopy, int id, string record, string name)
    {
        using var b = Lab.MakeWorld(saveCopy, 1, mod: true);
        Losses(b, id, record);
        var squad = b.World.Platoons.Find(id)!;
        bool before = false, after = false, early = false;
        var error = b.Run(w =>
        {
            b.EnsurePools();
            bool Any() => b.Mod!.Look(w, record).CanUpdate || b.Mod.CanFill(w, record, Part.Strength) || b.Mod.CanFill(w, record, Part.Likeness);
            // The game can mark it in the world's first tick, before this step: the unmarked answer is then taken with the game's mark lifted for one look.
            early = squad.Regenerate;
            squad.Regenerate = false;
            before = Any();
            squad.Regenerate = early;
            if (!early) Lab.Pop.GetMethod("CheckRegeneration", Lab.Any)!.Invoke(b.Population, [w, squad.Origin]);
            if (squad is not { Regenerate: true, State: PlatoonState.Unloaded }) throw new InvalidOperationException("not marked, or not out of the world");
            after = Any();
        });
        Say.Check(error is null && before && !after,
            $"1.5 {name}, out of the world: allowed before the game marks the squad ({before}), all refused after ({!after}); marked by the game's own first tick: {early}; error {error?.Message ?? "none"}");
    }

    static void Control(string saveCopy, int id, string record, Vector2 at, string name)
    {
        using var b = Lab.MakeWorld(saveCopy, 1);
        var member = Losses(b, id, record)!;
        var squad = b.World.Platoons.Find(id)!;
        var error = b.Run(w =>
        {
            b.EnsurePools();
            Lab.Pop.GetMethod("CheckRegeneration", Lab.Any)!.Invoke(b.Population, [w, squad.Origin]);
            if (!squad.Regenerate) throw new InvalidOperationException("the game did not mark the squad");
            Lab.Pop.GetMethod("Activate", Lab.Any)!.Invoke(b.Population, [w, squad]);
        });
        Say.Check(error is null && squad.State == PlatoonState.Loaded && member.Gone && !InWorld(b.World, member, out _),
            $"1.4 control: outside a load the game makes {name}'s squad again, and the save's person is gone (squad {squad.State}, gone {member.Gone}, error {error?.Message ?? "none"})");
    }
}
