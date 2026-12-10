using System.Collections.Frozen;
using BountyDossiers.Core;
using Meitou.Localisation;

namespace BountyDossiers.Game;

/// <summary>
/// Keeps poster descriptions brief outside the dossier and exposes location knowledge to Quest Log.
/// </summary>
internal static class PosterText
{
    /// <summary>The posters whose clicks and text are ours. Set once, before the first world.</summary>
    static volatile FrozenSet<string> s_ours = FrozenSet<string>.Empty;

    /// <summary>The people those posters are about. Set once, with them.</summary>
    static volatile FrozenSet<string> s_people = FrozenSet<string>.Empty;

    /// <summary>The targets whose location is known in the RUNNING world. Empty before one runs, so everything starts hidden.</summary>
    static volatile FrozenSet<string> s_known = FrozenSet<string>.Empty;

    internal static void SetOurs(IEnumerable<Poster> posters)
    {
        s_ours = posters.Select(p => p.Id).ToFrozenSet(StringComparer.Ordinal);
        s_people = posters.Select(p => p.Target).OfType<string>().ToFrozenSet(StringComparer.Ordinal);
    }

    /// <summary>Whether someone's location is known in the running world (null: none of our posters is about them). Any thread.</summary>
    internal static bool? Known(string target) => s_people.Contains(target) ? s_known.Contains(target) : null;

    /// <summary>What the running world knows. Any thread.</summary>
    internal static void SetKnown(IEnumerable<string> targets)
    {
        s_known = targets.ToFrozenSet(StringComparer.Ordinal);
    }

    static volatile FrozenSet<string> s_purchased = FrozenSet<string>.Empty;

    internal static bool? Purchased(string target) => s_people.Contains(target) ? s_purchased.Contains(target) : null;

    internal static void SetPurchased(IEnumerable<string> targets) => s_purchased = targets.ToFrozenSet(StringComparer.Ordinal);

    internal static string? Source(ShownTextContext asked) =>
        asked is { Kind: ShownTextKind.Record, Field: "description" } && s_ours.Contains(asked.Key)
            ? "Right-click this poster in your inventory to open its dossier." : null;
}
