using System.Reflection;
using BountyDossiers;
using BountyDossiersCheck;
using HarmonyLib;
using Meitou.Modding;

// Offline checks of Bounty Dossiers against the game it was built for (see BountyDossiersCheck.csproj). Exit code = the number of failures.
string gameDir = typeof(Program).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GameDir")?.Value ?? "";
Console.WriteLine($"game: {gameDir}");

// The game DLLs this check references are copied beside it; anything they need in turn comes from the game folder. AccessTools.TypeByName only
// searches LOADED assemblies, so the game's own is loaded first, as it always is in the game.
AppDomain.CurrentDomain.AssemblyResolve += (_, e) => FromGame(gameDir, e.Name);
Assembly.Load("MeitouClient");

string mode = args.FirstOrDefault() ?? "all";
bool known = mode == "all";
if (mode is "all" or "hooks") { known = true; CheckHooks(); CheckMembers(); }
if (mode is "all" or "settings") { known = true; CheckSettings(); }
if (mode is "link") { known = true; LinkCheck.Run(args[1]); }
if (mode is "recognition") { known = true; RecognitionCheck.Run(); }
if (mode is "api") { known = true; ApiCheck.Run(); }
if (mode is "catalog") { known = true; CatalogCheck.Run(args[1]); }
if (mode is "looks-hooks") { known = true; LooksCheck.Hooks(args[1]); }
if (mode is "looks-saved") { known = true; LooksCheck.SavedLooks(); }
if (mode is "looks-people") { known = true; LooksCheck.People(ulong.Parse(args[1])); }
if (mode is "saved-loaded") { known = true; SavedCheck.Run(args[1]); }
if (mode is "towns") { known = true; LeadsCheck.Towns(args.Length > 2 ? args[2] : null, ulong.Parse(args[1])); }
if (mode is "override") { known = true; LeadsCheck.Override(); }
if (mode is "time") { known = true; LeadsCheck.Time(args.Length > 1 ? args[1] : null); }
if (mode is "roaming") { known = true; LeadsCheck.Roaming(); }
if (mode is "places") { known = true; LeadsCheck.Places(args[1]); }
if (mode is "closed") { known = true; LeadsCheck.Closed(); }
if (mode is "strength") { known = true; LeadsCheck.Strength(); }
if (mode is "buying") { known = true; BuyingCheck.Buying(); }
if (mode is "refunds") { known = true; BuyingCheck.Refunds(); }
if (mode is "threads") { known = true; BuyingCheck.Threads(); }
if (mode is "languages") { known = true; CatalogCheck.Languages(); }
if (mode is "marked") { known = true; MarkedCheck.Run(args[1], args.Length < 3); }
if (mode is "opening") { known = true; OpeningCheck.Run(); }
if (mode is "opening-time") { known = true; OpeningCheck.Time(args.Length > 1 ? args[1] : null); }
if (mode is "window") { known = true; WindowCheck.Run(args[1]); }
if (mode is "paths") return Preflight.Run();
if (mode is "test-mod") { known = true; TestModCheck.Run(); }
if (mode is "records") { known = true; TestModCheck.Records(); }
if (mode is "review") { known = true; ReviewCheck.Run(); }
if (mode is "holders") { known = true; HolderCheck.Run(args[1]); }
if (mode is "rumour") { known = true; RumourCheck.Run(); }
if (mode is "circles") { known = true; CircleCheck.Run(args[1]); }
if (mode is "map") { known = true; MapCheck.Run(args[1]); }
if (mode is "stuck") { known = true; StuckCheck.Run(args[1]); }
if (mode is "states") { known = true; StatesCheck.Run(); }
if (mode is "trade") { known = true; TradeCheck.Run(); }
if (mode is "failed-load") { known = true; LooksCheck.FailedLoad(); }
Say.Check(known, $"mode '{mode}' is one of the check's modes");

Console.WriteLine(Say.Failures == 0 ? $"ALL PASS ({Say.Passes})" : $"{Say.Failures} FAILED, {Say.Passes} passed");
return Say.Failures;

void CheckMembers()
{
    foreach (var (part, missing) in BountyDossiers.Game.Members.Groups)
        Say.Check(missing.Length == 0, $"members for {part}: {(missing.Length == 0 ? "all found" : "MISSING " + string.Join(", ", missing))}");
}

void CheckHooks()
{
    var harmony = new Harmony("bountydossiers.check");
    foreach (var hook in Hooks.All)
    {
        string? problem = Hooks.Problem(hook);
        Say.Check(problem is null, $"{hook.Name}: {problem ?? Describe(hook.Find()!)}");
        if (problem is not null) continue;

        try
        {
            harmony.Patch(hook.Find()!, hook.Prefix, hook.Postfix, finalizer: hook.Finalizer);
            Say.Check(true, $"{hook.Name}: patch applied");
        }
        catch (Exception e)
        {
            Say.Check(false, $"{hook.Name}: patch refused: {e.GetBaseException().Message}");
        }
    }

    harmony.UnpatchAll("bountydossiers.check");
}

void CheckSettings()
{
    // The game builds the group with an internal constructor (ModSettingsGroup(modId, name, target)); it throws on a setting it refuses.
    try
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object?[] arguments = ["BountyDossiers", "Bounty Dossiers", new BountyDossiersSettings()];
        var group = (ModSettingsGroup)Activator.CreateInstance(typeof(ModSettingsGroup), flags, null, arguments, null)!;
        Say.Check(group.Settings.Count == 11, $"settings: {group.Settings.Count} of 11 accepted: {string.Join(" | ", group.Settings.Select(s => $"{s.Label} [{s.Kind}]"))}");
    }
    catch (Exception e)
    {
        Say.Check(false, $"settings refused: {e.GetBaseException().Message}");
    }

    var o = new BountyDossiersSettings().ToOptions();
    Say.Check((o.Location, o.Strength, o.Likeness, o.Rumour) == (new Price(1, 100), new Price(3, 300), new Price(5, 500), new Price(0.5f, 50))
        && o is { BarkeepRange: 300, BuyAnywhere: false, MapCircles: true }, $"settings: the defaults are the approved ones ({o.Describe()})");
}

static string Describe(MethodBase method) =>
    $"found {method.DeclaringType?.FullName}.{method.Name}({string.Join(", ", method.GetParameters().Select(p => $"{p.ParameterType.Name} {p.Name}"))})";

static Assembly? FromGame(string gameDir, string name)
{
    string file = Path.Combine(gameDir, new AssemblyName(name).Name + ".dll");
    return File.Exists(file) ? Assembly.LoadFrom(file) : null;
}

/// <summary>The results. A check that never ran is not a pass, so the last line counts them.</summary>
static class Say
{
    internal static int Failures, Passes;

    internal static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + what);
        if (ok) Passes++;
        else Failures++;
    }
}
