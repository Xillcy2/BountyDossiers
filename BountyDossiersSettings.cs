using Meitou.Modding;

namespace BountyDossiers;

/// <summary>
/// The settings group on Esc > Settings > Mods. One bad setting refuses the whole mod, so BountyDossiersCheck builds this group offline. The player's
/// values live in meitou.user.json, so an update keeps them; the values below are the defaults. The page sets a property on the window thread and
/// raises Changed; the simulation copies <see cref="Options.Current"/> in <c>Inputs</c>.
/// </summary>
public sealed class BountyDossiersSettings
{
    const string Prices = "Prices", Barkeeps = "Barkeeps";

    [Setting("Location price (%)", SubGroup = Prices, Min = 0, Max = 20, Step = 0.5, Hint = "Percent of the highest reward a barkeep asks for where someone is.")]
    public float LocationPercent { get; set; } = 1;

    [Setting("Location minimum (cats)", SubGroup = Prices, Min = 0, Max = 5000, Step = 50, Hint = "The least the location costs.")]
    public int LocationMinimum { get; set; } = 100;

    [Setting("Strength price (%)", SubGroup = Prices, Min = 0, Max = 20, Step = 0.5, Hint = "Percent of the highest reward for how well someone fights.")]
    public float StrengthPercent { get; set; } = 3;

    [Setting("Strength minimum (cats)", SubGroup = Prices, Min = 0, Max = 5000, Step = 50, Hint = "The least the strength costs.")]
    public int StrengthMinimum { get; set; } = 300;

    [Setting("Likeness price (%)", SubGroup = Prices, Min = 0, Max = 20, Step = 0.5, Hint = "Percent of the highest reward for what someone looks like.")]
    public float LikenessPercent { get; set; } = 5;

    [Setting("Likeness minimum (cats)", SubGroup = Prices, Min = 0, Max = 5000, Step = 50, Hint = "The least the likeness costs.")]
    public int LikenessMinimum { get; set; } = 500;

    [Setting("Update rumour price (%)", SubGroup = Prices, Min = 0, Max = 20, Step = 0.5,
        Hint = "Percent of the highest reward for hearing again where someone is. Updating the picture is always free.")]
    public float RumourPercent { get; set; } = 0.5f;

    [Setting("Update rumour minimum (cats)", SubGroup = Prices, Min = 0, Max = 5000, Step = 50, Hint = "The least an updated rumour costs.")]
    public int RumourMinimum { get; set; } = 50;

    [Setting("Barkeep range (metres)", SubGroup = Barkeeps, Min = 10, Max = 100, Step = 5,
        Hint = "How near a barkeep must be to whoever holds the poster.")]
    public int BarkeepRange { get; set; } = 30;

    [Setting("Buy anywhere", SubGroup = Barkeeps, Hint = "On: no barkeep is needed.")]
    public bool BuyAnywhere { get; set; }

    [Setting("Circles on the map", Hint = "On: the map shows a circle around each place you know about.")]
    public bool MapCircles { get; set; } = true;

    /// <summary>The settings as the mod reads them.</summary>
    internal Options ToOptions() => new()
    {
        Location = new Price(LocationPercent, LocationMinimum), Strength = new Price(StrengthPercent, StrengthMinimum),
        Likeness = new Price(LikenessPercent, LikenessMinimum), Rumour = new Price(RumourPercent, RumourMinimum),
        BarkeepRange = BarkeepRange * Options.UnitsPerMetre, BuyAnywhere = BuyAnywhere, MapCircles = MapCircles,
    };
}

/// <summary>A percent of the reward, and the least it costs.</summary>
internal readonly record struct Price(float Percent, int Minimum)
{
    internal int Of(long reward) => Core.Prices.Of(Percent, Minimum, reward);
}

/// <summary>The settings as the mod reads them: one immutable object, replaced whole when a setting changes.</summary>
internal sealed record Options
{
    internal const float UnitsPerMetre = 10;

    /// <summary>The settings now (set at Initialize and on every change).</summary>
    internal static volatile Options Current = new BountyDossiersSettings().ToOptions();

    internal Price Location { get; init; }
    internal Price Strength { get; init; }
    internal Price Likeness { get; init; }
    internal Price Rumour { get; init; }
    /// <summary>In world units.</summary>
    internal float BarkeepRange { get; init; }
    internal bool BuyAnywhere { get; init; }
    internal bool MapCircles { get; init; }

    internal Price Of(Core.Part part) => part switch
    {
        Core.Part.Location => Location,
        Core.Part.Strength => Strength,
        _ => Likeness,
    };

    /// <summary>One line for the log.</summary>
    internal string Describe() => $"prices {Location.Percent}/{Strength.Percent}/{Likeness.Percent}% (least {Location.Minimum}/{Strength.Minimum}/"
        + $"{Likeness.Minimum}), barkeep within {BarkeepRange / UnitsPerMetre} m{(BuyAnywhere ? ", buy anywhere" : "")}";
}
