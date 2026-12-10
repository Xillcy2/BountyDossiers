using System.Numerics;
using System.Reflection;
using System.Text.Json;
using BountyDossiers.Core;
using BountyDossiers.Game;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;

namespace BountyDossiersTest;

/// <summary>
/// Makes the states a live run needs, with the game's own code, in a serial step. Every answer says whether the state really holds afterwards: a tool that
/// did nothing must never look like a pass.
/// </summary>
internal static class Deeds
{
    internal static readonly MethodInfo? Link = AccessTools.Method(typeof(CarrySystem), "Link"), Unlink = AccessTools.Method(typeof(CarrySystem), "Unlink");

    internal static string? Missing() => Link is null ? "CarrySystem.Link" : Unlink is null ? "CarrySystem.Unlink" : null;

    /// <param name="who">A target's record id, or a character as slot.generation.</param>
    internal static string Do(World world, PopulationSystem pop, PopulationData data, string deed, string who)
    {
        if (deed == "discover")
        {
            for (int i = 0; i < data.Sites.Count; i++) world.Player.Know(i, TownKnowledge.Discovered | TownKnowledge.Explored);
            return Answer(deed, data.Sites.Count > 0 && world.Player.Towns.Count(t => (t & TownKnowledge.Discovered) != 0) == data.Sites.Count);
        }

        if (Person(world, pop, data, who) is not { } id || !world.Characters.TryResolveNext(id, out int slot) || world.Characters.Cold(slot) is not { } c) return Answer(deed, false, "nobody found in the world");

        switch (deed)
        {
            case "kill":
                c.Medical?.Kill();
                return Answer(deed, c.Medical is { Dead: true });
            case "cage":
                foreach (var cage in world.Fixtures.All.Where(f => f.Kind == FixtureKind.Cage && !f.Restrains && FixtureRegistry.IsFree(world.Characters, f)).ToList())
                    if (world.Fixtures.Imprison(world, id, cage)) break;
                return Answer(deed, c.IsImprisoned);
            case "free":
                bool was = c.IsImprisoned;
                world.Fixtures.ReleaseHeld(world, id);
                return Answer(deed, was && !c.IsImprisoned);
            case "carry":
                // The nearest who is nobody's on a poster and not the player's, so the holder hardly moves. Squad leaders are left out: barkeepers lead theirs.
                var from = world.Characters.Next[slot].Position;
                int carrier = Enumerable.Range(0, world.Characters.HighWater).Where(s => s != slot && world.Characters.Next[s].Alive
                    && world.Characters.Cold(s) is { Animal: null, IsPlayer: false, Medical: { Incapacitated: false }, InSomething: HeldState.None, Carrying.IsNone: true, CarriedBy.IsNone: true } o
                    && BountyDossiers.BountyDossiersMod.Catalog?.Targets.Contains(o.RecordId) != true && world.Squads.Find(o.SquadId)?.Leader.Slot != s)
                    .OrderBy(s => Vector3.DistanceSquared(world.Characters.Next[s].Position, from)).FirstOrDefault(-1);
                if (carrier < 0 || !c.CarriedBy.IsNone || !c.Carrying.IsNone || c.InSomething != HeldState.None) return Answer(deed, false, "nobody to carry them, or they are held already");
                Link!.Invoke(null, [world.Characters, carrier, slot]);
                return Answer(deed, !c.CarriedBy.IsNone);
            case "drop":
                if (!world.Characters.TryResolveNext(c.CarriedBy, out int by)) return Answer(deed, false, "not carried");
                Unlink!.Invoke(world.SystemOf<CarrySystem>(), [world, by, slot, true, false]);
                return Answer(deed, c.CarriedBy.IsNone);
            case "nobounty":
                bool had = c.Bounties is { Any: true };
                c.Bounties = null;
                return Answer(deed, had && c.Bounties is null, had ? "" : "they had none");
            default:
                return Answer(deed, false, "no such deed");
        }
    }

    static CharacterId? Person(World world, PopulationSystem pop, PopulationData data, string who)
    {
        if (who.Split('.') is [var slot, var generation] && int.TryParse(slot, out int s) && int.TryParse(generation, out int g)) return new CharacterId(s, g);

        return BountyDossiers.Game.People.Find(world, pop, data, who) is { In: KeptIn.World } found ? found.Id : null;
    }

    static string Answer(string deed, bool done, string why = "") => JsonSerializer.Serialize(new { deed, done, why });

    /// <summary>The posters of people who are Seen and really in the world now.</summary>
    internal static string SeenNow(World world, PopulationSystem pop, PopulationData data) =>
        JsonSerializer.Serialize(BountyDossiers.BountyDossiersMod.Catalog!.Posters.Values.Where(p => p.Target is { } t
                && DossierSystem.Current!.Look(world, t) is { Standing: Standing.Seen, Found.In: KeptIn.World })
            .OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).Select(p => new { p.Id, p.Name, p.Target }));

    /// <summary>Where every town is, by the number its icon on the map has.</summary>
    internal static string Towns(World world, PopulationSystem pop, PopulationData data) =>
        JsonSerializer.Serialize(data.Sites.Select((s, i) => new { i, x = s.Position.X, z = s.Position.Z }));

    /// <summary>The circles the map has, and for each person found, how far they are from each of their circles' centres.</summary>
    internal static string Circles(World world, PopulationSystem pop, PopulationData data)
    {
        var mod = DossierSystem.Current!;
        return JsonSerializer.Serialize(mod.OnMap.Select(c =>
        {
            Vector2? at = BountyDossiers.Game.People.Find(world, pop, data, c.Target)?.At;
            float? away = at is { } p ? Vector2.Distance(p, new Vector2(c.X, c.Z)) : null;
            return new { c.Target, c.Name, c.Heard, c.X, c.Z, c.Radius, c.Several, away, inside = away is { } d ? d <= c.Radius : (bool?)null };
        }));
    }
}
