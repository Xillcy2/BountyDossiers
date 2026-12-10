using BountyDossiers.Game;
using Meitou.Content;
using Meitou.Modding;

namespace BountyDossiers;

/// <summary>
/// Bounty Dossiers: barkeeps sell what they know about the people on wanted posters. See README.txt.
/// </summary>
/// <remarks>
/// Meitou makes this class (meitou.json "entry") and calls <see cref="Initialize"/> once per game session, on a background thread, after the game
/// data is loaded and before the first world exists. If it throws, the game drops everything the mod registered, so a missing game member switches
/// a part off and never throws.
/// </remarks>
public sealed class BountyDossiersMod : IMod
{
    /// <summary>The context, for code on other threads that queues commands or logs.</summary>
    internal static ModContext? Context;

    /// <summary>The posters and their people.</summary>
    internal static volatile Catalog? Catalog;

    /// <summary>The identities (null: nobody can be shown before they are made). The same in every world.</summary>
    internal static volatile Identities? Who;

    public void Initialize(ModContext c)
    {
        Context = c;
        var on = new List<string>();
        var off = new List<string>();

        var settings = new BountyDossiersSettings();
        var group = c.AddSettings(settings);
        Options.Current = settings.ToOptions();
        group.Changed += _ =>
        {
            Options.Current = settings.ToOptions();
            if (DossierSystem.Current?.View is not null) c.Enqueue(new RefreshPoster { Tick = c.Tick });
        };

        Catalog = Catalog.Build(c.Data);

        foreach (var hook in Hooks.All)
        {
            try
            {
                if (Hooks.Problem(hook) is { } problem)
                {
                    off.Add($"{hook.Name} ({problem})");
                    continue;
                }

                c.Harmony.Patch(hook.Find()!, hook.Prefix, hook.Postfix, finalizer: hook.Finalizer);
                on.Add(hook.Name);
            }
            catch (Exception e)
            {
                off.Add($"{hook.Name} (patch refused: {e.GetBaseException().GetType().Name})");
            }
        }

        Ui.TradeClicks.Send = c.Enqueue;
        Ui.TradeClicks.TurnOn(Hooks.Trade.All(on.Contains));
        Ui.Figure.TurnOn(Hooks.Figure.All(on.Contains));
        if (!Ui.Figure.Supported) off.Add("the figure (likeness is not for sale without it)");

        var (ours, taken) = PosterClicks.Register(Catalog.Posters.Values, c.AddItemUse);
        PosterText.SetOurs(ours);
        foreach (string poster in taken) c.Log($"left alone: {poster}");

        var leads = new Leads(c.Population, Catalog.Targets);

        // From the base data every world shares, before the first world: the identities never move as a world changes.
        try
        {
            if (GameInstall.Locate() is { } install)
            {
                Who = Identities.Build(c.Population, Catalog.Targets, install.Root);
                if (!LookLock.TurnOn(c.Data, c.Population.PlayerFaction, Who, on)) off.Add("likeness before they are made (it needs both look hooks)");
            }
            else
            {
                off.Add("likeness before they are made (the Kenshi folder was not found)");
            }
        }
        catch (Exception e)
        {
            off.Add($"likeness before they are made ({e.GetType().Name})");
            c.LogError($"likeness before they are made: {Core.Trouble.Of(e)}");
        }

        // A new system for every world: each new game and each load builds one, and the main menu's world has its own.
        c.AddSystem("dossiers", b => new DossierSystem(b, Catalog, Who, leads), Meitou.Simulation.SystemAnchor.End);

        foreach (var (part, missing) in Members.Groups)
            if (missing.Length > 0) off.Add($"{part} (not in this game: {string.Join(", ", missing)})");

        Ui.PosterWindow.Register(c, c.Folder);
        c.AddUi(new Ui.PosterWindow.Extension());

        // Only whether the mod works: never who a poster is about, where anyone is or what a part would say.
        s_health = $"{c.Manifest.Version}, off: {Join(off)}";
        c.AddDebugCommand("Bounty Dossiers: status", _ => Health());
        c.AddConsoleCommand("bountydossiers", "bountydossiers", "whether Bounty Dossiers works", _ => Health());
        c.Log($"ready {c.Manifest.Version}: {Data()}; {Options.Current.Describe()}; on: {Join(on)}; off: {Join(off)}");
    }

    static string s_health = "not ready";

    /// <summary>The F10 row and the console command: the same for every world, so it can give nothing away. Any thread.</summary>
    internal static string Health() => $"Bounty Dossiers {s_health}; {Data()}";

    static string Data() => Catalog is not { } c ? "not ready"
        : $"{c.Posters.Values.Count(p => p.Target is not null)} of {c.Posters.Count} posters lead to one of {c.Targets.Count} targets; "
            + $"{Who?.All.Keys.Count(Who.Covered) ?? 0} of {Who?.All.Count ?? 0} identities can be shown before they are made";

    static string Join(List<string> parts) => parts.Count == 0 ? "none" : string.Join(", ", parts);
}
