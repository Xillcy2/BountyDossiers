using System.Text.Json;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using BountyDossiers.Ui;
using Meitou.Simulation;

namespace BountyDossiersTest;

/// <summary>The console command <c>bdtest</c>. Every answer is JSON or one word. A space in an id is written ~. Window thread.</summary>
internal static class Commands
{
    const string Help = "guard | status | page | posters | open <poster> [slot.gen] | close | buy [part] [price] | update | text <poster> | where <id> | keep <id> | compare <id> | result "
        + "| key <Key> [ctrl] [shift] | down/move/up <x> <y> [right] [shift] | read [folder] | pictures | time <n> | timed | still on/off | spin on/off | turn <pixels> | fail [times] | hear | do <kill|cage|free|carry|drop|nobounty|discover> <id or slot.gen> | circles | seen | towns | setting <circles on/off> | map <pixels for 1 of 4096> <x> <z> | ql [pick] <record> | title | newgame <start>";

    internal static string Run(string[] a)
    {
        try { return Answer(a); }
        catch (Exception e) { return "ERROR " + e.GetBaseException().Message; }
    }

    static string Arg(string[] a, int i) => a.Length > i ? a[i].Replace('~', ' ') : "";

    static string Answer(string[] a)
    {
        if (TestMod.Context is not { } c) return "not ready";

        var mod = DossierSystem.Current;
        var view = mod?.View;
        string Send(SimCommand command)
        {
            c.Enqueue(command);
            return "sent";
        }

        string Ask(Func<World, Meitou.Simulation.Population.PopulationSystem, Meitou.Simulation.Population.PopulationData, string> job)
        {
            Jobs.Result = "pending";
            Jobs.Asked.Enqueue(job);
            return "asked";
        }

        switch (Arg(a, 0))
        {
            case "guard":
                var now = Guard.Now();
                return Json(new { ok = Guard.Problem(now) is null, problem = Guard.Problem(now), now.Data, now.Saves, now.Quick, now.Auto, now.Kenshi, now.Work, now.Program, now.Settings, now.Other, Guard.Scans });
            case "status":
                return Json(new
                {
                    mod = mod?.Status(), last = mod?.Last?.Serial, opening = view?.Opening, carrier = view?.Carrier.ToString(), window = Input.Screens.Contains(PosterWindow.Screen), screens = Input.Screens,
                    shown = PosterWindow.Shown?.Opening, supported = Figure.Supported, showing = Figure.Showing, drawn = Figure.Drawn is { } d ? $"{d.Stage} {d.Width}x{d.Height}, opening {d.Opening}" : null,
                    Figure.Draws, Figure.NotReady, Figure.Failures, Figure.LastError, Figure.TexturesMade, Figure.TexturesFreed, Figure.StudioMade,
                    lookRuns = LookLock.GameRuns, LookLock.NotRebuilt, colourRuns = ColourLock.Runs, Pictures.Frames,
                });
            case "page": return view is null ? "none" : PageText(Words.Make(view.Facts with { Figures = Figure.Supported }));
            case "posters":
                return Json(BountyDossiersMod.Catalog!.Posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => new { p.Id, p.Name, p.Target }));
            case "open":
                var carrier = Arg(a, 2).Split('.') is [var slot, var generation] ? new CharacterId(int.Parse(slot), int.Parse(generation)) : CharacterId.None;
                return Send(new OpenPoster(Arg(a, 1), carrier) { Tick = c.Tick });
            case "close": return Send(new ClosePoster { Tick = c.Tick });
            case "buy" when view is { Poster.Target: { } target }:
                var part = Arg(a, 1) is { Length: > 0 } named ? Enum.Parse<Part>(named, ignoreCase: true) : view.Next ?? Part.Location;
                int price = Arg(a, 2) is { Length: > 0 } asked ? int.Parse(asked) : view.Price;
                return Send(new BuyPart(target, part, price, view.Carrier, view.Poster.Id) { Tick = c.Tick });
            case "update" when view is { Poster.Target: { } target }: return Send(new UpdatePicture(target, view.Carrier, view.Poster.Id) { Tick = c.Tick });
            case "hear" when view is { Poster.Target: { } target, Dossier.Lead: { } lead }:
                return Send(new UpdateRumour(target, lead.Hours, view.RumourPrice, view.Carrier, view.Poster.Id) { Tick = c.Tick });
            case "do": { string deed = Arg(a, 1), who = Arg(a, 2); return Ask((w, pop, data) => Deeds.Do(w, pop, data, deed, who)); }
            case "circles": return Ask(Deeds.Circles);
            case "seen": return Ask(Deeds.SeenNow);
            case "towns": return Ask(Deeds.Towns);
            case "setting":   // what the mod does when its setting changes
                Options.Current = Options.Current with { MapCircles = Arg(a, 1) == "on" };
                return Send(new RefreshPoster { Tick = c.Tick });
            case "ql": return Arg(a, 1) == "pick" ? QuestLogView.Pick(Arg(a, 2)) : QuestLogView.State(Arg(a, 1), Input.Drawn);
            case "map": return Input.Map(a[1..]);
            case "text": return c.Data.Find(Arg(a, 1)) is { } record ? Json(new { shown = record.GetShownString("description"), real = record.GetString("description") }) : "no such poster";
            case "where": { string id = Arg(a, 1); return Ask((w, pop, data) => People.Where(w, pop, data, id)); }
            case "keep": { string id = Arg(a, 1); return Ask((w, pop, data) => People.Keep(w, pop, data, id)); }
            case "compare": { string id = Arg(a, 1); return Ask((w, _, _) => People.Compare(w, id)); }
            case "result": return Jobs.Result;
            case "key": return Input.Press(Arg(a, 1), a.Contains("ctrl"), a.Contains("shift"));
            case "down": case "move": case "up": return Input.Mouse(a[0], a[1..]);
            case "read":
                (Pictures.SaveDir, Pictures.Result) = (Arg(a, 1) is { Length: > 0 } dir ? dir : null, "pending");
                Pictures.Wanted = true;
                return "asked";
            case "pictures": return Pictures.Result;
            case "time": Pictures.StartTiming(int.Parse(a[1])); return "timing";
            case "timed": return Pictures.Timing;
            case "still": Pictures.Still = Arg(a, 1) == "on"; return Pictures.Still ? "still" : "moving";
            case "spin": Pictures.Spin = Arg(a, 1) == "on"; return Pictures.Spin ? "spinning" : "stopped";
            case "turn": Figure.Turn(float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture)); return "turned";
            case "fail": Figure.FailLeft = Arg(a, 1) is { Length: > 0 } n ? int.Parse(n) : 1; return "armed";
            case "title": return Input.Leave(null);
            case "newgame": return Input.Leave(string.Join(' ', a[1..]).Replace('~', ' '));
            default: return Help;
        }
    }

    /// <summary>Each field by name: the JSON writer leaves out internal ones, so the page itself would come out as {}.</summary>
    internal static string PageText(Page p)
    {
        static List<string>? Lines(IReadOnlyList<Line>? lines) => lines?.Select(l => l.Right.Length == 0 ? l.Left : $"{l.Left}: {l.Right}").ToList();
        return Json(new { p.Title, p.Reward, p.Text, p.Notice, p.Next, p.Reason, p.Buy, p.CanBuy, p.UpdateShown, p.CanUpdate, p.Rumour, p.CanRumour, p.RumourReason, Stamp = p.Stamp.ToString(), p.Known, Stage = p.Stage.ToString(), p.NoFigure,
            Location = Lines(p.Location), Strength = Lines(p.Strength), Likeness = Lines(p.Likeness) });
    }

    static string Json(object o) => JsonSerializer.Serialize(o);
}
