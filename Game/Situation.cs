using System.Numerics;
using BountyDossiers.Core;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>What is known of a target now, read together in one serial step. The lists are filled only for someone not made.</summary>
internal sealed record Situation(Found? Found, Facts Facts, Standing Standing, ClosedWhy Why, Reward? Reward, IReadOnlyList<int> Towns,
    IReadOnlyList<BiomeGroupData> Regions)
{
    internal bool CanUpdate => Standings.CanUpdate(Facts) && Found is { Remade: false };
}

internal sealed partial class DossierSystem
{
    /// <summary>The town lists, for every target together: asked once, only if something needs them.</summary>
    sealed class TownsNow(DossierSystem system, World world)
    {
        bool _read;
        Dictionary<string, List<int>>? _towns;

        /// <summary>The towns that can make a target (null: cannot be told yet).</summary>
        internal IReadOnlyList<int>? Of(string target)
        {
            if (!_read)
            {
                _towns = system._population is { } pop ? system._leads.Towns(world, pop, system._data) : null;
                _read = true;
            }

            return _towns is null ? null : _towns.TryGetValue(target, out var list) ? list : [];
        }
    }

    /// <summary>Where a target stands now, read on its own (for the offline checks).</summary>
    internal Situation Look(World world, string target) => Read(world, target, new TownsNow(this, world));

    /// <summary>Whether a part could be filled in now, whatever is next for sale (for the offline checks).</summary>
    internal bool CanFill(World world, string target, Part part)
    {
        var now = Look(world, target);
        return part == Part.Strength ? StrengthNow(world, target, now) is not null : part == Part.Likeness ? PictureNow(world, target, now) is not null
            : LeadNow(world, target, now) is not null;
    }

    /// <summary>Where a target stands now. Reads only.</summary>
    Situation Read(World world, string target, TownsNow towns)
    {
        if (_population is not { } pop || _data.Db.Find(target) is not { } record)
            return new Situation(null, new Facts(), Standing.CannotTell, ClosedWhy.None, null, [], []);

        var facts = WhereNow(world, target, out var found);
        IReadOnlyList<int> places = [];
        IReadOnlyList<BiomeGroupData> regions = [];
        Reward? reward;
        if (found is not null)
        {
            WarnAboutHook(found);
            reward = found.Ledger(world, _data, out var ledger) ? Made(world, ledger) : null;
            facts = facts with { Bounty = reward?.Now };
        }
        else
        {
            reward = NotMade(_data, record);
            facts = facts with { Bounty = reward.Now };
            if (!facts.Claimed && facts.Registry != Registry.Dead && reward.Now == BountyNow.Active)
            {
                var listed = towns.Of(target);
                places = listed ?? [];
                var wild = listed is { Count: 0 } ? _leads.Roams(world, pop, _data, target) : null;
                regions = wild ?? [];
                facts = facts with { Towns = listed?.Count, Roams = wild is null ? null : wild.Count > 0, Raids = _leads.Raids(target).Count > 0 };
            }
        }

        var (standing, why) = Standings.Of(facts);
        return new Situation(found, facts, standing, why, reward, places, regions);
    }

    /// <summary>The reward of someone who exists.</summary>
    static Reward Made(World world, BountyLedger? ledger)
    {
        // As the game's own sweep counts it (CrimeSystem), which only removes run-out entries of people in the world.
        double hoursPerTick = world.TickSeconds * 11.0 / 1200.0;
        return Reward.Made((ledger?.Entries ?? []).Select(e =>
            new Reward.Entry(e.FactionName, e.Amount, e.Claimed, (world.Tick - e.RaisedTick) * hoursPerTick, CrimeTable.LifetimeHours(e.Amount))));
    }

    /// <summary>The reward of someone not made, by the game's own rule (<c>SpawnBounties.Roll</c>).</summary>
    internal static Reward NotMade(PopulationData data, GameRecord record)
    {
        var listed = record.GetReferences("bounty factions") is { Count: > 0 } refs
            ? refs.Select(r => data.FactionIndex(r.TargetStringId)) : [data.FactionIndex(SpawnBounties.DefaultEmpire)];
        var payers = new List<(string, string)>();
        foreach (int f in listed)
        {
            if ((uint)f >= (uint)data.Factions.Count) continue;

            int legal = data.Factions[f].LegalSystem is { } id ? data.FactionIndex(id) : -1;
            int payer = legal >= 0 ? legal : data.Factions[f].BooksBounties ? f : -1;
            if (payer >= 0) payers.Add((data.Factions[payer].Id, data.Factions[payer].Name));
        }

        return Reward.NotMade(payers, Catalog.Number(record, "bounty amount"), Catalog.Number(record, "bounty amount fuzz"), Catalog.Number(record, "bounty chance"));
    }

    #region The parts

    static int s_warned;

    /// <summary>
    /// Someone who seems to have been made this session without their identity, while the hook never ran. Only a log line: what it reads is not part of
    /// the state (other threads count the calls, and they carry over between worlds), and a recruit can look the same. What turns people off is
    /// a hook that is not in (<see cref="LookLock.Base"/>) and a rolled look without its seed (<see cref="Likeness.Roll"/>).
    /// </summary>
    void WarnAboutHook(Found found)
    {
        if (LookLock.GameRuns > 0 || LookLock.Base is not { } always || found.Cold is not { Save: null, IsPlayer: false, Appearance.Loadout: { } look } cold
            || _who?.Covered(cold.RecordId) != true || LookLock.FactionFor(always, cold.RecordId, look.Seed).Theirs) return;
        if (Interlocked.Exchange(ref s_warned, 1) == 0)
            BountyDossiersMod.Context?.LogError("someone does not have their own look, and the look hook has not run yet: if this is a new game, it may not work");
    }

    /// <summary>Whether they can be shown before they are made. Without either hook there is no <see cref="LookLock.Base"/>, so nobody can.</summary>
    bool CanShowBefore(string target) => LookLock.Base is not null && _who?.Covered(target) == true;

    /// <summary>A look is made by the game's code and by other mods' patches: when that fails, only what needed it cannot be used.</summary>
    static T? Try<T>(string what, Func<T?> make) where T : class
    {
        try { return make(); }
        catch (Exception e)
        {
            BountyDossiersMod.Context?.LogError($"{what} failed: {Trouble.Of(e)}");
            return null;
        }
    }

    /// <summary>
    /// Locks a target's look when it can be. A look that can still be rebuilt is never replaced; one that cannot be is, unless its picture was sold.
    /// </summary>
    void LockLook(string target, Situation now)
    {
        if (_who is not { } who || !CanShowBefore(target) || now.Found is not null || now.Facts.Claimed || now.Facts.Registry == Registry.Dead) return;

        var dossier = Of(target);
        if (dossier.Locked is { } locked && (dossier.Picture is not null || Likeness.Rebuild(_data, target, locked.Look) is not null)) return;
        if (Try("a look", () => Likeness.Roll(_data, who, target)) is { } rolled && DossierFile.CanKeep(target, dossier with { Locked = rolled }))
            Set(target, dossier with { Locked = rolled });
    }

    /// <summary>Part 1 as it would be sold now, or null when it cannot be filled in. The price is put in by the sale.</summary>
    Lead? LeadNow(World world, string target, Situation now)
    {
        // The region is the one at the circle's centre, never at the person: otherwise it could say which side of a border they are on.
        Place Around(Vector2 at)
        {
            var centre = Circles.Seen(target, at);
            return new Place("", _data.BiomeGroupAt(centre) ?? "", centre.X, centre.Y, Circles.Radius);
        }

        Lead Of(LeadKind kind, IEnumerable<Place> places) => new(kind, 0, world.GameHours, [.. places], false);
        return now.Standing switch
        {
            Standing.Seen => Of(LeadKind.Seen, [Around(now.Found!.At)]),
            Standing.Home => HomeLead(world, target, now.Towns),
            Standing.Roams => Of(LeadKind.Roams, now.Regions.Select(r => new Place(r.Id, r.Id, 0, 0, 0))),
            Standing.Raids => Of(LeadKind.Raids, _leads.Raids(target).Select(f => new Place(_data.Factions[f].Id, _data.Factions[f].Id, 0, 0, 0))),
            _ => null,
        };
    }

    Lead HomeLead(World world, string target, IReadOnlyList<int> towns) => new(LeadKind.Home, 0, world.GameHours, [.. towns.Select(t =>
    {
        var site = _data.Sites[t];
        var centre = Circles.Centre(target, site.InstanceId.Length > 0 ? site.InstanceId : site.Record.Id, new Vector2(site.Position.X, site.Position.Z));
        return new Place(site.InstanceId, site.Town.Id, centre.X, centre.Y, Circles.Radius);
    })], false);

    /// <summary>Part 2 as it would be sold now, or null.</summary>
    Strength? StrengthNow(World world, string target, Situation now)
    {
        if (now.Found is { } found)
            return found.Remade || found.Parts(_data) is not { } person ? null : Fight.Real(person, 0, world.GameHours);
        if (_data.Db.Find(target) is not { } record) return null;

        var locked = CanShowBefore(target) && Of(target).Locked is { } l ? Likeness.Rebuild(_data, target, l.Look) : null;
        return Fight.Expected(_data, record, locked, locked is not null ? [_data.Bodies.Race(locked.Race)] : PossibleRaces(target, record), 0, world.GameHours);
    }

    /// <summary>The races someone without a usable locked look can be made with.</summary>
    List<RaceData> PossibleRaces(string target, GameRecord record)
    {
        var races = record.GetReferences("race").Concat((_who?.SquadsOf.GetValueOrDefault(target) ?? [])
            .SelectMany(s => _data.Db.Find(s)?.GetReferences("race override") ?? []));
        return [.. races.Select(r => r.TargetStringId).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)
            .Select(_data.Db.Find).OfType<GameRecord>().Select(_data.Bodies.Race)];
    }

    /// <summary>Part 3 as it would be sold now, or null.</summary>
    Picture? PictureNow(World world, string target, Situation now)
    {
        if (now.Found is { } found)
            return found.Remade || found.Parts(_data) is not { } person ? null : Likeness.Now(_data, target, person, 0, world.GameHours);
        return _population is { } pop && _who is { } who && CanShowBefore(target) && Of(target).Locked is { } locked
            ? Likeness.Before(pop, _data, who, target, locked, 0, world.GameHours) : null;
    }

    #endregion
}
