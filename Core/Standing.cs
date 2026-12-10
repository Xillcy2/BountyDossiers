namespace BountyDossiers.Core;

/// <summary>Where a target stands (spec section 3).</summary>
internal enum Standing
{
    /// <summary>Dead, caged or in the player's faction (<see cref="ClosedWhy"/>).</summary>
    Closed,
    /// <summary>Nobody pays for them (any more).</summary>
    NoBounty,
    /// <summary>They exist, and where they are is known.</summary>
    Seen,
    /// <summary>Not made yet: 1 to 4 placed towns can make them.</summary>
    Home,
    /// <summary>Not made yet: a wild region can still send out a squad that always includes them.</summary>
    Roams,
    /// <summary>The game cannot answer yet.</summary>
    CannotTell,
    /// <summary>Not made yet: they only lead a faction's raids.</summary>
    Raids,
    /// <summary>No lead.</summary>
    Cold,
}

/// <summary>Why a poster is closed.</summary>
internal enum ClosedWhy { None, Dead, Caged, Yours }

/// <summary>What the game's list of unique people says about someone.</summary>
internal enum Registry { Alive, Dead, Imprisoned }

/// <summary>What is known about a target now. The lead answers are asked only for someone not made.</summary>
internal sealed record Facts
{
    /// <summary>Found in one of the four places the game keeps people, with their own state (which wins over the game's list).</summary>
    internal bool Found { get; init; }
    internal bool Dead { get; init; }
    internal bool Caged { get; init; }
    internal bool Yours { get; init; }

    /// <summary>A squad made them (the game never makes them twice while this holds).</summary>
    internal bool Claimed { get; init; }
    internal Registry Registry { get; init; }

    /// <summary>The bounty: the ledger's if found, else the record's. Null: it could not be read.</summary>
    internal BountyNow? Bounty { get; init; }

    /// <summary>How many placed towns can make them (null: cannot be told yet).</summary>
    internal int? Towns { get; init; }
    /// <summary>A wild region can send them out (null: cannot be told yet).</summary>
    internal bool? Roams { get; init; }
    internal bool Raids { get; init; }
}

internal static class Standings
{
    /// <summary>More towns than this is no lead.</summary>
    internal const int MostTowns = 4;

    internal static (Standing Standing, ClosedWhy Why) Of(Facts f)
    {
        if (f.Found)
        {
            if (f.Dead) return (Standing.Closed, ClosedWhy.Dead);
            if (f.Caged) return (Standing.Closed, ClosedWhy.Caged);
            if (f.Yours) return (Standing.Closed, ClosedWhy.Yours);
            if (f.Bounty is not { } bounty) return (Standing.CannotTell, ClosedWhy.None);
            return (bounty == BountyNow.Active ? Standing.Seen : Standing.NoBounty, ClosedWhy.None);
        }

        if (f.Registry == Registry.Dead) return (Standing.Closed, ClosedWhy.Dead);
        if (f.Claimed) return f.Registry == Registry.Imprisoned ? (Standing.Closed, ClosedWhy.Caged) : (Standing.Cold, ClosedWhy.None);

        // Not made. The game starts people of `prisoners` squads as imprisoned before they exist, and a town can still make them: leads come first.
        if (f.Bounty != BountyNow.Active) return (f.Bounty is null ? Standing.CannotTell : Standing.NoBounty, ClosedWhy.None);
        if (f.Towns is not { } towns) return (Standing.CannotTell, ClosedWhy.None);
        if (towns > MostTowns) return (Standing.Cold, ClosedWhy.None);
        if (towns > 0) return (Standing.Home, ClosedWhy.None);
        if (f.Roams is not { } roams) return (Standing.CannotTell, ClosedWhy.None);
        if (roams) return (Standing.Roams, ClosedWhy.None);
        if (f.Raids) return (Standing.Raids, ClosedWhy.None);
        return f.Registry == Registry.Imprisoned ? (Standing.Closed, ClosedWhy.Caged) : (Standing.Cold, ClosedWhy.None);
    }

    /// <summary>Parts are for sale only here.</summary>
    internal static bool Sells(Standing s) => s is Standing.Seen or Standing.Home or Standing.Roams or Standing.Raids;

    /// <summary>The picture can be brought up to date: found alive, not caged and not the player's, whatever their bounty.</summary>
    internal static bool CanUpdate(Facts f) => f is { Found: true, Dead: false, Caged: false, Yours: false };
}
