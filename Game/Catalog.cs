using System.Collections.Frozen;
using BountyDossiers.Core;
using Meitou.Data;
using Meitou.Data.Fcs;

namespace BountyDossiers.Game;

/// <summary>A "WANTED:" poster. <paramref name="Target"/> null: a cold case.</summary>
internal sealed record Poster(string Id, string Name, string? Target);

/// <summary>The posters and the people they can be about, from the merged data. Fixed once built, so any thread may read it.</summary>
internal sealed class Catalog
{
    /// <summary>Every unique person with a bounty.</summary>
    internal required FrozenSet<string> Targets { get; init; }
    /// <summary>Poster (ITEM) id -> poster.</summary>
    internal required FrozenDictionary<string, Poster> Posters { get; init; }

    /// <summary>Target -> the name on their poster; with two posters, the one with the first id.</summary>
    internal required FrozenDictionary<string, string> Names { get; init; }

    internal string? NameOf(string target) => Names.GetValueOrDefault(target);

    internal Poster? Find(string posterId) => Posters.GetValueOrDefault(posterId);

    /// <summary>As the game reads them: a number may be stored as a float (<c>SpawnBounties.IntOf</c>).</summary>
    internal static int Number(GameRecord r, string key) =>
        r.Ints.TryGetValue(key, out int v) ? v : r.Floats.TryGetValue(key, out float f) ? (int)MathF.Round(f) : 0;

    internal static bool IsTarget(GameRecord r) =>
        r.Type == FcsRecordType.Character && r.GetBool("unique") && Number(r, "bounty amount") > 0 && Number(r, "bounty chance") > 0;

    internal static Catalog Build(GameDatabase db)
    {
        var named = new Dictionary<string, List<Core.Posters.Person>>(StringComparer.Ordinal);
        var targets = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in db.OfType(FcsRecordType.Character))
        {
            bool target = IsTarget(r);
            if (target) targets.Add(r.StringId);
            string name = Core.Posters.Normal(r.BaseName);   // never Name, which a translation changes
            (named.TryGetValue(name, out var list) ? list : named[name] = []).Add(new Core.Posters.Person(r.StringId, r.BaseName, target));
        }

        Core.Posters.Person? Person(string id) =>
            db.Find(id) is { Type: FcsRecordType.Character } r ? new Core.Posters.Person(id, r.BaseName, targets.Contains(id)) : null;

        var posters = new Dictionary<string, Poster>(StringComparer.Ordinal);
        foreach (var r in db.OfType(FcsRecordType.Item))
            if (Core.Posters.IsPoster(Number(r, "item function"), r.BaseName))
                posters[r.StringId] = new Poster(r.StringId, Core.Posters.ShownName(r.BaseName, r.Name),
                    Core.Posters.Match(r.StringId, r.BaseName, Person, n => named.TryGetValue(n, out var list) ? list : []));

        return new Catalog
        {
            Names = posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target)
                .ToFrozenDictionary(p => p.Target!, p => p.Name, StringComparer.Ordinal),
            Targets = targets.ToFrozenSet(StringComparer.Ordinal), Posters = posters.ToFrozenDictionary(StringComparer.Ordinal),
        };
    }
}
