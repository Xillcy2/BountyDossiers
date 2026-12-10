using BountyDossiers.Core;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>Part 2 (spec section 4): how well someone fights, and what with.</summary>
internal static class Fight
{
    /// <summary>In the order of <see cref="Fighters.Names"/>.</summary>
    internal static readonly StatsEnumerated[] Six =
    [
        StatsEnumerated.MeleeAttack, StatsEnumerated.MeleeDefence, StatsEnumerated.Strength, StatsEnumerated.Dexterity, StatsEnumerated.Toughness,
        StatsEnumerated.MartialArts,
    ];

    /// <summary>Someone who exists, or null when their stats cannot be read.</summary>
    internal static Strength? Real(PersonParts person, int paid, double hours) => person.Stats is not { } stats ? null
        : new Strength(paid, hours, [.. Six.Select(s => new Stat(stats.Stored(s), stats.Stored(s)))], Ids(person.Weapons), Real: true, OneOf: false);

    /// <summary>
    /// Someone not made yet: their record's stats as a range (the random part, then the race's multipliers), and the weapons of the look they will be
    /// made with, or every weapon they could have. With several possible <paramref name="races"/>, the range covers them all. Null when none is known.
    /// </summary>
    internal static Strength? Expected(PopulationData data, GameRecord record, CharacterAppearance? look, IReadOnlyList<RaceData> races, int paid, double hours)
    {
        if (races.Count == 0) return null;

        var stats = BaseStats.Read(data.Db, record);
        var ends = races.SelectMany(r => new[] { stats.Make(r, -1), stats.Make(r, 1) }).ToList();
        var range = Six.Select(s => new Stat(ends.Min(e => e.Stored(s)), ends.Max(e => e.Stored(s)))).ToArray();
        if (look?.Loadout is { } kit)
        {
            var theirs = kit.Weapons.Select(w => w.Weapon.StringId).Concat(kit.Crossbow is { } bow ? [bow.Weapon.StringId] : []).ToList();
            return new Strength(paid, hours, range, Ids(theirs), Real: false, OneOf: false);
        }

        var possible = record.GetReferences("weapons").Concat(record.GetReferences("crossbows")).Where(r => r.Values.Value0 > 0)
            .Select(r => r.TargetStringId);
        return new Strength(paid, hours, range, Ids(possible), Real: false, OneOf: true);
    }

    /// <summary>By id, never by name: a name is in the player's language, and would change the save and the state hash with it.</summary>
    static List<string> Ids(IEnumerable<string> ids) => [.. ids.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

    /// <summary>The average of the six for the player's best living fighter (the game's own list of the player's people), or null.</summary>
    internal static float? Best(World world)
    {
        float? best = null;
        var table = world.Characters;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { IsPlayer: true, Stats: { } stats, Medical: not { Dead: true }, Animal: null }) continue;

            float average = Six.Average(s => stats.Stored(s));
            if (best is null || average > best) best = average;
        }

        return best;
    }
}
