namespace BountyDossiers.Core;

/// <summary>One circle on the map. <paramref name="Several"/>: the rumour names several places, and this is one of them.</summary>
internal sealed record MapCircle(string Target, string Name, double Heard, float X, float Z, float Radius, bool Several)
{
    internal string Label => Several ? Name + "?" : Name;
}

/// <summary>Which circles the map shows (owner's answer C).</summary>
internal static class MapRule
{
    /// <summary>The game lets all mods together add 256 things to the map's window, and a circle takes three.</summary>
    internal const int Most = 40;

    /// <summary>
    /// Whether someone's circles are gone: dead, locked up or the player's. Found: their own state. Made but not found: the game's list. Not made:
    /// only when the list says dead, because a town can still make people who start out marked as prisoners.
    /// </summary>
    internal static bool Gone(Facts f) => f.Found ? f.Dead || f.Caged || f.Yours
        : f.Registry == Registry.Dead || (f.Claimed && f.Registry == Registry.Imprisoned);

    /// <summary>The circles in view: the newest rumours, then by the person's id. The newest comes last, so it is drawn on top.</summary>
    internal static List<MapCircle> Pick(IEnumerable<MapCircle> all, Func<MapCircle, bool> inView)
    {
        var picked = all.Where(inView).OrderByDescending(c => c.Heard).ThenBy(c => c.Target, StringComparer.Ordinal).Take(Most).ToList();
        picked.Reverse();
        return picked;
    }
}
