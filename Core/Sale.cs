namespace BountyDossiers.Core;

/// <summary>The three parts, in the order they are sold.</summary>
internal enum Part { Location = 1, Strength = 2, Likeness = 3 }

/// <summary>Why nothing was sold (<see cref="None"/>: it can be).</summary>
internal enum Refusal
{
    None,
    /// <summary>The buyer is not a living, awake character of the player's.</summary>
    NoBuyer,
    /// <summary>The buyer does not carry that poster.</summary>
    NoPoster,
    /// <summary>The poster is a cold case.</summary>
    ColdCase,
    NothingMore,
    /// <summary>Another part is next (a second click on the same one, for example).</summary>
    NotNext,
    /// <summary>Where the target stands sells nothing.</summary>
    NotForSale,
    /// <summary>Nobody can describe them yet (part 3).</summary>
    NoDescription,
    /// <summary>The part cannot be filled in now.</summary>
    NotKnown,
    NoBarkeep,
    PriceChanged,
    NoCats,
    /// <summary>There is no picture to update: part 3 is not known.</summary>
    NoPicture,
    /// <summary>They are not found, or dead, caged or the player's, so there is nothing new to see.</summary>
    NotAround,
    /// <summary>There is no rumour to update: part 1 is not known.</summary>
    NoRumour,
    /// <summary>They heard it less than an hour ago.</summary>
    JustHeard,
    /// <summary>Nobody knows anything newer than the rumour: they are not Seen.</summary>
    NoNews,
    /// <summary>Something went wrong, so nothing was done.</summary>
    Failed,
}

/// <summary>What one purchase is checked against.</summary>
internal sealed record Purchase
{
    internal required bool Buyer { get; init; }
    internal required bool Poster { get; init; }
    internal required bool Target { get; init; }
    internal required Part Asked { get; init; }
    /// <summary>The next part for sale, or null when all are known.</summary>
    internal required Part? Next { get; init; }
    internal required Standing Standing { get; init; }
    /// <summary>The next part can be filled in right now.</summary>
    internal required bool Known { get; init; }
    /// <summary>A barkeep is near, or the Buy anywhere setting is on.</summary>
    internal required bool Barkeep { get; init; }
    internal required int ShownPrice { get; init; }
    internal required int Price { get; init; }
    internal required long Cats { get; init; }
}

internal static class Sales
{
    /// <summary>The lowest part that is not known (a refund can leave part 1 unknown while the others are kept).</summary>
    internal static Part? Next(bool location, bool strength, bool likeness) =>
        !location ? Part.Location : !strength ? Part.Strength : !likeness ? Part.Likeness : null;

    /// <summary>
    /// Whether the purchase can be made, and why not. Whether the part can be filled in comes last (owner, 2026-12-01): it can give away whether they
    /// exist, so only someone who could pay a barkeep learns it.
    /// </summary>
    internal static Refusal Check(Purchase p)
    {
        if (!p.Buyer) return Refusal.NoBuyer;
        if (!p.Poster) return Refusal.NoPoster;
        if (!p.Target) return Refusal.ColdCase;
        if (p.Next is not { } next) return Refusal.NothingMore;
        if (p.Asked != next) return Refusal.NotNext;
        if (!Standings.Sells(p.Standing)) return Refusal.NotForSale;
        if (!p.Barkeep) return Refusal.NoBarkeep;
        if (p.ShownPrice != p.Price) return Refusal.PriceChanged;
        if (p.Cats < p.Price) return Refusal.NoCats;
        if (p.Known) return Refusal.None;
        return next == Part.Likeness ? Refusal.NoDescription : Refusal.NotKnown;
    }
}

/// <summary>What a free picture update is checked against. It needs no barkeep, no cats and no bounty.</summary>
internal sealed record PictureUpdate(bool Buyer, bool Poster, bool Target, bool Pictured, bool Around, bool Known)
{
    internal Refusal Check() => !Buyer ? Refusal.NoBuyer : !Poster ? Refusal.NoPoster : !Target ? Refusal.ColdCase : !Pictured ? Refusal.NoPicture
        : !Around ? Refusal.NotAround : !Known ? Refusal.NotKnown : Refusal.None;
}

/// <summary>What a paid update of the rumour is checked against.</summary>
internal sealed record RumourUpdate
{
    internal required bool Buyer { get; init; }
    internal required bool Poster { get; init; }
    internal required bool Target { get; init; }
    /// <summary>When the known rumour was heard (null: part 1 is not known).</summary>
    internal required double? Heard { get; init; }
    /// <summary>The rumour the button was drawn for.</summary>
    internal required double ShownHeard { get; init; }
    internal required double Now { get; init; }
    internal required Standing Standing { get; init; }
    internal required bool Barkeep { get; init; }
    internal required int ShownPrice { get; init; }
    internal required int Price { get; init; }
    internal required long Cats { get; init; }
    /// <summary>They are Seen, and where they are can be filled in.</summary>
    internal required bool News { get; init; }

    /// <summary>The button is there, whether or not there is newer news: only what the poster tells for free decides it (owner's answer A).</summary>
    internal static bool Shown(bool known, Standing standing) => known && Standings.Sells(standing);

    /// <summary>Less than an hour apart either way: a load cuts the clock down to the minute, and a slider can move it back.</summary>
    internal static bool Just(double heard, double now) => Math.Abs(now - heard) < 1;

    /// <summary>News comes last: whether there is any gives away whether they exist, so only someone who could pay a barkeep learns it.</summary>
    internal Refusal Check()
    {
        if (!Buyer) return Refusal.NoBuyer;
        if (!Poster) return Refusal.NoPoster;
        if (!Target) return Refusal.ColdCase;
        if (Heard is not { } heard) return Refusal.NoRumour;
        if (!Standings.Sells(Standing)) return Refusal.NotForSale;
        if (ShownHeard != heard) return Refusal.NotNext;
        if (Just(heard, Now)) return Refusal.JustHeard;
        if (!Barkeep) return Refusal.NoBarkeep;
        if (ShownPrice != Price) return Refusal.PriceChanged;
        if (Cats < Price) return Refusal.NoCats;
        return News ? Refusal.None : Refusal.NoNews;
    }
}

/// <summary>A sold town now, for a rumour that may be wrong.</summary>
internal enum TownNow
{
    /// <summary>It can still make the target.</summary>
    Counts,
    /// <summary>It cannot: it was made, or with nothing pending it no longer lists them.</summary>
    Out,
    /// <summary>It is loading, waiting for new people or a new version, loaded but not made, or gone from the data.</summary>
    CannotTell,
}

/// <summary>What happens to a sold Home rumour.</summary>
internal enum RumourStep { Keep, Move, Refund }

internal static class Rumours
{
    /// <summary>
    /// Whether a sold Home rumour was wrong (spec section 3). Anything that cannot be told keeps it: a refund is never a guess.
    /// </summary>
    /// <param name="madeSince">They were made after the sale (the game can un-make someone later, and the rumour was right then).</param>
    /// <param name="exists">They are claimed or found now.</param>
    /// <param name="sold">Each sold town now.</param>
    /// <param name="counting">How many placed towns can make them now; null when it cannot be told.</param>
    internal static RumourStep Check(bool madeSince, bool exists, IReadOnlyCollection<TownNow> sold, int? counting)
    {
        if (madeSince || exists || sold.Count == 0 || sold.Any(t => t != TownNow.Out) || counting is not { } towns) return RumourStep.Keep;
        return towns == 0 ? RumourStep.Refund : towns <= Standings.MostTowns ? RumourStep.Move : RumourStep.Keep;
    }
}
