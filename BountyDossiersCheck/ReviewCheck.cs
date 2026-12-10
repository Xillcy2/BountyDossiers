using System.Reflection;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using BountyDossiers.Ui;
using Meitou.Game.Ui;
using Meitou.Simulation;
using Meitou.Simulation.Items;

namespace BountyDossiersCheck;

/// <summary>Step 8 of M2 (m2/rules-offline.md): what the two code reviews found, each the way it really happens.</summary>
static class ReviewCheck
{
    static void Paused(BuyingCheck.Stage s) => s.W.ApplyPausedInterfaceCommands();
    static void Running(BuyingCheck.Stage s) => s.Change(_ => { });

    internal static void Run()
    {
        Lab.Setup();
        // Each part has its own world: together they use up everyone who is there.
        foreach (var part in (Action<BuyingCheck.Stage, List<Poster>>[])[Clicks, Dragging, HowOften, Messages])
        {
            using var s = new BuyingCheck.Stage(631);
            part(s, Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).ToList());
            if (part == Messages) Reuse(s);
        }

        NoIdentities();
        Swap();
    }

    /// <summary>A fresh poster whose parts 1 and 2 can both be bought at the bar, already open.</summary>
    static Poster? Fresh(BuyingCheck.Stage s, List<Poster> posters)
    {
        foreach (var p in posters.ToList())
        {
            posters.Remove(p);
            if (s.Mod.Of(p.Target!).Known != 0 || s.Mod.Look(s.W, p.Target!) is not { Standing: Standing.Seen }) continue;
            s.Give(p.Id);
            s.AtBar();
            s.Open(p.Id);
            if (s.Mod.View is { Button: Refusal.None, Next: Part.Location }) return p;
            s.Take(p.Id);
        }

        return null;
    }

    static void Clicks(BuyingCheck.Stage s, List<Poster> posters)
    {
        long now = 100_000;
        PosterWindow.Send = s.W.Commands.Enqueue;
        (PosterWindow.Tick, PosterWindow.Clock) = (() => s.W.Tick, () => now);
        void Press(string action) => PosterWindow.Act(new MyGuiEvent(PosterWindow.Screen, PosterLayout.Buy, action));
        string last = "";
        foreach (var (how, apply) in new (string, Action<BuyingCheck.Stage>)[] { ("paused", Paused), ("running", Running) })
            foreach (int gap in (int[])[0, 100, 300, 499])
            {
                now += 10_000;
                if (Fresh(s, posters) is not { } p) { Say.Check(false, $"8.1 INVALID: no poster left for {how}, {gap} ms"); return; }
                PosterWindow.Show(s.Mod.View!.Opening);
                (long cats, int price) = (s.W.Player.Money, s.Mod.View.Price);
                Press(PosterWindow.Offer(s.Mod.View));
                apply(s);
                s.AtBar();
                bool offered = s.Mod.View is { Button: Refusal.None, Next: Part.Strength, Dossier.Known: 1 };   // the second click really could buy part 2
                now += gap;
                Press(PosterWindow.Offer(s.Mod.View!));
                apply(s);
                Say.Check(offered && s.Mod.Of(p.Target!).Known == 1 && cats - s.W.Player.Money == price,
                    $"8.1 {how}, the second click {gap} ms later on the redrawn button (it offers part 2: {offered}): {s.Mod.Of(p.Target!).Known} part bought, {cats - s.W.Player.Money} paid of {price}");

                now += 600;
                s.AtBar();
                (cats, price) = (s.W.Player.Money, s.Mod.View!.Price);
                Press(PosterWindow.Offer(s.Mod.View));
                apply(s);
                if (gap == 300)
                    Say.Check(s.Mod.Of(p.Target!).Known == 2 && cats - s.W.Player.Money == price, $"8.1 {how}, after the wait the next click buys part 2 ({s.Mod.Of(p.Target!).Known} known, {cats - s.W.Player.Money} of {price})");
                last = p.Id;
            }

        // A button that was drawn before the poster changed.
        now += 10_000;
        if (Fresh(s, posters) is not { } old) { Say.Check(false, "8.1 INVALID: no poster left for the old page"); return; }
        PosterWindow.Show(s.Mod.View!.Opening);
        string drawn = PosterWindow.Offer(s.Mod.View);
        s.Buy(old.Id, old.Target!, Part.Location);
        s.AtBar();
        (long had, long serial) = (s.W.Player.Money, s.Mod.Last!.Serial);
        Press(drawn);
        Paused(s);
        Say.Check(s.Mod.Of(old.Target!).Known == 1 && s.W.Player.Money == had && s.Mod.Last is { Refusal: Refusal.NotNext } l && l.Serial > serial,
            $"8.1 a click on a button drawn before the last purchase asks for what it showed, and buys nothing ({s.Mod.Last!.Refusal})");
        now += 10_000;
        var offer = BuyOffer.Read(PosterWindow.Offer(s.Mod.View!))!.Value;
        Press((offer with { Price = offer.Price - 1 }).Action);
        Paused(s);
        Say.Check(s.W.Player.Money == had && s.Mod.Last!.Refusal == Refusal.PriceChanged, $"8.1 a button drawn with another price buys nothing ({s.Mod.Last!.Refusal})");
        now += 10_000;
        serial = s.Mod.Last!.Serial;
        Press((offer with { Opening = offer.Opening - 1 }).Action);
        Press("buy");
        Paused(s);
        Say.Check(s.Mod.Last!.Serial == serial && s.W.Player.Money == had, "8.1 a button of another opening, and one without an offer, send nothing");
        now += 10_000;
        if (Fresh(s, posters) is { } next)
        {
            PosterWindow.Show(s.Mod.View!.Opening);
            Press(PosterWindow.Offer(s.Mod.View));
            Paused(s);
            Say.Check(s.Mod.Of(next.Target!).Known == 1, "8.1 another poster's button works after the wait");

            // UPDATE RUMOUR, pressed as a player does: on the button that was drawn.
            void Hear(string action) => PosterWindow.Act(new MyGuiEvent(PosterWindow.Screen, PosterLayout.Rumour, action));
            foreach (var (how, apply) in new (string, Action<BuyingCheck.Stage>)[] { ("paused", Paused), ("running", Running) })
            {
                s.W.GameHours += 30;
                s.AtBar();
                s.Open(next.Id);
                PosterWindow.Show(s.Mod.View!.Opening);
                now += 10_000;
                string button = PosterWindow.Rumour(s.Mod.View);
                (long cats, int price, double heard) = (s.W.Player.Money, s.Mod.View.RumourPrice, s.Mod.Of(next.Target!).Lead!.Hours);
                bool offered = Words.Make(s.Mod.View.Facts).CanRumour;
                Hear(button);
                apply(s);
                double then = s.Mod.Of(next.Target!).Lead!.Hours;
                // An hour passes at once, so the second press really could pay again: by the game's rule it is for sale.
                s.W.GameHours += 2;
                s.AtBar();
                s.Open(next.Id);
                PosterWindow.Show(s.Mod.View!.Opening);
                bool again = Words.Make(s.Mod.View.Facts).CanRumour;
                now += 300;
                Hear(PosterWindow.Rumour(s.Mod.View));
                Press(PosterWindow.Offer(s.Mod.View));   // BUY shares the wait
                apply(s);
                Say.Check(offered && again && price > 0 && cats - s.W.Player.Money == price && then > heard && s.Mod.Of(next.Target!).Lead!.Hours == then && s.Mod.Of(next.Target!).Known == 1,
                    $"8.14 UPDATE RUMOUR, {how}: a double click pays once ({cats - s.W.Player.Money} of {price}; for sale before {offered}, and again {again}), and BUY right after does nothing");
                now += 10_000;
                (cats, long serial2) = (s.W.Player.Money, s.Mod.Last!.Serial);
                Hear(button);   // of an earlier opening
                now += 10_000;
                Hear("update");
                now += 10_000;
                Hear(PosterWindow.Offer(s.Mod.View!));
                apply(s);
                Say.Check(s.Mod.Last!.Serial == serial2 && s.W.Player.Money == cats, $"8.14 {how}: a button of another opening, and one that is no rumour button, send nothing");
                now += 10_000;
                var stale = RumourOffer.Read(PosterWindow.Rumour(s.Mod.View!))!.Value;
                Hear((stale with { Heard = heard }).Action);
                apply(s);
                Say.Check(s.Mod.Last!.Refusal == Refusal.NotNext && s.W.Player.Money == cats, $"8.14 {how}: a button drawn for the rumour before pays nothing ({s.Mod.Last.Refusal})");
            }
        }
    }

    static InventoryItemToken Token(BuyingCheck.Stage s, CharacterId who, string record)
    {
        var all = s.Cold(who).Inventory!.All().ToList();
        int index = all.FindIndex(i => i.Record == record);
        var item = all[index];
        return new(index, item.Record, item.Section, item.X, item.Y, item.Quantity, item.Quality) { ModTag = item.ModTag };
    }

    static void Dragging(BuyingCheck.Stage s, List<Poster> posters)
    {
        // Set up as the game has it: a grid place for the poster, and a second person of the player's beside the buyer.
        s.Change(_ => { var c = s.Cold(s.Stranger); (c.IsPlayer, c.Faction) = (true, s.B.Data.PlayerFaction); });
        foreach (var (how, apply) in new (string, Action<BuyingCheck.Stage>)[] { ("paused", Paused), ("running", Running) })
        {
            if (Fresh(s, posters) is not { } p) { Say.Check(false, $"8.2 INVALID: no poster left ({how})"); return; }
            long opening = s.Mod.View!.Opening;
            void Send(SimCommand command)
            {
                s.W.Commands.Enqueue(command);
                apply(s);
            }

            void Near() => s.Change(w => w.Characters.Next[s.Stranger.Slot].Position = w.Characters.Next[s.Buyer.Slot].Position);
            bool Lift(CharacterId from)
            {
                s.AtBar();
                Near();
                Send(new LiftItem(from, ItemOwner.Of(from), Token(s, from, p.Id), 99) { Tick = s.W.Tick });
                return s.W.Player.Held?.Item.Record == p.Id && s.Cold(from).Inventory!.All().All(i => i.Record != p.Id);
            }

            bool lifted = Lift(s.Buyer);
            Say.Check(lifted && s.Mod.View is { Button: Refusal.NoBuyer } v && v.Opening == opening && v.Carrier == s.Buyer,
                $"8.2 {how}: lifted for real ({lifted}), the window stays, and nothing can be bought ({s.Mod.View?.Button})");
            (long cats, int known) = (s.W.Player.Money, s.Mod.Of(p.Target!).Known);
            Send(new BuyPart(p.Target!, Part.Location, s.Mod.View?.Price ?? 0, s.Buyer, p.Id) { Tick = s.W.Tick });
            Say.Check(s.W.Player.Money == cats && s.Mod.Of(p.Target!).Known == known && s.Mod.Last!.Refusal != Refusal.None, $"8.2 {how}: a purchase while it is lifted is refused ({s.Mod.Last!.Refusal})");

            Send(new ReturnHeld { Tick = s.W.Tick });
            s.AtBar();
            Say.Check(s.W.Player.Held is null && s.Mod.View is { } back && back.Opening == opening && back.Carrier == s.Buyer, $"8.2 {how}: put back, the same opening with the same person");

            lifted = Lift(s.Buyer);
            Send(new GiveHeld(s.Stranger) { Tick = s.W.Tick });
            bool given = s.W.Player.Held is null && s.Cold(s.Stranger).Inventory!.All().Any(i => i.Record == p.Id);
            Say.Check(lifted && given && s.Mod.View is { } there && there.Opening == opening && there.Carrier == s.Stranger,
                $"8.2 {how}: dragged to another person (lifted {lifted}, given {given}), the window follows them ({s.Mod.View?.Carrier})");

            // Another person has a copy of their own: the window must not jump to them while it is only lifted.
            s.Give(p.Id);
            lifted = Lift(s.Stranger);
            Say.Check(lifted && s.Mod.View is { } stays && stays.Opening == opening && stays.Carrier == s.Stranger, $"8.2 {how}: lifted while another person has a copy, it does not jump ({s.Mod.View?.Carrier})");
            Send(new ReturnHeld { Tick = s.W.Tick });
            s.Take(p.Id);
            s.AtBar();

            lifted = Lift(s.Stranger);
            Send(new DropHeld { Tick = s.W.Tick });
            bool dropped = s.W.Player.Held is null && s.Cold(s.Stranger).Inventory!.All().All(i => i.Record != p.Id);
            Say.Check(lifted && dropped && s.Mod.View is null, $"8.2 {how}: dropped on the ground (lifted {lifted}, dropped {dropped}), the window closes");
        }

        // Lifted from somewhere else, or by someone who is not the one carrying it.
        if (posters.FirstOrDefault(p => s.Mod.Of(p.Target!).Known == 0) is not { } other) { Say.Check(false, "8.2 INVALID: no poster for the owners"); return; }
        var item = s.B.Data.Items.Create(other.Id)!;
        bool Counts(ItemOwner from, ItemInstance held)
        {
            bool counts = false;
            s.Change(w =>
            {
                w.Player.Held = new HeldItem { Item = held, From = from, Section = "main" };
                counts = Nearby.Lifted(w, s.Buyer, other.Id) is { Carries: true, Able: false };
                w.Player.Held = null;
            });
            return counts;
        }

        Say.Check(Counts(ItemOwner.Of(s.Buyer), item), "8.2 their own poster on the mouse counts");
        Say.Check(!Counts(ItemOwner.Stock, item) && !Counts(ItemOwner.AtSite("x"), item) && !Counts(ItemOwner.Of(s.Keeper), item) && !Counts(ItemOwner.Of(s.Stranger), item),
            "8.2 lifted from a shop, a container, another body or someone else, it does not count as theirs");
        var bag = s.B.Data.Db.Records.Values.Select(r => r.Type == Meitou.Data.Fcs.FcsRecordType.Container ? s.B.Data.Items.Create(r.StringId) : null).FirstOrDefault(i => i?.Contents is not null);
        bool empty = bag is not null && !Counts(ItemOwner.Of(s.Buyer), bag);
        bag?.Contents!.Items.Add(item);
        Say.Check(bag is not null && empty && Counts(ItemOwner.Of(s.Buyer), bag), $"8.2 a bag on the mouse counts only when the poster is in it ({bag?.Record ?? "no bag found"})");
    }

    /// <summary>One the game also takes while paused.</summary>
    sealed record OtherMod : SimCommand, IPausedCommand;

    static void HowOften(BuyingCheck.Stage s, List<Poster> posters)
    {
        if (Fresh(s, posters) is not { } p) { Say.Check(false, "8.3 INVALID: no poster left"); return; }
        int Looks(Func<SimCommand>? each, int ticks = 60)
        {
            int looks = 0;
            for (int i = 0; i < ticks; i++)
            {
                var before = s.Mod.View;
                if (each is not null) s.W.Commands.Enqueue(each());
                Running(s);
                if (!ReferenceEquals(before, s.Mod.View)) looks++;
            }

            return looks;
        }

        int none = Looks(null);
        int camera = Looks(() => new Meitou.Simulation.Bodies.CameraViewCommand(default, System.Numerics.Vector3.UnitX, 1, 1, 1000) { Tick = s.W.Tick });
        int other = Looks(() => new OtherMod { Tick = s.W.Tick });
        Say.Check(s.Mod.View is not null && none is >= 3 and <= 5 && camera <= none + 1 && other <= none + 1, $"8.3 looks in 60 running ticks: {none} alone, {camera} with the camera's command every tick, {other} with another mod's");

        // Still seen at once, paused and running.
        foreach (var (how, apply) in new (string, Action<BuyingCheck.Stage>)[] { ("paused", Paused), ("running", Running) })
        {
            s.AtBar();
            while (s.W.Tick % 15 is 13 or 14 or 0) Running(s);   // not the regular look
            s.W.Commands.Enqueue(new RefreshPoster { Tick = s.W.Tick });
            Paused(s);
            bool could = s.Mod.View is { Button: Refusal.None };
            long cats = s.W.Player.Money;
            s.W.Player.Money = 0;
            s.W.Commands.Enqueue(new OtherMod { Tick = s.W.Tick });
            apply(s);
            Say.Check(could && s.Mod.View is { Button: Refusal.NoCats }, $"8.3 {how}: cats spent by another command are seen in that step (could buy {could}, now {s.Mod.View?.Button}, tick {s.W.Tick})");
            s.W.Player.Money = cats;
            s.W.Commands.Enqueue(new OtherMod { Tick = s.W.Tick });
            apply(s);
        }
    }

    /// <summary>
    /// Runs something while one of the mod's own fields is missing, so the mod's code really fails in the middle. (A patch that throws is not
    /// reliable: the compiler may have built the patched method into its callers already.)
    /// </summary>
    static Outcome Broken(DossierSystem mod, string field, Func<Outcome> work)
    {
        var f = typeof(DossierSystem).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic) ?? throw new InvalidOperationException("INVALID: no field " + field);
        object? kept = f.GetValue(mod);
        f.SetValue(mod, null);
        try { return work(); }
        finally { f.SetValue(mod, kept); }
    }

    static void Messages(BuyingCheck.Stage s, List<Poster> posters)
    {
        if (Fresh(s, posters) is not { } p) { Say.Check(false, "8.5 INVALID: no poster left"); return; }
        string target = p.Target!;
        (long cats, int price) = (s.W.Player.Money, s.Mod.View!.Price);
        var bought = Broken(s.Mod, "_nearby", () => s.Buy(p.Id, target, Part.Location, price));
        Say.Check(bought is { Refusal: Refusal.Failed, Asked: true, Paid: 0 } && s.W.Player.Money == cats && s.Mod.Of(target).Known == 0
            && Words.Refused(bought.Refusal) == "Something went wrong. Nothing was taken", $"8.5 an error inside a purchase is told, and takes nothing ({bought.Refusal}, told {bought.Asked})");
        s.AtBar();
        Say.Check(s.Buy(p.Id, target, Part.Location).Refusal == Refusal.None && s.Mod.Of(target).Known == 1, "8.5 the next click works");
        foreach (var part in (Part[])[Part.Strength, Part.Likeness]) { s.AtBar(); s.Buy(p.Id, target, part); }
        if (s.Mod.Of(target).Picture is not { } picture) { Say.Check(false, "8.5 INVALID: part 3 was not bought"); return; }
        var updated = Broken(s.Mod, "_data", () => s.Update(p.Id, target));
        Say.Check(updated is { Refusal: Refusal.Failed, Asked: true } && ReferenceEquals(s.Mod.Of(target).Picture, picture), $"8.5 an error inside an update is told, and changes nothing ({updated.Refusal})");
        var opened = s.Open(p.Id);
        Say.Check(opened is { Asked: false, Refusal: Refusal.None }, "8.5 opening a poster is not answered as a purchase");

        // Old news goes when the target's state changes.
        if (Fresh(s, posters) is not { } q) { Say.Check(false, "8.5 INVALID: no poster left for the news"); return; }
        object open = typeof(DossierSystem).GetField("_open", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(s.Mod)!;
        void News() { open.GetType().GetProperty("News", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(open, RumourNews.Refunded);
            open.GetType().GetProperty("Refunded", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(open, 0);
            s.Paused(new RefreshPoster { Tick = s.W.Tick }); }
        News();
        string free = Words.Make(s.Mod.View!.Facts).Notice;
        s.AtBar();
        s.Buy(q.Id, q.Target!, Part.Location);
        string after = Words.Make(s.Mod.View!.Facts).Notice;
        Say.Check(free == "The rumour was wrong" && after == "", $"8.5 a wrong rumour that was free says so (\"{free}\"), and not after the new location is bought (\"{after}\")");
        News();
        s.Change(w => s.Mod.Look(w, q.Target!).Found!.Cold!.Medical!.Kill());
        s.Paused(new RefreshPoster { Tick = s.W.Tick });
        Say.Check(Words.Make(s.Mod.View!.Facts).Notice == "They are dead. This case is closed.", $"8.5 newer news replaces it (\"{Words.Make(s.Mod.View.Facts).Notice}\")");
    }

    static void Reuse(BuyingCheck.Stage s)
    {
        var two = new List<Subject>();
        foreach (var p in Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderByDescending(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target))
        {
            s.Give(p.Id);
            s.Open(p.Id);
            if (s.Mod.View?.Subject is { } first)
            {
                var looks = new HashSet<object>(ReferenceEqualityComparer.Instance);
                for (int i = 0; i < 50; i++) { s.Open(p.Id); looks.Add(s.Mod.View!.Subject!.Look); }
                if (two.Count == 0) Say.Check(looks.Count == 1 && looks.Contains(first.Look), $"8.13 50 openings of one poster use {looks.Count} look");
                two.Add(first);
            }

            s.Take(p.Id);
            if (two.Count == 2) break;
        }

        Say.Check(two.Count == 2 && !ReferenceEquals(two[0].Look, two[1].Look), $"8.13 two people never share one ({two.Count} drawn)");
        if (Lab.Catalog.Posters.Values.FirstOrDefault(p => p.Target is { } t && s.Mod.Of(t).Picture is not null) is { Target: { } who })
        {
            var picture = s.Mod.Of(who).Picture!;
            var a = s.Mod.SubjectOf(s.B.Population, who, picture);
            var same = s.Mod.SubjectOf(s.B.Population, who, picture with { Hours = picture.Hours + 5, Look = [.. picture.Look] });
            var body = s.Mod.SubjectOf(s.B.Population, who, picture with { Body = new Body(0.11f, 0.22f, 0.33f, 0.44f, 0.55f) });
            Say.Check(a is not null && ReferenceEquals(a, same) && body is not null && !ReferenceEquals(a.Look, body.Look), "8.13 the same picture is the same look, and a changed one is another");
        }
        else Say.Check(false, "8.13 INVALID: nobody's picture was bought");
    }

    static void NoIdentities()
    {
        var who = Lab.Who;
        Lab.Who = null!;
        try
        {
            using var s = new BuyingCheck.Stage(641);
            var posters = Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).ToList();
            while (Fresh(s, posters) is { } p)
            {
                foreach (var part in (Part[])[Part.Location, Part.Strength, Part.Likeness]) { s.AtBar(); s.Buy(p.Id, p.Target!, part); }
                if (s.Mod.Of(p.Target!).Picture is null) continue;
                var page = Words.Make(s.Mod.View!.Facts with { Figures = true });
                Say.Check(s.Mod.View.Subject is not null && page is { Known: 3, Stage: FigureStage.Full, Likeness: not null }, $"8.4 without identities, a part 3 that was bought is shown ({page.Known} / 3, {page.Stage})");
                return;
            }

            Say.Check(false, "8.4 INVALID: part 3 could not be bought without identities");
        }
        finally { Lab.Who = who; }
    }

    sealed class Fields
    {
        internal string? A = "game a", B = "game b";
        internal int C = 7;
        internal string? D = "game d";
    }

    internal static void Overloaded(int a) => _ = a;
    internal static void Overloaded(string a) => _ = a;

    static void Swap()
    {
        var fields = ((string[])["A", "B", "C", "D"]).Select(n => typeof(Fields).GetField(n, BindingFlags.Instance | BindingFlags.NonPublic)!).ToList();
        var bad = new List<string>();
        for (int at = 0; at < 4; at++)
        {
            var target = new Fields();
            object?[] ours = ["our a", "our b", 1, "our d"], want = [.. ours];
            ours[at] = want[at] = new object();   // the wrong type: it cannot be set
            bool threw = false, ran = false;
            try { Figure.Swapped(fields, target, ours, () => ran = true); }
            catch (Exception) { threw = true; }
            if (!threw || ran || target is not { A: "game a", B: "game b", C: 7, D: "game d" } || !ours.SequenceEqual(want)) bad.Add($"{at}: {target.A} {target.B} {target.C} {target.D}; ours {string.Join(" ", ours)}");
        }

        Say.Check(bad.Count == 0, $"8.11 a field that cannot be set, at each of 4 places: the game's are back and none became ours ({string.Join(" | ", bad)})");
        var t = new Fields();
        object?[] mine = ["our a", "our b", 1, "our d"];
        try { Figure.Swapped(fields, t, mine, () => { t.B = "made inside"; throw new InvalidOperationException(); }); } catch (InvalidOperationException) { }
        Say.Check(t is { A: "game a", B: "game b", C: 7, D: "game d" } && mine is ["our a", "made inside", 1, "our d"], "8.11 after an error inside the draw, theirs are back, and what the draw made is ours");
        Say.Check(Figure.Missing() is null, $"8.11 every member is there, with the right type ({Figure.Missing() ?? "none missing"})");
        Say.Check(Figure.One(typeof(ReviewCheck), nameof(Overloaded)) is null && Figure.One(typeof(ReviewCheck), nameof(Overloaded), [typeof(int)]) is not null && Figure.One(typeof(ReviewCheck), "Nowhere") is null
            && Figure.One(null, "x") is null, "8.12 two matches, or none, give nothing instead of an error");
    }
}
