using System.Globalization;
using System.Text;
using BountyDossiers.Core;

namespace BountyDossiers.Ui;

/// <summary>
/// Where everything in the window is, in pixels at 1080p and 100% interface scale. Every place is a share of the window, so it keeps its shape at
/// every size. What is known never moves anything: each part has one fixed place.
/// </summary>
internal static class PosterLayout
{
    /// <summary>The window, and the game's own frame round the inside of it (Kenshi_WindowCX: a 38 pixel bar and 3 pixels all round).</summary>
    internal const float Width = 900, Height = 684, InsideWidth = 894, InsideHeight = 640;

    internal const string Root = "BdRoot", Picture = "BdPicture", Figure = "BdFigure", Buy = "BdBuy", Update = "BdUpdate", Glow = "BdGlow", Rumour = "BdRumour";

    internal const string Details = "BdDetails", DossierTab = "BdDossierTab", PosterTab = "BdPosterTab", PosterText = "BdText";

    /// <summary>The pictures the mod ships, found by file name in its folder.</summary>
    internal const string Backdrop = "BountyDossiersBackdrop.png", Smudge = "BountyDossiersSmudge.png", Stamp = "BountyDossiersStamp.png",
        White = "BountyDossiersWhite.png";
    internal static string StateFile(StateStamp stamp) => $"BountyDossiersStamp{stamp}.png";
    internal static readonly string[] Art = [Backdrop, Smudge, Stamp, White, .. Enum.GetValues<StateStamp>().Where(s => s != StateStamp.None).Select(StateFile)];

    /// <summary>The picture is 2 by 3, as M0 drew it.</summary>
    internal const float PictureWidth = 300, PictureHeight = 450;

    const string Light = "0.88 0.84 0.74", Quiet = "0.67 0.62 0.52", Gold = "0.91 0.74 0.40";

    internal static (string Name, Part Part, float Y, float Height)[] Boxes { get; } =
        [("BdPlace", Part.Location, 58, 110), ("BdFight", Part.Strength, 174, 208), ("BdLooks", Part.Likeness, 388, 118)];

    /// <summary>
    /// The window's size on this screen, smaller when the screen is too small for it (the game keeps 24 pixels free). The game's frame keeps its size
    /// then, so it is the inside that shrinks and keeps its shape.
    /// </summary>
    internal static (float Width, float Height) Size(float screenWidth, float screenHeight, float scale)
    {
        scale = MathF.Max(0.1f, scale);
        float side = (Width - InsideWidth) * scale, bar = (Height - InsideHeight) * scale;
        float fit = MathF.Min(1, MathF.Min((screenWidth - 24 - side) / (InsideWidth * scale), (screenHeight - 24 - bar) / (InsideHeight * scale)));
        return (MathF.Floor(InsideWidth * scale * fit + side), MathF.Floor(InsideHeight * scale * fit + bar));
    }

    internal static string Xml()
    {
        var x = new StringBuilder();
        x.Append("<MyGUI type=\"Layout\" version=\"3.2.0\">\n")
            .Append(F($"<Widget type=\"Window\" skin=\"Kenshi_WindowCX\" position=\"0 0 {Width} {Height}\" layer=\"Window\" name=\"{Root}\">\n"));

        const float tabHeight = 30;
        float topOffset = 0;
        Open("Widget", "PanelEmpty", Details, 0, 0, InsideWidth, InsideHeight);
        Set("NeedMouse", "false");
        topOffset = tabHeight;

        // The left side: what they are worth, the picture and how much is known.
        Text("BdRewardLabel", 12, 8, 70, 24, Quiet);
        Text("BdReward", 82, 8, 230, 24, Light, "Right VCenter");
        Text("BdDeadLabel", 12, 32, 130, 24, Quiet);
        Text("BdDead", 142, 32, 170, 24, Light, "Right VCenter");
        Open("Widget", "PanelEmpty", Picture, 12, 62, PictureWidth, PictureHeight);
        x.Append("</Widget>\n");
        Image("BdBackdrop", 12, 62, PictureWidth, PictureHeight);
        Image(Figure, 12, 62, PictureWidth, PictureHeight);
        Text("BdNoFigure", 22, 150, 280, 60, "0.20 0.14 0.08", "Center", wrap: true);
        Image("BdState", 34, 232, 256, 117);
        Image("BdStamp", 48, 408, 228, 78);
        Text("BdDossier", 12, 518, 84, 24, Gold, font: "Kenshi_PaintedTextFont_Medium");
        for (int i = 1; i <= 3; i++) Image("BdBar" + i, 72 + 34 * i, 525, 28, 10);
        Text("BdCount", 242, 518, 70, 24, Light, "Right VCenter");
        Text("BdNotice", 12, 548, 300, 60, Gold, "Left Top", wrap: true);

        // The right side: who pays, the three parts, and the purchase controls.
        Text("BdPayers", 328, 8, 554, 46, Light, "Left Top", wrap: true);
        foreach (var (name, part, y, height) in Boxes)
        {
            Open("Widget", "Kenshi_GenericTextBoxSkin", name, 328, y, 554, height);
            x.Append("</Widget>\n");
            Text(name + "Title", 342, y + (part == Part.Location ? 3 : 6), part == Part.Likeness ? 150 : 300, 24, Gold, font: "Kenshi_PaintedTextFont_Medium");
            var smudges = Words.Smudges(part);
            for (int i = 0; i < smudges.Count; i++) Image(name + "Smudge" + i, 342, y + 34 + 24 * i, 526 * smudges[i], 22);
        }

        // Three lines need 62 or more here (measured in the game: its text box has a margin inside). The box is light there, so the reason is too.
        Button(Rumour, 668, 61, 200, 24);
        Scroll("BdPlaceText", 342, 85, 526, 64);
        Text("BdRumourReason", 542, 149, 326, 19, Light, "Right VCenter");
        for (int i = 0; i < Fighters.Names.Length; i++)
        {
            float left = 342 + 270 * (i / 3), top = 206 + 23 * (i % 3);
            Text("BdStat" + i, left, top, 150, 22, Quiet);
            Text("BdStatValue" + i, left + 150, top, 100, 22, Light, "Right VCenter");
        }

        Scroll("BdFightText", 342, 278, 526, 98);
        Scroll("BdLooksText", 342, 420, 526, 80);
        Text("BdUpdateReason", 492, 393, 200, 26, Quiet, "Right VCenter");
        Image(Glow, 697, 390, 174, 30);
        Button(Update, 700, 393, 168, 24);
        topOffset = 0;
        Text("BdNext", 332, 578, 250, 24, Light);
        Text("BdReason", 332, 602, 260, 36, Quiet, "Left Top", wrap: true);
        Button(Buy, 598, 586, 284, 42);
        x.Append("</Widget>\n");

        Scroll(PosterText, 24, 56, 846, 566);
        Button(DossierTab, 12, 6, 114, 26);
        Button(PosterTab, 132, 6, 114, 26);
        return x.Append("</Widget>\n</MyGUI>\n").ToString();

        static string F(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);

        void Open(string type, string skin, string name, float left, float top, float width, float height) =>
            x.Append(F($"<Widget type=\"{type}\" skin=\"{skin}\" position_real=\"{left / InsideWidth:0.######} {(top + topOffset) / InsideHeight:0.######} {width / InsideWidth:0.######} {height / InsideHeight:0.######}\" name=\"{name}\">\n"));

        void Set(string key, string value) => x.Append($"<Property key=\"{key}\" value=\"{value}\"/>\n");

        void Text(string name, float left, float top, float width, float height, string colour, string align = "Left VCenter",
            string font = "Kenshi_StandardFont_Medium", bool wrap = false)
        {
            Open("TextBox", "Kenshi_TextboxStandardText", name, left, top, width, height);
            Set("FontName", font);
            Set("TextColour", colour);
            Set("TextAlign", align);
            Set("NeedMouse", "false");
            if (wrap) Set("WordWrap", "true");
            x.Append("</Widget>\n");
        }

        void Image(string name, float left, float top, float width, float height)
        {
            Open("ImageBox", "ImageBox", name, left, top, width, height);
            Set("NeedMouse", "false");
            x.Append("</Widget>\n");
        }

        void Scroll(string name, float left, float top, float width, float height)
        {
            Open("EditBox", "Kenshi_EditBoxStrechEmpty", name,   // the game's frameless box that really has a scroll bar (its own spelling)
                 left, top, width, height);
            foreach (string key in (string[])["MultiLine", "Static", "ReadOnly", "WordWrap", "VisibleVScroll"]) Set(key, "true");
            Set("TextColour", Light);
            x.Append("</Widget>\n");
        }

        void Button(string name, float left, float top, float width, float height)
        {
            Open("Button", "Kenshi_Button2", name, left, top, width, height);
            x.Append("</Widget>\n");
        }
    }
}
