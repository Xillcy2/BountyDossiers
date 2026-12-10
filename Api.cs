using BountyDossiers.Game;

namespace BountyDossiers;

/// <summary>
/// For other mods (Quest Log uses it). Find it by reflection: assembly "BountyDossiers", type "BountyDossiers.Api". It says nothing about where
/// anyone is and lists nobody.
/// </summary>
public static class Api
{
    /// <summary>
    /// Whether the player knows where the person on a wanted poster is, in the world that is running. <paramref name="recordId"/>: their CHARACTER
    /// record. Null: nobody this mod's posters are about, or the mod is not running. Any thread; it never throws.
    /// </summary>
    public static bool? LocationKnown(string recordId) =>
        // Null until a world runs with the mod in it: one that could not start must not make another mod hide anything.
        recordId is not null && DossierSystem.Current is not null ? PosterText.Known(recordId) : null;

    /// <summary>Whether a dossier part for this character was acquired through a successful purchase in the running world.</summary>
    public static bool? DossierPurchased(string recordId) =>
        recordId is not null && DossierSystem.Current is not null ? PosterText.Purchased(recordId) : null;
}
