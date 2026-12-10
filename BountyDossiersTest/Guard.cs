using System.Collections;
using System.Reflection;
using HarmonyLib;
using Meitou.Content;
using Meitou.Data.Save;
using Meitou.Simulation.Saving;

namespace BountyDossiersTest;

/// <summary>
/// The test game may only use the test folders. The game says nothing when a setting does not reach it, and then uses the owner's folders. So a separate
/// program, started the same way, asks this BEFORE a start: only that can prevent writes. The game asks again once its mods load, but by then
/// it has opened its log and read its settings, and may have written caches: stopping there proves nothing about what was written.
/// </summary>
internal static class Guard
{
    internal const string Base = @"E:\BountyProofTest", Data = Base + @"\meitou", Saves = Data + @"\save", Kenshi = Base + @"\steamapps\common\Kenshi";

    /// <summary>The exit code when a folder is wrong, or the test mod could not start.</summary>
    internal const int Stopped = 87;

    /// <summary>The only Meitou settings a run may have. Others can move caches, shaders or the list of mods.</summary>
    static readonly string[] Allowed = [DataFolder.EnvironmentVariable, "MEITOU_VK_VALIDATION"];

    /// <param name="Work">The working folder: settings, look presets and tutorial progress are kept there.</param>
    /// <param name="Program">The program's folder: its logs, and settings when the working folder has none.</param>
    /// <param name="Settings">The settings file the game reads, and writes back to.</param>
    /// <param name="Other">Meitou settings that are not allowed.</param>
    internal sealed record Folders(string Data, string Saves, string Quick, string Auto, string? Kenshi, string Work, string Program, string Settings, string Other);

    internal static Folders Now()
    {
        string work = Directory.GetCurrentDirectory(), program = AppContext.BaseDirectory;
        string settings = new[] { work, program }.Select(f => Path.Combine(f, "meitou.user.json")).FirstOrDefault(File.Exists) ?? Path.Combine(work, "meitou.user.json");
        var other = Environment.GetEnvironmentVariables().Cast<DictionaryEntry>().Select(e => (string)e.Key)
            .Where(n => n.StartsWith("MEITOU_", StringComparison.OrdinalIgnoreCase) && !Allowed.Contains(n, StringComparer.OrdinalIgnoreCase)).Order(StringComparer.Ordinal);
        return new(DataFolder.Root, QuickSave.DefaultRoot, QuickSave.Folder(), QuickSave.AutosaveFolder(0), GameInstall.Locate()?.Root, work, program, settings, string.Join(", ", other));
    }

    /// <summary>Null when every folder is the test one, and nothing on the way to it is a link. (Mods and game data may be links: only read.)</summary>
    internal static string? Problem(Folders f, string root = Base)
    {
        string At(string path) => root + path[Base.Length..];
        static string Full(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        static bool Same(string? path, string want) => path is not null && Full(path).Equals(want, StringComparison.OrdinalIgnoreCase);
        static bool In(string path, string folder) => Full(path).StartsWith(folder + @"\", StringComparison.OrdinalIgnoreCase);

        if (!Same(f.Data, At(Data))) return $"the data folder is {f.Data}";
        if (!Same(f.Saves, At(Saves))) return $"the save folder is {f.Saves}";
        if (!In(f.Quick, At(Saves))) return $"quicksaves go to {f.Quick}";
        if (!In(f.Auto, At(Saves))) return $"autosaves go to {f.Auto}";
        if (!Same(f.Kenshi, At(Kenshi))) return $"Kenshi is {f.Kenshi ?? "not found"}";
        if (!In(f.Work, root)) return $"the working folder is {f.Work}";
        if (!In(f.Program, root)) return $"the program is in {f.Program}";
        if (!In(f.Settings, root)) return $"the settings file is {f.Settings}";
        if (f.Other.Length > 0) return $"settings that are not allowed: {f.Other}";

        // The game saves its list of mods into Kenshi's data folder, whatever list it was started with, so that folder must not be a link either.
        string data = Path.Combine(At(Kenshi), "data");
        foreach (string path in (string[])[f.Quick, f.Auto, f.Work, f.Program, f.Settings, Path.Combine(f.Data, "cache"), Path.Combine(data, "mods.cfg"), Path.Combine(data, "__mods.list"),
            Path.Combine(At(Kenshi), "_screens")])
            if (Link(path) is { } link) return $"a link on the way to {path}: {link}";
        return null;
    }

    /// <summary>The first part of a path that is a link (a junction or a symbolic link), or null. Parts that do not exist yet are no links.</summary>
    internal static string? Link(string path)
    {
        for (string? at = Path.GetFullPath(path); at is not null; at = Path.GetDirectoryName(at))
        {
            FileSystemInfo part = Directory.Exists(at) ? new DirectoryInfo(at) : new FileInfo(at);
            if (part.Exists ? part.Attributes.HasFlag(FileAttributes.ReparsePoint) : part.LinkTarget is not null) return at;
        }

        return null;
    }

    internal static long Scans;

    internal static MethodBase? ScanTarget() => AccessTools.Method(typeof(SaveCatalog), nameof(SaveCatalog.Scan), [typeof(string), typeof(string[])]);

    /// <summary>The list of saves (title, Continue, load window) never holds the owner's, nor original Kenshi's. A load of a named folder is not a list.</summary>
    public static void BeforeScan(ref string writableRoot, ref string[] readOnlyRoots)
    {
        Scans++;
        (writableRoot, readOnlyRoots) = (Saves, []);
    }

    /// <summary>
    /// Runs the start of the test mod. Whatever goes wrong ends the game: otherwise the game would take the test mod out, guard included, and go on.
    /// </summary>
    internal static void OrStop(Action start, Action<string> stop)
    {
        try { start(); }
        catch (Exception e) { stop(e.ToString()); }
    }

    internal static void Stop(string why)
    {
        Console.WriteLine($"BountyDossiersTest: STOPPED: {why}");
        Console.Out.Flush();
        Environment.Exit(Stopped);
    }
}
