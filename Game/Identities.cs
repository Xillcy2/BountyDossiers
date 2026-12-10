using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>
/// Who the targets are and the one identity of each (spec section 5), from the BASE data only: the towns' own records, never a save's versions.
/// </summary>
internal sealed class Identities
{
    internal const int MaxSeeds = 30;

    /// <summary>Person -> the squads that can make them, by id.</summary>
    internal required Dictionary<string, List<string>> SquadsOf { get; init; }
    /// <summary>The identities of the targets the game can make.</summary>
    internal required Dictionary<string, LookLock.Identity> All { get; init; }
    /// <summary>Why a target with an identity cannot be sold before they are made (no entry: they can).</summary>
    internal required Dictionary<string, string> NotCovered { get; init; }
    /// <summary>Rolled targets moved to another seed so they look different, and those 30 seeds could not separate.</summary>
    internal required (List<string> Moved, List<string> Stuck) Separated { get; init; }

    internal bool Covered(string id) => All.ContainsKey(id) && !NotCovered.ContainsKey(id);

    internal static int SeedOf(string record, int n) =>
        (int)(Rng.StableHash("BountyDossiers.look:" + record + (n == 0 ? "" : "#" + n)) & 0x7FFFFFFF);

    /// <summary>The people a squad template can make (its leader is only the first entry).</summary>
    internal static IEnumerable<(string Person, bool Chosen)> PeopleOf(GameRecord squad)
    {
        if (squad.GetReferences("leader") is { Count: > 0 } leader) yield return (leader[0].TargetStringId, false);
        foreach (string list in (string[])["squad", "squad2"])
            foreach (var c in squad.GetReferences(list)) yield return (c.TargetStringId, false);
        foreach (var c in squad.GetReferences("choosefrom list")) yield return (c.TargetStringId, true);
    }

    internal static Identities Build(PopulationData data, IReadOnlySet<string> targets, string installRoot)
    {
        var db = data.Db;
        var squadsOf = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var replacements = new HashSet<string>(StringComparer.Ordinal);
        var slaves = new HashSet<string>(StringComparer.Ordinal);
        var starts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in db.Records.Values.OrderBy(r => r.StringId, StringComparer.Ordinal))
        {
            if (r.GetReferences("unique replacement spawn") is { Count: > 0 } swap) replacements.Add(swap[0].TargetStringId);
            if (r.Type == FcsRecordType.NewGameStartoff)
                foreach (string list in r.ReferenceLists)
                    foreach (var link in r.GetReferences(list)) starts.Add(link.TargetStringId);
            if (!SquadFactory.IsTemplate(r)) continue;
            foreach (var s in r.GetReferences("slaves")) slaves.Add(s.TargetStringId);
            foreach (string person in PeopleOf(r).Select(p => p.Person).Distinct())
                if (targets.Contains(person)) (squadsOf.TryGetValue(person, out var list) ? list : squadsOf[person] = []).Add(r.StringId);
        }

        // The squad and faction of the first placed town that lists them, in the town's own (base) version.
        string? Valid(string? f) => f is not null && data.FactionIndex(f) >= 0 ? f : null;
        var home = new Dictionary<string, (string Squad, string? Faction)>(StringComparer.Ordinal);
        foreach (var site in data.Sites)
        {
            var town = site.Record;
            var faction = Valid(town.Faction) is { } tf ? data.Factions[data.FactionIndex(tf)] : null;
            var residents = ResidentHomes.Entries(town, faction).Select(l => l.Id).ToList();
            if (ResidentHomes.DefaultResident(town, faction) is { } d) residents.Add(d.Id);
            void Add(string squad, string? made)
            {
                if (db.Find(squad) is not { } r || !SquadFactory.IsTemplate(r)) return;
                foreach (var (person, _) in PeopleOf(r)) if (targets.Contains(person)) home.TryAdd(person, (squad, made));
            }

            foreach (string id in residents)
            {
                if (db.Find(id) is not { } r || !SquadFactory.IsTemplate(r)) continue;
                var t = SquadTemplate.From(r);
                string? made = Valid(t.Faction) ?? faction?.Id;
                Add(id, made);
                foreach (var mate in t.Housemates) Add(mate.Id, made);
            }

            foreach (var bar in PopulationSystem.BarEntries(town, faction))
                if (db.Find(bar.Id) is { } r && SquadFactory.IsTemplate(r)) Add(bar.Id, Valid(SquadTemplate.From(r).Faction) ?? faction?.Id);
        }

        var all = new Dictionary<string, LookLock.Identity>(StringComparer.Ordinal);
        var notCovered = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, squads) in squadsOf)
        {
            var records = squads.Select(s => db.Find(s)!).ToList();
            var first = records.OrderBy(r => r.GetReferences("leader") is { Count: > 0 } l && l[0].TargetStringId == id ? 0 : 1)
                .ThenBy(r => r.StringId, StringComparer.Ordinal).First();
            var template = SquadTemplate.From(first);
            string? faction = Valid(template.Faction) ?? (data.SpawnFactionOf(template) is >= 0 and var wild ? data.Factions[wild].Id : null);
            if (home.TryGetValue(id, out var place)) (first, faction) = (db.Find(place.Squad)!, place.Faction);
            all[id] = new LookLock.Identity(SeedOf(id, 0), faction, first.GetReferences("race override"));

            if (replacements.Contains(id)) notCovered[id] = "a replacement for someone else";
            else if (squads.Any(slaves.Contains)) notCovered[id] = "can be made as a slave";
            else if (starts.Contains(id) || squads.Any(starts.Contains)) notCovered[id] = "in a new-game start";
            else if (records.Select(r => r.GetBool("malnourished")).Distinct().Count() > 1) notCovered[id] = "squads differ in hunger";
        }

        // Looking different: hand-made looks are kept and taken first, then the rolled ones in id order take the first free seed.
        Loadout Roll(string id, LookLock.Identity who, int n) => CharacterGenerator.Generate(db, installRoot, db.Find(id)!, SeedOf(id, n), null,
            who.Faction is { } f ? db.Find(f) : null, who.RaceOverride);
        var taken = new HashSet<string>(StringComparer.Ordinal);
        var (rolled, moved, stuck) = (new List<(string Id, Loadout Look)>(), new List<string>(), new List<string>());
        foreach (string id in all.Keys.Order(StringComparer.Ordinal))
        {
            var look = Roll(id, all[id], 0);
            if (look.Generated) rolled.Add((id, look));
            else taken.Add(Features(look));
        }

        foreach (var (id, look) in rolled)
        {
            int n = 0;
            string features = Features(look);
            while (!taken.Add(features) && ++n <= MaxSeeds) features = Features(Roll(id, all[id], n));
            if (n == 0) continue;
            if (n > MaxSeeds) { stuck.Add(id); continue; }
            all[id] = all[id] with { Seed = SeedOf(id, n) };
            moved.Add(id);
        }

        return new Identities
        {
            SquadsOf = squadsOf, All = all, NotCovered = notCovered, Separated = (moved, stuck),
        };
    }

    /// <summary>What makes two faces look alike: race, sex, head, hair, beard and face shape.</summary>
    internal static string Features(Loadout l)
    {
        string S(string key) => l.Appearance.Record.Strings.GetValueOrDefault(key, "");
        return string.Join("|", l.Race.StringId, l.Female, S("head"), S("hair style"), S("beard"), l.MorphIndex);
    }
}
