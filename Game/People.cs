using System.Numerics;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace BountyDossiers.Game;

/// <summary>The four places the game keeps someone who exists.</summary>
internal enum KeptIn
{
    /// <summary>In the world.</summary>
    World,
    /// <summary>In a squad that left the world (<c>Platoon.Stored</c>).</summary>
    Stored,
    /// <summary>In a squad of the save's that is not in the world (<c>Platoon.Saved</c>).</summary>
    Saved,
    /// <summary>In a squad left behind in the wild (<c>PopulationSystem._keptWild</c>).</summary>
    Wild,
}

/// <summary>Someone found, and their own state.</summary>
/// <param name="At">Where they are, or where the game will put them back.</param>
/// <param name="Remade">They are out of the world, and their squad comes back as other people (or its home was replaced).</param>
/// <param name="NeverLoaded">Known only from the save's own records: never in the world since it was loaded.</param>
internal sealed record Found(KeptIn In, CharacterId Id, Vector2 At, bool Dead, bool Caged, bool Yours, bool Remade, bool NeverLoaded, CharacterCold? Cold,
    SavedMember? Member, SavedPlatoon? Platoon)
{
    /// <summary>Their stats, look and so on, or null when they cannot be read now.</summary>
    internal PersonParts? Parts(PopulationData data)
    {
        if (Cold is { } c) return new PersonParts(c.Race, c.Stats, c.Medical, c.Appearance, c.ShapedBuild, Weapons(c.Inventory));
        if (Member is not { } m || Platoon is not { } squad) return null;

        // Back out of the world: what the squad kept then. The save's own record is older.
        if (m.Position is not null)
            return new PersonParts(RaceOf(m, data), m.Stats, m.Medical, m.Look, null, Weapons(m.Inventory));

        return People.ReadSaved(m, squad, data) is { } p ? new PersonParts(p.Race, p.Stats, p.Medical, p.Look, null, p.Weapons) : null;
    }

    /// <summary>Their bounties (null: none). False when they cannot be read now.</summary>
    internal bool Ledger(World world, PopulationData data, out BountyLedger? ledger)
    {
        ledger = null;
        if (Cold is { } c)
        {
            ledger = c.Bounties;
            return true;
        }

        if (Member is not { } m || world.Saved is not { } saved) return false;

        try
        {
            // As the game does when it puts them back: what the squad kept, else the save's, counted from the save's own clock.
            ledger = m.Bounties ?? BountySave.Read(m.Source.GameState, data.Relations, saved.Clock, 0, world.TickSeconds);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    static RaceData? RaceOf(SavedMember m, PopulationData data) =>
        m.Look?.Race is { } race ? data.Bodies.Race(race) : null;

    static List<string> Weapons(Inventory? inventory) => [.. (inventory?.Items ?? [])
        .Where(i => i.Section is "hip" or "back" && i.Type is FcsRecordType.Weapon or FcsRecordType.Crossbow).Select(i => i.Record)];
}

/// <summary>Finding someone by record id, wherever the game keeps them (spec section 3). Reads only; serial steps only.</summary>
internal static class People
{
    /// <summary>
    /// The person, or null when they are in none of the four places. When several match, the one the game's own link names comes first, then a
    /// living one before a body, then one in the world.
    /// </summary>
    internal static Found? Find(World world, PopulationSystem pop, PopulationData data, string id)
    {
        var link = world.Uniques.Find(id)?.Handle ?? CharacterId.None;
        Found? best = null;
        int bestRank = int.MaxValue;
        foreach (var f in All(world, pop, data, id))
        {
            bool linked = !link.IsNone && f.Id == link;
            int rank = linked ? 0 : (f.Dead ? 4 : 2) + (f.In == KeptIn.World ? 0 : 1);
            if (rank < bestRank) (best, bestRank) = (f, rank);
        }

        return best;
    }

    static IEnumerable<Found> All(World world, PopulationSystem pop, PopulationData data, string id)
    {
        var table = world.Characters;
        bool Mine(CharacterCold c) => c.IsPlayer || (world.Player.Faction >= 0 && c.Faction == world.Player.Faction);

        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || table.Cold(slot) is not { } c || c.RecordId != id) continue;

            var squad = world.Squads.Find(c.SquadId);
            // A load brings a marked squad in with its saved people (Meitou 0.25.0, #1744). They are really here, so the mark does not count (owner's
            // answer E); the game makes the squad again only when it next comes in.
            var platoon = squad is null || squad.PlatoonId < 0 ? null : world.Platoons.Find(squad.PlatoonId);
            var at = table.Next[slot].Position;
            yield return new Found(KeptIn.World, new CharacterId(slot, table.Next[slot].Generation), new Vector2(at.X, at.Z), c.Medical is { Dead: true },
                c.IsImprisoned, Mine(c), platoon is { ReplacedHome: true }, false, c, null, null);
        }

        foreach (var p in world.Platoons.All)
        {
            if (p.Stored is { } stored)
                foreach (var f in InStored(world, stored, id, Mine, p.Position - stored.Anchor, Remade(p), KeptIn.Stored)) yield return f;
            if (p.Saved is not { } saved || p.State == PlatoonState.Loaded) continue;

            foreach (var m in saved.Members)
            {
                if (m.Gone || (m.Cold?.RecordId ?? m.Source.RecordId) != id) continue;

                // Out of the world, and not only listed while its character is in it.
                if (!m.Live.IsNone && table.TryResolveNext(m.Live, out _)) continue;

                var place = m.Position ?? m.Source.Position;
                var moved = p.Position - saved.Anchor;
                if (m.Cold is { } c)
                {
                    yield return new Found(KeptIn.Saved, CharacterId.None, Back(world, c, place, moved), m.Dead || c.Medical is { Dead: true }, c.IsImprisoned, Mine(c), Remade(p), false, c,
                        m, saved);
                    continue;
                }

                bool never = m.Position is null;
                // As the game itself reads it (SavedLiving), and without making their look.
                bool dead = never ? m.Source.Medical?.Bools.GetValueOrDefault("dead") == true : m.Medical is { Dead: true };
                var held = Held(world, m, id);
                int faction = m.Source.OwnerFactionId is { Length: > 0 } owner && data.FactionIndex(owner) is >= 0 and var f1 ? f1 : p.Faction;
                yield return new Found(KeptIn.Saved, CharacterId.None, Back(world, held, place, moved), m.Dead || dead, held.IsImprisoned, world.Player.Faction >= 0 && faction == world.Player.Faction, Remade(p), never,
                    null, m, saved);
            }
        }

        foreach (var kept in Members.KeptWild(pop))
            foreach (var f in InStored(world, kept, id, Mine, Vector2.Zero, false, KeptIn.Wild)) yield return f;
    }

    /// <summary>
    /// Where the game puts someone back: moved as far as their squad has travelled, or in the bed or cage they are in, when it knows it.
    /// </summary>
    static Vector2 Back(World world, CharacterCold person, Vector3 place, Vector2 moved) =>
        new Vector2(place.X, place.Z) + (Members.BackInPlace(world, person) ? Vector2.Zero : moved);

    /// <summary>The bed or cage someone known only from the save is in, read by the game's own reader into a throwaway.</summary>
    static CharacterCold Held(World world, SavedMember m, string id)
    {
        var held = new CharacterCold { RecordId = id, Name = "" };
        try
        {
            if (world.Saved is { } saved) HeldSave.Read(m.Source.GameState, held, saved.Handles, saved.InstanceOf);
        }
        catch (Exception)
        {
            held.InSomething = HeldSave.StateOf(m.Source.GameState);   // the state alone, without the bed or cage
        }

        return held;
    }

    static IEnumerable<Found> InStored(World world, StoredSquad squad, string id, Func<CharacterCold, bool> mine, Vector2 moved, bool remade, KeptIn place)
    {
        foreach (var (m, body) in squad.Members.Select(m => (m, false)).Concat(squad.Dead.Select(m => (m, true))))
            if (m.Cold.RecordId == id)
                yield return new Found(place, CharacterId.None, Back(world, m.Cold, m.Position, moved), body || m.Cold.Medical is { Dead: true },
                    m.Cold.IsImprisoned, mine(m.Cold), remade, false, m.Cold, null, null);
    }

    static bool Remade(Platoon? p) => p is { Regenerate: true } or { ReplacedHome: true };

    /// <summary>Someone never loaded since the save was, as the game's own load reads them, or null.</summary>
    internal static Members.SavedPerson? ReadSaved(SavedMember m, SavedPlatoon squad, PopulationData data)
    {
        // The game's reader gives someone whose record is gone another record. Ours only asks about records that exist.
        if (Members.MissingForSavedPeople.Length > 0 || data.Db.Find(m.Source.RecordId) is null) return null;

        try
        {
            return Members.ReadSaved(m, squad, data);
        }
        catch (Exception e)
        {
            BountyDossiersMod.Context?.LogError($"a saved person could not be read: {Core.Trouble.Of(e)}");
            return null;
        }
    }
}
