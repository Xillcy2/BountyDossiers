using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using BountyDossiers.Ui;
using HarmonyLib;
using Meitou.Game.Rendering.Frame;
using Meitou.Game.Rendering.Gpu;
using Meitou.Game.Rendering.Ui;

namespace BountyDossiersTest;

/// <summary>The pictures handed to the interface, read back after a frame, and frame times (M0's measuring tools). Window thread.</summary>
internal static class Pictures
{
    internal const string Ours = "BountyDossiers:figure";

    static readonly ConcurrentDictionary<string, (GpuTexture Texture, long Frame, long Count)> s_given = new(StringComparer.Ordinal);
    internal static volatile bool Wanted;
    internal static volatile string Result = "none", Timing = "none";
    internal static string? SaveDir;
    internal static bool Still, Spin;

    static readonly Stopwatch s_clock = new();
    static readonly List<double> s_times = [];
    static int s_left;
    static long s_studio;
    internal static long Frames;

    internal static MethodBase? GivenTarget() => AccessTools.Method(typeof(UiPainter), "SetTexture");
    internal static MethodBase? FrameTarget() => AccessTools.TypeByName("Meitou.Game.Editor.CharacterEditorHost") is { } t ? AccessTools.Method(t, "SaveStudioShot") : null;
    internal static MethodBase? ClipTarget() => AccessTools.TypeByName("Meitou.Game.Editor.EditorBarScene") is { } t ? AccessTools.Method(t, "EditorClipTime") : null;

    public static void AfterGiven(string name, GpuTexture texture) =>
        s_given[name] = (texture, Frames, s_given.TryGetValue(name, out var was) ? was.Count + 1 : 1);

    /// <summary>The time of NUE's standing pose: one constant while the test holds it still.</summary>
    public static void AfterClip(ref float __result)
    {
        if (Still) __result = 0;
    }

    /// <summary>After the frame's pictures are saved, where the game itself reads textures back.</summary>
    public static void AfterFrame(GpuContext context)
    {
        Frames++;
        if (!Wanted) return;

        Wanted = false;
        try
        {
            var pictures = new Dictionary<string, object>();
            var counts = new SortedDictionary<string, long>(StringComparer.Ordinal);
            foreach (var (name, (texture, given, count)) in s_given)
            {
                bool ours = name.StartsWith(Ours, StringComparison.Ordinal);
                if (!ours && !name.Contains("nue", StringComparison.OrdinalIgnoreCase)) continue;

                counts[name] = count;
                // Only one handed over in THIS frame is surely alive (M0 read a freed one, and its test game crashed).
                if (given < Frames - 1 || ours && !ReferenceEquals(texture, Figure.Picture)) continue;

                byte[] p = context.ReadBack(texture, 4);
                int solid = 0;
                var colours = new HashSet<int>();
                for (int i = 0; i < p.Length; i += 4)
                {
                    if (p[i + 3] <= 127) continue;
                    solid++;
                    colours.Add(p[i] | p[i + 1] << 8 | p[i + 2] << 16);
                }

                string? file = null;
                if (SaveDir is { } dir)
                {
                    file = Path.Combine(dir, name.Replace(':', '_') + ".png");
                    FramebufferCapture.SavePng(context, texture, file, texture.Desc.Width, texture.Desc.Height);
                }

                pictures[name] = new { width = texture.Desc.Width, height = texture.Desc.Height, hash = Convert.ToHexString(SHA256.HashData(p))[..16],
                    solid = Math.Round(400.0 * solid / p.Length, 2), colours = colours.Count, file };
            }

            SaveDir = null;
            Result = JsonSerializer.Serialize(new { frame = Frames, pictures, counts });
        }
        catch (Exception e) { Result = JsonSerializer.Serialize(new { error = e.GetBaseException().Message }); }
    }

    internal static void StartTiming(int frames)
    {
        s_times.Clear();
        (s_left, Timing, s_studio) = (frames, "running", Figure.StudioMade);
        s_clock.Restart();
    }

    internal static void Frame()
    {
        if (Spin) Figure.Turn(2);
        if (s_left <= 0) return;

        s_times.Add(s_clock.Elapsed.TotalMilliseconds);
        s_clock.Restart();
        if (--s_left > 0) return;

        var sorted = s_times.Skip(1).Order().ToList();
        Timing = JsonSerializer.Serialize(new { frames = sorted.Count, median = Math.Round(sorted[sorted.Count / 2], 3),
            p95 = Math.Round(sorted[(int)(sorted.Count * 0.95)], 3), studioMade = Figure.StudioMade - s_studio });
    }
}
