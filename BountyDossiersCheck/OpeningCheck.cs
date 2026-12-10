using System.Diagnostics;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Localisation;
using Meitou.Simulation;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;

namespace BountyDossiersCheck;

/// <summary>Step 3 of M2 (m2/rules-offline.md): opening a poster, its hidden text, who holds it and who is drawn.</summary>
static class OpeningCheck
{
    static readonly object s_host = new();

    /// <summary>The poster's text as the game shows it.</summary>
    static string Shown(string poster) => Lab.Db.Find(poster)!.GetShownString("description");
    static string Real(string poster) => Lab.Db.Find(poster)!.GetString("description");

    static void Click(BuyingCheck.Stage s, CharacterId holder, string poster, CharacterId? into = null)
    {
        var inventory = s.Cold(holder).Inventory!;
        var all = inventory.All().ToList();
        int index = all.FindIndex(i => i.Record == poster);
        s.W.Commands.Enqueue(new QuickMoveItem(holder, TokenOf(all[index], index), false, false) { Tick = s.W.Tick, Into = into ?? CharacterId.None });
        s.W.ApplyPausedInterfaceCommands();
    }

    static InventoryItemToken TokenOf(ItemInstance item, int index) => new(index, item.Record, item.Section, item.X, item.Y, item.Quantity, item.Quality)
        { ModTag = item.ModTag };

    static void Nothing(BuyingCheck.Stage s)
    {
        s.W.Commands.Enqueue(new BuyingCheck.Nothing { Tick = s.W.Tick });
        s.W.ApplyPausedInterfaceCommands();
    }

    internal static void Run()
    {
        Lab.Setup(seen: false);
        var posters = Lab.Catalog.Posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();

        const string hint = "Right-click this poster in your inventory to open its dossier.";

        // 3.2 one poster is another mod's.
        var withText = posters.Where(p => p.Target is not null && Real(p.Id).Length > 0).ToList();
        string taken = withText[0].Id;
        var owners = new Dictionary<string, string> { [taken] = "another mod" };
        List<Poster> some = [];
        List<string> left = [];
        try
        {
            (some, left) = PosterClicks.Register(posters, (id, _) =>
            {
                if (!owners.TryAdd(id, "ours")) throw new InvalidOperationException($"The use of item '{id}' is taken by mod '{owners[id]}'.");
            });
        }
        catch (InvalidOperationException e)
        {
            Say.Check(false, $"3.2 one taken poster stopped the rest (in the game, the whole mod): {e.Message}");
        }

        ShownText.Add(s_host, "test", PosterText.Source);
        PosterText.SetOurs(some);
        ShownText.Refresh();
        Say.Check(some.Count == posters.Count - 1 && left.Count == 1 && left[0].StartsWith(taken) && owners[taken] == "another mod" && Shown(taken) == Real(taken)
            && Shown(withText[1].Id) == hint, $"3.2 one poster is taken: {some.Count} of {posters.Count} are ours, its text stays, and the next one's is hidden");

        var (ours, none) = PosterClicks.Register(posters, (_, _) => { });
        PosterText.SetOurs(ours);
        ShownText.Refresh();
        Say.Check(none.Count == 0 && posters.All(p => Shown(p.Id) == hint), $"3.3 all {posters.Count} posters show the opening hint before a world runs");
        var cold = posters.First(p => p.Target is null && Real(p.Id).Length > 0);
        Say.Check(Shown(cold.Id) == hint, "3.3 a cold case shows the same opening hint");

        using var s = new BuyingCheck.Stage(661);
        var (w, mod) = (s.W, s.Mod);
        Standing Stands(Poster p) => mod.Look(w, p.Target!).Standing;
        var home = withText.Where(p => Stands(p) == Standing.Home && Lab.Who.Covered(p.Target!)).DistinctBy(p => p.Target).ToList();
        var seen = withText.Where(p => Stands(p) == Standing.Seen && mod.Look(w, p.Target!).Found!.Parts(s.B.Data)?.Look is { Animal: null, Loadout.Clothing.Count: > 0 }).DistinctBy(p => p.Target).ToList();
        Say.Check(home.Count >= 3 && seen.Count >= 2, $"3 set-up: {home.Count} posters of people not made (3), {seen.Count} of people here with clothes (2)");
        var (a, b) = (home[0], seen[0]);
        foreach (var p in (Poster[])[a, b, seen[1], home[1], cold]) s.Give(p.Id);
        s.AtBar();

        // 3.1
        long tick = w.Tick;
        int count = s.Cold(s.Buyer).Inventory!.All().Count();
        Click(s, s.Buyer, a.Id);
        Say.Check(mod.View?.Poster == a && mod.View.Carrier == s.Buyer && w.Tick == tick && s.Cold(s.Buyer).Inventory!.All().Count() == count
            && s.Cold(s.Buyer).Inventory!.All().Count(i => i.Record == a.Id) == 1, $"3.1 a right click opens {a.Name}'s poster while paused, and the poster stays ({mod.View?.Poster.Name}, {mod.Last?.Refusal})");
        Click(s, s.Buyer, cold.Id);
        Say.Check(mod.View is { Facts: { Target: false } facts } && facts.Text == Real(cold.Id) && mod.View.Subject is null && Words.Make(facts) is { Notice: "No leads on this one", Buy: "" },
            "3.1 a right click opens a cold case, with its text");
        s.Change(_ => { var c = s.Cold(s.Stranger); (c.IsPlayer, c.Faction) = (true, s.B.Data.PlayerFaction); });
        s.AtBar();
        s.Paused(new ClosePoster { Tick = w.Tick });
        Click(s, s.Buyer, a.Id, s.Stranger);
        Say.Check(mod.View is null, "3.1 a click that moves it to another person's window opens nothing");
        if (s.Cold(s.Buyer).Inventory!.All().All(i => i.Record != a.Id)) { s.Change(_ => s.Cold(s.Stranger).Inventory!.Items.RemoveAll(i => i.Record == a.Id)); s.Give(a.Id); s.AtBar(); }
        Lab.Clicks = false;
        using (var without = new BuyingCheck.Stage(661))
        {
            without.Give(a.Id);
            without.AtBar();
            Click(without, without.Buyer, a.Id);
            Say.Check(without.Mod.View is null, "3.1 control: without the handler the same click opens nothing");
        }

        Lab.Clicks = true;
        Nothing(s);   // the other world is gone: this one runs again

        // 3.7 (and 3.3 while nothing is known)
        int wrong = 0, opened = 0, shownText = 0;
        foreach (var p in posters.Where(p => p.Target is not null))
        {
            s.Change(_ => s.Cold(s.Buyer).Inventory!.Items.Add(s.B.Data.Items.Create(p.Id)!));
            s.Open(p.Id);
            if (mod.View is not { } v) continue;
            opened++;
            bool free = v.Standing == Standing.Raids;
            bool open = v.Standing is Standing.Closed or Standing.NoBounty;
            if (v.Facts.Text.Length > 0) shownText++;
            if (v.Facts.Fight is not null || v.Facts.Looks is not null || (v.Facts.Place is not null) != free || v.Facts.Text != (free || open ? Real(p.Id) : "")
                || Shown(p.Id) != hint) { wrong++; Console.WriteLine($"  {p.Name}: {v.Standing}, {v.Facts}"); }
            s.Change(_ => s.Cold(s.Buyer).Inventory!.Items.RemoveAll(i => i.Record == p.Id));
        }

        Say.Check(opened >= 100 && wrong == 0, $"3.7 {opened} posters opened with nothing bought: {wrong} hold something unknown ({shownText} may show their text)");
        foreach (var p in (Poster[])[a, b, seen[1], home[1], cold]) s.Give(p.Id);
        s.AtBar();

        // 3.6, not made: the locked look.
        Click(s, s.Buyer, a.Id);
        var locked = Likeness.Before(s.B.Population, s.B.Data, Lab.Who, a.Target!, mod.Of(a.Target!).Locked!, 0, 0)!;
        Say.Check(mod.View!.Subject is { } first && Stable.Hash(Likeness.Drawn(Lab.Db, first.Look, false)) == locked.Drawn && first.Body == locked.Body, $"3.6 {a.Name}, not made: the locked look is drawn");

        // 3.5
        string before = Words.Make(mod.View!.Facts).Buy;
        long paused = w.Tick;
        w.Player.Money = 1;   // spent while paused
        bool old = mod.View!.Button == Refusal.None;
        Nothing(s);
        Say.Check(old && mod.View!.Button == Refusal.NoCats && w.Tick == paused, $"3.5 cats spent while paused: {(old ? "still for sale until a command" : "?")}, then {mod.View!.Button}");
        w.Player.Money = 1_000_000;
        Nothing(s);
        var normal = Options.Current;
        Options.Current = normal with { Location = new Price(20, 7770) };
        string still = Words.Make(mod.View!.Facts).Buy;
        long at = w.Tick;
        s.W.Commands.Enqueue(new RefreshPoster { Tick = w.Tick });
        s.W.ApplyPausedInterfaceCommands();
        string now = Words.Make(mod.View!.Facts).Buy;
        Say.Check(still == before && now != before && w.Tick == at, $"3.5 a changed price shows after the settings refresh, while paused: {before} -> {now}");
        Options.Current = normal;
        Nothing(s);
        long one = mod.View!.Opening;
        Click(s, s.Buyer, b.Id);
        s.W.Commands.Enqueue(new ClosePoster(one) { Tick = w.Tick });
        s.W.ApplyPausedInterfaceCommands();
        bool stays = mod.View?.Poster == b && mod.View.Opening != one;
        s.W.Commands.Enqueue(new ClosePoster(mod.View?.Opening ?? -1) { Tick = w.Tick });
        s.W.ApplyPausedInterfaceCommands();
        Say.Check(stays && mod.View is null, $"3.5 a late close for the opening before does nothing ({stays}); its own closes it");

        // 3.6, in the world without a lock: their look when it opened.
        Click(s, s.Buyer, b.Id);
        var person = s.Cold(mod.Look(w, b.Target!).Found!.Id);
        var subject = mod.View!.Subject;
        string drawn = subject is null ? "" : Likeness.Drawn(Lab.Db, subject.Look, false);
        Say.Check(mod.Of(b.Target!).Locked is null && subject is not null && !ReferenceEquals(subject.Look, person.Appearance) && drawn == Likeness.Drawn(Lab.Db, person.Appearance!, false),
            $"3.6 {b.Name}, here and without a lock: their look, in an object of its own");
        s.Change(_ =>
        {
            person.Inventory!.Items.RemoveAll(i => i.Section != "main");
            object assembly = Lab.Pop.GetField("_assembly", Lab.Any)!.GetValue(s.B.Population)!;
            assembly.GetType().GetMethod("RefreshLook", Lab.Any)!.Invoke(assembly, [person]);
        });
        s.AtBar();
        for (int i = 0; i < 40; i++) w.RunTick();
        s.AtBar();
        Nothing(s);
        bool changed = Likeness.Drawn(Lab.Db, person.Appearance!, false) != drawn;
        Say.Check(changed && mod.View is { } same && ReferenceEquals(same.Subject, subject) && Likeness.Drawn(Lab.Db, subject!.Look, false) == drawn,
            $"3.6 their clothes went (they look different: {changed}); the drawn one did not change");
        Click(s, s.Buyer, b.Id);
        Say.Check(mod.View!.Subject is { } again && Likeness.Drawn(Lab.Db, again.Look, false) == Likeness.Drawn(Lab.Db, person.Appearance!, false), "3.6 opened again: their look now");
        s.Buy(b.Id, b.Target!, Part.Location);
        s.Buy(b.Id, b.Target!, Part.Strength);
        bool hidden = mod.View!.Facts.Looks is null;
        s.Buy(b.Id, b.Target!, Part.Likeness);
        var full = Words.Make(mod.View!.Facts);
        Say.Check(hidden && mod.View.Subject is not null && full is { Known: 3, Stage: FigureStage.Full, Likeness: not null } && mod.View.Facts.Looks!.Race.Length > 0 && mod.View.Facts.Text == Real(b.Id),
            $"3.6 after part 3: the picture, and what they look like ({string.Join("; ", full.Likeness!.Select(l => l.Left + " " + l.Right))})");
        Console.WriteLine($"  location: {string.Join("; ", full.Location!.Select(l => l.Left + " " + l.Right))} | strength: {string.Join("; ", full.Strength!.Select(l => l.Left + " " + l.Right))} | {full.Reward} {full.Payers}");
        var gone = seen[1];
        s.Change(x => mod.Look(x, gone.Target!).Found!.Cold!.Medical!.Kill());
        s.AtBar();
        Click(s, s.Buyer, gone.Id);
        Say.Check(mod.Of(gone.Target!).Locked is null && mod.View is { Subject: null, Standing: Standing.Closed } && Words.Make(mod.View.Facts) is { NoFigure: "No picture yet", Notice: "They are dead. This case is closed." },
            "3.6 dead, without a lock: nobody is drawn");

        // 3.3, the rest. Each text is asked before each change.
        string text = Real(a.Id);
        bool hintBeforePurchase = Shown(a.Id) == hint;
        Click(s, s.Buyer, a.Id);
        s.Buy(a.Id, a.Target!, Part.Location);
        Say.Check(hintBeforePurchase && Shown(a.Id) == hint && mod.View!.Facts.Text == text, "3.3 part 1 bought: full text in the dossier and a short hover hint");
        var bought = mod.Of(a.Target!);
        byte[] file = s.File();
        using (var other = Lab.MakeWorld(null, 662, mod: true))
        {
            other.Mod!.Read(new MemoryStream([1, 0, 0, 0, 0]));
            Say.Check(Shown(a.Id) == hint, "3.3 another world built and read (a load that fails there): the hover hint persists");
            other.Mod.Ready(other.World, false);
            bool newGame = Shown(a.Id) == hint && Shown(b.Id) == hint;
            mod.Ready(w, true);
            Say.Check(newGame && Shown(a.Id) == hint, "3.3 the hover hint persists across world switches");
        }

        mod.Read(new MemoryStream(file));
        mod.Ready(w, true);
        Say.Check(Shown(a.Id) == hint, "3.3 loading with part 1 keeps the hover hint");
        var pools = Members.Pools(s.B.Population, s.B.Data)!;
        var sites = bought.Lead!.Places.Select(x => s.B.Data.Sites.Single(t => t.InstanceId == x.Id).Index).ToList();
        s.Change(_ => { foreach (int site in sites) pools[site] = new Meitou.Simulation.Population.SitePools { Started = true }; });
        s.AtBar();
        Click(s, s.Buyer, a.Id);
        Say.Check(mod.View is { News: RumourNews.Refunded } && Shown(a.Id) == hint && mod.View.Facts.Text == "" , $"3.3 refunded: hidden again ({mod.View?.News}, {mod.View?.Standing}: {Words.Make(mod.View!.Facts).Notice})");
        mod.Read(new MemoryStream(file));
        mod.Ready(w, true);
        bool backAgain = Shown(a.Id) == hint;
        ShownText.Add(s_host, "a broken mod", _ => throw new InvalidOperationException("broken"));
        bool afterError = Shown(home[1].Id) == hint && Shown(a.Id) == hint;
        mod.Read(new MemoryStream(Empty()));
        mod.Ready(w, true);
        Say.Check(backAgain && afterError && Shown(a.Id) == hint, $"3.3 another mod's source throws: ours still answers ({afterError}); loading without part 1 keeps the hint");

        // 3.4, all while paused. The changes are made by the test; the window learns of them from the next paused command.
        void Outside(string what, Action set, Func<bool> want, Action undo)
        {
            s.AtBar();
            Click(s, s.Buyer, home[1].Id);
            bool ready = mod.View is { Button: Refusal.None } v && v.Carrier == s.Buyer;
            long t = w.Tick;
            set();
            Nothing(s);
            Say.Check(ready && want() && w.Tick == t, $"3.4 {what}: {(mod.View is { } v2 ? $"open, {v2.Carrier}, {v2.Button}" : "closed")}");
            undo();
        }

        var mine = s.Cold(s.Buyer);
        var friend = s.Cold(s.Stranger);
        var item = mine.Inventory!.Items.First(i => i.Record == home[1].Id);
        var knocked = typeof(Meitou.Simulation.Bodies.MedicalState).GetProperty("Unconscious")!;
        Outside("dropped", () => mine.Inventory!.Items.Remove(item), () => mod.View is null, () => mine.Inventory!.Items.Add(item));
        Outside("given to another person of the player's", () => { mine.Inventory!.Items.Remove(item); friend.Inventory!.Items.Add(item); },
            () => mod.View is { } v && v.Carrier == s.Stranger, () => { friend.Inventory!.Items.Remove(item); mine.Inventory!.Items.Add(item); });
        Outside("knocked out", () => knocked.SetValue(mine.Medical, true), () => mod.View is { Button: Refusal.NoBuyer }, () => knocked.SetValue(mine.Medical, false));
        Outside("in a bed", () => mine.InSomething = HeldState.Bed, () => mod.View is { Button: Refusal.NoBuyer }, () => mine.InSomething = HeldState.None);
        var animal = Enumerable.Range(0, w.Characters.HighWater).Select(w.Characters.Cold).First(c => c?.Animal is not null)!.Animal;
        Outside("an animal", () => mine.Animal = animal, () => mod.View is { Button: Refusal.NoBuyer } v && v.Carrier == s.Buyer, () => mine.Animal = null);
        s.AtBar();
        Click(s, s.Buyer, home[1].Id);
        bool openFirst = mod.View is not null;
        mine.Medical!.Kill();
        Nothing(s);
        Say.Check(openFirst && mod.View is null, $"3.4 dead: {(mod.View is null ? "closed" : "open")}");
    }

    static byte[] Empty()
    {
        var m = new MemoryStream();
        DossierFile.Write(m, new Dictionary<string, Dossier>());
        return m.ToArray();
    }

    internal static void Time(string? save)
    {
        Lab.Setup(seen: false);
        using var s = save is null ? new BuyingCheck.Stage(671) : new BuyingCheck.Stage(1, save: save);
        var (w, mod) = (s.W, s.Mod);
        var (opening, refresh, buying, updating) = (new List<double>(), new List<double>(), new List<double>(), new List<double>());
        string slowest = "";
        double Timed(List<double> into, Action act)
        {
            long t = Stopwatch.GetTimestamp();
            act();
            into.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds);
            return into[^1];
        }

        foreach (var p in Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            s.Give(p.Id);
            s.AtBar();
            double worst = opening.DefaultIfEmpty(0).Max();
            if (Timed(opening, () => s.Open(p.Id)) > worst) slowest = $"{p.Name}, {mod.View?.Standing}";
            if (mod.View is null) throw new InvalidOperationException($"INVALID: {p.Name} did not open ({mod.Last})");
            Timed(refresh, () => Nothing(s));
            if (Standings.Sells(mod.View!.Standing))
                while (mod.View is { Next: { } next, Button: Refusal.None }) Timed(buying, () => s.Buy(p.Id, p.Target!, next));
            if (mod.View is { Update: Refusal.None }) Timed(updating, () => s.Update(p.Id, p.Target!));
            s.Take(p.Id);
        }

        string Line(List<double> all) => all.Count == 0 ? "none" : $"{all.Count} times, median {all.Order().ElementAt(all.Count / 2):F1} ms, 95% within {all.Order().ElementAt((int)(all.Count * 0.95)):F1}, slowest {all.Max():F1}";
        Say.Check(opening.Count >= 100 && opening.Order().ElementAt((int)(opening.Count * 0.95)) <= 50 && opening.Max() <= 200,
            $"3.8 opening, {(save is null ? "a new world" : "the save copy")} (limits 50 and 200): {Line(opening)} ({slowest})");
        Console.WriteLine($"(written down) refreshing: {Line(refresh)}; buying: {Line(buying)}; updating: {Line(updating)}");
        Say.Check(buying.Count > 50 && refresh.Count == opening.Count, "3.8 set-up: the purchases really happened");
    }
}
