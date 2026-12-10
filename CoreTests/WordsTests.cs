using BountyDossiers.Core;

/// <summary>The window's words. <c>Is</c> is the test program's own.</summary>
static class WordsTests
{
    internal sealed class Tester(Action<bool, object?, object?, string> say)
    {
        internal void Is<T>(T got, T want, string what) => say(EqualityComparer<T>.Default.Equals(got, want), got, want, what);
    }

    static string Text(IReadOnlyList<Line>? lines) => lines is null ? "smudged" : string.Join("; ", lines.Select(l => l.Right.Length == 0 ? l.Left : $"{l.Left}={l.Right}"));

    /// <summary>The whole page as text: everything a player could see.</summary>
    static string All(Page p) => string.Join("\n", p.Title, p.Reward, p.Dead, p.Payers, Text(p.Location), Text(p.Strength), Text(p.Likeness), p.Text, p.Notice, p.Next,
        p.Reason, p.Buy, p.CanBuy, p.UpdateShown, p.CanUpdate, p.UpdateReason, p.Pulse, p.Rumour, p.CanRumour, p.RumourReason, p.Stamp, p.Known, p.Stage, p.NoFigure, p.Identified);

    internal static void Run(Tester t)
    {
        var reward = new Reward(BountyNow.Active, [new("United Cities", 100000, 100000), new("Shek Kingdom", 60000, 60000)], false);
        var start = new PageFacts
        {
            Name = "Bugmaster", Target = true, Standing = Standing.Seen, Reward = reward, Text = "Lives in Arach.", Next = Part.Location, Price = 1000, Figure = true, Hours = 240,
        };
        var place = new KnownPlace(LeadKind.Home, 192, ["Arach", "Mongrel"]);
        Stat[] six = [new(95, 95), new(90, 99.6f), new(95, 95), new(95, 95), new(95, 95), new(10, 10)];
        var fight = new KnownFight(240, six, ["Foreign Sabre"], true, false, Against.FarStronger);
        var looks = new KnownLooks(216, "Greenlander", false, ["Rag Loincloth"], false);

        // Nothing known.
        var p = Words.Make(start);
        t.Is((p.Title, p.Reward, p.Dead, p.Payers), ("WANTED: Bugmaster", "c.100,000", "c.50,000", "Wanted by United Cities, Shek Kingdom"), "the heading: the highest payer, never a sum");
        t.Is((Text(p.Location), Text(p.Strength), Text(p.Likeness), p.Known), ("smudged", "smudged", "smudged", 0), "nothing known: all smudged");
        t.Is((p.Text, p.Notice, p.Stage, p.Identified), ("", "", FigureStage.Black, false), "nothing known: the text is hidden and the figure black");
        t.Is((p.Next, p.Reason, p.Buy, p.CanBuy), ("Next: Rumoured location", "", "BUY MORE INFORMATION c.1,000", true), "the button");
        t.Is((p.UpdateShown, p.CanUpdate, p.Pulse), (false, false, false), "no Update button before part 3");

        // One part after another.
        p = Words.Make(start with { Place = place, Next = Part.Strength, Price = 3000 });
        t.Is((Text(p.Location), Text(p.Strength), p.Text, p.Known), ("Rumoured in=Arach, Mongrel; Heard 2 days ago", "smudged", "Lives in Arach.", 1), "part 1 known");
        t.Is(p.Stage, FigureStage.Black, "part 1 known: still black");
        p = Words.Make(start with { Place = place, Fight = fight, Next = Part.Likeness });
        t.Is(Text(p.Strength), "ATTACK=95; DEFENCE=90 to 100; STRENGTH=95; DEXTERITY=95; TOUGHNESS=95; MARTIAL ARTS=10; Armed with=Foreign Sabre; "
            + "Next to your best fighter=far stronger; Seen today", "part 2 known");
        t.Is((p.Stage, p.Next, p.Known), (FigureStage.Blurred, "Next: Likeness", 2), "part 2 known: out of focus");
        var all = start with { Place = place, Fight = fight, Looks = looks, Next = null };
        p = Words.Make(all);
        t.Is(Text(p.Likeness), "Race=Greenlander, male; Wears=Rag Loincloth; Described 1 day ago", "part 3 known");
        t.Is((p.Stage, p.Identified, p.Reason, p.Buy, p.Next, p.CanBuy, p.Known), (FigureStage.Full, true, "Nothing more to buy", "", "", false, 3), "everything known");
        t.Is(Text(Words.Make(all with { Looks = looks with { Female = true, Race = "", Worn = [], Guess = true } }).Likeness),
            "Race=Unknown, female; Wears=nothing; Build may differ slightly; Described 1 day ago", "part 3, with gaps");
        p = Words.Make(all with { Looks = new KnownLooks(216, "", null, null, false), Figure = false });
        t.Is((Text(p.Likeness), p.Stage, p.NoFigure, p.Known), ("Race=Unknown; Described 1 day ago", FigureStage.None, "This picture can't be shown", 3), "a stored look that cannot be made any more");
        t.Is(Text(Words.Make(all with { Fight = fight with { Weapons = ["A", "B"], OneOf = true, Against = null, Real = false, Stats = [] } }).Strength),
            "Armed with=one of A, B; Heard today", "part 2 of someone not made, without a fighter to compare with");
        t.Is(Text(Words.Make(all with { Fight = fight with { Weapons = ["A"], OneOf = true, Stats = [], Against = null } }).Strength), "Armed with=A; Seen today", "only one weapon is possible");
        t.Is(Text(Words.Make(all with { Fight = fight with { Weapons = [], Stats = [new(float.NaN, 1)], Against = null } }).Strength), "ATTACK=0 to 1; Armed with=nothing; Seen today",
            "a number that is not one, and somebody really unarmed");
        t.Is(Text(Words.Make(all with { Fight = fight with { Weapons = [], Stats = [], Against = null, Real = false } }).Strength), "Armed with=nothing known; Heard today", "nobody knows their weapon");
        t.Is(Words.Make(start with { Fight = fight }).Stage, FigureStage.Blurred, "after a refund, part 2 still shows the figure out of focus");
        t.Is(Words.Make(start with { Fight = fight, Looks = looks }).Text, "", "after a refund, the text is hidden again");

        // The kinds of lead.
        string Lead(LeadKind kind, params string[] names) => Words.Make(start with { Place = new KnownPlace(kind, 240, names) }).Location![0] is var l ? l.Left + "|" + l.Right : "";
        t.Is(Lead(LeadKind.Seen, "The Hub"), "Seen around|The Hub", "seen");
        t.Is(Lead(LeadKind.Seen), "Seen around|somewhere unnamed", "seen where the map has no name");
        t.Is(Lead(LeadKind.Roams, "Vain"), "May be roaming|Vain", "roams");
        t.Is(Lead(LeadKind.Raids, "Dust Bandits"), "No fixed home. Leads raids for Dust Bandits.|", "raids");
        t.Is(Lead(LeadKind.Raids), "No fixed home. Leads raids for a faction.|", "raids of a faction that is gone");

        // Rewards.
        string Pays(Reward? r) => Words.Make(start with { Reward = r }) is var x ? $"{x.Reward}|{x.Dead}|{x.Payers}" : "";
        t.Is(Pays(new Reward(BountyNow.Active, [new("A", 1000, 1501)], true)), "up to c.1,501 (rumoured)|up to c.750|Wanted by A", "a range, rumoured, and half dropped");
        t.Is(Pays(null), "||", "no reward can be read");
        t.Is(Pays(Reward.Nothing), "||", "no reward");
        t.Is(Pays(new Reward(BountyNow.Active, [new("A", 1, 1), new("B", 1, 1), new("C", 1, 1), new("D", 1, 1), new("E", 1, 1)], false)), "c.1|c.0|Wanted by A, B, C and 2 more", "five payers");
        t.Is(Words.List(["1", "2", "3", "4", "5", "6"], Words.MostNames), "1, 2, 3, 4, 5, 6", "six names fit");
        t.Is(Words.List(["1", "2", "3", "4", "5", "6", "7"], Words.MostNames), "1, 2, 3, 4, 5, 6 and 1 more", "seven do not");
        t.Is(Words.List(["1", "2", "3"], Words.MostPayers), "1, 2, 3", "three payers fit");

        // Days.
        t.Is((Words.Ago("Heard", 100, 123.9), Words.Ago("Heard", 100, 124), Words.Ago("Heard", 100, 147.9), Words.Ago("Heard", 100, 148)),
            ("Heard today", "Heard 1 day ago", "Heard 1 day ago", "Heard 2 days ago"), "days ago");
        t.Is((Words.Ago("Heard", 100, 50), Words.Ago("Heard", double.NaN, 50)), ("Heard today", "Heard today"), "a date in the future, or none");
        t.Is(Words.Ago("Heard", double.NegativeInfinity, 50), "Heard today", "a date that is no date (a number that is not one becomes 0 by itself, so this needs the guard)");

        // Where they stand.
        string Notice(Standing s, ClosedWhy why = ClosedWhy.None, Reward? r = null) => Words.Make(start with { Standing = s, Why = why, Reward = r ?? reward, Button = Refusal.NotForSale }).Notice;
        t.Is((Notice(Standing.Closed, ClosedWhy.Dead), Notice(Standing.Closed, ClosedWhy.Caged), Notice(Standing.Closed, ClosedWhy.Yours)),
            ("They are dead. This case is closed.", "They are locked up.", "They are with you."), "closed");
        t.Is((Notice(Standing.NoBounty, r: Reward.Nothing), Notice(Standing.NoBounty, r: new Reward(BountyNow.Claimed, [], false))), ("No active bounty.", "Bounty already claimed."), "no bounty");
        t.Is((Notice(Standing.CannotTell), Notice(Standing.Cold), Notice(Standing.Home), Notice(Standing.Roams), Notice(Standing.Raids)),
            ("Nothing to go on yet. Look at this poster again later.", "The trail is cold. Look at this poster again later.", "", "", ""), "the other states");
        foreach (var s in Enum.GetValues<Standing>())
        {
            var x = Words.Make(start with { Standing = s, Button = Standings.Sells(s) ? Refusal.None : Refusal.NotForSale });
            t.Is((x.Buy.Length > 0, x.CanBuy, x.Next.Length > 0), (Standings.Sells(s), Standings.Sells(s), Standings.Sells(s)), $"{s}: the button is there only when something is for sale");
            t.Is(x.Text.Length > 0, s is Standing.Closed or Standing.NoBounty, $"{s}, part 1 unknown: the text in the window (answer C)");
            t.Is(Words.Make(start with { Standing = s, Place = place }).Text, "Lives in Arach.", $"{s}, part 1 known: the text in the window");
        }

        // The stamps, and what they come with.
        StateStamp Stamp(Standing s, ClosedWhy why = ClosedWhy.None) => Words.Make(start with { Standing = s, Why = why }).Stamp;
        t.Is((Stamp(Standing.Closed, ClosedWhy.Dead), Stamp(Standing.Closed, ClosedWhy.Caged), Stamp(Standing.Closed, ClosedWhy.Yours)),
            (StateStamp.Dead, StateStamp.Captured, StateStamp.Recruited), "the stamps of closed posters");
        t.Is((Stamp(Standing.NoBounty), Stamp(Standing.Cold), Stamp(Standing.CannotTell)), (StateStamp.NoBounty, StateStamp.ColdTrail, StateStamp.None), "the other stamps");
        t.Is((Stamp(Standing.Seen), Stamp(Standing.Home), Stamp(Standing.Roams), Stamp(Standing.Raids)), (StateStamp.None, StateStamp.None, StateStamp.None, StateStamp.None), "no stamp while it sells");
        t.Is(Words.Make(new PageFacts { Name = "Fog Kings", Target = false, Standing = Standing.Cold }).Stamp, StateStamp.None, "no stamp on a cold case");
        t.Is(Words.Make(start with { Standing = Standing.Closed, Why = ClosedWhy.Caged, Found = true }).Notice, "They are locked up. If they get out, this poster opens again.", "locked up, and found");
        var raid = start with { Standing = Standing.Raids, Place = new KnownPlace(LeadKind.Raids, 192, ["Dust Bandits"]), Next = Part.Strength, Rumour = Refusal.NoBarkeep, RumourPrice = 500 };
        t.Is(Words.Make(raid).Notice, "Everyone knows this, so it was free.", "a rumour from raids");
        t.Is(All(Words.Make(raid with { Standing = Standing.Seen })), All(Words.Make(raid)), "without a barkeep, a raid leader who now exists looks the same");
        t.Is((Words.Make(raid with { Fight = fight }).Notice, Words.Make(raid with { Looks = looks }).Notice, Words.Make(raid with { Place = place }).Notice), ("", "", ""), "the raid line is only for that rumour alone");
        t.Is(Words.Make(raid with { Standing = Standing.Cold }).Notice, "The trail is cold. Look at this poster again later.", "a state comes before the raid line");

        // The search circle line.
        t.Is(Text(Words.Make(start with { Place = place, OnMap = true }).Location), "Rumoured in=Arach, Mongrel; Search circle=1.5 km (see your map); Heard 2 days ago", "on the map");
        t.Is(Text(Words.Make(start with { Place = place, OnMap = true, Standing = Standing.Closed }).Location), "Rumoured in=Arach, Mongrel; Heard 2 days ago", "closed: no search circle");
        t.Is(Words.Make(start with { OnMap = true }).Location is null, true, "part 1 unknown: nothing about a circle");

        // UPDATE RUMOUR.
        string Rumour(PageFacts f) => Words.Make(f) is var x ? $"{x.Rumour}|{x.CanRumour}|{x.RumourReason}" : "";
        var told = start with { Place = place, RumourPrice = 500 };
        t.Is(Rumour(told), "UPDATE RUMOUR c.500|True|", "the rumour can be updated");
        t.Is(Rumour(told with { Fight = fight, Looks = looks, Next = null }), "UPDATE RUMOUR c.500|True|", "also when all three parts are known");
        t.Is(Rumour(told with { Rumour = Refusal.NoNews }), "UPDATE RUMOUR c.500|False|Nobody has newer news", "no news");
        t.Is((Rumour(start with { RumourPrice = 500 }), Rumour(told with { Target = false })), ("|False|", "|False|"), "no button without part 1, or on a cold case");
        foreach (var s in Enum.GetValues<Standing>())
            t.Is(Words.Make(told with { Standing = s }).Rumour.Length > 0, s is Standing.Seen or Standing.Home or Standing.Roams or Standing.Raids, $"{s}: whether UPDATE RUMOUR is there");

        t.Is(Words.Make(start with { Moved = true }).Notice, "The rumour has changed, for free", "a moved rumour");
        t.Is(Words.Make(start with { Wrong = true, Refunded = 1200, Standing = Standing.Cold }).Notice, "The rumour was wrong. You got c.1,200 back", "a refund comes before the state");

        // Cold cases.
        p = Words.Make(new PageFacts { Name = "Fog Kings", Target = false, Reward = reward, Text = "Two of them.", Button = Refusal.ColdCase, Update = Refusal.ColdCase, Next = Part.Location, Figure = true });
        t.Is((p.Text, p.Notice, p.Buy, p.Reason, p.Stage, p.NoFigure, p.Reward), ("Two of them.", "No leads on this one", "", "", FigureStage.None, "", ""), "a cold case");

        // Buttons.
        var reasons = Enum.GetValues<Refusal>().Where(r => r != Refusal.None).ToList();
        t.Is(reasons.All(r => Words.Why(r) is { Length: > 0 } w && w != "Not possible now"), true, "every refusal has its own words");
        t.Is((Words.Why(Refusal.NoBarkeep), Words.Why(Refusal.NoCats), Words.Why(Refusal.NoDescription), Words.Why(Refusal.None)),
            ("Find a barkeep", "Not enough cats", "Nobody can describe them yet", ""), "the approved words");
        t.Is(reasons.All(r => !Words.Make(start with { Button = r }).CanBuy && Words.Make(start with { Button = r }).Reason == Words.Why(r)), true, "a grey button says why");
        t.Is(reasons.All(r => Words.Make(all with { Update = r, Pulse = true }) is { UpdateShown: true, CanUpdate: false, Pulse: false } x && x.UpdateReason == Words.Why(r)), true,
            "a grey Update says why and never pulses");
        t.Is(Words.Make(all with { Pulse = true }) is { UpdateShown: true, CanUpdate: true, Pulse: true, UpdateReason: "" }, true, "Update pulses");
        t.Is(Words.Refused(Refusal.PriceChanged), "The price has changed. Nothing was taken", "a refused purchase says why");
        t.Is((Words.Make(start).Stats, Words.Make(all).Stats, Words.Make(all with { Fight = fight with { Stats = [new(1, 1)] } }).Stats), (0, 6, 1), "how many lines are stats");
        t.Is(Words.Make(all).Pulse, false, "Update does not pulse when nothing changed");
        t.Is(Words.Make(start with { Pulse = true }).Pulse, false, "nothing pulses before part 3");

        // No figure.
        t.Is((Words.Make(start with { Figure = false }).Stage, Words.Make(start with { Figure = false }).NoFigure), (FigureStage.None, "No picture yet"), "nobody to draw");
        p = Words.Make(start with { Place = place, Fight = fight, Next = Part.Likeness, Figures = false });
        t.Is((p.Stage, p.NoFigure, p.Buy, p.Reason), (FigureStage.None, "No picture yet", "", "The figure cannot be drawn here, so this is not sold"), "no figures on this computer");
        t.Is(Words.Make(start with { Figures = false }).CanBuy, true, "no figures: the other parts are still sold");
        t.Is(Words.Make(all with { Figures = false }) is { UpdateShown: false, Pulse: false, CanUpdate: false }, true, "no figures: no picture to update");
        t.Is(Text(Words.Make(all with { Figures = false }).Likeness).StartsWith("Race="), true, "no figures: what was bought still shows");

        // The window and the open poster.
        (long View, long Shown, long Told, bool Open, WindowStep Want, string What)[] steps =
        [
            (0, 0, 0, false, WindowStep.None, "nothing is open"), (7, 0, 0, false, WindowStep.Open, "a poster opens"), (7, 7, 0, true, WindowStep.None, "it stays open"),
            (7, 7, 0, false, WindowStep.Tell, "the player closed the window"), (7, 7, 7, false, WindowStep.None, "the mod was told, and has not closed it yet"),
            (0, 7, 0, true, WindowStep.Close, "nobody has the poster any more"), (0, 7, 7, false, WindowStep.None, "closed both ways"),
            (8, 7, 0, true, WindowStep.Open, "another poster opens over it"), (8, 7, 7, false, WindowStep.Open, "another one, right after the first was closed"),
            (9, 7, 0, true, WindowStep.Open, "another world's poster is never taken for this one"), (7, 0, 7, false, WindowStep.None, "one already told as closed is not opened again"),
        ];
        foreach (var s in steps) t.Is(WindowRule.Next(s.View, s.Shown, s.Told, s.Open), s.Want, "window: " + s.What);

        // The figure.
        t.Is((FigureRule.Size(FigureStage.Blurred, 300), FigureRule.Size(FigureStage.Blurred, 1200), FigureRule.Size(FigureStage.Blurred, float.NaN)), ((30, 45), (30, 45), (30, 45)),
            "the blur is the same at every window size");
        t.Is((FigureRule.Size(FigureStage.Full, 300), FigureRule.Size(FigureStage.Black, 301.2f), FigureRule.Size(FigureStage.Full, 5000), FigureRule.Size(FigureStage.Full, 3),
            FigureRule.Size(FigureStage.Full, float.NaN)), ((300, 450), (302, 453), (1200, 1800), (60, 90), (60, 90)), "the picture follows the window, 2 by 3, within limits");
        t.Is((FigureRule.Yaw(FigureStage.Full, 2), FigureRule.Yaw(FigureStage.Blurred, 2), FigureRule.Yaw(FigureStage.Black, 2)), (2f, FigureRule.StartYaw, FigureRule.StartYaw), "only the full figure turns");
        t.Is((FigureRule.IsGone(1000, 1000 + FigureRule.Gone), FigureRule.IsGone(1000, 1001 + FigureRule.Gone)), (false, true), "a window not laid out for a while is gone");
        t.Is((FigureRule.CanFree(1000, 1000 + FigureRule.Keep), FigureRule.CanFree(1000, 1001 + FigureRule.Keep)), (false, true), "a replaced picture is kept for a while");
        t.Is(FigureRule.Gone >= 5 * FigureRule.Reused && FigureRule.Keep >= 2 * FigureRule.Gone, true, "both are far longer than the game uses a layout again");

        t.Is((FigureRule.CanTry(0, 9000, 9000), FigureRule.CanTry(1, 9000, 10_999), FigureRule.CanTry(1, 9000, 11_000), FigureRule.CanTry(4, 9000, 11_000), FigureRule.CanTry(5, 9000, 99_000)),
            (true, false, true, true, false), "after a failure it waits two seconds, and five in a row turn it off");
        t.Is((FigureRule.Draws(true, true, false, true, 1000, 1010), FigureRule.Draws(false, true, false, true, 1000, 1010), FigureRule.Draws(true, false, false, true, 1000, 1010),
            FigureRule.Draws(true, true, true, true, 1000, 1010), FigureRule.Draws(true, true, false, false, 1000, 1010), FigureRule.Draws(true, true, false, true, 1000, 2000)),
            (true, false, false, false, false, false), "it draws only when it works, may try, the editor is closed, something is wanted and the window was just laid out");

        // The trade right click.
        t.Is((TradeRule.Opens(true, false, true), TradeRule.Opens(true, true, true), TradeRule.Opens(true, null, true), TradeRule.Opens(true, false, false), TradeRule.Opens(false, false, true)),
            (true, false, false, false, false), "a plain right click on our poster opens it; Shift, a drag, another item, or a missing hook sells");

        // Errors in the log: never the message, at any depth.
        string trouble = "";
        try
        {
            try { _ = new Dictionary<string, int>()["secret-id"]; }
            catch (Exception inner) { throw new InvalidOperationException("secret name", inner); }
        }
        catch (Exception e) { trouble = Trouble.Of(e) + (e.ToString().Contains("secret-id") && e.ToString().Contains("secret name") ? "" : " CONTROL FAILED"); }

        t.Is((trouble.Contains("secret"), trouble.Contains("CONTROL FAILED"), trouble.Contains("KeyNotFoundException"), trouble.Contains("InvalidOperationException"), trouble.Contains(" at ")),
            (false, false, true, true, true), "an error is logged without its messages, with its kind, its cause and where it happened");

        t.Is(Words.Make(start with { Wrong = true, Standing = Standing.Cold }).Notice, "The rumour was wrong", "a wrong rumour that cost nothing still says so");

        // Clicks on BUY.
        var offer = new BuyOffer(7, Part.Strength, 12_345);
        t.Is((BuyOffer.Read(offer.Action), BuyOffer.Read("buy"), BuyOffer.Read("update"), BuyOffer.Read("buy:7:99:5"), BuyOffer.Read("buy:7:1:-5"), BuyOffer.Read("buy:7:1:5:6"), BuyOffer.Read("sell:7:1:5")),
            ((BuyOffer?)offer, (BuyOffer?)null, (BuyOffer?)null, (BuyOffer?)null, (BuyOffer?)null, (BuyOffer?)null, (BuyOffer?)null), "a button's offer is read back whole, and nothing else is read as one");
        t.Is((new BuyOffer(8, Part.Strength, 12_345) == offer, BuyOffer.Read(new BuyOffer(7, Part.Likeness, 0).Action)), (false, (BuyOffer?)new BuyOffer(7, Part.Likeness, 0)), "the opening, part and price all count");
        long? pressed = null;
        var presses = new List<bool>();
        foreach (long at in (long[])[1000, 1000, 1100, 1300, 1899, 2498, 3098, 3698]) presses.Add(ClickRule.Counts(ref pressed, at));
        t.Is(string.Join(",", presses), "True,False,False,False,False,False,True,True", "a press counts only when none came in the last 600 ms, whether or not that one counted");
        t.Is(ClickRule.Wait > 500, true, "the wait is longer than a double click");

        // The smudges are fixed, and nothing unknown can change anything: two people who differ only in what is not bought give one page.
        foreach (var part in Enum.GetValues<Part>())
            t.Is(Words.Smudges(part).Count is 2 or 3 && Words.Smudges(part).All(w => w is > 0.2f and < 0.6f) && Words.Smudges(part).SequenceEqual(Words.Smudges(part)), true, $"{part}: the smudges");
        var other = start with { Text = "Somewhere else entirely, and much longer than the other one." };
        t.Is(All(Words.Make(start)), All(Words.Make(other)), "a hidden text changes nothing");
        t.Is(All(Words.Make(start)) == All(Words.Make(other with { Place = place })), false, "control: a text that is shown does");
        foreach (var (x, y, what) in new[] { (Standing.Seen, Standing.Home, "seen or at home"), (Standing.Home, Standing.Roams, "at home or roaming") })
            t.Is(All(Words.Make(start with { Standing = x })), All(Words.Make(start with { Standing = y })), $"before part 1, {what} reads the same");
    }
}
