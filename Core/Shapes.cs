using System.Numerics;

namespace BountyDossiers.Core;

/// <summary>A hash that is the same on every machine and in every session (64-bit FNV-1a, then mixed).</summary>
internal static class Stable
{
    internal static ulong Hash(ReadOnlySpan<byte> bytes)
    {
        ulong h = 14695981039346656037;
        foreach (byte b in bytes) h = (h ^ b) * 1099511628211;
        h = (h ^ (h >> 33)) * 0xff51afd7ed558ccd;
        h = (h ^ (h >> 33)) * 0xc4ceb9fe1a85ec53;
        return h ^ (h >> 33);
    }

    internal static ulong Hash(string text) => Hash(System.Text.Encoding.UTF8.GetBytes(text));
}

/// <summary>The circle on the map (spec section 4).</summary>
internal static class Circles
{
    /// <summary>1.5 km.</summary>
    internal const float Radius = 15000;
    /// <summary>The centre is at most this share of the radius away.</summary>
    internal const float MostOffset = 0.6f;

    /// <summary>
    /// The side of the squares a Seen circle stands for (1.27 km). The furthest point of a square is just within the largest offset
    /// (<see cref="MostOffset"/>), so whoever is in it is always inside the circle.
    /// </summary>
    internal const float Side = 12700;

    /// <summary>
    /// The centre for someone Seen: the middle of the square they are in. The squares never change and lie differently for each person, so
    /// one square always gives one circle: buying again, or going away and coming back, says nothing more, and neither does having found them once.
    /// </summary>
    internal static Vector2 Seen(string target, Vector2 at)
    {
        ulong h = Stable.Hash($"BountyDossiers.square:{target}");
        return new Vector2(Middle(at.X, (uint)h), Middle(at.Y, (uint)(h >> 32)));

        static float Middle(double v, uint shift)
        {
            double start = shift / 4294967296.0 * Side;
            return (float)((Math.Floor((v - start) / Side) + 0.5) * Side + start);
        }
    }

    /// <summary>
    /// A rumoured town's centre: moved by a fixed amount, so the town is always inside but never reliably at the middle. It depends on the target AND
    /// the town's id.
    /// </summary>
    internal static Vector2 Centre(string target, string place, Vector2 at)
    {
        ulong h = Stable.Hash($"BountyDossiers.circle:{target}|{place}");
        float angle = (uint)h / 4294967296f * MathF.Tau;
        float away = (uint)(h >> 32) / 4294967296f * MostOffset * Radius;
        return at + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * away;
    }
}

/// <summary>The four body values that are drawn (the game's BodyBuild), and the fifth it keeps.</summary>
internal sealed record Body(float Muscle, float Definition, float Starvation, float ShapeMuscle, float ShapeStarvation);

/// <summary>When the Update button pulses (spec section 7).</summary>
internal static class Pulse
{
    /// <summary>A body has to differ clearly: M0's limit for "looks the same".</summary>
    internal const float BodyLimit = 0.10f;

    /// <summary>
    /// Whether the person now looks different from the picture. <paramref name="pictured"/> and <paramref name="now"/> are hashes of everything drawn
    /// except the body's shape, and never of record numbers, names or seeds (a load or a gear change alters those without changing the person).
    /// </summary>
    internal static bool Needed(ulong pictured, ulong now, Body? picturedBody, Body? nowBody)
    {
        if (pictured != now) return true;
        if (picturedBody is not { } a || nowBody is not { } b) return false;

        static bool Apart(float x, float y) => MathF.Abs(x - y) > BodyLimit;
        return Apart(a.Definition, b.Definition) || Apart(a.Starvation, b.Starvation) || Apart(a.ShapeMuscle, b.ShapeMuscle)
            || Apart(a.ShapeStarvation, b.ShapeStarvation);
    }
}

/// <summary>How a target compares with the player's best fighter.</summary>
internal enum Against { FarWeaker, Weaker, AboutEven, Stronger, FarStronger }

/// <summary>One stat: the same number twice, or the range the game can roll.</summary>
internal readonly record struct Stat(float Low, float High)
{
    internal float Middle => (Low + High) / 2;
}

internal static class Fighters
{
    /// <summary>The six stats, in the order they are shown and saved.</summary>
    internal static readonly string[] Names = ["Attack", "Defence", "Strength", "Dexterity", "Toughness", "Martial arts"];

    internal const float Clear = 7, Far = 20;

    /// <summary>By the average of the six stats (a range counts as its middle). Null without a fighter of the player's to compare with.</summary>
    internal static Against? Compare(IReadOnlyList<Stat> theirs, float? best)
    {
        if (best is not { } mine || theirs.Count == 0) return null;

        float apart = theirs.Average(s => s.Middle) - mine;
        return apart >= Far ? Against.FarStronger : apart >= Clear ? Against.Stronger : apart > -Clear ? Against.AboutEven
            : apart > -Far ? Against.Weaker : Against.FarWeaker;
    }
}
