using System.Numerics;
using Meitou.Data.Gameplay;
using Meitou.Data.Save;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Items;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>Who is near: the one holding the poster, and the barkeeps (spec section 6). Reads only; serial steps only.</summary>
internal sealed class Nearby(PopulationData data)
{
    /// <summary>The <c>building designation</c> of a bar.</summary>
    const int Bar = 3;

    readonly Dictionary<string, bool> _barkeeps = new(StringComparer.Ordinal);

    /// <summary>Whether a squad of this template runs a bar: one that sells. Wandering bounty hunters share the designation, but have no shop.</summary>
    bool RunsBar(string template)
    {
        if (!_barkeeps.TryGetValue(template, out bool runs))
            _barkeeps[template] = runs = data.Db.Find(template) is { } r && SquadFactory.IsTemplate(r)
                && SquadTemplate.From(r) is { BuildingDesignation: Bar, HasShop: true };
        return runs;
    }

    /// <summary>
    /// Whether a barkeep is within <paramref name="range"/> of <paramref name="at"/>: alive, conscious, not the player's and not hostile to them, the
    /// leader of a squad that runs a bar and has a home building.
    /// </summary>
    internal bool Barkeep(World world, Vector3 at, float range)
    {
        var table = world.Characters;
        int player = world.Player.Faction;
        foreach (var squad in world.Squads.All)
        {
            if (squad.HomeBuilding is null || !RunsBar(squad.TemplateId) || !table.TryResolveNext(squad.Leader, out int slot)
                || table.Cold(slot) is not { IsPlayer: false, Medical.Incapacitated: false } keeper || keeper.Faction == player) continue;
            if (CharacterFacts.HostileToPlayer(data.Relations, player, keeper.Faction, fightsPlayer: false)) continue;
            if (Vector3.Distance(table.Next[slot].Position, at) <= range) return true;
        }

        return false;
    }

    /// <summary>
    /// Someone who may hold a poster (owner's answer D). <paramref name="Able"/>: they can buy: the player's, alive, conscious, no animal, and not in bed,
    /// carried, in a cage (or pole or peeler) or playing dead (owner, 2026-12-01).
    /// <paramref name="Carries"/>: the player's and alive, with the poster in their inventory or a bag. A body holds nothing.
    /// </summary>
    internal readonly record struct Holder(CharacterId Id, Vector3 At, bool Able, bool Carries);

    /// <summary>
    /// The character <paramref name="who"/> as a holder of the poster. <see cref="CharacterId.None"/>: the first of the player's who carries it and can
    /// buy, else the first who carries it.
    /// </summary>
    internal static Holder Find(World world, CharacterId who, string poster)
    {
        var table = world.Characters;
        if (!who.IsNone) return table.TryResolveNext(who, out int named) ? Of(table, named, poster) : default;

        Holder first = default;
        for (int slot = 0; slot < table.HighWater; slot++)
        {
            if (!table.Next[slot].Alive || Of(table, slot, poster) is not { Carries: true } holder) continue;
            if (holder.Able) return holder;
            if (!first.Carries) first = holder;
        }

        return first;
    }

    /// <summary>
    /// The carrier while THEIR poster (or their bag with it) is on the mouse: picking an item up takes it out of the inventory at once, long before
    /// it is put down. They cannot buy meanwhile. Nothing lifted from a shop, a container or another body counts.
    /// </summary>
    internal static Holder? Lifted(World world, CharacterId carrier, string poster)
    {
        if (world.Player.Held is not { From: { Holder: ItemHolder.Character } from } held || from.Character != carrier
            || (held.Item.Record != poster && held.Item.Contents?.All().Any(i => i.Record == poster) != true)
            || !world.Characters.TryResolveNext(carrier, out int slot)
            || world.Characters.Cold(slot) is not { IsPlayer: true, Medical: not { Dead: true } }) return null;

        return new Holder(carrier, world.Characters.Next[slot].Position, Able: false, Carries: true);
    }

    /// <summary>
    /// Carried now, or as the save just loaded says: the game links the two again only once it runs, and a load can start paused. By the game's own
    /// rule (<c>CarrySystem.RestoreSavedLinks</c>): for someone of the player's, both must name each other, and neither carry nor be carried yet.
    /// </summary>
    static bool Carried(CharacterTable table, int slot, CharacterCold c)
    {
        if (!c.CarriedBy.IsNone) return true;
        if (c is not { Save: { CarryPartner.IsNull: false, CarryIsCarrier: false } mine, Carrying.IsNone: true }) return false;

        for (int other = 0; other < table.HighWater; other++)
            if (other != slot && table.Next[other].Alive && table.Cold(other) is { Save: { CarryIsCarrier: true } theirs, Carrying.IsNone: true, CarriedBy.IsNone: true }
                && Same(mine.CarryPartner, theirs.Source.Handle) && Same(theirs.CarryPartner, mine.Source.Handle)) return true;
        return false;
    }

    /// <summary>The same person of a save (the game's <c>SameCharacterHandle</c>: not the type).</summary>
    static bool Same(Hand a, Hand b) => !a.IsNull && !b.IsNull && (a.C, a.Cs, a.I, a.S) == (b.C, b.Cs, b.I, b.S);

    static Holder Of(CharacterTable table, int slot, string poster)
    {
        if (table.Cold(slot) is not { IsPlayer: true, Medical: not { Dead: true } } c) return default;

        return new Holder(new CharacterId(slot, table.Next[slot].Generation), table.Next[slot].Position,
            c is { Medical: { Incapacitated: false, PlayingDead: false }, Animal: null, InSomething: HeldState.None } && !Carried(table, slot, c), c.Inventory?.All().Any(i => i.Record == poster) == true);
    }
}
