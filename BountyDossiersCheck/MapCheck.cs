using System.Numerics;
using System.Reflection;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using BountyDossiers.Ui;
using Meitou.Data.Gameplay;
using Meitou.Data.Ui;
using Meitou.Game.Host;
using Meitou.Game.Ui;
using Meitou.Simulation;
using Meitou.Simulation.Player;
using Meitou.Simulation.Population;

namespace BountyDossiersCheck;

/// <summary>
/// Step 5 of M3 (plan-m3.md): the circles in the game's own map window, opened without a game. Its own code lays out the window, moves and zooms the map,
/// places the town icons and adds our controls. Every circle is measured against two of those icons, never against our own formula.
/// </summary>
static class MapCheck
{
    const float Pixel = 1;

    sealed class Window
    {
        internal readonly object Ui, Map, Screens;
        internal readonly UiHost Host;
        readonly MethodInfo _arrange;
        readonly Delegate _bind, _add;
        internal readonly WorldSession Session;
        internal readonly int W, H;
        internal readonly float Scale;

        internal Window(PopulationData data, UiMode mode, int w, int h, float scale, string gui)
        {
            (W, H, Scale) = (w, h, scale);
            Session = new WorldSession(Vector3.Zero, (-5000, -5000, 5000, 5000), (_, _) => 0, systems: []);
            for (int i = 0; i < data.Sites.Count; i++) Session.World.Player.Know(i, TownKnowledge.Discovered | TownKnowledge.Explored);
            Session.World.RunTick();
            var type = typeof(WorldSession).Assembly.GetType("Meitou.Game.PlayerInterface")!;
            Func<float, float, float> ground = (_, _) => 0;
            Func<CharacterSnapshot, Vector3> where = c => c.Position;
            Ui = Activator.CreateInstance(type, Lab.Any, null, [Session, ground, where], null)!;
            Set("Width", w);
            Set("Height", h);
            Set("InterfaceScale", scale);
            var files = Directory.EnumerateFiles(gui, "*", SearchOption.AllDirectories).GroupBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key!, g => g.First(), StringComparer.OrdinalIgnoreCase);
            Func<string, string?> resolve = n => files.GetValueOrDefault(Path.GetFileName(n));
            type.GetMethod("LoadUi", Lab.Any)!.Invoke(Ui, [mode, resolve]);
            Map = Get("WorldMap");
            Func<IReadOnlyList<TownSite>> towns = () => data.Sites;
            Map.GetType().GetProperty("MapTowns", Lab.Any)!.SetValue(Map, towns);
            Screens = Get("FaithfulScreens");
            Host = (UiHost)type.GetField("_uiHost", Lab.Any)!.GetValue(Ui)!;
            _arrange = Screens.GetType().GetMethods(Lab.Any).Single(m => m.Name == "Arrange" && m.GetParameters().Length == 4);
            object router = Get("ScreenRouter");
            Delegate Of(string name, int parameter) => Delegate.CreateDelegate(_arrange.GetParameters()[parameter].ParameterType, router, router.GetType().GetMethod(name, Lab.Any)!);
            (_bind, _add) = (Of("BindFaithfulScreen", 2), Of("AddFaithfulContent", 3));
            Call(Screens, "Open", "overview");
            Call(Screens, "SetTab", "overview", "TabsMain", 0);
            Arrange();
        }

        internal object Get(string name) => Ui.GetType().GetProperty(name, Lab.Any)?.GetValue(Ui) ?? Ui.GetType().GetField(name, Lab.Any)!.GetValue(Ui)!;

        internal void Set(string name, object value)
        {
            if (Ui.GetType().GetProperty(name, Lab.Any) is { } p) p.SetValue(Ui, value);
            else Ui.GetType().GetField(name, Lab.Any)!.SetValue(Ui, value);
        }

        internal static object? Call(object on, string name, params object[] args) =>
            on.GetType().GetMethods(Lab.Any).First(m => m.Name == name && m.GetParameters().Length == args.Length).Invoke(on, args);

        internal IReadOnlyList<UiControl> Arrange()
        {
            Screens.GetType().GetProperty("WindowScale", Lab.Any)?.SetValue(Screens, Scale);
            var frames = (IEnumerable<MyGuiScreenFrame>)_arrange.Invoke(Screens, [W, H, _bind, _add])!;
            return frames.Single(f => f.Id == "overview").Controls;
        }

        internal UiWorldMapView? View => (UiWorldMapView?)Map.GetType().GetProperty("ModView", Lab.Any)!.GetValue(Map);

        /// <summary>The game's own zoom, as the wheel and buttons do it: pixels on the screen for one of the map's 4096.</summary>
        internal void Zoom(float scale, Vector2 about)
        {
            Call(Map, "MapScaleAt", about, scale);
            Arrange();
        }

        internal void CentreOn(Vector2 world)
        {
            Call(Map.GetType().GetField("_mapView", Lab.Any)!.GetValue(Map)!, "CentreOn", UiWorldMapView.WorldToMap(world));
            Arrange();
        }
    }

    sealed class Extension : IUiExtension
    {
        public string Id => "BountyDossiers.window";
        public void Register(UiRegistration registration) => MapCircles.Register(registration);
    }

    sealed class Crowd(int count) : IUiExtension
    {
        public string Id => "another.mod";

        public void Register(UiRegistration registration) => registration.AddScreenControls("overview", "MapImage", UiAnchorPlacement.Inside, c =>
        {
            if (c.Map is null) return null;
            var root = new UiNode("crowd") { Pickable = false };
            for (int i = 1; i < count; i++) root.Children.Add(new UiNode("x" + i, UiNodeKind.Label) { Text = "x", Placement = new UiPlacement(5, 5, 100, 100) });
            return root;
        });
    }

    /// <summary>The running world's circles, as the game's thread publishes them.</summary>
    static void Show(Lab.Bench b, params MapCircle[] circles)
    {
        DossierSystem.Current = b.Mod;
        b.Mod!.OnMap = circles;
    }

    static Vector2 Middle(UiRect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
    static List<UiControl> Rings(IEnumerable<UiControl> all) => [.. all.Where(c => c.Name.Contains("BountyDossiers") && c.Name.Contains("/ring"))];
    static List<UiControl> Names(IEnumerable<UiControl> all) => [.. all.Where(c => c.Name.Contains("BountyDossiers") && c.Name.Contains("/name"))];

    /// <summary>
    /// How far a ring is from where it must be, in pixels, by the game's own icons of two towns: the furthest apart that are in view. Null: there are not two.
    /// </summary>
    static (float Centre, float Width, string Towns)? Measure(PopulationData data, IReadOnlyList<UiControl> all, UiControl ring, MapCircle c)
    {
        var icons = new List<(string Name, Vector2 World, Vector2 Screen)>();
        for (int i = 0; i < data.Sites.Count; i++)
            if (all.FirstOrDefault(x => x.Name == "map-town-" + i) is { } icon)
                icons.Add((data.Sites[i].Town.Name, new Vector2(data.Sites[i].Position.X, data.Sites[i].Position.Z), Middle(icon.Bounds)));
        var pair = (from a in icons from b in icons let d = MathF.Min(MathF.Abs(a.World.X - b.World.X), MathF.Abs(a.World.Y - b.World.Y)) where d > 0 orderby d descending select (a, b)).FirstOrDefault();
        if (pair.a.Name is null || Vector2.Distance(pair.a.Screen, pair.b.Screen) < 40) return null;

        var scale = (pair.b.Screen - pair.a.Screen) / (pair.b.World - pair.a.World);
        var centre = pair.a.Screen + (new Vector2(c.X, c.Z) - pair.a.World) * scale;
        float wide = MathF.Abs(c.Radius * 2 * scale.X), high = MathF.Abs(c.Radius * 2 * scale.Y);
        return (Vector2.Distance(Middle(ring.Bounds), centre), MathF.Max(MathF.Abs(ring.Bounds.Width - wide), MathF.Abs(ring.Bounds.Height - high)), $"{pair.a.Name} and {pair.b.Name}");
    }

    internal static void Run(string art)
    {
        Lab.Setup(seen: false);
        using var b = Lab.MakeWorld(null, 701, mod: true);
        var data = b.Data;
        string gui = Path.Combine(Lab.Install.DataDirectory, "gui");
        Say.Check(!MapCircles.Find(art).Any(), "12.0 every ring picture is there");
        var normal = Options.Current;
        // Beside a town, as a rumour is.
        var town = data.Sites.Where(t => t.Town.Type == TownType.Town).OrderBy(t => new Vector2(t.Position.X, t.Position.Z).Length()).First();
        var at = new Vector2(town.Position.X, town.Position.Z);
        var circle = new MapCircle("a", "Someone", 10, at.X + 4000, at.Y - 3000, Circles.Radius, false);

        int measured = 0, wrong = 0;
        float worst = 0;
        var levels = new HashSet<string>();
        var notMeasured = new List<string>();
        foreach (var mode in Enum.GetValues<UiMode>())
            foreach (var (w, h) in new[] { (1280, 720), (1920, 1080), (3840, 2160) })
                foreach (float scale in (float[])[0.5f, 1, 2])
                {
                    Window window;
                    try { window = new Window(data, mode, w, h, scale, gui); }
                    catch (Exception e) { Say.Check(false, $"12.1 INVALID: {mode} {w}x{h} at {scale * 100:0}%: {e.GetBaseException()}"); return; }
                    using var session = window.Session;
                    using var registered = window.Host.Register(new Extension());
                    Show(b, circle);
                    float ui = h / 1080f * scale;
                    string where = $"{mode} {w}x{h} at {scale * 100:0}%";
                    // The least, the most, each side of both changes, and between.
                    foreach (float s in (float[])[0, 0.39f * ui, 0.41f * ui, 0.55f * ui, 0.74f * ui, 0.76f * ui, 1.1f * ui, 99])
                        foreach (var move in (Vector2[])[Vector2.Zero, new(6000, -4000)])
                        {
                            window.Arrange();
                            if (window.View is not { } before) { Say.Check(false, $"12.1 INVALID: {where}: no map"); return; }
                            window.Zoom(0, Middle(before.Viewport));
                            window.CentreOn(at + move);
                            window.Zoom(s, Middle(before.Viewport));
                            window.CentreOn(at + move);
                            var all = window.Arrange();
                            var view = window.View!;
                            levels.Add($"{where}: {view.Level}");
                            var rings = Rings(all);
                            if (rings.Count != 1) { wrong++; Console.WriteLine($"  {where}, zoom {s}: {rings.Count} rings"); continue; }
                            if (Measure(data, all, rings[0], circle) is not { } m) { notMeasured.Add($"{where}, level {view.Level}, map {view.Image.Width:0} wide"); continue; }
                            measured++;
                            worst = MathF.Max(worst, MathF.Max(m.Centre, m.Width));
                            if (m.Centre > Pixel || m.Width > Pixel || rings[0].Clip is not { } clip || clip.X < view.Viewport.X - 0.1f || clip.X + clip.Width > view.Viewport.X + view.Viewport.Width + 0.1f)
                            { wrong++; Console.WriteLine($"  {where}, zoom {s} ({m.Towns}): centre off by {m.Centre:F2}, size by {m.Width:F2}, clip {rings[0].Clip}"); }
                            if (w == 1920 && scale == 1 && mode == UiMode.Faithful && move == Vector2.Zero)
                                Console.WriteLine($"  {where}: level {view.Level}, map {view.Image.Width:0} wide in a view of {view.Viewport.Width:0}x{view.Viewport.Height:0}, ring {rings[0].Bounds.Width:0.0} wide, by {m.Towns}: centre off by {m.Centre:F3}, size by {m.Width:F3}");
                        }
                }

        foreach (string line in notMeasured.Distinct()) Console.WriteLine($"  (written down) not measured, no two town icons far enough apart in view: {line}");
        var missing = (from mode in Enum.GetValues<UiMode>() from size in new[] { "1280x720", "1920x1080", "3840x2160" } from scale in new[] { 50, 100, 200 } from level in new[] { 0, 1, 2 }
                       let name = $"{mode} {size} at {scale}%: {level}" where !levels.Contains(name) select name).ToList();
        foreach (string line in missing) Console.WriteLine($"  (written down) this zoom level is never reached: {line}");
        Say.Check(measured >= 150 && wrong == 0, $"12.1 {measured} circles measured against the game's own town icons: {wrong} wrong, the worst off by {worst:F3} pixels (limit {Pixel}); {notMeasured.Count} could not be measured");

        // From here on: 1080p.
        var view1 = new Window(data, UiMode.Faithful, 1920, 1080, 1, gui);
        using var disposed = view1.Session;
        var mine = view1.Host.Register(new Extension());
        Show(b, circle);
        var ring = Rings(view1.Arrange()).Single();
        var shown = view1.Arrange();
        // Controls: a wrong radius, centre and zoom are each caught by the same measurement.
        bool Caught(MapCircle really) => Measure(data, shown, ring, really) is { } m && (m.Centre > Pixel || m.Width > Pixel);
        Say.Check(Measure(data, shown, ring, circle) is { Centre: <= Pixel, Width: <= Pixel } && Caught(circle with { Radius = Circles.Radius * 1.05f }) && Caught(circle with { X = circle.X + 1500 }) && Caught(circle with { Z = circle.Z - 1500 }),
            "12.2 controls: a radius 5% off and a centre 150 m off, either way, are caught");
        view1.Zoom(0.6f, Middle(view1.View!.Viewport));
        view1.CentreOn(at);
        Say.Check(Measure(data, view1.Arrange(), ring, circle) is { Width: > Pixel }, "12.2 control: a ring left at the last zoom's size is caught");

        // Names: whole and in view at all four edges, and above the ring when there is room.
        var v = view1.View!.Viewport;
        int cut = 0, edges = 0;
        foreach (bool whole in (bool[])[false, true])
        {
            // Zoomed right out, the map is narrower than its view, and the game cuts everything off at the MAP's edge.
            view1.Zoom(whole ? 0 : 0.6f, Middle(v));
            view1.CentreOn(whole ? Vector2.Zero : at);
            var image = view1.View!.Image;
            if (whole && image.Width >= v.Width - 20) { Say.Check(false, "12.3 INVALID: the whole map has no margins here"); return; }
            float x0 = MathF.Max(v.X, image.X), y0 = MathF.Max(v.Y, image.Y), x1 = MathF.Min(v.X + v.Width, image.X + image.Width), y1 = MathF.Min(v.Y + v.Height, image.Y + image.Height);
            var area = new UiRect(x0, y0, x1 - x0, y1 - y0);
        foreach (var (dx, dy, edge) in new[] { (-1f, 0f, "left"), (1f, 0f, "right"), (0f, -1f, "top"), (0f, 1f, "bottom") })
            foreach (string name in (string[])["Al", "The Person With The Longest Name Of All Of Them"])
            {
                // The ring's centre just inside the edge of what can be seen of the map.
                var world = view1.View!.ScreenToWorld(Middle(area) + new Vector2(dx * (area.Width / 2 - 2), dy * (area.Height / 2 - 2)));
                Show(b, circle with { X = world.X, Z = world.Y, Name = name, Several = true });
                var all = view1.Arrange();
                var label = Names(all).SingleOrDefault();
                edges++;
                if (label is null || label.Caption != name + "?" || label.Bounds != MapCircles.NameBox(view1.View!, DossierSystem.Current!.OnMap[0]) && MathF.Abs(label.Bounds.Width - MapCircles.NameBox(view1.View!, DossierSystem.Current!.OnMap[0]).Width) > 0.1f
                    || label.Bounds.X < area.X - 0.1f || label.Bounds.Y < area.Y - 0.1f || label.Bounds.X + label.Bounds.Width > area.X + area.Width + 0.1f || label.Bounds.Y + label.Bounds.Height > area.Y + area.Height + 0.1f || label.Bounds.Width < 30)
                { cut++; Console.WriteLine($"  {(whole ? "whole map" : "zoomed in")}, {edge}, {name}: {label?.Bounds} '{label?.Caption}' in {area}"); }
            }
        }

        Say.Check(edges == 16 && cut == 0, $"12.3 names at all four edges, zoomed in and with the whole map: {cut} of {edges} cut off or moved out of view");
        view1.Zoom(0.6f, Middle(v));
        Show(b, circle with { Name = "#1 Fan" });
        view1.CentreOn(new Vector2(circle.X, circle.Z));
        var top = view1.Arrange();
        Say.Check(Names(top).Single() is { Caption: "##1 Fan" }, "12.3 a # in a name is doubled, so it starts no colour");

        // Clicks, drags and the game's own tooltips go through; the name has its own tooltip.
        Show(b, circle);
        top = view1.Arrange();
        var over = Rings(top).Single().Bounds;
        int blocked = 0, points = 0;
        for (float x = 0.1f; x < 1; x += 0.2f)
            for (float y = 0.1f; y < 1; y += 0.2f)
            {
                var p = new Vector2(over.X + over.Width * x, over.Y + over.Height * y);
                if (!v.Contains(p.X, p.Y)) continue;
                points++;
                if (Hit(top, p) is not { } hit || hit.Name.Contains("BountyDossiers")) blocked++;
            }

        var ours = top.Where(c => c.Name.Contains("BountyDossiers")).ToList();
        Say.Check(points >= 5 && blocked == 0 && ours.Count >= 4 && ours.All(c => c.Pickable == false && c.Action.Length == 0), $"12.4 presses go to the map at all {points} points over a ring ({blocked} blocked)");
        var carriers = ours.Where(c => c.Properties.Keys.Any(k => k.Contains("ooltip", StringComparison.Ordinal)) || c.Properties.Values.Any(x => x.StartsWith("Heard", StringComparison.Ordinal))).ToList();
        Say.Check(carriers.Count == 1 && carriers[0].Name.Contains("/name") && carriers[0].Properties.Values.Any(x => x.StartsWith("Heard", StringComparison.Ordinal)), $"12.4 only the name has a tooltip ({string.Join(", ", carriers.Select(c => c.Name))})");
        // The game's own choice of tooltip: ours on the name, and not 15 pixels beside its letters ("Someone" is 55 wide in the game's font).
        var nameBox = Names(top).Single().Bounds;
        bool Ours(Vector2 p)
        {
            view1.Set("Mouse", p);
            return Window.Call(view1.Get("TooltipRuntime"), "TooltipTarget", top) is UiControl target && target.Name.Contains("BountyDossiers");
        }

        Vector2 on0 = Middle(nameBox), side = new(55 / 2f + 15, 0);
        Say.Check(Ours(on0) && Ours(on0 + new Vector2(20, 0)) && !Ours(on0 + side) && !Ours(on0 - side),
            $"12.4 the game picks our tooltip on the name ({Ours(on0)}), but not beside it ({Ours(on0 + side)}, {Ours(on0 - side)})");
        foreach (string known in Lab.Catalog.Names.Values.Concat(["Щука Жестокий", "The Person With The Longest Name Of All Of Them?"]).Distinct().Order(StringComparer.Ordinal))
            Console.WriteLine($"NAME|{MapCircles.NameWidth(known).ToString(System.Globalization.CultureInfo.InvariantCulture)}|{known}");
        var (icons, onScreen) = BountyDossiersTest.Input.OnMap(top);
        Say.Check(icons.Count > 0 && icons.Count == Enumerable.Range(0, data.Sites.Count).Count(i => top.Any(c => c.Name == "map-town-" + i)) && onScreen == ours.Count,
            $"12.10 the live run's tool reads the same {icons.Count} town icons, and {onScreen} controls of ours");
        var imageBefore = view1.View!.Image;
        bool down = (bool)Window.Call(view1.Map, "MapPointerDown", Middle(over), Enum.Parse(view1.Map.GetType().GetMethod("MapPointerDown", Lab.Any)!.GetParameters()[1].ParameterType, "Left"))!;
        Window.Call(view1.Map, "MapPointerMove", Middle(over) + new Vector2(30, 20));
        view1.Arrange();
        Say.Check(down && view1.View!.Image != imageBefore, $"12.4 dragging from inside a ring moves the map ({imageBefore.X:0},{imageBefore.Y:0} to {view1.View!.Image.X:0},{view1.View.Image.Y:0})");

        // The setting, another tab, no circles.
        Options.Current = normal with { MapCircles = false };
        int off = Rings(view1.Arrange()).Count;
        Options.Current = normal;
        int on = Rings(view1.Arrange()).Count;
        Window.Call(view1.Screens, "SetTab", "overview", "TabsMain", 1);
        view1.Arrange();
        int otherTab = view1.Arrange().Count(c => c.Name.Contains("BountyDossiers"));
        Window.Call(view1.Screens, "SetTab", "overview", "TabsMain", 0);
        Show(b);
        int none = view1.Arrange().Count(c => c.Name.Contains("BountyDossiers"));
        Say.Check((off, on, otherTab, none) == (0, 1, 0, 0), $"12.5 setting off {off}, on again {on}, on another tab {otherTab}, nothing known {none}");

        // Many: the newest 40 in view, the newest on top; zoomed in, the rest show.
        view1.Zoom(0, Middle(v));
        var many = Enumerable.Range(0, 90).Select(i => new MapCircle($"t{i:D2}", $"P{i}", i, (i % 10 - 4.5f) * 24000, (i / 10 - 4) * 24000, Circles.Radius, false)).ToArray();
        Show(b, many);
        var names = Names(view1.Arrange()).Select(c => c.Caption).ToList();
        Say.Check(names.Count == MapRule.Most && names[^1] == "P89" && names[0] == "P50" && Rings(view1.Arrange()).Count == MapRule.Most, $"12.6 {many.Length} known, all in view: {names.Count} show, {names.FirstOrDefault()} to {names.LastOrDefault()}");
        view1.Zoom(0.5f, Middle(v));
        view1.CentreOn(new Vector2(many[0].X, many[0].Z));
        Say.Check(Names(view1.Arrange()).Any(c => c.Caption == "P0"), "12.6 zoomed in on the oldest: it shows");
        view1.Zoom(0, Middle(v));
        var errors = new List<string>();
        view1.Host.Diagnostic += d => errors.Add($"{d.Extension} {d.Operation}");
        mine.Dispose();
        using (view1.Host.Register(new Crowd(200)))
        using (view1.Host.Register(new Extension()))
        {
            var crowded = view1.Arrange();
            int total = crowded.Count(c => c.Name.StartsWith("another.mod", StringComparison.Ordinal) || c.Name.StartsWith("BountyDossiers", StringComparison.Ordinal));
            Say.Check(total == 256 && Rings(crowded).Count == MapRule.Most && Names(crowded).Count < MapRule.Most && errors.Count == 1 && errors[0].Contains("past the limit"),
                $"12.7 beside another mod's 200: {total} controls, {Rings(crowded).Count} rings and {Names(crowded).Count} names; the game says so {errors.Count} time(s) and carries on");
        }

        Options.Current = normal;
        Say.Check((MapCircles.PictureFor(40, MapCircles.Sizes), MapCircles.PictureFor(64, MapCircles.Sizes), MapCircles.PictureFor(65, MapCircles.Sizes), MapCircles.PictureFor(3000, MapCircles.Sizes), MapCircles.PictureFor(100, [512]), MapCircles.PictureFor(100, []))
            == (64, 64, 128, 1024, 512, 0), "12.8 the ring picture for each size, also with some or all missing");
    }

    static UiControl? Hit(IReadOnlyList<UiControl> controls, Vector2 p) =>
        (UiControl?)typeof(MyGuiPresentation).GetMethods(Lab.Any).First(m => m.Name == "HitTest" && m.GetParameters().Length == 3).Invoke(null, [controls, p.X, p.Y]);
}
