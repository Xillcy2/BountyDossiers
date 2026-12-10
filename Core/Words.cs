using System.Globalization;

namespace BountyDossiers.Core;

/// <summary>One line of a part: a label and its value (no value: a sentence).</summary>
internal readonly record struct Line(string Left, string Right = "");

/// <summary>
/// Everything the window is made from. A part is null until it is known, and whoever fills this in gives an unknown part NOTHING: no text, size or
/// smudge below can then depend on it. Names are already in the player's language.
/// </summary>
internal sealed record PageFacts
{
    internal required string Name { get; init; }
    /// <summary>The poster is about somebody (else a cold case).</summary>
    internal required bool Target { get; init; }
    internal Standing Standing { get; init; } = Standing.Cold;
    internal ClosedWhy Why { get; init; }
    internal Reward? Reward { get; init; }
    internal KnownPlace? Place { get; init; }
    internal KnownFight? Fight { get; init; }
    internal KnownLooks? Looks { get; init; }
    /// <summary>The poster's own text.</summary>
    internal string Text { get; init; } = "";
    internal Part? Next { get; init; }
    internal int Price { get; init; }
    internal Refusal Button { get; init; }
    internal Refusal Update { get; init; }
    internal bool Pulse { get; init; }
    internal Refusal Rumour { get; init; }
    internal int RumourPrice { get; init; }
    /// <summary>The map shows this rumour's circle or circles.</summary>
    internal bool OnMap { get; init; }
    /// <summary>The game knows where they are, so it also knows when they get out.</summary>
    internal bool Found { get; init; }
    internal bool Moved { get; init; }
    /// <summary>The sold rumour was wrong, and what was paid came back (it can have cost nothing).</summary>
    internal bool Wrong { get; init; }
    internal int Refunded { get; init; }
    /// <summary>The figure can be drawn on this computer (never on Macs). Without it, likeness is not sold.</summary>
    internal bool Figures { get; init; } = true;
    /// <summary>There is somebody to draw.</summary>
    internal bool Figure { get; init; }
    internal double Hours { get; init; }
}

/// <summary>Part 1, when known.</summary>
internal sealed record KnownPlace(LeadKind Kind, double Hours, IReadOnlyList<string> Names);

/// <summary>Part 2, when known. <paramref name="Against"/>: null without a fighter of the player's.</summary>
internal sealed record KnownFight(double Hours, IReadOnlyList<Stat> Stats, IReadOnlyList<string> Weapons, bool Real, bool OneOf, Against? Against);

/// <summary>Part 3, when known (its values are empty or null when the stored look cannot be made any more). <paramref name="Guess"/>: they do not exist yet, and their build may differ a little.</summary>
internal sealed record KnownLooks(double Hours, string Race, bool? Female, IReadOnlyList<string>? Worn, bool Guess);

/// <summary>How the figure is drawn.</summary>
internal enum FigureStage { None, Black, Blurred, Full }

/// <summary>The stamp across the picture that says where they stand (owner's answer D).</summary>
internal enum StateStamp { None, Dead, Captured, Recruited, NoBounty, ColdTrail }

/// <summary>The window, ready to show. A part that is null is smudged.</summary>
internal sealed record Page
{
    internal required string Title { get; init; }
    internal required string Reward { get; init; }
    internal required string Dead { get; init; }
    internal required string Payers { get; init; }
    internal IReadOnlyList<Line>? Location { get; init; }
    internal IReadOnlyList<Line>? Strength { get; init; }
    /// <summary>How many of the first strength lines are stats (they stand in columns).</summary>
    internal int Stats { get; init; }
    internal IReadOnlyList<Line>? Likeness { get; init; }
    /// <summary>The poster's own text ("": hidden, or it has none).</summary>
    internal required string Text { get; init; }
    internal string PosterTextNote { get; init; } = "";
    /// <summary>What is going on with them, or with the rumour ("": nothing to say).</summary>
    internal required string Notice { get; init; }
    internal required string Next { get; init; }
    internal required string Reason { get; init; }
    /// <summary>The buy button's words ("": no button).</summary>
    internal required string Buy { get; init; }
    internal required bool CanBuy { get; init; }
    internal required bool UpdateShown { get; init; }
    internal required bool CanUpdate { get; init; }
    internal required string UpdateReason { get; init; }
    internal required bool Pulse { get; init; }
    /// <summary>UPDATE RUMOUR with its price ("": no button).</summary>
    internal required string Rumour { get; init; }
    internal required bool CanRumour { get; init; }
    internal required string RumourReason { get; init; }
    internal required StateStamp Stamp { get; init; }
    internal required int Known { get; init; }
    internal required FigureStage Stage { get; init; }
    /// <summary>What stands in the picture's place ("": the figure does).</summary>
    internal required string NoFigure { get; init; }
    internal bool Identified => Likeness is not null;
}

/// <summary>When a poster's own text is hidden (spec section 1, owner's answer C).</summary>
internal static class Hiding
{
    /// <summary>In the window: also shown once nothing can be sold for good, or it could stay hidden forever.</summary>
    internal static bool Window(bool target, bool locationKnown, Standing standing) =>
        target && !locationKnown && standing is not (Standing.Closed or Standing.NoBounty);
}

/// <summary>Every word the window shows (English: names alone are in the player's language).</summary>
internal static class Words
{
    internal const int MostPayers = 3, MostNames = 6;

    /// <summary>The smudges of each unknown part, as widths. They are the same for everybody, whatever is behind them.</summary>
    internal static IReadOnlyList<float> Smudges(Part part) => part switch
    {
        Part.Location => [0.50f, 0.42f],
        Part.Strength => [0.38f, 0.52f, 0.32f],
        _ => [0.48f, 0.35f],
    };

    internal static string Cats(long amount) => "c." + amount.ToString("N0", CultureInfo.InvariantCulture);

    /// <summary>The first few names, then how many more there are.</summary>
    internal static string List(IReadOnlyList<string> names, int most) =>
        names.Count <= most ? string.Join(", ", names) : $"{string.Join(", ", names.Take(most))} and {names.Count - most} more";

    internal static string Ago(string verb, double then, double now)
    {
        double hours = now - then;
        int days = double.IsFinite(hours) ? (int)Math.Clamp(Math.Floor(hours / 24), 0, 99999) : 0;
        return days switch { 0 => $"{verb} today", 1 => $"{verb} 1 day ago", _ => $"{verb} {days} days ago" };
    }

    static string Number(Stat s)
    {
        string low = Whole(s.Low), high = Whole(s.High);
        return low == high ? low : $"{low} to {high}";

        static string Whole(float v) => MathF.Round(float.IsFinite(v) ? v : 0).ToString("0", CultureInfo.InvariantCulture);
    }

    internal static string Name(Part part) => part switch
    {
        Part.Location => "Rumoured location",
        Part.Strength => "Strength",
        _ => "Likeness",
    };

    internal static Page Make(PageFacts f)
    {
        int known = (f.Place is null ? 0 : 1) + (f.Fight is null ? 0 : 1) + (f.Looks is null ? 0 : 1);
        bool hidden = Hiding.Window(f.Target, f.Place is not null, f.Standing);
        bool sells = f.Target && Standings.Sells(f.Standing) && f.Next is not null && (f.Figures || f.Next != Part.Likeness);
        var stage = !f.Target || !f.Figures || !f.Figure ? FigureStage.None
            : f.Looks is not null ? FigureStage.Full : f.Fight is not null ? FigureStage.Blurred : FigureStage.Black;
        var reward = f.Target ? f.Reward : null;
        bool rumour = f.Target && RumourUpdate.Shown(f.Place is not null, f.Standing);
        return new Page
        {
            Title = "WANTED: " + f.Name,
            Reward = reward is { Most: > 0 } ? (reward.UpTo ? "up to " : "") + Cats(reward.Most) + (reward.Rumoured ? " (rumoured)" : "") : "",
            Dead = reward is { Most: > 0 } ? (reward.UpTo ? "up to " : "") + Cats(reward.MostDead) : "",
            Payers = reward is { Payers.Count: > 0 } ? "Wanted by " + List([.. reward.Payers.Select(p => p.Name)], MostPayers) : "",
            Location = f.Place is { } place ? Where(place, f.Hours, f.OnMap && f.Standing != Standing.Closed) : null,
            Strength = f.Fight is { } fight ? Fights(fight, f.Hours) : null,
            Stats = Math.Min(f.Fight?.Stats.Count ?? 0, Fighters.Names.Length),
            Likeness = f.Looks is { } looks ? Like(looks, f.Hours) : null,
            Text = hidden ? "" : f.Text,
            PosterTextNote = hidden ? "Learn the target’s location in the Dossier tab to read this poster."
                : string.IsNullOrWhiteSpace(f.Text) ? "This poster has no additional text." : "",
            Notice = Notice(f),
            Next = sells ? "Next: " + Name(f.Next!.Value) : "",
            Reason = !f.Target ? "" : f.Next is null ? "Nothing more to buy"
                : !f.Figures && f.Next == Part.Likeness ? "The figure cannot be drawn here, so this is not sold" : sells ? Why(f.Button) : "",
            Buy = sells ? "BUY MORE INFORMATION " + Cats(f.Price) : "",
            CanBuy = sells && f.Button == Refusal.None,
            UpdateShown = f.Looks is not null && f.Figures,
            CanUpdate = f.Looks is not null && f.Figures && f.Update == Refusal.None,
            UpdateReason = f.Looks is not null && f.Figures && f.Update != Refusal.None ? Why(f.Update) : "",
            Pulse = f.Looks is not null && f.Figures && f.Update == Refusal.None && f.Pulse,
            Rumour = rumour ? "UPDATE RUMOUR " + Cats(f.RumourPrice) : "",
            CanRumour = rumour && f.Rumour == Refusal.None,
            RumourReason = rumour ? Why(f.Rumour) : "",
            Stamp = Stamped(f),
            Known = known,
            Stage = stage,
            NoFigure = stage != FigureStage.None || !f.Target ? "" : f.Looks is null ? "No picture yet" : "This picture can't be shown",
        };
    }

    static StateStamp Stamped(PageFacts f) => !f.Target ? StateStamp.None : f.Standing switch
    {
        Standing.Closed => f.Why switch
        {
            ClosedWhy.Dead => StateStamp.Dead,
            ClosedWhy.Caged => StateStamp.Captured,
            _ => StateStamp.Recruited,
        },
        Standing.NoBounty => StateStamp.NoBounty,
        Standing.Cold => StateStamp.ColdTrail,
        _ => StateStamp.None,
    };

    static List<Line> Where(KnownPlace p, double now, bool onMap)
    {
        string names = p.Names.Count == 0 ? "somewhere unnamed" : List(p.Names, MostNames);
        List<Line> lines =
        [
            p.Kind switch
            {
                LeadKind.Seen => new Line("Seen around", names),
                LeadKind.Home => new Line("Rumoured in", names),
                LeadKind.Roams => new Line("May be roaming", names),
                _ => new Line($"No fixed home. Leads raids for {(p.Names.Count == 0 ? "a faction" : List(p.Names, MostPayers))}."),
            },
        ];
        if (onMap) lines.Add(new Line("Search circle", "1.5 km (see your map)"));
        lines.Add(new Line(Ago("Heard", p.Hours, now)));
        return lines;
    }

    static List<Line> Fights(KnownFight f, double now)
    {
        var lines = new List<Line>();
        for (int i = 0; i < Math.Min(f.Stats.Count, Fighters.Names.Length); i++) lines.Add(new Line(Fighters.Names[i].ToUpperInvariant(), Number(f.Stats[i])));
        lines.Add(new Line("Armed with", f.Weapons.Count == 0 ? f.Real ? "nothing" : "nothing known" : (f.OneOf && f.Weapons.Count > 1 ? "one of " : "") + List(f.Weapons, MostNames)));
        if (f.Against is { } against) lines.Add(new Line("Next to your best fighter", Compared(against)));
        lines.Add(new Line(Ago(f.Real ? "Seen" : "Heard", f.Hours, now)));
        return lines;
    }

    internal static string Compared(Against against) => against switch
    {
        Against.FarWeaker => "far weaker",
        Against.Weaker => "weaker",
        Against.AboutEven => "about even",
        Against.Stronger => "stronger",
        _ => "far stronger",
    };

    static List<Line> Like(KnownLooks l, double now)
    {
        var lines = new List<Line>
        {
            new("Race", (l.Race.Length == 0 ? "Unknown" : l.Race) + (l.Female is { } female ? female ? ", female" : ", male" : "")),
        };
        if (l.Worn is { } worn) lines.Add(new Line("Wears", worn.Count == 0 ? "nothing" : List(worn, MostNames)));
        if (l.Guess) lines.Add(new Line("Build may differ slightly"));
        lines.Add(new Line(Ago("Described", l.Hours, now)));
        return lines;
    }

    /// <summary>One plain line. The rumour's news comes first: it happened just now, and it is about the player's money.</summary>
    static string Notice(PageFacts f)
    {
        if (!f.Target) return "No leads on this one";
        if (f.Wrong) return f.Refunded > 0 ? $"The rumour was wrong. You got {Cats(f.Refunded)} back" : "The rumour was wrong";
        if (f.Moved) return "The rumour has changed, for free";
        return f.Standing switch
        {
            Standing.Closed => f.Why switch
            {
                ClosedWhy.Dead => "They are dead. This case is closed.",
                // Not found: the game's list says so, and it can be out of date.
                ClosedWhy.Caged => "They are locked up." + (f.Found ? " If they get out, this poster opens again." : ""),
                _ => "They are with you.",
            },
            Standing.NoBounty => f.Reward?.Now == BountyNow.Claimed ? "Bounty already claimed." : "No active bounty.",
            Standing.CannotTell => "Nothing to go on yet. Look at this poster again later.",
            Standing.Cold => "The trail is cold. Look at this poster again later.",
            // By the rumour, never by whether they still only lead raids: that would give away that they now exist.
            _ => f is { Place.Kind: LeadKind.Raids, Fight: null, Looks: null } ? "Everyone knows this, so it was free." : "",
        };
    }

    /// <summary>What a refused purchase or update says for a while.</summary>
    internal static string Refused(Refusal r) => $"{Why(r)}. Nothing was taken";

    /// <summary>Why a button is grey. Never anything about the target that is not bought yet.</summary>
    internal static string Why(Refusal r) => r switch
    {
        Refusal.None => "",
        Refusal.NoBuyer => "The holder can't do this now",
        Refusal.NoPoster => "Nobody has the poster",
        Refusal.ColdCase => "No leads on this one",
        Refusal.NothingMore => "Nothing more to buy",
        Refusal.NotNext => "You already know that",
        Refusal.NotForSale => "Nothing for sale now",
        Refusal.NoDescription => "Nobody can describe them yet",
        Refusal.NotKnown => "Nobody knows yet",
        Refusal.NoBarkeep => "Find a barkeep",
        Refusal.PriceChanged => "The price has changed",
        Refusal.NoCats => "Not enough cats",
        Refusal.NoPicture => "There is no picture to update",
        Refusal.NotAround => "They can't be seen now",
        Refusal.NoRumour => "There is no rumour to update",
        Refusal.JustHeard => "You only just heard this",
        Refusal.NoNews => "Nobody has newer news",
        Refusal.Failed => "Something went wrong",
        _ => "Not possible now",
    };
}
