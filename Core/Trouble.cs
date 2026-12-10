namespace BountyDossiers.Core;

/// <summary>
/// An error for the log: what kind it was and where it happened, never its message. A message can hold a record id ("the key ... was not present"),
/// which can give away who a poster is about.
/// </summary>
internal static class Trouble
{
    internal static string Of(Exception e)
    {
        var text = new System.Text.StringBuilder();
        for (Exception? at = e; at is not null; at = at.InnerException)
        {
            if (text.Length > 0) text.Append("\n caused by ");
            text.Append(at.GetType().Name);
            if (at.StackTrace is { } trace) text.Append('\n').Append(trace);
        }

        return text.ToString();
    }
}
