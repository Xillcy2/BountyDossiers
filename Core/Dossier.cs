namespace BountyDossiers.Core;

/// <summary>What kind of lead part 1 is.</summary>
internal enum LeadKind : byte { Seen = 1, Home = 2, Roams = 3, Raids = 4 }

/// <summary>
/// A place of a lead. <paramref name="Id"/>: a town's placement id (never its number in a list, which a mod change moves), a biome group's or a
/// faction's record id, or "" for where someone was seen. <paramref name="Record"/>: the record whose name is shown (the town's version when it was
/// sold), "" for none: a name is never saved, because it is in the player's language. <paramref name="Radius"/> 0: no circle.
/// </summary>
internal sealed record Place(string Id, string Record, float X, float Z, float Radius);

/// <summary>Part 1 as sold. <paramref name="MadeSince"/>: they were made after it was sold, so a Home rumour was right.</summary>
internal sealed record Lead(LeadKind Kind, int Paid, double Hours, IReadOnlyList<Place> Places, bool MadeSince)
{
    public bool Equals(Lead? o) => o is not null && (Kind, Paid, Hours, MadeSince) == (o.Kind, o.Paid, o.Hours, o.MadeSince) && Places.SequenceEqual(o.Places);
    public override int GetHashCode() => HashCode.Combine(Kind, Paid, Hours, MadeSince, Places.Count);
}

/// <summary>
/// Part 2 as sold: the six stats (<see cref="Fighters.Names"/>) and what they fight with. <paramref name="Real"/>: the stats were read from the
/// person. <paramref name="Weapons"/>: record ids. <paramref name="OneOf"/>: the weapons are the ones they could have, not the ones they have.
/// </summary>
internal sealed record Strength(int Paid, double Hours, IReadOnlyList<Stat> Stats, IReadOnlyList<string> Weapons, bool Real, bool OneOf)
{
    public bool Equals(Strength? o) => o is not null && (Paid, Hours, Real, OneOf) == (o.Paid, o.Hours, o.Real, o.OneOf) && Stats.SequenceEqual(o.Stats)
        && Weapons.SequenceEqual(o.Weapons);
    public override int GetHashCode() => HashCode.Combine(Paid, Hours, Real, Stats.Count);
}

/// <summary>
/// The look the game will make someone with: as it was ROLLED, never a finished person's (that makes another person for 51 of 314). The only look the
/// look hook may use.
/// </summary>
internal sealed record Locked(byte[] Look, int Seed, string? Faction)
{
    public bool Equals(Locked? o) => o is not null && (Seed, Faction) == (o.Seed, o.Faction) && Look.AsSpan().SequenceEqual(o.Look);
    public override int GetHashCode() => HashCode.Combine(Seed, Faction, Look.Length);
}

/// <summary>
/// Part 3: what the poster shows. Only a sale or an update changes it, and the look hook never sees it.
/// </summary>
/// <param name="Rolled">The look is as rolled and still has to be finished by the game (someone not made yet); otherwise it is drawn as it is.</param>
/// <param name="Drawn">A hash of everything drawn, for the pulse.</param>
internal sealed record Picture(int Paid, double Hours, bool Rolled, byte[] Look, float Scale, Body? Body, ulong Drawn)
{
    public bool Equals(Picture? o) => o is not null && (Paid, Hours, Rolled, Scale, Body, Drawn) == (o.Paid, o.Hours, o.Rolled, o.Scale, o.Body, o.Drawn)
        && Look.AsSpan().SequenceEqual(o.Look);
    public override int GetHashCode() => HashCode.Combine(Paid, Hours, Rolled, Scale, Body, Drawn, Look.Length);
}

/// <summary>Everything kept for one target. A part that is null is not known.</summary>
internal sealed record Dossier
{
    internal bool Purchased { get; init; }
    internal Lead? Lead { get; init; }
    internal Strength? Strength { get; init; }
    internal Picture? Picture { get; init; }
    internal Locked? Locked { get; init; }

    internal Part? Next => Sales.Next(Lead is not null, Strength is not null, Picture is not null);
    internal int Known => (Lead is null ? 0 : 1) + (Strength is null ? 0 : 1) + (Picture is null ? 0 : 1);
}
