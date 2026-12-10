using System.Numerics;
using BountyDossiers.Core;
using Meitou.Data;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>
/// Where someone not made yet can appear (spec section 3): the towns that list them, the wild regions that must include them, and the raids they lead.
/// What never changes is read once. The rest reads the world as it is, never makes or plans anything, and belongs in serial steps
/// (<c>TownOverrides.Choose</c> fills a cache it shares with the game).
/// </summary>
internal sealed class Leads
{
    readonly record struct Gate(string Id, int Value);

    /// <summary>A target a squad can have. <paramref name="Gates"/>: their own world states, which count only for <c>choosefrom list</c>.</summary>
    sealed record Member(string Id, Gate[] Gates);

    /// <summary>A squad that can have a target, or whose housemates can.</summary>
    sealed record Listed(SquadTemplate Template, Gate[] Gates, Member[] People, string[] Housemates);

    readonly GameDatabase _db;
    readonly Dictionary<string, Listed> _squads = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<string>> _squadsWith = new(StringComparer.Ordinal);
    readonly Dictionary<string, List<int>> _raids = new(StringComparer.Ordinal);

    internal Leads(PopulationData data, IReadOnlySet<string> targets)
    {
        _db = data.Db;
        var leaders = new HashSet<string>(StringComparer.Ordinal);
        foreach (var record in _db.Records.Values.Where(SquadFactory.IsTemplate).OrderBy(r => r.StringId, StringComparer.Ordinal))
        {
            var t = SquadTemplate.From(record);
            if (record.GetReferences("leader") is { Count: > 0 } first) leaders.Add(first[0].TargetStringId);

            var people = new List<Member>();
            void Add(string id, Gate[] gates) { if (targets.Contains(id)) people.Add(new Member(id, gates)); }
            if (t.Leader is { } leader) Add(leader.Id, []);
            foreach (var e in t.Squad.Concat(t.Squad2)) if (Most(e) > 0) Add(e.Id, []);
            if (Math.Max(t.NumRandomChars, t.NumRandomCharsMax) > 0)
                foreach (var e in t.ChooseFrom) if (e.V0 >= 0) Add(e.Id, GatesOf(e.Id));

            string[] mates = [.. t.Housemates.Where(h => (h.V1 > 0 && h.V1 > h.V0 ? h.V1 : h.V0) > 0).Select(h => h.Id)];
            if (people.Count == 0 && mates.Length == 0) continue;

            _squads[record.StringId] = new Listed(t, [.. t.WorldState.Select(w => new Gate(w.Id, w.V0))], [.. people], mates);
            foreach (string id in people.Select(p => p.Id).Distinct())
                (_squadsWith.TryGetValue(id, out var list) ? list : _squadsWith[id] = []).Add(record.StringId);
        }

        for (int f = 0; f < data.Factions.Count; f++)
            foreach (var link in data.Factions[f].Campaigns)
            {
                if (_db.Find(link.Id) is not { Type: FcsRecordType.FactionCampaign } campaign) continue;

                // Without a squad they lead, the game can never make them for a raid.
                foreach (string id in CampaignData.From(_db, campaign, ancestorsTwice: false).SpecialLeaders.Distinct())
                    if (targets.Contains(id) && leaders.Contains(id) && !(_raids.TryGetValue(id, out var list) ? list : _raids[id] = []).Contains(f))
                        _raids[id].Add(f);
            }
    }

    /// <summary>The most a <c>squad</c> entry can make (<c>SquadFactory.Count</c>).</summary>
    static int Most(RecordLink e) => e.V1 is not (0 or 100) && e.V1 > e.V0 ? e.V1 : e.V0;

    Gate[] GatesOf(string id) => _db.Find(id) is { } r ? [.. r.GetReferences("world state").Select(w => new Gate(w.TargetStringId, w.Values.Value0))] : [];

    bool Pass(IWorldStates states, Gate[] gates)
    {
        foreach (var g in gates) if (!IWorldStates.Passes(states, _db, g.Id, g.Value)) return false;
        return true;
    }

    /// <summary>The factions whose raids the target leads.</summary>
    internal IReadOnlyList<int> Raids(string target) => _raids.TryGetValue(target, out var list) ? list : [];

    /// <summary>Whether a squad the save lists but the game has not made yet (<c>Platoon.Unmade</c>) could be the one that makes the target.</summary>
    internal bool UnmadeCouldMake(World world, string target) =>
        _squadsWith.TryGetValue(target, out var squads) && world.Platoons.All.Any(p => p.Unmade && squads.Contains(p.TemplateId));

    #region Towns

    /// <summary>The towns whose squads are still their own (the game's <c>HoldsSquads</c>, for all towns at once).</summary>
    internal static HashSet<int> Holding(World world) =>
        [.. world.Platoons.All.Where(p => p.Pinned && !p.Unmade && !p.Guest).Select(p => p.Origin)];

    /// <summary>Why a town cannot make anyone new now, or null. The pools must be ready.</summary>
    internal static string? Closed(PopulationSystem pop, SitePools?[] pools, TownSite site, HashSet<int> holding)
    {
        if (pools[site.Index] is { Started: true }) return "already made";
        if (holding.Contains(site.Index)) return "holds squads";

        var (status, repopulate) = Members.StateOf(pop, site.Index);
        return status != SiteStatus.Unloaded ? "loaded or loading"
            : repopulate ? "new version's people not made yet"
            : Members.VersionWaiting(pop, site) ? "new version waiting" : null;
    }

    /// <summary>
    /// What a town that was sold is now. Anything on its way (loading, new people, another version) cannot be told, even when the town was made before:
    /// those people could be the target.
    /// </summary>
    internal static TownNow StateOfSold(PopulationSystem pop, PopulationData data, string instance, HashSet<int> holding, IReadOnlyCollection<int> counting)
    {
        if (Members.MissingForTowns.Length > 0 || Members.Pools(pop, data) is not { } pools) return TownNow.CannotTell;

        // A town with no placement id, or one it shares, cannot be told from another: never a guess that could refund by mistake.
        TownSite? site = null;
        foreach (var s in data.Sites)
        {
            if (instance.Length == 0 || s.InstanceId != instance) continue;
            if (site is not null) return TownNow.CannotTell;
            site = s;
        }

        if (site is null) return TownNow.CannotTell;
        if (counting.Contains(site.Index)) return TownNow.Counts;

        var (status, repopulate) = Members.StateOf(pop, site.Index);
        if (status == SiteStatus.Loading || repopulate || Members.VersionWaiting(pop, site)) return TownNow.CannotTell;
        if (pools[site.Index] is { Started: true } || holding.Contains(site.Index)) return TownNow.Out;
        return status == SiteStatus.Unloaded ? TownNow.Out : TownNow.CannotTell;   // loaded but not made: it may still be
    }

    /// <summary>
    /// Target -> the placed towns (by number, in order) that can still make them, for all targets together; null when it cannot be told yet.
    /// </summary>
    internal Dictionary<string, List<int>>? Towns(World world, PopulationSystem pop, PopulationData data)
    {
        if (Members.MissingForTowns.Length > 0 || Members.Pools(pop, data) is not { } pools) return null;

        var states = pop.States;
        var holding = Holding(world);
        int player = world.Player.Faction >= 0 ? world.Player.Faction : data.PlayerFaction;
        var found = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        foreach (var site in data.Sites)
        {
            var town = site.Town;
            var faction = town.Faction is { } f && data.FactionIndex(f) is >= 0 and var fi ? data.Factions[fi] : null;
            var admit = data.ResidentAdmit(site.Index, player);
            HashSet<string>? people = null;
            void Squad(string id, bool resident)
            {
                // The player's own towns house nobody (a guest mod can let some in), but their bar squads are made all the same.
                if (!_squads.TryGetValue(id, out var squad) || (resident && admit?.Invoke(squad.Template) == false)) return;

                if (Pass(states, squad.Gates))
                    foreach (var p in squad.People) if (Pass(states, p.Gates)) (people ??= new HashSet<string>(StringComparer.Ordinal)).Add(p.Id);
                if (!resident) return;
                foreach (string mate in squad.Housemates) Squad(mate, resident: false);
            }

            // An entry of another priority is never given a home (0 to 5 are; 100 counts as 0).
            foreach (var entry in ResidentHomes.Entries(town, faction)) if (entry.V1 is 100 or (>= 0 and <= 5)) Squad(entry.Id, true);
            if (ResidentHomes.DefaultResident(town, faction) is { } usual) Squad(usual.Id, true);
            foreach (var entry in PopulationSystem.BarEntries(town, faction)) if (entry is { V0: > 0, V1: >= 0 }) Squad(entry.Id, false);

            if (people is null || Closed(pop, pools, site, holding) is not null) continue;
            foreach (string p in people) (found.TryGetValue(p, out var list) ? list : found[p] = []).Add(site.Index);
        }

        return found;
    }

    #endregion

    #region The wild

    /// <summary>
    /// Whether the squad always includes the target: they lead it, or are in a list that always makes at least one, or are the only one a
    /// <c>choosefrom list</c> that always picks someone can pick now.
    /// </summary>
    internal bool MustInclude(SquadTemplate t, string target, IWorldStates states)
    {
        if (t.Leader?.Id == target || t.Squad.Concat(t.Squad2).Any(e => e.Id == target && e.V0 >= 1)) return true;
        if (t.NumRandomChars < 1) return false;

        bool only = false;
        foreach (var e in t.ChooseFrom)
        {
            if (e.V0 < 0 || !Pass(states, GatesOf(e.Id))) continue;
            if (e.Id != target) return false;
            only = true;
        }

        return only;
    }

    /// <summary>The squads of a biome group that always include the target and can be sent out now, by template id.</summary>
    internal List<string> WildSquads(BiomeGroupData group, string target, IWorldStates states) => [.. group.HomelessSpawns
        .Where(e => e.V0 > 0 && _squads.TryGetValue(e.Id, out var squad) && squad.People.Any(p => p.Id == target) && Pass(states, squad.Gates)
            && MustInclude(squad.Template, target, states)).Select(e => e.Id)];

    /// <summary>
    /// The biome groups that can still send out a squad that always includes the target; null when it cannot be told yet. Empty: none can.
    /// </summary>
    internal List<BiomeGroupData>? Roams(World world, PopulationSystem pop, PopulationData data, string target)
    {
        if (data.Biomes is not { } biomes || !_squadsWith.ContainsKey(target)) return [];

        var groups = new Dictionary<int, BiomeGroupData>();
        for (int g = 0; g < biomes.Groups.Count; g++)
            if (PopulationSystem.HomelessCount(biomes.Groups[g], pop.Settings.PopulationMultiplier) >= 1 && WildSquads(biomes.Groups[g], target, pop.States).Count > 0)
                groups[g] = biomes.Groups[g];
        if (groups.Count == 0) return [];
        if (Members.MissingForRoaming.Length > 0 || pop.WildSites.Count == 0) return null;

        var zones = PopulationSystem.TownZones(data);
        var found = new SortedDictionary<int, BiomeGroupData>();
        foreach (var sector in pop.WildSites)
            if (sector.Kind == WildKind.Sector && groups.TryGetValue(sector.Group, out var group) && !found.ContainsKey(sector.Group)
                && SectorSends(pop, data, sector, zones)) found[sector.Group] = group;
        return [.. found.Values];
    }

    /// <summary>Whether a sector sends out its biome's squads at all (the checks at the start of the game's <c>BuildSector</c>).</summary>
    internal static bool SectorSends(PopulationSystem pop, PopulationData data, WildSite sector, HashSet<ZoneCoordinate> townZones)
    {
        if (townZones.Contains(sector.Zone)) return false;

        var (minX, minZ, maxX, maxZ) = WeatherAreas.CellRect(sector.Zone.X, sector.Zone.Y);
        var centre = new Vector2((minX + maxX) / 2, (minZ + maxZ) / 2);
        if (data.PlayerFaction >= 0 && NearestTown(data, centre) is { } near && data.SiteFactions[near.Index] == data.PlayerFaction) return false;
        return Members.OwnNest(pop, sector, centre) is not { RoamingSquads.Count: > 0 };
    }

    /// <summary>The game's own nearest town (<c>PopulationSystem.NearestTown</c>): never a nest marker, a point of interest or a null town.</summary>
    static TownSite? NearestTown(PopulationData data, Vector2 at)
    {
        TownSite? best = null;
        float least = float.MaxValue;
        foreach (var s in data.Sites)
        {
            if (s.Town.Type is TownType.NestMarker or TownType.PointOfInterest or TownType.Null) continue;
            float d = Vector2.Distance(at, new Vector2(s.Position.X, s.Position.Z));
            if (d < least) (best, least) = (s, d);
        }

        return best;
    }

    #endregion
}
