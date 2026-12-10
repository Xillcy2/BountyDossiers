namespace BountyDossiers.Core;

/// <summary>What the window does this frame.</summary>
internal enum WindowStep
{
    None,
    /// <summary>Show this opening.</summary>
    Open,
    /// <summary>Nothing is open in the mod any more: close the window.</summary>
    Close,
    /// <summary>The player closed the window (the X, or the game's own Esc, which tell nobody): close the poster in the mod.</summary>
    Tell,
}

/// <summary>
/// Keeps the window and the open poster together. Openings are numbered once per session, so one of another world (a load, a new game, the title) is
/// never the one shown.
/// </summary>
internal static class WindowRule
{
    /// <param name="view">The opening the running world has open (0: none).</param>
    /// <param name="shown">The opening the window was last opened for (0: none).</param>
    /// <param name="told">The opening whose closing was already told.</param>
    /// <param name="open">The window is open.</param>
    internal static WindowStep Next(long view, long shown, long told, bool open)
    {
        if (view == 0) return open ? WindowStep.Close : WindowStep.None;
        if (view != shown) return view == told ? WindowStep.None : WindowStep.Open;
        return open || view == told ? WindowStep.None : WindowStep.Tell;
    }
}
