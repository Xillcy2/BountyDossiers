namespace BountyDossiers.Core;

/// <summary>The size and the turn of the figure's picture.</summary>
internal static class FigureRule
{
    /// <summary>The blurred picture, whatever the window's size: a bigger window must not make it clearer (owner's answer B).</summary>
    internal const int BlurWidth = 30, BlurHeight = 45;

    const int Least = 60, Most = 1200;

    /// <summary>How the figure first stands, turned a little.</summary>
    internal const float StartYaw = 0.25f;

    /// <summary>The picture's size for a stage, shown <paramref name="width"/> pixels wide (2 by 3).</summary>
    internal static (int Width, int Height) Size(FigureStage stage, float width)
    {
        if (stage == FigureStage.Blurred) return (BlurWidth, BlurHeight);

        int w = (int)Math.Clamp(float.IsFinite(width) ? MathF.Round(width / 2) * 2 : Least, Least, Most);
        return (w, w * 3 / 2);
    }

    /// <summary>Only the full figure turns: turning the others would show more of the shape than is known.</summary>
    internal static float Yaw(FigureStage stage, float turned) => stage == FigureStage.Full ? turned : StartYaw;

    /// <summary>
    /// The game uses a window's last layout again for up to 50 ms (Meitou 0.25.0, <c>UiReuseSeconds</c>), even while paused. So a window that was not
    /// laid out for this long (milliseconds) is gone, and a picture a layout may still name is kept this long after it was replaced.
    /// </summary>
    internal const long Reused = 50, Gone = 500, Keep = 1000;

    internal static bool IsGone(long asked, long now) => now - asked > Gone;

    internal static bool CanFree(long replaced, long now) => now - replaced > Keep;

    /// <summary>Broken after this many failed draws one after another. One that fails once (a model being loaded, say) is tried again.</summary>
    internal const int MostFailures = 5;

    /// <summary>After a failure, the next try waits this long (milliseconds), so a short problem cannot use them all up in a few frames.</summary>
    internal const long Retry = 2000;

    internal static bool CanTry(int failed, long failedAt, long now) => failed < MostFailures && (failed == 0 || now - failedAt >= Retry);

    /// <summary>Whether to draw now. Asked while drawing: the frame call stops in the character editor and at the title, so it can block nothing there.</summary>
    internal static bool Draws(bool supported, bool canTry, bool editor, bool wanted, long asked, long now) =>
        supported && canTry && !editor && wanted && !IsGone(asked, now);
}
