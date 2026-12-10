using System.Globalization;
using System.Numerics;
using System.Reflection;
using HarmonyLib;
using Meitou.Game;

namespace BountyDossiersTest;

/// <summary>Keys and the mouse through the game's own interface methods (never through Windows), and leaving the world. Window thread.</summary>
internal static class Input
{
    static readonly Type? Host = AccessTools.TypeByName("Meitou.Game.GameHost"), Player = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
    static readonly FieldInfo? PlayerField = Host?.GetField("Player", AccessTools.all), NewGame = Host?.GetField("NewGame", AccessTools.all);
    static readonly MethodInfo? Key = Method("UiKey"), Down = Method("MouseDown"), Move = Method("MouseMove"), Up = Method("MouseUp");

    static readonly PropertyInfo? WorldMap = Player?.GetProperty("WorldMap", AccessTools.all);
    static readonly PropertyInfo? Frame = Player?.GetProperty("UiFrame", AccessTools.all);
    static readonly MethodInfo? ScaleAt = AccessTools.Method(WorldMap?.PropertyType, "MapScaleAt");
    static readonly FieldInfo? MapView = AccessTools.Field(WorldMap?.PropertyType, "_mapView");
    static readonly PropertyInfo? Shown = AccessTools.Property(WorldMap?.PropertyType, "ModView");

    static MethodInfo? Method(string name) => Player?.GetMethods(AccessTools.all).SingleOrDefault(m => m.Name == name && m.DeclaringType == Player);

    internal static object? HostNow;

    /// <summary>The open windows, the top one last.</summary>
    internal static string[] Screens = [];

    internal static MethodBase? HostTarget() => BountyDossiers.Ui.Figure.FillTarget();

    public static void AfterFill(object __instance) => HostNow = BountyDossiers.Ui.Figure.HostOf(__instance);

    internal static string? Missing()
    {
        var gone = new List<string>();
        foreach (var (name, member) in new (string, MemberInfo?)[] { ("Player", PlayerField), ("NewGame", NewGame), ("UiKey", Key), ("MouseDown", Down), ("MouseMove", Move),
            ("MouseUp", Up), ("WorldMap", WorldMap), ("MapScaleAt", ScaleAt), ("_mapView", MapView), ("ModView", Shown), ("UiFrame", Frame), ("MainMenuRequested", NewGame?.FieldType.GetField("MainMenuRequested", AccessTools.all)),
            ("NewGameRequested", NewGame?.FieldType.GetField("NewGameRequested", AccessTools.all)) })
            if (member is null) gone.Add(name);
        return gone.Count == 0 ? null : string.Join(", ", gone);
    }

    static object Interface => PlayerField!.GetValue(HostNow ?? throw new InvalidOperationException("no game yet"))!;

    internal static string Press(string key, bool ctrl, bool shift) =>
        $"taken: {Key!.Invoke(Interface, [Enum.Parse(Key.GetParameters()[0].ParameterType, key, ignoreCase: true), ctrl, shift])}";

    internal static string Mouse(string what, string[] a)
    {
        var p = new Vector2(float.Parse(a[0], CultureInfo.InvariantCulture), float.Parse(a[1], CultureInfo.InvariantCulture));
        bool shift = a.Contains("shift");
        object Button() => Enum.Parse(Down!.GetParameters()[0].ParameterType, a.Contains("right") ? "Right" : "Left");
        switch (what)
        {
            case "down": return $"taken: {Down!.Invoke(Interface, [Button(), p, shift, false, false])}";
            case "up": Up!.Invoke(Interface, [Button(), p, shift]); return "up";
            default: Move!.Invoke(Interface, [p]); return "moved";
        }
    }

    /// <summary>Everything on the screen.</summary>
    internal static IReadOnlyList<Meitou.Data.Ui.UiControl> Drawn => (IReadOnlyList<Meitou.Data.Ui.UiControl>)Frame!.GetValue(Interface)!;

    /// <summary>The game's town icons, by town number, and how many of our controls are on the screen (its ui-tree only lists what can be clicked).</summary>
    internal static (List<object> Icons, int Ours) OnMap(IReadOnlyList<Meitou.Data.Ui.UiControl> all) =>
        ([.. all.Where(c => c.Name.StartsWith("map-town-", StringComparison.Ordinal) && int.TryParse(c.Name["map-town-".Length..], out _))
            .Select(c => (object)new { i = int.Parse(c.Name["map-town-".Length..], CultureInfo.InvariantCulture), x = c.Bounds.X + c.Bounds.Width / 2, y = c.Bounds.Y + c.Bounds.Height / 2 })],
         all.Count(c => c.Name.StartsWith("BountyDossiers", StringComparison.Ordinal)));

    /// <summary>Zooms and centres the open map with its own code. Without arguments: how it is now. The answer is as last drawn, so ask again a frame later.</summary>
    internal static string Map(string[] a)
    {
        object map = WorldMap!.GetValue(Interface)!;
        if (Shown!.GetValue(map) is not Meitou.Game.Ui.UiWorldMapView view) return "{\"open\":false}";
        if (a.Length == 3)
        {
            float[] n = [.. a.Select(x => float.Parse(x, CultureInfo.InvariantCulture))];
            var v = view.Viewport;
            ScaleAt!.Invoke(map, [new Vector2(v.X + v.Width / 2, v.Y + v.Height / 2), n[0]]);
            ((Meitou.Game.Ui.UiMapView)MapView!.GetValue(map)!).CentreOn(Meitou.Game.Ui.UiWorldMapView.WorldToMap(new Vector2(n[1], n[2])));
        }

        var (icons, ours) = OnMap(Drawn);
        return System.Text.Json.JsonSerializer.Serialize(new { open = true, icons, ours, view.Level, view.UiScale, image = new[] { view.Image.X, view.Image.Y, view.Image.Width }, view = new[] { view.Viewport.X, view.Viewport.Y, view.Viewport.Width, view.Viewport.Height } });
    }

    /// <summary>To the title (null) or a new game. Only with every folder the test one, and the list of saves replaced.</summary>
    internal static string Leave(string? start)
    {
        if (Guard.Problem(Guard.Now()) is { } problem) return "refused: " + problem;
        if (Harmony.GetPatchInfo(Guard.ScanTarget())?.Prefixes.Any(p => p.PatchMethod.DeclaringType == typeof(Guard)) != true) return "refused: the list of saves is not replaced";

        object launch = NewGame!.GetValue(HostNow ?? throw new InvalidOperationException("no game yet"))!;
        if (start is null) NewGame.FieldType.GetField("MainMenuRequested", AccessTools.all)!.SetValue(launch, true);
        else NewGame.FieldType.GetField("NewGameRequested", AccessTools.all)!.SetValue(launch, start);
        return start ?? "main menu";
    }
}
