using System.Collections.Frozen;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using BountyDossiersTest;
using Meitou.Simulation;
using Meitou.Simulation.Factions;

namespace BountyDossiersCheck;

/// <summary>
/// Step 6 of M3 (plan-m3.md): one named test for every state, each on a real poster opened by the player's own command: what it says, its stamp, its
/// buttons and its circles.
/// </summary>
static class StatesCheck
{
    /// <summary>In a step, as the mod always looks: between steps the game's table still holds the step before, without anybody just made.</summary>
    static T In<T>(BuyingCheck.Stage s, Func<World, T> read)
    {
        T? answer = default;
        s.Change(x => answer = read(x));
        return answer!;
    }

    static Situation Now(BuyingCheck.Stage s, string target) => In(s, x => s.Mod.Look(x, target));

    internal static void Run()
    {
        Lab.Setup(seen: false);
        var posters = Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).ToList();
        using var s = new BuyingCheck.Stage(731);
        var (w, mod) = (s.W, s.Mod);
        var tested = new HashSet<(Standing, ClosedWhy)>();

        Page? Open(Poster p)
        {
            s.Give(p.Id);
            s.AtBar();
            s.Open(p.Id);
            var page = mod.View is { } v && v.Poster == p ? Words.Make(v.Facts) : null;
            return page;
        }

        void Is(string name, Poster? p, Standing standing, ClosedWhy why, StateStamp stamp, string notice, bool sells)
        {
            if (p is null) { Say.Check(false, $"13 {name}: INVALID: no poster of anybody in this state"); return; }
            var page = Open(p);
            var now = Now(s, p.Target!);
            bool right = page is not null && (now.Standing, now.Why) == (standing, why) && page.Stamp == stamp && page.Notice == notice && page.Buy.Length > 0 == sells
                && page.Rumour.Length > 0 == (sells && mod.Of(p.Target!).Lead is not null);
            if (right) tested.Add((standing, why));
            Say.Check(right, $"13 {name} ({p.Name}): {now.Standing} {now.Why}, stamp {page?.Stamp}, \"{page?.Notice}\", BUY '{page?.Buy}', rumour '{page?.Rumour}'");
        }

        Poster? First(Standing standing) => In(s, x => posters.FirstOrDefault(p => mod.Look(x, p.Target!).Standing == standing));
        void Deed(string deed, Poster? p)
        {
            string answer = "";
            s.Change(x => answer = Deeds.Do(x, s.B.Population, s.B.Data, deed, p?.Target ?? ""));
            if (!answer.Contains("\"done\":true")) Say.Check(false, $"13 INVALID: {deed} was not done for {p?.Name}: {answer}");
        }

        // The game's pools taken away: it cannot answer about anybody not made.
        var home = First(Standing.Home);
        var pools = Lab.Pop.GetFields(Lab.Any).First(f => f.FieldType == typeof(Meitou.Simulation.Population.SitePools[]));
        object? kept = pools.GetValue(s.B.Population);
        Is("Home", home, Standing.Home, ClosedWhy.None, StateStamp.None, "", true);
        if (home is not null)
        {
            pools.SetValue(s.B.Population, Array.CreateInstance(typeof(Meitou.Simulation.Population.SitePools), 0));
            Is("Can't tell yet", In(s, x => posters.FirstOrDefault(p => p != home && mod.Look(x, p.Target!).Standing == Standing.CannotTell)), Standing.CannotTell, ClosedWhy.None, StateStamp.None,
                "Nothing to go on yet. Look at this poster again later.", false);
            pools.SetValue(s.B.Population, kept);
        }

        Is("Seen", First(Standing.Seen), Standing.Seen, ClosedWhy.None, StateStamp.None, "", true);
        Is("Roams", First(Standing.Roams), Standing.Roams, ClosedWhy.None, StateStamp.None, "", true);
        Is("Cold", First(Standing.Cold), Standing.Cold, ClosedWhy.None, StateStamp.ColdTrail, "The trail is cold. Look at this poster again later.", false);

        // Closed, each way, with a circle that goes; and both kinds of no bounty, whose circle stays.
        var seen = In(s, x => posters.Where(p => mod.Look(x, p.Target!) is { Standing: Standing.Seen, Found.In: KeptIn.World } && mod.Of(p.Target!).Lead is null).Take(4).ToList());
        if (seen.Count < 4) { Say.Check(false, $"13 INVALID: {seen.Count} people here for the other states (4)"); return; }
        foreach (var p in seen) { Open(p); s.Buy(p.Id, p.Target!, Part.Location); }
        Say.Check(seen.All(p => mod.OnMap.Count(c => c.Target == p.Target) == 1), "13 set-up: four circles");
        // The search circle line: only with a circle, and at once when the setting changes, also while paused (RefreshPoster is what a change sends).
        bool Line(Poster p) { Open(p); return Shows(); }
        bool Shows() => Words.Make(mod.View!.Facts).Location?.Any(l => l.Left == "Search circle") == true;
        bool Set(bool circles)
        {
            Options.Current = Options.Current with { MapCircles = circles };
            long tick = w.Tick;
            s.Paused(new RefreshPoster { Tick = tick });
            return Shows() && w.Tick == tick;
        }

        bool line = Line(seen[0]), off = Set(false), on = Set(true);
        Say.Check(line && !off && on, $"13.4 the search circle line, paused: {line}, with the setting off {off}, on again {on}");
        if (First(Standing.Roams) is { } roams)
        {
            Open(roams);
            bool sold = s.Buy(roams.Id, roams.Target!, Part.Location).Refusal == Refusal.None;
            Say.Check(sold && !Line(roams), $"13.4 someone who roams ({roams.Name}; part 1 sold: {sold}) has no search circle line");
        }
        else Say.Check(false, "13.4 INVALID: nobody roams");

        Deed("kill", seen[0]);
        Is("Dead", seen[0], Standing.Closed, ClosedWhy.Dead, StateStamp.Dead, "They are dead. This case is closed.", false);
        Deed("cage", seen[1]);
        Is("Locked up", seen[1], Standing.Closed, ClosedWhy.Caged, StateStamp.Captured, "They are locked up. If they get out, this poster opens again.", false);
        s.Change(x => mod.Look(x, seen[2].Target!).Found!.Cold!.IsPlayer = true);
        Is("With you", seen[2], Standing.Closed, ClosedWhy.Yours, StateStamp.Recruited, "They are with you.", false);
        Deed("nobounty", seen[3]);
        Is("No bounty", seen[3], Standing.NoBounty, ClosedWhy.None, StateStamp.NoBounty, "No active bounty.", false);
        Say.Check(seen.Select(p => mod.OnMap.Count(c => c.Target == p.Target)).SequenceEqual([0, 0, 0, 1]), $"13 circles: none for the dead, locked up or yours; kept without a bounty ({string.Join(" ", seen.Select(p => mod.OnMap.Count(c => c.Target == p.Target)))})");
        Deed("free", seen[1]);
        Is("Freed", seen[1], Standing.Seen, ClosedWhy.None, StateStamp.None, "", true);
        Say.Check(mod.OnMap.Any(c => c.Target == seen[1].Target), "13 freed: the circle is back");
        s.Change(x =>
        {
            foreach (var e in mod.Look(x, seen[1].Target!).Found!.Cold!.Bounties!.Entries) e.Claimed = true;
        });
        Is("Claimed", seen[1], Standing.NoBounty, ClosedWhy.None, StateStamp.NoBounty, "Bounty already claimed.", false);
        Say.Check(mod.OnMap.Any(c => c.Target == seen[1].Target), "13 claimed: the circle stays");

        // Marked as locked up in the game's list, but not found: nothing is promised.
        string gone = In(s, x => posters.First(p => mod.Look(x, p.Target!) is { Found: null, Standing: Standing.Home } && mod.Of(p.Target!).Lead is null && p != home)).Target!;
        var entries = (System.Collections.IDictionary)typeof(World).GetProperty("Uniques")!.PropertyType.GetField("_entries", Lab.Any)!.GetValue(w.Uniques)!;
        s.Change(_ => entries[gone] = new UniqueEntry { Claimed = true, State = UniqueState.Imprisoned });
        Is("Locked up by the list only", posters.First(p => p.Target == gone), Standing.Closed, ClosedWhy.Caged, StateStamp.Captured, "They are locked up.", false);

        var cold = Lab.Catalog.Posters.Values.Where(p => p.Target is null).OrderBy(p => p.Id, StringComparer.Ordinal).First();
        Say.Check(Open(cold) is { Stamp: StateStamp.None, Notice: "No leads on this one", Buy: "", Rumour: "" }, $"13 a cold case ({cold.Name})");

        if (Raid()) tested.Add((Standing.Raids, ClosedWhy.None));
        var all = Enum.GetValues<Standing>().Where(x => x != Standing.Closed).Select(x => (x, ClosedWhy.None)).Concat(Enum.GetValues<ClosedWhy>().Where(x => x != ClosedWhy.None).Select(x => (Standing.Closed, x)));
        var missing = all.Where(x => !tested.Contains(x)).ToList();
        Say.Check(missing.Count == 0, $"13 every state was really shown on a poster: {tested.Count}; missing: {(missing.Count == 0 ? "none" : string.Join(", ", missing))}");
        Made();
    }

    /// <summary>
    /// No poster of these mods is about someone who only leads raids, so this world gets one: a cold case's poster, in a copy of the list. The leader is
    /// then made by the game's own code, as its spawn command makes anybody.
    /// </summary>
    static bool Raid()
    {
        var real = Lab.Catalog;
        string? leader;
        using (var look = new BuyingCheck.Stage(733))
            leader = In(look, x => real.Targets.Order(StringComparer.Ordinal).FirstOrDefault(t => Lab.Who.Covered(t) && look.Mod.Look(x, t).Standing == Standing.Raids));
        if (leader is null) { Say.Check(false, "13 Raids: INVALID: nobody only leads raids"); return false; }

        Say.Check(real.Posters.Values.All(p => p.Target != leader), $"13 Raids: no poster of these mods is about {Lab.Names([leader])}; a copy of the list gives them one");
        var poster = real.Posters.Values.Where(p => p.Target is null).OrderBy(p => p.Id, StringComparer.Ordinal).First() with { Target = leader };
        var posters = real.Posters.Values.Select(p => p.Id == poster.Id ? poster : p).ToFrozenDictionary(p => p.Id, StringComparer.Ordinal);
        var names = real.Names.Append(new(leader, poster.Name)).ToFrozenDictionary(StringComparer.Ordinal);
        Lab.Catalog = new Catalog { Targets = real.Targets, Posters = posters, Names = names };
        try
        {
            using var s = new BuyingCheck.Stage(733);
            var (w, mod) = (s.W, s.Mod);
            Page Open()
            {
                s.Open(poster.Id);
                return Words.Make(mod.View!.Facts);
            }

            s.Give(poster.Id);
            s.Place(s.Bar + new System.Numerics.Vector3(5000, 0, 0));
            long cats = w.Player.Money;
            Open();   // part 1 is free, so opening the poster away from any barkeep is enough
            w.GameHours += 2;
            var before = Open();
            bool right = mod.View!.Standing == Standing.Raids && before is { Stamp: StateStamp.None, Notice: "Everyone knows this, so it was free.", RumourReason: "Find a barkeep" }
                && mod.Of(leader).Lead is { Kind: LeadKind.Raids, Paid: 0 } && w.Player.Money == cats && mod.OnMap.Count == 0
                && before.Location!.All(l => l.Left != "Search circle");
            Say.Check(right, $"13 Raids: {mod.View.Standing}, '{before.Notice}', rumour '{before.Rumour}' ({before.RumourReason}), paid {cats - w.Player.Money}, circles {mod.OnMap.Count}");

            s.Change(x => s.B.Population.SpawnSandbox(x, leader, new System.Numerics.Vector2(s.Bar.X + 20000, s.Bar.Z), player: false, faction: Lab.Leads.Raids(leader)[0]));
            // Their bounty has a chance, and the game's own roll decides by id: the first id that wins it is used.
            s.Change(x => mod.Look(x, leader).Found!.Cold!.Bounties ??= Enumerable.Range(1, 1000)
                .Select(n => Meitou.Simulation.Crime.SpawnBounties.Roll(s.B.Data, Lab.Db.Find(leader), x.Seed, new CharacterId(n, 1), x.Tick)).FirstOrDefault(l => l is not null));
            var now = Now(s, leader);
            if (now.Standing != Standing.Seen) { Say.Check(false, $"13.2 INVALID: the raid leader was made, but is {now.Standing} {now.Why}"); return right; }

            var after = Open();
            Say.Check(Free(before) == Free(after),
                $"13.2 the raid leader now exists (their bounty: the game's roll, for the first id that wins it), and away from a barkeep the poster says the same\n   {Commands.PageText(before)}\n   {Commands.PageText(after)}");
            return right;
        }
        finally { Lab.Catalog = real; }
    }

    /// <summary>
    /// Everything on a page but what is free to see: the reward, who pays, and the prices worked out from it. With all three parts, UPDATE PICTURE is
    /// left out too: it is approved (spec section 7), free, and only works once they can be seen.
    /// </summary>
    static string Free(Page page)
    {
        string[] free = page.Known == 3 ? ["Reward", "Dead", "Payers", "CanUpdate", "UpdateReason", "Pulse"] : ["Reward", "Dead", "Payers"];
        return string.Join('\n', typeof(Page).GetProperties(Lab.Any).Where(p => p.GetIndexParameters().Length == 0 && p.GetMethod is { IsStatic: false } && p.Name != "EqualityContract" && !free.Contains(p.Name)).Select(p =>
            $"{p.Name}: " + (p.GetValue(page) switch
            {
                IEnumerable<Line> lines => string.Join(" / ", lines),
                string text => System.Text.RegularExpressions.Regex.Replace(text, @"c\.[\d,]+", "c.N"),
                var other => other?.ToString() ?? "none",
            })));
    }

    /// <summary>
    /// Review finding 1 (decided by the owner, 2026-12-01): someone whose look cannot be kept before they exist. With parts 1 and 2 known, BUY says
    /// "Nobody can describe them yet" only to someone who could pay a barkeep, and "Find a barkeep" away from one.
    /// </summary>
    static void Uncovered(BuyingCheck.Stage s)
    {
        var people = In(s, x => Lab.Catalog.Posters.Values.Where(p => p.Target is { } t && !Lab.Who.Covered(t) && Standings.Sells(s.Mod.Look(x, t).Standing))
            .OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).Select(p => (p.Id, p.Name, Target: p.Target!, Now: s.Mod.Look(x, p.Target!))).ToList());
        Console.WriteLine($"  (written down) not made, for sale, and cannot be shown before they exist: {people.Count(p => p.Now.Found is null)} of {Lab.Catalog.Names.Count} people on posters: "
            + string.Join(", ", people.Where(p => p.Now.Found is null).Select(p => $"{p.Name} ({p.Now.Standing})")));
        var one = people.FirstOrDefault(p => p.Now is { Found: null, Standing: Standing.Home });
        if (one.Id is null) { Say.Check(false, "13.5 INVALID: nobody here cannot be shown before they exist"); return; }
        s.Give(one.Id);
        s.AtBar();
        s.Open(one.Id);
        bool sold = s.Buy(one.Id, one.Target, Part.Location).Refusal == Refusal.None && s.Buy(one.Id, one.Target, Part.Strength).Refusal == Refusal.None;
        string Reason()
        {
            s.Open(one.Id);
            return Words.Make(s.Mod.View!.Facts).Reason;
        }

        string bar = Reason();
        s.Change(x => x.Player.Money = 0);
        s.AtBar();
        string poor = Reason();
        s.Place(s.Bar + new System.Numerics.Vector3(5000, 0, 0));
        string away = Reason();
        Say.Check(sold && (bar, poor, away) == ("Nobody can describe them yet", "Not enough cats", "Find a barkeep"), $"13.5 {one.Name}, parts 1 and 2 sold: {sold}; at a barkeep '{bar}', without cats '{poor}', away '{away}'");
    }

    /// <summary>
    /// The same poster before and after the game makes its person. Away from a barkeep nothing may change but what the poster always told for free (the
    /// reward, and the prices that are worked out from it). What answer A still gives away at a barkeep is tested by itself.
    /// </summary>
    static void Made()
    {
        using var s = new BuyingCheck.Stage(732);
        var (w, mod) = (s.W, s.Mod);
        int same = 0, pictures = 0, rewards = 0, news = 0, sold = 0;
        var other = new List<string>();
        foreach (var p in Lab.Catalog.Posters.Values.Where(p => p.Target is { } t && Lab.Who.Covered(t)).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target))
        {
            if (same >= 6) break;
            string target = p.Target!;
            if (Now(s, target) is not { Standing: Standing.Home } now) continue;
            s.Give(p.Id);
            s.AtBar();
            s.Open(p.Id);
            if (s.Buy(p.Id, target, Part.Location).Refusal != Refusal.None) { s.Take(p.Id); continue; }
            // Two people each with one, two and three parts known.
            int parts = same / 2 + 1;
            if (parts > 1 && s.Buy(p.Id, target, Part.Strength).Refusal != Refusal.None || parts > 2 && s.Buy(p.Id, target, Part.Likeness).Refusal != Refusal.None) { s.Take(p.Id); continue; }
            sold++;
            w.GameHours += 2;   // or it was only just heard

            (Page Page, string Reason, Subject? Drawn) At(bool bar)
            {
                if (bar) s.AtBar();
                else s.Place(s.Bar + new System.Numerics.Vector3(5000, 0, 0));
                s.Open(p.Id);
                var page = Words.Make(mod.View!.Facts);
                return (page, page.RumourReason, mod.View.Subject);
            }

            var (away, atBar) = (At(false), At(true));
            s.Change(x =>
            {
                foreach (int town in now.Towns)
                    if (mod.Look(x, target).Found is null && Lab.Predict(s.B, s.B.Data.Sites[town]).People.Count > 0) Lab.LoadTown.Invoke(s.B.Population, [x, s.B.Data.Sites[town], s.B.StateOf(town)]);
            });
            if (Now(s, target) is { Standing: not Standing.Seen } then) { other.Add($"{p.Name} {then.Standing}"); s.Take(p.Id); continue; }

            var (away2, atBar2) = (At(false), At(true));
            same++;
            if (away.Page.Reward + away.Page.Payers != away2.Page.Reward + away2.Page.Payers) rewards++;
            if (away.Page.CanUpdate != away2.Page.CanUpdate) pictures++;
            if (atBar.Reason == "Nobody has newer news" && atBar2.Reason == "") news++;
            Say.Check(Free(away.Page) == Free(away2.Page) && away.Reason == "Find a barkeep" && away2.Reason == away.Reason,
                $"13.2 {p.Name}, {parts} known: made by its own town, and away from a barkeep the poster says the same (rumour: '{away2.Reason}'){(Free(away.Page) == Free(away2.Page) ? "" : $"\n   {Free(away.Page)}\n   {Free(away2.Page)}")}");
            Say.Check(ReferenceEquals(away.Drawn, away2.Drawn) && away.Drawn is not null, $"13.2 {p.Name}, {parts} known: the same picture is drawn");
            s.Take(p.Id);
        }

        Say.Check(same == 6, $"13.2 set-up: {same} people were made by their own town after part 1 was sold (6), of {sold} sold; the others: {string.Join(", ", other)}");
        Say.Check(news == same, $"13.3 what answer A still gives away, at a barkeep with enough cats: the grey reason goes when they exist ({news} of {same}). Their free reward line also changed for {rewards}");
        Say.Check(pictures == 2, $"13.3 and, anywhere, with all three parts known: the free UPDATE PICTURE works once they exist ({pictures} of 2; approved in spec section 7)");
        Uncovered(s);
    }
}
