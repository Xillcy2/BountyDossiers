using System.Globalization;

namespace BountyDossiers.Core;

/// <summary>
/// What a BUY button that was DRAWN offers. The button carries it, so a click can only ask for the part and price that were on the screen: the game may
/// use a window's last layout a little longer, and the poster may have changed since.
/// </summary>
internal readonly record struct BuyOffer(long Opening, Part Part, int Price)
{
    const string Start = "buy";

    internal string Action => string.Create(CultureInfo.InvariantCulture, $"{Start}:{Opening}:{(int)Part}:{Price}");

    internal static BuyOffer? Read(string action) => action.Split(':') is [Start, var opening, var part, var price]
        && long.TryParse(opening, NumberStyles.None, CultureInfo.InvariantCulture, out long o) && int.TryParse(part, NumberStyles.None, CultureInfo.InvariantCulture, out int p)
        && Enum.IsDefined((Part)p) && int.TryParse(price, NumberStyles.None, CultureInfo.InvariantCulture, out int c) ? new BuyOffer(o, (Part)p, c) : null;
}

/// <summary>The same for UPDATE RUMOUR: the rumour it was drawn for (by when it was heard) and the price.</summary>
internal readonly record struct RumourOffer(long Opening, double Heard, int Price)
{
    const string Start = "rumour";

    /// <summary>The date's bits, so that it comes back exactly.</summary>
    internal string Action => string.Create(CultureInfo.InvariantCulture, $"{Start}:{Opening}:{BitConverter.DoubleToInt64Bits(Heard)}:{Price}");

    internal static RumourOffer? Read(string action) => action.Split(':') is [Start, var opening, var heard, var price]
        && long.TryParse(opening, NumberStyles.None, CultureInfo.InvariantCulture, out long o) && long.TryParse(heard, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out long h)
        && int.TryParse(price, NumberStyles.None, CultureInfo.InvariantCulture, out int c) ? new RumourOffer(o, BitConverter.Int64BitsToDouble(h), c) : null;
}

/// <summary>
/// The game tells a window about every press, also the second one of a double click, and by then the same button offers the next part. So a press soon
/// after another does nothing, whether or not that one did anything.
/// </summary>
internal static class ClickRule
{
    /// <summary>Longer than a double click (the game uses 500 ms), in milliseconds.</summary>
    internal const long Wait = 600;

    internal static bool Counts(ref long? last, long now)
    {
        bool counts = last is not { } before || now - before >= Wait;
        last = now;
        return counts;
    }
}
