using System.Numerics;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Simulation;

namespace BountyDossiersCheck;

/// <summary>Step 3 of M3 (plan-m3.md): the paid update of a rumour, in a real world, by the same command the window sends.</summary>
static class RumourCheck
{
    static Outcome Hear(BuyingCheck.Stage s, Poster p, double? heard = null, int? price = null, CharacterId? who = null) =>
        s.Paused(Command(s, p, heard, price, who));

    static UpdateRumour Command(BuyingCheck.Stage s, Poster p, double? heard = null, int? price = null, CharacterId? who = null) =>
        new(p.Target!, heard ?? s.Mod.Of(p.Target!).Lead?.Hours ?? 0, price ?? Price(s, p), who ?? s.Buyer, p.Id) { Tick = s.W.Tick };

    static int Price(BuyingCheck.Stage s, Poster p) => Options.Current.Rumour.Of(s.Mod.Look(s.W, p.Target!).Reward?.Most ?? 0);

    static Vector2 At(BuyingCheck.Stage s, Poster p) => s.Mod.Look(s.W, p.Target!).Found!.At;

    /// <summary>The world's clock moved, as hours passing, a load or the slider move it.</summary>
    static void Clock(BuyingCheck.Stage s, double hours)
    {
        s.W.GameHours += hours;
        s.AtBar();
    }

    static void Put(BuyingCheck.Stage s, Poster p, Dossier dossier)
    {
        var m = new MemoryStream();
        DossierFile.Write(m, new Dictionary<string, Dossier> { [p.Target!] = dossier });
        m.Position = 0;
        s.Mod.Read(m);
        s.Mod.Ready(s.W, true);
        s.Open(p.Id);
    }

    internal static void Run()
    {
        Lab.Setup(seen: false);
        using var s = new BuyingCheck.Stage(681);
        var (w, mod) = (s.W, s.Mod);
        var posters = Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).ToList();
        var seen = posters.Where(p => mod.Look(w, p.Target!) is { Standing: Standing.Seen, CanUpdate: true }).ToList();
        var home = posters.Where(p => mod.Look(w, p.Target!).Standing == Standing.Home && Lab.Who.Covered(p.Target!)).ToList();
        if (seen.Count < 2 || home.Count < 1) { Say.Check(false, $"10 INVALID: {seen.Count} posters of people here (2), {home.Count} of people not made (1)"); return; }
        var (a, b, h) = (seen[0], seen[1], home[0]);
        foreach (var p in (Poster[])[a, b, h]) s.Give(p.Id);
        s.AtBar();
        Clock(s, 1000);

        // Part 1, then at once.
        s.Open(a.Id);
        BuyingCheck.Refused(s, Refusal.NoRumour, "part 1 is not known", () => Hear(s, a));
        s.Buy(a.Id, a.Target!, Part.Location);
        Say.Check(mod.View is { Rumour: Refusal.JustHeard }, $"10.1 right after part 1 the button says so ({mod.View?.Rumour})");
        BuyingCheck.Refused(s, Refusal.JustHeard, "right after part 1", () => Hear(s, a));
        Clock(s, 0.9);
        BuyingCheck.Refused(s, Refusal.JustHeard, "nearly an hour later", () => Hear(s, a));
        Clock(s, 0.2);
        s.Open(a.Id);
        Say.Check(mod.View is { Rumour: Refusal.None } && mod.View.RumourPrice == Price(s, a), $"10.1 after an hour it can be bought ({mod.View?.Rumour}, {mod.View?.RumourPrice})");

        // One payment, by hand, paused and running.
        foreach (bool running in (bool[])[false, true])
        {
            Clock(s, 24);
            s.Open(a.Id);
            long most = mod.View!.Reward!.Most, cats = w.Player.Money, tick = w.Tick;
            int byHand = (int)Math.Max(50, (most * 5 + 9999) / 10000 * 10), price = Price(s, a);
            var old = mod.Of(a.Target!).Lead!;
            var command = Command(s, a);
            w.Commands.Enqueue(command);
            w.Commands.Enqueue(command with { });   // the second click of a double click
            if (running) s.Change(_ => { });
            else w.ApplyPausedInterfaceCommands();
            var lead = mod.Of(a.Target!).Lead!;
            Say.Check(price == byHand && cats - w.Player.Money == price && mod.Last is { Refusal: Refusal.NotNext } && lead is { Kind: LeadKind.Seen, Places.Count: 1 } && lead.Paid == price
                && lead.Hours > old.Hours + 20 && w.Tick == tick + (running ? 1 : 0),
                $"10.2 a double click, {(running ? "running" : "paused")}: one payment of {cats - w.Player.Money} ({price}; by hand {byHand} of {most}), the second click {mod.Last?.Refusal}");
            var place = lead.Places[0];
            Say.Check(Vector2.Distance(new(place.X, place.Z), At(s, a)) <= place.Radius * 0.6f && place.Places() == old.Places[0].Places() && place.Record == old.Places[0].Record,
                "10.2 they are inside the circle, and in the same square it is the same circle and region");
        }

        // Another square: another circle, and not at the same offset. Back again: the first circle.
        var found = mod.Look(w, a.Target!).Found!;
        var first = mod.Of(a.Target!).Lead!.Places[0];
        var start = w.Characters.Previous[found.Id.Slot].Position;
        var there = start + new Vector3(3 * Circles.Side + 500, 0, 700);
        Lead Go(Vector3 to)
        {
            Clock(s, 5);
            // In the step the update is bought in, so they cannot walk on before it.
            s.Change(x => x.Characters.Next[found.Id.Slot].Position = to);
            s.Open(a.Id);
            Hear(s, a);
            return mod.Of(a.Target!).Lead!;
        }

        var moved = Go(there);
        var at = At(s, a);
        var p1 = moved.Places[0];
        Vector2 offset1 = new Vector2(first.X, first.Z) - new Vector2(start.X, start.Z), offset2 = new Vector2(p1.X, p1.Z) - at;
        Say.Check(p1.Places() != first.Places() && Vector2.Distance(new(p1.X, p1.Z), at) <= p1.Radius * 0.6f && Vector2.Distance(offset1, offset2) > 300,
            $"10.3 in another square: a new circle, them inside it, at another offset ({offset1} and {offset2})");
        var back = Go(start);
        Say.Check(back.Places[0].Places() == first.Places() && back.Hours > moved.Hours, "10.3 back in the first square: the first circle again, with a new date");
        Say.Check(back.Places[0].Record == (s.B.Data.BiomeGroupAt(new(back.Places[0].X, back.Places[0].Z)) ?? ""), "10.3 the region is the one at the circle's centre");

        // Every other reason. Each takes nothing (cats, dossiers and the whole world's state).
        Clock(s, 24);
        s.Open(a.Id);
        BuyingCheck.Refused(s, Refusal.NoBuyer, "a stranger asks", () => Hear(s, a, who: s.Stranger));
        BuyingCheck.Refused(s, Refusal.NotNext, "a button drawn for an older rumour", () => Hear(s, a, mod.Of(a.Target!).Lead!.Hours - 24));
        BuyingCheck.Refused(s, Refusal.PriceChanged, "another price", () => Hear(s, a, price: Price(s, a) - 10));
        s.Change(_ => w.Player.Money = Price(s, a) - 1);
        BuyingCheck.Refused(s, Refusal.NoCats, "one cat short", () => Hear(s, a));
        s.Change(_ => w.Player.Money = 1_000_000);
        s.Place(s.Bar + new Vector3(5000, 0, 0));
        BuyingCheck.Refused(s, Refusal.NoBarkeep, "no barkeep near", () => Hear(s, a));
        s.AtBar();
        BuyingCheck.Refused(s, Refusal.ColdCase, "another person's poster", () => s.Paused(Command(s, a) with { Poster = b.Id }));
        s.Take(a.Id);
        BuyingCheck.Refused(s, Refusal.NoPoster, "the poster is gone", () => Hear(s, a));
        s.Give(a.Id);
        s.AtBar();

        // Every kind of rumour becomes Seen, also when all three parts are known; strength and likeness stay.
        s.Open(b.Id);
        foreach (var part in (Part[])[Part.Location, Part.Strength, Part.Likeness]) s.Buy(b.Id, b.Target!, part);
        var all = mod.Of(b.Target!);
        Say.Check(all.Known == 3, "10.4 set-up: all three parts bought");
        foreach (var kind in Enum.GetValues<LeadKind>())
        {
            Clock(s, 24);
            Put(s, b, all with { Lead = new Lead(kind, 777, w.GameHours - 30, [new Place(kind == LeadKind.Home ? "x" : "", "", 5, 5, kind is LeadKind.Seen or LeadKind.Home ? Circles.Radius : 0)], kind == LeadKind.Home) });
            s.AtBar();
            s.Open(b.Id);
            long cats = w.Player.Money;
            int price = Price(s, b);
            var got = Hear(s, b);
            var now = mod.Of(b.Target!);
            Say.Check(got.Refusal == Refusal.None && cats - w.Player.Money == price && now.Lead is { Kind: LeadKind.Seen } n && n.Paid == price && now.Strength == all.Strength && now.Picture == all.Picture
                && Words.Make(mod.View!.Facts).Location![0].Left == "Seen around", $"10.4 a rumour of kind {kind}, at 3 of 3: {got.Refusal}, paid {cats - w.Player.Money}; the rest stays as bought");
        }

        // Saved, loaded, and the clock moved either way.
        var kept = mod.Of(b.Target!);
        byte[] file = s.File();
        mod.Read(new MemoryStream(file));
        mod.Ready(w, true);
        Say.Check(mod.Of(b.Target!) == kept && s.File().AsSpan().SequenceEqual(file), "10.5 saved and loaded: the same rumour");
        foreach (var (hours, want, what) in new[] { (-0.5, Refusal.JustHeard, "the clock half an hour back, as a load can do"), (-5.0, Refusal.None, "the clock five hours back, as the slider can do"),
            (0.5, Refusal.JustHeard, "half an hour later"), (5.0, Refusal.None, "five hours later") })
        {
            Put(s, b, kept with { Lead = kept.Lead! with { Hours = w.GameHours - hours } });
            s.AtBar();
            s.Open(b.Id);
            Say.Check(mod.View!.Rumour == want, $"10.5 {what}: {mod.View.Rumour}");
        }

        // Not made: whether there is news is told only to someone who could pay a barkeep.
        s.Open(a.Id);
        s.Buy(a.Id, a.Target!, Part.Location);   // the loads above kept only the other one
        Say.Check(mod.Of(a.Target!).Lead is not null, "10.6 set-up: the first person's rumour is known again");
        s.Open(h.Id);
        s.Buy(h.Id, h.Target!, Part.Location);
        Clock(s, 24);
        s.Open(h.Id);
        BuyingCheck.Refused(s, Refusal.NoNews, "not made, at a barkeep", () => Hear(s, h));
        Say.Check(mod.View is { Rumour: Refusal.NoNews } && Words.Make(mod.View.Facts) is { Rumour.Length: > 0, CanRumour: false, RumourReason: "Nobody has newer news" }, "10.6 not made, at a barkeep: the button is there, and grey");
        s.Change(_ => w.Player.Money = 0);
        BuyingCheck.Refused(s, Refusal.NoCats, "not made, with no cats", () => Hear(s, h));
        s.Change(_ => w.Player.Money = 1_000_000);
        s.Place(s.Bar + new Vector3(5000, 0, 0));
        s.Open(h.Id);
        var away = mod.View!.Rumour;
        s.Open(a.Id);
        Say.Check(away == Refusal.NoBarkeep && mod.View!.Rumour == Refusal.NoBarkeep, $"10.6 with no barkeep near, someone not made and someone Seen say the same ({away}, {mod.View.Rumour})");
        var normal = Options.Current;
        Options.Current = normal with { BuyAnywhere = true };
        var anywhere = Hear(s, a);
        Options.Current = normal;
        Say.Check(anywhere.Refusal == Refusal.None, $"10.6 Buy anywhere needs no barkeep ({anywhere.Refusal})");
        s.AtBar();

        // Nothing for sale.
        Clock(s, 24);
        s.Open(a.Id);
        s.Change(x => mod.Look(x, a.Target!).Found!.Cold!.Medical!.Kill());
        s.AtBar();
        int last = Price(s, a);
        BuyingCheck.Refused(s, Refusal.NotForSale, "they are dead", () => Hear(s, a, price: last));
        Say.Check(mod.View is { } dead && Words.Make(dead.Facts) is { Rumour: "", Stamp: StateStamp.Dead }, "10.6 dead: no button");
    }

    /// <summary>The circle alone.</summary>
    static (float, float, float) Places(this Place p) => (p.X, p.Z, p.Radius);
}
