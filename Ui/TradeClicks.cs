using System.Reflection;
using BountyDossiers.Core;
using BountyDossiers.Game;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Items;

namespace BountyDossiers.Ui;

/// <summary>
/// During a trade a right click sells, and barkeeps are traders. The game's sale cannot tell Shift from a single poster's quantity (1 either way), so
/// the click itself is noted, for as long as it is handled. Window thread. An error leaves the game's own rule.
/// </summary>
internal static class TradeClicks
{
    static readonly Type? Map = AccessTools.TypeByName("Meitou.Game.Ui.WorldMap"), Trade = AccessTools.TypeByName("Meitou.Game.Ui.TradeWindows");

    /// <summary>Whether Shift is held for the right click being handled (null: none is).</summary>
    static bool? s_click;
    static bool s_on;

    internal static MethodBase? ClickTarget() => Map?.GetMethods(AccessTools.all).OnlyOne(m => m.Name == "InventoryRightClick"
        && m.GetParameters().Select(p => (p.Name, p.ParameterType)).SequenceEqual([("p", typeof(System.Numerics.Vector2)), ("shift", typeof(bool))]));

    internal static MethodBase? SellTarget() => Trade?.GetMethods(AccessTools.all).OnlyOne(m => m.Name == "Sell" && m.ReturnType == typeof(void)
        && m.GetParameters().Select(p => p.Name).SequenceEqual(["trade", "seller", "token", "quantity", "x", "y"])
        && m.GetParameters()[1].ParameterType == typeof(CharacterId) && m.GetParameters()[2].ParameterType == typeof(InventoryItemToken));

    internal static void TurnOn(bool both) => s_on = both;

    public static void BeforeClick(bool shift) => s_click = shift;

    /// <summary>Also after an error, so a click is never remembered.</summary>
    public static void AfterClick() => s_click = null;

    /// <summary>False: the poster opens, and nothing is sold (nor the question about a stolen one asked).</summary>
    public static bool BeforeSell(CharacterId seller, InventoryItemToken token)
    {
        try
        {
            if (!TradeRule.Opens(s_on, s_click, PosterClicks.IsOurs(token.Record)) || Send is not { } send) return true;

            send(new OpenPoster(token.Record, seller) { Tick = BountyDossiersMod.Context?.Tick ?? 0 });
            return false;
        }
        catch (Exception e)
        {
            BountyDossiersMod.Context?.LogError($"a right click on a poster in a trade: {Trouble.Of(e)}");
            return true;
        }
    }

    /// <summary>Sends a command (null before the mod is ready).</summary>
    internal static Action<SimCommand>? Send = null;
}
