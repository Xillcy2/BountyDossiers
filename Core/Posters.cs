using System.Text;
using System.Text.RegularExpressions;

namespace BountyDossiers.Core;

/// <summary>
/// Which person a wanted poster is about (spec section 2): the hand-checked table first, else a name that equals exactly one CHARACTER's. Never a loose
/// match: the base game's "The Red Bandit" would find Red, and a mod's "High Paladin 'Crusader'" several randomly named paladins.
/// </summary>
internal static partial class Posters
{
    /// <summary>The ITEM <c>item function</c> of a poster (books and letters have it too, so the name counts as well).</summary>
    internal const int Function = 13;
    const string Prefix = "WANTED:";

    internal static bool IsPoster(int function, string name) => function == Function && name.TrimStart().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    /// <summary>The name shown in the window: the poster's own, because a record's name can be random ("High Paladin /HNNAME/").</summary>
    internal static string ShownName(string poster)
    {
        string name = poster.Trim();
        return name.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) ? name[Prefix.Length..].Trim() : name;
    }

    /// <summary>
    /// The name shown when a translation renamed the poster: what follows its own word for "WANTED:" (up to the first colon). Only ever for showing:
    /// everything the mod decides reads the name in the data files.
    /// </summary>
    internal static string ShownName(string poster, string translated)
    {
        if (translated == poster) return ShownName(poster);

        int colon = translated.IndexOfAny([':', '\uFF1A']);
        string name = colon >= 0 ? translated[(colon + 1)..].Trim() : "";
        return name.Length > 0 ? name : translated.Trim();
    }

    /// <summary>A part of a name the game fills in at random, such as /NAME/.</summary>
    [GeneratedRegex("/[A-Za-z0-9_]+/")]
    private static partial Regex Token();

    internal static bool HasToken(string name) => Token().IsMatch(name);

    /// <summary>The name without case, punctuation or a leading "the"; "" when nothing is left.</summary>
    internal static string Normal(string name)
    {
        var text = new StringBuilder(name.Length);
        foreach (char c in name)
        {
            if (char.IsLetterOrDigit(c)) text.Append(char.ToLowerInvariant(c));
            else if (c is '\'' or '"' or '`' or '‘' or '’' or '“' or '”') continue;   // "Kral's" = "Krals"
            else if (text.Length > 0 && text[^1] != ' ') text.Append(' ');
        }

        string normal = text.ToString().TrimEnd();
        return normal.StartsWith("the ", StringComparison.Ordinal) ? normal[4..] : normal;
    }

    /// <summary>A CHARACTER as the matching sees it. <paramref name="Target"/>: unique, with a bounty amount and chance above 0.</summary>
    internal readonly record struct Person(string Id, string Name, bool Target);

    /// <summary>
    /// The target of a poster, or null (a cold case). <paramref name="named"/>: every CHARACTER with a <see cref="Normal"/> name, not only the
    /// targets (two people with one name are never guessed between); <paramref name="find"/>: a CHARACTER by id.
    /// </summary>
    internal static string? Match(string posterId, string posterName, Func<string, Person?> find, Func<string, IReadOnlyList<Person>> named)
    {
        if (PosterTable.Rows.TryGetValue(posterId, out string? row) && find(row) is { Target: true }) return row;

        string shown = ShownName(posterName);
        if (HasToken(shown) || Normal(shown) is not { Length: > 0 } name) return null;
        return named(name) is [{ Target: true } only] && !HasToken(only.Name) ? only.Id : null;
    }
}
