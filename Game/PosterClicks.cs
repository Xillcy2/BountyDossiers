using System.Collections.Frozen;
using Meitou.Modding;
using Meitou.Simulation;

namespace BountyDossiers.Game;

/// <summary>Right clicks on posters: each poster is registered on its own, and one another mod already uses is left alone, text included.</summary>
internal static class PosterClicks
{
    /// <summary>The posters (cold cases too) whose right click is ours. Set once, before the first world.</summary>
    static volatile FrozenSet<string> s_ours = FrozenSet<string>.Empty;

    internal static bool IsOurs(string record) => s_ours.Contains(record);

    /// <summary>Registers every poster that is free. <paramref name="add"/> is the game's <c>AddItemUse</c>.</summary>
    internal static (List<Poster> Ours, List<string> Taken) Register(IEnumerable<Poster> posters, Action<string, ItemUseHandler> add)
    {
        var ours = new List<Poster>();
        var taken = new List<string>();
        foreach (var poster in posters.OrderBy(p => p.Id, StringComparer.Ordinal))
        {
            try
            {
                add(poster.Id, Use);
                ours.Add(poster);
            }
            catch (InvalidOperationException)
            {
                taken.Add(poster.Id);
            }
        }

        s_ours = ours.Select(p => p.Id).ToFrozenSet(StringComparer.Ordinal);
        return (ours, taken);
    }

    /// <summary>
    /// In a serial step of the click's own world. Always true: the click is used, so it never moves the poster too.
    /// </summary>
    internal static bool Use(ItemUse use)
    {
        if (use.World.SystemOf<DossierSystem>() is not { } system) return false;

        system.Clicked(use.World, use.Item.Record, use.User);
        return true;
    }
}
