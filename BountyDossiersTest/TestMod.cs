using System.Reflection;
using BountyDossiers.Game;
using BountyDossiers.Ui;
using HarmonyLib;
using Meitou.Modding;
using Meitou.Simulation;

namespace BountyDossiersTest;

/// <summary>TEST ONLY. Never installed or uploaded. Measures Bounty Dossiers in a running test game, and stops a game that would use real folders.</summary>
public sealed class TestMod : IMod
{
    internal static ModContext? Context;

    internal sealed record Hook(string Name, Func<MethodBase?> Find, HarmonyMethod? Prefix = null, HarmonyMethod? Postfix = null);

    static HarmonyMethod Of(Type type, string name) => new(type, name);

    internal static readonly Hook[] Hooks =
    [
        new("save list", Guard.ScanTarget, Prefix: Of(typeof(Guard), nameof(Guard.BeforeScan))),
        new("first publish", People.PublishTarget, Postfix: Of(typeof(People), nameof(People.AfterBody))),
        new("look hook, per person", LookLock.Target, Postfix: Of(typeof(Runs), nameof(Runs.AfterLook))),
        new("colour hook, per person", ColourLock.Target, Postfix: Of(typeof(Runs), nameof(Runs.AfterColour))),
        new("pictures", Pictures.GivenTarget, Postfix: Of(typeof(Pictures), nameof(Pictures.AfterGiven))),
        new("frame end", Pictures.FrameTarget, Postfix: Of(typeof(Pictures), nameof(Pictures.AfterFrame))),
        new("still pose", Pictures.ClipTarget, Postfix: Of(typeof(Pictures), nameof(Pictures.AfterClip))),
        new("game", Input.HostTarget, Postfix: Of(typeof(Input), nameof(Input.AfterFill))),
    ];

    public void Initialize(ModContext c)
    {
        Context = c;
        Guard.OrStop(() => Start(c), Guard.Stop);
    }

    /// <summary>Its last line is the one the start script waits for: it ends its own game when that line does not come (the game may refuse this mod).</summary>
    static void Start(ModContext c)
    {
        var now = Guard.Now();
        if (Guard.Problem(now) is { } problem) throw new InvalidOperationException(problem);

        // A missing hook is an error here: a test tool that is off would look like a pass.
        foreach (var hook in Hooks)
            c.Harmony.Patch(hook.Find() ?? throw new InvalidOperationException($"not in this game: {hook.Name}"), hook.Prefix, hook.Postfix);
        if ((Input.Missing() ?? Deeds.Missing()) is { } missing) throw new InvalidOperationException($"not in this game: {missing}");

        c.AddSystem("bountydossierstest", b => new Jobs(b), SystemAnchor.End);
        c.AddFrame(f =>
        {
            Pictures.Frame();
            Input.Screens = [.. f.OpenScreens];
        });
        c.AddConsoleCommand("bdtest", "bdtest <command>", "TEST ONLY: Bounty Dossiers test commands", a => Commands.Run([.. a.Arguments]));
        c.Log($"TEST MOD ready, with {now}");
    }
}

/// <summary>Runs asked work in a serial step of the world.</summary>
internal sealed class Jobs : ITickSystem
{
    internal static readonly System.Collections.Concurrent.ConcurrentQueue<Func<World, Meitou.Simulation.Population.PopulationSystem, Meitou.Simulation.Population.PopulationData, string>> Asked = new();
    internal static volatile string Result = "none";
    internal static volatile Jobs? Current;

    internal readonly Meitou.Simulation.Population.PopulationData Data;
    readonly Meitou.Simulation.Population.PopulationSystem? _population;

    internal Jobs(SystemBuildContext b)
    {
        (Data, _population) = (b.Data, b.Find<Meitou.Simulation.Population.PopulationSystem>());
        Current = this;
    }

    /// <summary>The world that runs.</summary>
    internal static World? Running;

    public void SlowWorld(World world)
    {
        Running = world;
        while (_population is { } pop && Asked.TryDequeue(out var job))
        {
            try { Result = job(world, pop, Data); }
            catch (Exception e) { Result = System.Text.Json.JsonSerializer.Serialize(new { error = e.ToString() }); }
        }
    }
}
