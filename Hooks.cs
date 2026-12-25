using System.Reflection;
using BountyDossiers.Game;
using HarmonyLib;

namespace BountyDossiers;

/// <summary>One Harmony patch and the game members it needs.</summary>
/// <param name="Name">For the log's on/off list.</param>
/// <param name="Wanted">The members, as a person would look them up in the source (said when one is missing).</param>
/// <param name="Find">The method to patch, or null when this game lacks it.</param>
/// <param name="Prefix">Runs before the method (may skip it).</param>
/// <param name="Postfix">Runs after the method (may change its result).</param>
/// <param name="Finalizer">Runs after the method, also after an error.</param>
/// <param name="Also">The other members the patch reads: null when all are there, else the first missing one.</param>
internal sealed record Hook(string Name, string Wanted, Func<MethodBase?> Find, HarmonyMethod? Prefix = null, HarmonyMethod? Postfix = null,
    Func<string?>? Also = null, HarmonyMethod? Finalizer = null);

/// <summary>
/// Everything the mod patches, found BY NAME (the other by-name members are in <see cref="Members"/>). A lookup that finds nothing fails
/// silently, so Initialize turns a missing member into an "off" part with a log line, and BountyDossiersCheck resolves and applies every hook.
/// </summary>
internal static class Hooks
{
    /// <summary>The two hooks part 3 needs for someone not made yet: both or neither.</summary>
    internal const string ColourLock = "colour lock", LookLock = "look lock";

    /// <summary>The figure's four: all or none.</summary>
    internal static readonly string[] Figure = ["figure: pose", "figure: pose key", "figure: draw", "figure: free"];

    /// <summary>The trade right click's two: both or neither.</summary>
    internal static readonly string[] Trade = ["trade: the click", "trade: the sale"];

    /// <summary>The hooks, in the order Initialize applies them.</summary>
    internal static readonly Hook[] All =
    [
        // The colour hook goes first: see ColourLock.
        new(ColourLock, "CharacterAssembly.FactionRecord(cold)", Game.ColourLock.Target,
            Postfix: new HarmonyMethod(typeof(Game.ColourLock), nameof(Game.ColourLock.Postfix))),
        new(LookLock, "GeneratedAppearances.Create(recordId, factionId, seed, templateId, explicitRaceOverride, female, allowedRaces)", Game.LookLock.Target,
            Prefix: new HarmonyMethod(typeof(Game.LookLock), nameof(Game.LookLock.Prefix))),

        // Last of all: NUE draws its own figure in its postfixes of the same methods.
        new(Figure[0], "CharacterFeed.FillDrawList(list)", Ui.Figure.FillTarget, Postfix: Last(nameof(Ui.Figure.AfterFill)), Also: Ui.Figure.Missing),
        new(Figure[1], "CharacterRenderer.GatherPortraitKeys()", Ui.Figure.KeysTarget, Postfix: Last(nameof(Ui.Figure.AfterKeys))),
        new(Figure[2], "CharacterRenderer.DrawPortraits()", Ui.Figure.DrawTarget, Postfix: Last(nameof(Ui.Figure.AfterDraw)), Also: Ui.Figure.Missing),
        new(Figure[3], "CharacterRenderer.Dispose()", Ui.Figure.DisposeTarget, Prefix: new HarmonyMethod(typeof(Ui.Figure), nameof(Ui.Figure.BeforeDispose))),

        new("likeness confirmation", "PlayerInterface.ShownName(character, place)", Ui.Recognition.Target,
            Postfix: new HarmonyMethod(typeof(Ui.Recognition), nameof(Ui.Recognition.Postfix)), Also: Ui.Recognition.Missing),

        new(Trade[0], "WorldMap.InventoryRightClick(p, shift)", Ui.TradeClicks.ClickTarget, Prefix: new HarmonyMethod(typeof(Ui.TradeClicks), nameof(Ui.TradeClicks.BeforeClick)),
            Finalizer: new HarmonyMethod(typeof(Ui.TradeClicks), nameof(Ui.TradeClicks.AfterClick))),
        new(Trade[1], "TradeWindows.Sell(trade, seller, token, quantity, x, y)", Ui.TradeClicks.SellTarget,
            Prefix: new HarmonyMethod(typeof(Ui.TradeClicks), nameof(Ui.TradeClicks.BeforeSell))),
    ];

    static HarmonyMethod Last(string postfix) => new(typeof(Ui.Figure), postfix) { priority = Priority.Last };

    /// <summary>Why a hook cannot be applied in this game, or null when it can.</summary>
    internal static string? Problem(Hook hook)
    {
        if (hook.Find() is null) return $"not in this game: {hook.Wanted}";

        return hook.Also?.Invoke() is { } missing ? $"not in this game: {missing}" : null;
    }
}
