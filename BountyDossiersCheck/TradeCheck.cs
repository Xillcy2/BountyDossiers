using System.Reflection;
using System.Runtime.CompilerServices;
using BountyDossiers;
using BountyDossiers.Game;
using BountyDossiers.Ui;
using HarmonyLib;
using Meitou.Simulation;
using Meitou.Simulation.Items;

namespace BountyDossiersCheck;

/// <summary>Step 6 of M2 (m2/rules-offline.md): both patches on the game's real methods.</summary>
static class TradeCheck
{
    static int s_sold;

    /// <summary>Runs after ours: it sees whether the game's own sale would run, and keeps it from running here (it needs the whole interface).</summary>
    public static bool Sale(bool __runOriginal)
    {
        if (__runOriginal) s_sold++;
        return false;
    }

    /// <summary>Inside a click: what the game's own click does with a poster during a trade.</summary>
    static Action? s_inside;

    public static void Inside() => s_inside?.Invoke();

    internal static void Run()
    {
        var install = Meitou.Content.GameInstall.Locate()!;
        var catalog = Catalog.Build(Meitou.Data.GameDatabase.Load(Meitou.Data.LoadOrder.FromInstall(install)));
        var posters = catalog.Posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();
        string taken = posters[0].Id, mine = posters.First(p => p.Target is not null && p.Id != taken).Id, cold = posters.First(p => p.Target is null && p.Id != taken).Id;
        PosterClicks.Register(posters, (id, _) => { if (id == taken) throw new InvalidOperationException("taken"); });

        var harmony = new Harmony("bountydossiers.trade");
        var (click, sell) = ((MethodInfo)TradeClicks.ClickTarget()!, (MethodInfo)TradeClicks.SellTarget()!);
        var hooks = Hooks.All.Where(h => Hooks.Trade.Contains(h.Name)).ToList();
        Say.Check(hooks.Count == 2 && hooks.All(h => Hooks.Problem(h) is null), $"6 both targets: {click.DeclaringType!.Name}.{click.Name}, {sell.DeclaringType!.Name}.{sell.Name}");
        var seen = new HarmonyMethod(typeof(TradeCheck), nameof(Sale)) { priority = Priority.Last };
        var inside = new HarmonyMethod(typeof(TradeCheck), nameof(Inside)) { priority = Priority.Last };
        foreach (var h in hooks) harmony.Patch(h.Find()!, h.Prefix, h.Postfix, finalizer: h.Finalizer);
        harmony.Patch(sell, prefix: seen);
        harmony.Patch(click, prefix: inside);

        var sent = new List<SimCommand>();
        TradeClicks.Send = sent.Add;
        TradeClicks.TurnOn(true);
        var seller = new CharacterId(3, 1);
        object trades = RuntimeHelpers.GetUninitializedObject(sell.DeclaringType!), map = RuntimeHelpers.GetUninitializedObject(click.DeclaringType!);

        // The quantity is what the game passes for a stack of one: the same with Shift and without.
        int Quantity(bool shift, int stack) => shift ? stack : 1;
        (int Sold, int Opened) Sell(string record, int quantity = 1)
        {
            (s_sold, int before) = (0, sent.Count);
            sell.Invoke(trades, [null, seller, new InventoryItemToken(0, record, "main", 0, 0, 1, 0), quantity, null, 0]);
            return (s_sold, sent.Count - before);
        }

        // A real click on a map with nothing behind it throws, after our prefixes have run.
        (int Sold, int Opened, bool Threw) Click(string record, bool shift)
        {
            var got = (0, 0);
            s_inside = () => got = Sell(record, Quantity(shift, 1));
            bool threw = false;
            try { click.Invoke(map, [System.Numerics.Vector2.Zero, shift]); }
            catch (TargetInvocationException) { threw = true; }
            s_inside = null;
            return (got.Item1, got.Item2, threw);
        }

        var (plain, shifted) = (Click(mine, false), Click(mine, true));
        Say.Check(plain is { Sold: 0, Opened: 1 } && sent[^1] is OpenPoster { } open && open.Poster == mine && open.Carrier == seller && shifted is { Sold: 1, Opened: 0 }
            && Quantity(false, 1) == Quantity(true, 1), $"6.1 one poster: a right click opens it ({plain}); with Shift it is sold ({shifted}); the quantity is 1 both times");
        Say.Check(Click(cold, false) is { Sold: 0, Opened: 1 }, "6.1 a cold case opens too");
        Say.Check(Sell(mine) is (1, 0), "6.2 outside a click (a drag, another mod) it is sold");
        Say.Check(Click("not-a-poster", false) is { Sold: 1, Opened: 0 } && Click(taken, false) is { Sold: 1, Opened: 0 }, "6.2 another item, and a poster another mod uses, are sold");
        TradeClicks.TurnOn(false);
        Say.Check(Click(mine, false) is { Sold: 1, Opened: 0 }, "6.2 without both hooks the game's rule is back");
        TradeClicks.TurnOn(true);

        bool threw = Click(mine, false).Threw;
        Say.Check(threw && Sell(mine) is (1, 0), $"6.3 after a click that threw ({threw}), a sale outside a click is a sale");
        harmony.Unpatch(click, hooks[0].Finalizer!.method);
        threw = Click(mine, false).Threw;
        Say.Check(threw && Sell(mine) is (0, 1), "6.3 control: without the finalizer, the click that threw is remembered");
        TradeClicks.AfterClick();
        harmony.UnpatchAll("bountydossiers.trade");
    }
}
