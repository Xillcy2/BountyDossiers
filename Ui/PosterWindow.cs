using System.Globalization;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace BountyDossiers.Ui;

/// <summary>
/// The poster's window. All on the window thread: it reads the running world's <see cref="PosterView"/> and sends commands, and never touches a world.
/// </summary>
internal static class PosterWindow
{
    /// <summary>The game draws the text of a box that scrolls in its own dark ink, whatever its layout says, unless the text has its own colour.</summary>
    const string Light = "#E0D6BD", Quiet = "#AA9E85", Gold = "#E8BD66";

    const string Id = "poster";
    internal const string Screen = "mod:BountyDossiers:poster";

    /// <summary>How long the reason of a refused purchase stays, in milliseconds.</summary>
    const long MessageTime = 5000;

    static ModContext? s_context;

    /// <summary>Set by <see cref="Register"/>; the check sets its own.</summary>
    internal static Action<SimCommand>? Send;
    internal static Func<long> Tick = () => 0, Clock = () => Environment.TickCount64;
    static long? s_pressed;
    static HashSet<string> s_art = [];
    static long s_shown, s_told;
    static bool s_readingPoster;
    static (PageFacts Facts, bool Figures, Page Page)? s_page;
    static (long Serial, long Until, string Text) s_message;

    internal static void Register(ModContext c, string folder)
    {
        ModWindowStyling.MeitouWindowTheme.Install(c, Screen);
        s_context = c;
        (Send, Tick) = (c.Enqueue, () => c.Tick);
        Figure.Editor = () => c.Interface.IsOpen(ModScreen.CharacterEditor);
        s_art = [.. PosterLayout.Art.Where(f => File.Exists(Path.Combine(folder, f)))];   // asking for a picture that is not there stops the game's drawing
        foreach (string missing in PosterLayout.Art.Except(s_art)) c.LogError($"picture missing: {missing}");
        foreach (string missing in MapCircles.Find(folder)) c.LogError($"picture missing: {missing}");
        c.AddWindow(Id, MyGuiReader.ParseLayout(PosterLayout.Xml()), Bind, Act);
        c.AddFrame(frame =>
        {
            Frame();
            Figure.Frame(frame, c.Interface.IsWindowOpen(Id));
        });
    }

    /// <summary>The poster the window shows now, or null: none, or the running world's is another.</summary>
    internal static PosterView? Shown => DossierSystem.Current?.View is { } v && v.Opening == s_shown && s_shown != s_told ? v : null;

    static void Frame()
    {
        if (s_context is not { } c) return;

        var view = DossierSystem.Current?.View;
        long opening = view?.Opening ?? 0;
        switch (WindowRule.Next(opening, s_shown, s_told, c.Interface.IsWindowOpen(Id)))
        {
            case WindowStep.Open:
                Show(opening);
                Figure.ResetScroll(Screen);
                if (!c.Interface.IsWindowOpen(Id) && !c.Interface.OpenWindow(Id)) Tell(c, opening);
                break;
            case WindowStep.Close:
                c.Interface.CloseWindow(Id);
                break;
            case WindowStep.Tell:
                Tell(c, opening);
                break;
        }

        if (opening == 0) (s_shown, s_page) = (0, null);
        Message(DossierSystem.Current?.Last);
    }

    internal static void Show(long opening)
    {
        (s_shown, s_page, s_message) = (opening, null, (DossierSystem.Current?.Last?.Serial ?? 0, 0, ""));
        s_readingPoster = false;
        Figure.Reset();
    }

    /// <summary>
    /// Called while drawing. The frame call stops at the title, and a window left there (hidden, but open) would take the Esc that quits the game.
    /// </summary>
    internal static void CloseAtTitle()
    {
        if (Shown is null && s_context is { } c && c.Interface.IsWindowOpen(Id)) c.Interface.CloseWindow(Id);
    }

    static void Tell(ModContext c, long opening)
    {
        s_told = opening;
        c.Enqueue(new ClosePoster(opening) { Tick = c.Tick });
    }

    /// <summary>A refused purchase or update says why for a while. The second click of a double click does not: the first one worked.</summary>
    static void Message(Outcome? last)
    {
        if (last is null || last.Serial == s_message.Serial) return;

        s_message = last.Asked && last.Refusal is not (Refusal.None or Refusal.NotNext)
            ? (last.Serial, Environment.TickCount64 + MessageTime, Words.Refused(last.Refusal)) : (last.Serial, 0, "");
    }

    internal static void Act(MyGuiEvent e)
    {
        if (e is { Widget: PosterLayout.DossierTab, Action: "dossier" } or { Widget: PosterLayout.PosterTab, Action: "poster" })
        {
            if (Shown is not null) s_readingPoster = e.Widget == PosterLayout.PosterTab;
            return;
        }

        if (s_readingPoster || Send is not { } send) return;

        if (e.Widget == PosterLayout.Buy && BuyOffer.Read(e.Action) is { } offer)
        {
            // Every press starts the wait, so this comes first.
            if (!ClickRule.Counts(ref s_pressed, Clock()) || Shown is not { Poster.Target: { } target } v || v.Opening != offer.Opening) return;
            send(new BuyPart(target, offer.Part, offer.Price, v.Carrier, v.Poster.Id) { Tick = Tick() });
        }
        else if (e.Widget == PosterLayout.Rumour && RumourOffer.Read(e.Action) is { } rumour)
        {
            // One wait for both paid buttons, as above.
            if (!ClickRule.Counts(ref s_pressed, Clock()) || Shown is not { Poster.Target: { } person } p || p.Opening != rumour.Opening) return;
            send(new UpdateRumour(person, rumour.Heard, rumour.Price, p.Carrier, p.Poster.Id) { Tick = Tick() });
        }
        else if (e is { Widget: PosterLayout.Update, Action: "update" } && Shown is { Poster.Target: { } who } view && PageOf(view).CanUpdate)
        {
            send(new UpdatePicture(who, view.Carrier, view.Poster.Id) { Tick = Tick() });
        }
    }

    /// <summary>
    /// Esc closes the poster first, but only when it is the top window. Anything else that wants Esc (a message, a menu, a text box or a dragged item)
    /// is in another window, which a click brings to the top.
    /// </summary>
    internal static bool Key(UiKeyInput key)
    {
        if (!key.Cancel || s_context is not { } c || Shown is not { } v || key.OpenScreens.Count == 0 || key.OpenScreens[^1] != Screen) return false;

        c.Interface.CloseWindow(Id);
        Tell(c, v.Opening);
        return true;
    }

    /// <summary>What the BUY button carries while this is on the screen.</summary>
    internal static string Offer(PosterView v) => v.Next is { } next ? new BuyOffer(v.Opening, next, v.Price).Action : "";

    /// <summary>What UPDATE RUMOUR carries while this is on the screen.</summary>
    internal static string Rumour(PosterView v) => v.Dossier.Lead is { } lead ? new RumourOffer(v.Opening, lead.Hours, v.RumourPrice).Action : "";

    internal static Page PageOf(PosterView v)
    {
        if (s_page is { } kept && ReferenceEquals(kept.Facts, v.Facts) && kept.Figures == Figure.Supported) return kept.Page;

        var page = Words.Make(v.Facts with { Figures = Figure.Supported });
        s_page = (v.Facts, Figure.Supported, page);
        return page;
    }

    static void Bind(UiWindowBind w)
    {
        var (width, height) = PosterLayout.Size(w.ScreenSize.X, w.ScreenSize.Y, w.UiScale);
        if (Shown is not { } v)
        {
            // Not this world's (a load, a new game or the title, where no frame call closes it).
            w.Bindings.Positions[PosterLayout.Root] = new UiRect(0, 0, width, height);
            w.Bindings.Hidden.Add(PosterLayout.Root);
            return;
        }

        string message = Environment.TickCount64 < s_message.Until ? s_message.Text : "";
        var page = PageOf(v);
        float picture = (width - (PosterLayout.Width - PosterLayout.InsideWidth) * w.UiScale) * PosterLayout.PictureWidth / PosterLayout.InsideWidth;
        string? figure = s_readingPoster ? null : Figure.Ask(v, page.Stage, picture);
        Fill(w.Bindings, page, width, height, s_art, figure, message, Environment.TickCount64, Offer(v), Rumour(v), s_readingPoster);
    }

    /// <summary>Puts a page into the layout. <paramref name="figure"/>: the figure's picture, or null while there is none to show.</summary>
    internal static void Fill(UiBindings b, Page page, float width, float height, IReadOnlySet<string> art, string? figure, string message, long time, string offer, string rumour, bool readingPoster = false)
    {
        b.Positions[PosterLayout.Root] = new UiRect(0, 0, width, height);   // the game centres it and adds how far it was dragged
        Text(PosterLayout.Root, page.Title.ToUpperInvariant());
        Tab(PosterLayout.DossierTab, "DOSSIER", "dossier", !readingPoster);
        Tab(PosterLayout.PosterTab, "POSTER", "poster", readingPoster);
        if (readingPoster)
        {
            b.Hidden.Add(PosterLayout.Details);
            b.Text[PosterLayout.PosterText] = page.PosterTextNote.Length > 0
                ? Light + Plain(page.PosterTextNote)
                : Light + Plain(page.Text);
            return;
        }

        b.Hidden.Add(PosterLayout.PosterText);
        Text("BdRewardLabel", page.Reward.Length > 0 ? "Reward" : "");
        Text("BdReward", page.Reward);
        Text("BdDeadLabel", page.Dead.Length > 0 ? "Brought in dead" : "");
        Text("BdDead", page.Dead);
        Text("BdPayers", page.Payers);
        Text("BdNotice", page.Notice);
        Text("BdDossier", "DOSSIER");
        Text("BdCount", $"{page.Known} / 3");
        Picture("BdBackdrop", PosterLayout.Backdrop);
        for (int i = 1; i <= 3; i++) Picture("BdBar" + i, PosterLayout.White, page.Known >= i ? "0.91 0.74 0.40 1" : "0.25 0.23 0.18 1");
        if (page.Identified && page.Stage == FigureStage.Full) Picture("BdStamp", PosterLayout.Stamp);
        else b.Hidden.Add("BdStamp");

        if (page.Stamp != StateStamp.None) Picture("BdState", PosterLayout.StateFile(page.Stamp));
        else b.Hidden.Add("BdState");

        if (figure is null) b.Hidden.Add(PosterLayout.Figure);
        else
        {
            var shown = new Dictionary<string, string> { ["ImageTexture"] = figure, ["ImageFlipV"] = "true" };
            if (page.Stage == FigureStage.Black) shown["Colour"] = "0 0 0 1";
            b.Properties[PosterLayout.Figure] = shown;
        }

        Text("BdNoFigure", page.NoFigure);
        Box("BdPlace", Part.Location, "1  RUMOURED LOCATION", page.Location, page.Location ?? []);
        Box("BdFight", Part.Strength, "2  STRENGTH", page.Strength, page.Strength?.Skip(page.Stats) ?? []);
        for (int i = 0; i < Fighters.Names.Length; i++)
        {
            bool known = page.Strength is not null && i < page.Stats;
            Text("BdStat" + i, known ? page.Strength![i].Left : "");
            Text("BdStatValue" + i, known ? page.Strength![i].Right : "");
        }

        Box("BdLooks", Part.Likeness, "3  LIKENESS", page.Likeness, page.Likeness ?? []);
        Text("BdNext", page.Next);
        Text("BdReason", message.Length > 0 ? message : page.Reason);

        Button(PosterLayout.Buy, page.Buy.Length > 0, page.CanBuy, page.Buy, offer);
        Button(PosterLayout.Rumour, page.Rumour.Length > 0, page.CanRumour, page.Rumour, rumour);
        Text("BdRumourReason", page.RumourReason);
        Button(PosterLayout.Update, page.UpdateShown, page.CanUpdate, "UPDATE PICTURE", "update");
        Text("BdUpdateReason", page.UpdateReason);
        if (page.Pulse) Picture(PosterLayout.Glow, PosterLayout.White, "0.95 0.78 0.35 " + Glow(time).ToString("0.00", CultureInfo.InvariantCulture));
        else b.Hidden.Add(PosterLayout.Glow);

        // A # starts a colour in the game's texts, so one in a name is doubled.
        void Text(string widget, string text)
        {
            b.Text[widget] = Plain(text);
            if (text.Length == 0) b.Hidden.Add(widget);
        }

        void Picture(string widget, string file, string? colour = null)
        {
            if (!art.Contains(file)) { b.Hidden.Add(widget); return; }
            var shown = new Dictionary<string, string> { ["ImageTexture"] = file };
            if (colour is not null) shown["Colour"] = colour;
            b.Properties[widget] = shown;
        }

        void Button(string widget, bool shown, bool enabled, string text, string action)
        {
            b.Text[widget] = enabled ? Gold + Plain(text) : Plain(text);   // the game's own colour for this button looks switched off on our window
            if (!shown) b.Hidden.Add(widget);
            if (!enabled) { b.Disabled.Add(widget); return; }
            b.Disabled.Remove(widget);
            b.Actions[widget] = action;
        }

        void Tab(string widget, string caption, string action, bool selected)
        {
            b.Text[widget] = (selected ? Gold : Light) + caption;
            b.Disabled.Remove(widget);
            b.Actions[widget] = action;
        }

        // A smudge is there when its part is not, whatever the part would say.
        void Box(string widget, Part part, string title, IReadOnlyList<Line>? known, IEnumerable<Line> lines)
        {
            Text(widget + "Title", title);
            b.Text[widget + "Text"] = string.Join('\n', lines.Select(l => l.Right.Length == 0 ? Light + Spaced(l.Left) : $"{Quiet}{Spaced(l.Left)}: {Light}{Spaced(l.Right)}"));
            if (known is null) b.Hidden.Add(widget + "Text");
            for (int i = 0; i < Words.Smudges(part).Count; i++)
            {
                if (known is null) Picture($"{widget}Smudge{i}", PosterLayout.Smudge);
                else b.Hidden.Add($"{widget}Smudge{i}");
            }
        }
    }

    static string Plain(string text) => text.Replace("#", "##", StringComparison.Ordinal);

    /// <summary>
    /// With single spaces only. The game makes several spaces into one when it wraps a text, and then no longer finds the line in the text its colours
    /// were counted in: every colour after that starts too late, by one more letter a line.
    /// </summary>
    static string Spaced(string text) => Plain(string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries)));

    /// <summary>The Update button's glow: up and down about once a second.</summary>
    internal static float Glow(long milliseconds) => 0.45f + 0.35f * MathF.Sin(milliseconds % 1000 / 1000f * MathF.Tau);

    /// <summary>The window's keys and the turning of the full figure. The game makes one interface per world, and asks each to register again.</summary>
    internal sealed class Extension : IUiExtension
    {
        public string Id => "BountyDossiers.window";

        public void Register(UiRegistration registration)
        {
            registration.AddText(PosterText.Source);
            registration.AddKeyInput(Key);
            MapCircles.Register(registration);
            string turn = registration.RegisterAction("turn", a => Figure.Turn(a.Delta.X));
            registration.AddScreenControls(Screen, PosterLayout.Picture, UiAnchorPlacement.Inside, _ =>
                Shown is { } v && PageOf(v).Stage == FigureStage.Full && Figure.Showing
                    ? new UiNode("turn", UiNodeKind.Panel) { Action = turn, Pointer = UiPointerEvents.Drag, Placement = UiPlacement.Fill } : null);
        }
    }
}
