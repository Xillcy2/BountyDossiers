using System.Numerics;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data.Ui;
using Meitou.Game.Ui;

namespace BountyDossiers.Ui;

/// <summary>
/// The circles on the game's map, added by its official screen controls: it gives the map's exact place and size at every zoom. On the window
/// thread; it only reads what the running world published.
/// </summary>
internal static class MapCircles
{
    /// <summary>The same ring at several sizes: the game has no smaller copies of a picture, so a thin line shrunk a lot would break up.</summary>
    internal static readonly int[] Sizes = [64, 128, 256, 512, 1024];

    internal static string File(int size) => $"BountyDossiersRing{size}.png";

    const float NameHeight = 24;
    static readonly Vector4 s_name = new(1, 0.93f, 0.75f, 1), s_shadow = new(0, 0, 0, 1);

    static string s_folder = "";
    static HashSet<int> s_have = [];

    /// <summary>Finds the pictures. The missing ones' names come back; the others are used for every size.</summary>
    internal static IEnumerable<string> Find(string folder)
    {
        s_folder = folder;
        s_have = [.. Sizes.Where(size => System.IO.File.Exists(Path.Combine(folder, File(size))))];
        return Sizes.Except(s_have).Select(File);
    }

    /// <summary>The smallest picture that need not be stretched, else the largest (0: none).</summary>
    internal static int PictureFor(float pixels, IReadOnlyCollection<int> have) => have.Order().FirstOrDefault(size => size >= pixels, have.DefaultIfEmpty(0).Max());

    internal static void Register(UiRegistration registration)
    {
        string style = registration.RegisterStyle("circle-name", new UiStyle { TextAlign = "HCenter VCenter" });
        registration.AddScreenControls("overview", "MapImage", UiAnchorPlacement.Inside,
            c => c.Map is { } map && Options.Current.MapCircles && DossierSystem.Current is { } system ? Build(map, system.OnMap, system.Hours, style) : null);
    }

    internal static UiNode? Build(UiWorldMapView map, IReadOnlyList<MapCircle> circles, double now, string style)
    {
        if (circles.Count == 0 || map.Image.Width <= 0) return null;

        var shown = MapRule.Pick(circles, c => InView(map, c));
        if (shown.Count == 0) return null;

        // Nothing here takes the pointer: presses, drags and move orders go to the map.
        var root = new UiNode("circles") { Pickable = false };
        foreach (var (c, i) in shown.Select((c, i) => (c, i)))
        {
            var (centre, radius) = OnScreen(map, c);
            if (PictureFor(radius * 2, s_have) is var size and > 0)
                root.Children.Add(new UiNode($"ring{i}", UiNodeKind.Image)
                {
                    Image = Path.Combine(s_folder, File(size)),
                    Placement = At(map, new UiRect(centre.X - radius, centre.Y - radius, radius * 2, radius * 2)),
                });
        }

        // The names over every ring.
        foreach (var (c, i) in shown.Select((c, i) => (c, i)))
        {
            string name = c.Label.Replace("#", "##", StringComparison.Ordinal);   // a # starts a colour
            var box = NameBox(map, c);
            root.Children.Add(Name($"shadow{i}", name, box with { X = box.X + 1, Y = box.Y + 1 }, s_shadow, ""));
            root.Children.Add(Name($"name{i}", name, box, s_name, Words.Ago("Heard", c.Heard, now)));
        }

        return root;

        UiNode Name(string id, string text, UiRect box, Vector4 colour, string tooltip) => new(id, UiNodeKind.Label)
        {
            Text = text, TextColour = colour, TextScale = map.UiScale, Style = style, Tooltip = tooltip, Placement = At(map, box),
        };
    }

    /// <summary>A place on the screen, as a node inside the whole map picture has it.</summary>
    static UiPlacement At(UiWorldMapView map, UiRect r) => new(r.Width, r.Height, r.X - map.Image.X, r.Y - map.Image.Y);

    internal static (Vector2 Centre, float Radius) OnScreen(UiWorldMapView map, MapCircle c)
    {
        var centre = map.WorldToScreen(new Vector2(c.X, c.Z));
        return (centre, map.WorldToScreen(new Vector2(c.X + c.Radius, c.Z)).X - centre.X);
    }

    /// <summary>
    /// The part of the map that can be seen. Zoomed right out, the map is narrower than its view, and the game cuts our controls off at the map's edge.
    /// </summary>
    internal static UiRect Visible(UiWorldMapView map)
    {
        var (v, m) = (map.Viewport, map.Image);
        float x = MathF.Max(v.X, m.X), y = MathF.Max(v.Y, m.Y);
        return new UiRect(x, y, MathF.Max(0, MathF.Min(v.X + v.Width, m.X + m.Width) - x), MathF.Max(0, MathF.Min(v.Y + v.Height, m.Y + m.Height) - y));
    }

    internal static bool InView(UiWorldMapView map, MapCircle c)
    {
        var (centre, radius) = OnScreen(map, c);
        var v = Visible(map);
        var nearest = Vector2.Clamp(centre, new Vector2(v.X, v.Y), new Vector2(v.X + v.Width, v.Y + v.Height));
        return Vector2.DistanceSquared(centre, nearest) < radius * radius;
    }

    /// <summary>
    /// A little wider than the name in the game's font (tools/check_names.py). Much wider, and its tooltip would hide those of the town icons beside it.
    /// </summary>
    internal static float NameWidth(string name) => 14 + name.Sum(ch => ch >= 0x1100 ? 15f : " iIjlt'.,-fr".Contains(ch) ? 5
        : char.IsUpper(ch) || ch is 'm' or 'w' ? 12 : ch >= 0x400 ? 9 : 7);

    /// <summary>
    /// Above the ring, or just inside the view when that is out of it. Always whole: the game centres a cut text in what is left of its box, so a
    /// box over the edge would move the name.
    /// </summary>
    internal static UiRect NameBox(UiWorldMapView map, MapCircle c)
    {
        var (centre, radius) = OnScreen(map, c);
        var v = Visible(map);
        // One pixel is kept for the shadow.
        float height = NameHeight * map.UiScale, width = MathF.Min(NameWidth(c.Label) * map.UiScale, v.Width - 1);
        return new UiRect(MathF.Max(v.X, MathF.Min(centre.X - width / 2, v.X + v.Width - width - 1)),
            MathF.Max(v.Y, MathF.Min(centre.Y - radius - height, v.Y + v.Height - height - 1)), width, height);
    }
}
