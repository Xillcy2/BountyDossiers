namespace BountyDossiers.Core;

/// <summary>A right click on one of our posters while a trade is open (owner's answer A): it opens the poster. Shift and a right click sells it, as dragging does.</summary>
internal static class TradeRule
{
    /// <param name="hooks">Both hooks are in. With one alone the game's own rule stays.</param>
    /// <param name="click">A right click is being handled now, and whether Shift is held for it. Null: something else sells.</param>
    /// <param name="ours">A right click on this poster is ours.</param>
    internal static bool Opens(bool hooks, bool? click, bool ours) => hooks && ours && click == false;
}
