using System.Diagnostics;
using System.Reflection;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;

namespace BountyDossiersCheck;

/// <summary>Step 4 of M3 (plan-m3.md): which circles the map shows, in real worlds.</summary>
static class CircleCheck
{
    static readonly MethodInfo s_all = typeof(DossierSystem).GetMethod("CheckAllCircles", Lab.Any)!, s_one = typeof(DossierSystem).GetMethod("CheckCircle", Lab.Any)!;

    static byte[] Save(IReadOnlyCollection<KeyValuePair<string, Dossier>> dossiers)
    {
        var m = new MemoryStream();
        DossierFile.Write(m, dossiers);
        return m.ToArray();
    }

    static int Of(DossierSystem mod, string target) => mod.OnMap.Count(c => c.Target == target);

    static Dossier Known(LeadKind kind, params Place[] places) => new() { Lead = new Lead(kind, 100, 5, places, kind == LeadKind.Home) };
    static Place Round(float x) => new("", "", x, 0, Circles.Radius);

    /// <summary>The most ticks until a target has this many circles (-1: never in 600).</summary>
    static int Until(BuyingCheck.Stage s, string target, int want)
    {
        for (int t = 0; t <= DossierSystem.CirclesWithin; t++)
        {
            if (Of(s.Mod, target) == want) return t;
            s.W.RunTick();
        }

        return -1;
    }

    internal static void Run(string saveCopy)
    {
        Lab.Setup(seen: false);
        using (var s = new BuyingCheck.Stage(691)) Changes(s);
        FromSave(saveCopy);
    }

    static void Changes(BuyingCheck.Stage s)
    {
        var (w, mod) = (s.W, s.Mod);
        var posters = Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).ToList();
        var seen = posters.Where(p => mod.Look(w, p.Target!).Standing == Standing.Seen).ToList();
        var home = posters.Where(p => mod.Look(w, p.Target!).Standing == Standing.Home).ToList();
        if (seen.Count < 4 || home.Count < 2) { Say.Check(false, $"11 INVALID: {seen.Count} posters of people here (4), {home.Count} of people not made (2)"); return; }
        Say.Check(mod.OnMap.Count == 0, "11.1 nothing known: no circles");

        // Bought: there at once, while paused.
        var (a, h) = (seen[0], home[0]);
        foreach (var p in (Poster[])[a, h]) { s.Give(p.Id); s.AtBar(); s.Open(p.Id); }
        Say.Check(mod.OnMap.Count == 0, "11.1 opened, nothing bought: no circles");
        long tick = w.Tick;
        s.Buy(h.Id, h.Target!, Part.Location);
        s.Open(a.Id);
        s.Buy(a.Id, a.Target!, Part.Location);
        var lead = mod.Of(h.Target!).Lead!;
        Say.Check(w.Tick == tick && Of(mod, a.Target!) == 1 && Of(mod, h.Target!) == lead.Places.Count && mod.OnMap.All(c => c.Radius == Circles.Radius && c.Several == (c.Target == h.Target && lead.Places.Count > 1))
            && mod.OnMap.Where(c => c.Target == h.Target).Select(c => (c.X, c.Z)).SequenceEqual(lead.Places.Select(p => (p.X, p.Z))) && mod.OnMap.First(c => c.Target == a.Target).Name == a.Name,
            $"11.1 bought: a circle for {a.Name} and {lead.Places.Count} for {h.Name}, exactly as sold, while paused");

        // No circles for the kinds without a place, and the name is the first poster's.
        byte[] before = s.File();
        mod.Read(new MemoryStream(Save(new Dictionary<string, Dossier>
        {
            [seen[1].Target!] = Known(LeadKind.Roams, new Place("g", "g", 0, 0, 0)), [seen[2].Target!] = Known(LeadKind.Raids, new Place("f", "f", 0, 0, 0)),
            [seen[3].Target!] = new Dossier { Strength = new Strength(1, 1, [.. Enumerable.Repeat(new Stat(1, 1), 6)], [], true, false) }, ["no-poster"] = Known(LeadKind.Seen, Round(1)),
        })));
        mod.Ready(w, true);
        Say.Check(mod.OnMap.Count == 0, "11.2 roamers, raids, strength alone, and someone no poster is about: no circles");
        var twice = Lab.Catalog.Posters.Values.Where(p => p.Target is not null).GroupBy(p => p.Target!).FirstOrDefault(g => g.Count() > 1);
        Say.Check(twice is not null && Lab.Catalog.NameOf(twice.Key) == twice.MinBy(p => p.Id, StringComparer.Ordinal)!.Name, $"11.2 with two posters, the name is the first id's ({twice?.Count() ?? 0} posters)");

        // Loads. Read alone changes nothing on the map; the world that runs does; another world's circles are never shown.
        mod.Read(new MemoryStream(before));
        Say.Check(DossierSystem.Current == mod && mod.OnMap.Count == 0, "11.3 read, but not running yet: no circles");
        mod.Ready(w, true);
        Say.Check(mod.OnMap.Count == 1 + lead.Places.Count && w.Tick >= tick, "11.3 ready: the circles are back, before any tick");
        using (var other = Lab.MakeWorld(null, 692, mod: true))
        {
            other.Mod!.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { [seen[1].Target!] = Known(LeadKind.Seen, Round(1)) })));
            Say.Check(DossierSystem.Current == mod && Of(DossierSystem.Current, seen[1].Target!) == 0 && Of(DossierSystem.Current, a.Target!) == 1, "11.3 a load that fails after reading: the running world's circles stay");
            other.Mod.Ready(other.World, true);
            Say.Check(DossierSystem.Current == other.Mod && Of(other.Mod, seen[1].Target!) == 1 && Of(other.Mod, a.Target!) == 0, "11.3 the other world runs: its circles only");
        }

        using (var fresh = Lab.MakeWorld(null, 693, mod: true))
        {
            fresh.Mod!.Ready(fresh.World, false);
            Say.Check(DossierSystem.Current!.OnMap.Count == 0, "11.3 a new game: none");
        }

        mod.Ready(w, true);

        // Dead, locked up and freed, with you: by itself, with no poster.
        mod.Read(new MemoryStream(Save(seen.Take(4).ToDictionary(p => p.Target!, _ => Known(LeadKind.Seen, Round(1))))));
        mod.Ready(w, true);
        foreach (var p in seen) s.Take(p.Id);
        Say.Check(mod.OnMap.Count == 4 && mod.View is null, "11.4 set-up: four circles, and no poster open or carried");
        s.Change(x => mod.Look(x, seen[0].Target!).Found!.Cold!.Medical!.Kill());
        int dead = Until(s, seen[0].Target!, 0);
        Say.Check(dead >= 0 && mod.OnMap.Count == 3, $"11.4 dead: gone within {dead} ticks, the others stay");
        var person = mod.Look(w, seen[1].Target!).Found!;
        s.Change(x => x.Fixtures.Imprison(x, person.Id, x.Fixtures.All.First(f => f.Kind == FixtureKind.Cage && FixtureRegistry.IsFree(x.Characters, f))));
        bool caged = person.Cold!.IsImprisoned;
        int locked = Until(s, seen[1].Target!, 0);
        s.Change(x => x.Fixtures.ReleaseHeld(x, person.Id));
        int freed = Until(s, seen[1].Target!, 1);
        Say.Check(caged && locked >= 0 && freed >= 0, $"11.4 locked up (by the game: {caged}): gone within {locked} ticks; freed: back within {freed}");
        s.Change(x => mod.Look(x, seen[2].Target!).Found!.Cold!.IsPlayer = true);
        Say.Check(Until(s, seen[2].Target!, 0) >= 0, "11.4 with you: gone");
        s.Change(x => { var c = mod.Look(x, seen[3].Target!).Found!.Cold!; c.Bounties = null; });
        for (int t = 0; t < DossierSystem.CirclesWithin; t++) w.RunTick();
        Say.Check(mod.Look(w, seen[3].Target!).Standing == Standing.NoBounty && Of(mod, seen[3].Target!) == 1, "11.4 no bounty left: the circle stays");

        // An open poster that closes takes its circle with it at once, while paused.
        s.Give(seen[3].Id);
        s.AtBar();
        s.Open(seen[3].Id);
        mod.Look(w, seen[3].Target!).Found!.Cold!.Medical!.Kill();
        tick = w.Tick;
        s.Open(seen[3].Id);
        Say.Check(w.Tick == tick && mod.View is { Standing: Standing.Closed } && Of(mod, seen[3].Target!) == 0, "11.4 a poster opened while paused, its person dead: the circle goes at once");

        // A load that stays paused leaves out the dead.
        byte[] file = s.File();
        mod.Read(new MemoryStream(file));
        mod.Ready(w, true);
        Say.Check(w.Tick == tick && Of(mod, seen[0].Target!) == 0 && Of(mod, seen[2].Target!) == 0 && Of(mod, seen[3].Target!) == 0 && Of(mod, seen[1].Target!) == 1,
            "11.5 loaded and still paused: only the free one's circle");

        // Made but not found, and not made: the game's own list (its own calls).
        string made = home[0].Target!, never = home[1].Target!;
        mod.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { [made] = Known(LeadKind.Home, Round(1)), [never] = Known(LeadKind.Home, Round(2)) })));
        mod.Ready(w, true);
        var entries = (System.Collections.IDictionary)UniqueRegistry().GetField("_entries", Lab.Any)!.GetValue(w.Uniques)!;
        void List(string target, UniqueState state, bool claimed) => s.Change(_ =>
        {
            var entry = new UniqueEntry();
            foreach (var (name, value) in new (string, object)[] { ("State", state), ("Claimed", claimed) }) typeof(UniqueEntry).GetProperty(name)!.SetValue(entry, value);
            entries[target] = entry;
        });
        bool At(string target, UniqueState state, bool claimed, bool gone)
        {
            List(target, state, claimed);
            s.Change(x => s_all.Invoke(mod, [x]));
            return Of(mod, target) == (gone ? 0 : 1);
        }

        Say.Check(At(made, UniqueState.Alive, true, false) && At(made, UniqueState.Imprisoned, true, true) && At(made, UniqueState.Dead, true, true), "11.6 made but not found: the game's list decides");
        Say.Check(At(never, UniqueState.Alive, false, false) && At(never, UniqueState.Imprisoned, false, false) && At(never, UniqueState.Dead, false, true), "11.6 not made: gone only when the list says dead");

        Moves(s, home.Where(p => p.Target != made && p.Target != never).ToList());
        Timed(s, posters);
    }

    static Type UniqueRegistry() => typeof(World).GetProperty("Uniques")!.PropertyType;

    /// <summary>A rumour that moves takes its circles along, and a refunded one loses them.</summary>
    static void Moves(BuyingCheck.Stage s, List<Poster> homes)
    {
        var (w, mod, data) = (s.W, s.Mod, s.B.Data);
        var pools = Members.Pools(s.B.Population, data)!;
        var pick = homes.Select(p => (Poster: p, Now: mod.Look(w, p.Target!))).FirstOrDefault(x => x.Now is { Standing: Standing.Home, Towns.Count: >= 2 });
        if (pick.Poster is not { } q) { Say.Check(false, "11.7 INVALID: nobody here is rumoured in two towns"); return; }
        s.Give(q.Id);
        s.AtBar();
        s.Open(q.Id);
        s.Buy(q.Id, q.Target!, Part.Location);
        var all = mod.Of(q.Target!);
        mod.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { [q.Target!] = all with { Lead = all.Lead! with { Places = [all.Lead.Places[0]] } } })));
        mod.Ready(w, true);
        var first = mod.OnMap.Single();
        s.Change(_ => pools[pick.Now.Towns[0]] = new Meitou.Simulation.Population.SitePools { Started = true });
        s.AtBar();
        s.Open(q.Id);
        Say.Check(mod.View is { News: RumourNews.Moved } && mod.OnMap.Count == all.Lead!.Places.Count - 1 && mod.OnMap.All(c => (c.X, c.Z) != (first.X, first.Z)), $"11.7 a moved rumour: its circles moved ({mod.View?.News}, {mod.OnMap.Count})");
        s.Change(_ => { foreach (int town in pick.Now.Towns) pools[town] = new Meitou.Simulation.Population.SitePools { Started = true }; });
        s.AtBar();
        s.Open(q.Id);
        Say.Check(mod.View is { News: RumourNews.Refunded } && mod.OnMap.Count == 0, $"11.7 a refunded rumour: its circles are gone ({mod.View?.News})");
    }

    static void Timed(BuyingCheck.Stage s, List<Poster> posters)
    {
        var (w, mod) = (s.W, s.Mod);
        mod.Read(new MemoryStream(Save(posters.ToDictionary(p => p.Target!, _ => Known(LeadKind.Home, Round(1), Round(2), Round(3), Round(4))))));
        mod.Ready(w, true);
        Say.Check(mod.OnMap.Select(c => c.Target).Distinct().Count() > posters.Count / 2, $"11.8 set-up: {posters.Count} people known, {mod.OnMap.Count} circles");
        Times("a new world", s.B, posters);

        // All are looked at within 20 seconds of play: every answer is made wrong by hand, and exactly that many ticks later all are right again.
        var gone = (HashSet<string>)typeof(DossierSystem).GetField("_gone", Lab.Any)!.GetValue(mod)!;
        var all = posters.Select(p => p.Target!).ToList();
        int wrong = 0;
        s.Change(x =>
        {
            s_all.Invoke(mod, [x]);
            var right = gone.ToHashSet();
            gone.Clear();
            gone.UnionWith(all.Where(t => !right.Contains(t)));
            wrong = all.Count;
            typeof(DossierSystem).GetField("_lastCircle", Lab.Any)!.SetValue(mod, "");
        });
        // Part of the way through, the first three lose their rumours (as a refund does): nobody after them may be skipped.
        for (int t = 0; t < DossierSystem.CirclesWithin / 2; t++) w.RunTick();
        s.Change(_ =>
        {
            foreach (string first in all.Order(StringComparer.Ordinal).Take(3))
            {
                typeof(DossierSystem).GetMethod("Set", Lab.Any)!.Invoke(mod, [first, mod.Of(first) with { Lead = null }]);
                all.Remove(first);
            }
        });
        for (int t = DossierSystem.CirclesWithin / 2 + 1; t < DossierSystem.CirclesWithin; t++) w.RunTick();
        var after = gone.ToHashSet();
        s.Change(x => s_all.Invoke(mod, [x]));
        after.SymmetricExceptWith(gone);
        Say.Check(wrong > 100 && after.Count == 0, $"11.8 {wrong} wrong answers, and three people taken off the list part of the way through: {after.Count} still wrong after {DossierSystem.CirclesWithin} ticks ({Lab.Names(after)})");
    }

    static void Times(string what, Lab.Bench b, List<Poster> posters)
    {
        var times = new List<double>();
        double all = 0;
        var watch = new Stopwatch();
        for (int round = 0; round < 3; round++)
            b.Run(w =>
            {
                foreach (var p in posters)
                {
                    watch.Restart();
                    s_one.Invoke(b.Mod, [w, p.Target!]);
                    if (round > 0) times.Add(watch.Elapsed.TotalMilliseconds);   // the first round only warms up
                }

                watch.Restart();
                s_all.Invoke(b.Mod, [w]);
                all = Math.Max(all, watch.Elapsed.TotalMilliseconds);
            });
        var sorted = times.Order().ToList();
        double p95 = sorted.Count == 0 ? double.NaN : sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
        Say.Check(p95 <= 2 && sorted[^1] <= 10 && all <= 200, $"11.8 {what}: one check 95% {p95:F2} ms (2), most {sorted[^1]:F2} (10); all {posters.Count} at a load {all:F1} ms (200)");
    }

    /// <summary>People known only from the save, right after a load, before any tick.</summary>
    static void FromSave(string saveCopy)
    {
        using var b = Lab.MakeWorld(saveCopy, 1, mod: true);
        var (w, mod) = (b.World, b.Mod!);
        var posters = Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).ToList();
        var only = (from p in w.Platoons.All
                    where p is { Saved: not null, State: PlatoonState.Unloaded }
                    from m in p.Saved!.Members
                    where !m.Gone && posters.Any(x => x.Target == m.Source.RecordId) && m.Source.Medical?.Bools.GetValueOrDefault("dead") != true
                    select m).ToList();
        if (only.Count < 2) { Say.Check(false, $"11.9 INVALID: {only.Count} people of posters known only from the save (2)"); return; }
        var (alive, killed) = (only[0].Source.RecordId, only[1].Source.RecordId);
        only[1].Source.Medical!.Bools["dead"] = true;   // in memory only: as a save in which they are dead
        mod.Read(new MemoryStream(Save(posters.ToDictionary(p => p.Target!, _ => Known(LeadKind.Seen, Round(1))))));
        mod.Ready(w, true);
        Say.Check(w.Tick == 0 && Of(mod, alive) == 1 && Of(mod, killed) == 0, $"11.9 known only from the save, loaded and still paused: {Lab.Names([alive])} has a circle ({Of(mod, alive)}), {Lab.Names([killed])}, dead in the save, has none ({Of(mod, killed)})");
        Times("the save copy", b, posters);
    }
}
