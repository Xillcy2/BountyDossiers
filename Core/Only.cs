namespace BountyDossiers.Core;

internal static class Only
{
    /// <summary>The one match, or null for none or several: a new overload in a later game version turns off one part, never the whole mod.</summary>
    internal static T? OnlyOne<T>(this IEnumerable<T> items, Func<T, bool> matches) where T : class => items.Where(matches).Take(2).ToList() is [var one] ? one : null;
}
