using System.Collections.Frozen;
using System.Reflection;
using BountyDossiers.Core;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>
/// One fixed identity per target (spec section 5): every look rolled for a squad template uses the same seed, faction and race override, or the look
/// locked when their poster was first opened. Calls with no template (people read from a save, slaves, replacements, starts, portraits) are left
/// alone. The tables are replaced whole and never changed, so any thread may run the hook. It never reads a world, and never throws into the game.
/// </summary>
internal static class LookLock
{
    internal sealed record Identity(int Seed, string? Faction, IReadOnlyList<GameReference>? RaceOverride);

    /// <summary>What is the same in every world: the merged data, the player's faction and the identities. Set once, before the first world.</summary>
    internal sealed record Fixed(GameDatabase Db, int PlayerFaction, FrozenDictionary<string, Identity> Identities);

    internal static volatile Fixed? Base;

    /// <summary>
    /// Turns the identities on, but only when BOTH hooks are in (<paramref name="hooks"/>: the ones that are). With one alone, people would not look
    /// like their posters, so then neither does anything, and nobody can be shown before they are made.
    /// </summary>
    internal static bool TurnOn(GameDatabase db, int playerFaction, Identities who, IReadOnlyCollection<string> hooks)
    {
        bool both = hooks.Contains(Hooks.ColourLock) && hooks.Contains(Hooks.LookLock);
        Base = both ? new Fixed(db, playerFaction, who.All.ToFrozenDictionary(StringComparer.Ordinal)) : null;
        return both;
    }

    /// <summary>
    /// The looks locked in the world that is RUNNING. A world is built, and its save read, before the load can still fail (the game then keeps the old
    /// world), so only <see cref="DossierSystem"/>'s Ready and Inputs may set this, never a constructor or a save reader.
    /// </summary>
    internal static volatile FrozenDictionary<string, Locked> Looks = FrozenDictionary<string, Locked>.Empty;

    /// <summary>How often the GAME's own call had its look set: proof that the hook runs, which being installed is not. Our own calls do not count.</summary>
    internal static long GameRuns;

    /// <summary>How often a locked look could not be rebuilt for the game's call (the identity was used instead).</summary>
    internal static long NotRebuilt;

    [ThreadStatic] static int t_ours;

    /// <summary>A call of our own is running on this thread.</summary>
    internal static bool IsOurs => t_ours > 0;

    /// <summary>Runs a call of our own, which does not count as the game's.</summary>
    internal static T Ours<T>(Func<T> call)
    {
        t_ours++;
        try { return call(); }
        finally { t_ours--; }
    }

    /// <summary>The private seven-argument Create every rolled look goes through, or null.</summary>
    internal static MethodBase? Target() => typeof(GeneratedAppearances).GetMethods(BindingFlags.Instance | BindingFlags.NonPublic)
        .OnlyOne(m => m.Name == "Create" && m.ReturnType == typeof(CharacterAppearance)
            && m.GetParameters().Select(x => x.ParameterType).SequenceEqual(new[] { typeof(string), typeof(string), typeof(int), typeof(string), typeof(IReadOnlyList<GameReference>), typeof(bool?), typeof(IReadOnlySet<string>) }));

    /// <summary>Bind the race override by position because its parameter name changed.</summary>
    public static bool Prefix(GeneratedAppearances __instance, string recordId, ref string? factionId, ref int seed, string? templateId,
        ref IReadOnlyList<GameReference>? __4, ref CharacterAppearance? __result)
    {
        if (templateId is null || Base is not { } always || !always.Identities.TryGetValue(recordId, out var who)) return true;

        if (t_ours == 0) Interlocked.Increment(ref GameRuns);
        if (Looks.TryGetValue(recordId, out var locked))
        {
            if (Rebuild(__instance, always.Db, recordId, locked.Look) is { } look)
            {
                __result = look;
                return false;
            }

            Interlocked.Increment(ref NotRebuilt);
        }

        (seed, factionId, __4) = (who.Seed, who.Faction, who.RaceOverride);
        return true;
    }

    /// <summary>A saved look made again, or null when it cannot be.</summary>
    internal static CharacterAppearance? Rebuild(IAppearanceSource source, GameDatabase db, string recordId, byte[] look)
    {
        try
        {
            return LookStore.Read(look, db.Find) is { } stored ? source.Create(recordId, stored.Loadout, stored.Shaved) : null;
        }
        catch (Exception)
        {
            return null;   // a look the game cannot make is one that cannot be used, whatever the reason
        }
    }

    /// <summary>Whether someone was made with their identity (or locked look), by the seed their look was made from, and that identity's faction.</summary>
    internal static (bool Theirs, string? Faction) FactionFor(Fixed always, string recordId, int seed)
    {
        if (Looks.TryGetValue(recordId, out var locked) && locked.Seed == seed) return (true, locked.Faction);
        if (always.Identities.TryGetValue(recordId, out var who) && who.Seed == seed) return (true, who.Faction);
        return (false, null);
    }
}

/// <summary>
/// The clothes' colours: the game dyes undyed gear, and draws it, with the colours of the faction the person is in. Both steps read
/// <c>CharacterAssembly.FactionRecord</c>, so someone made with their identity answers that identity's faction there, until they join the player.
/// Anyone else (made before the mod, or read from a save) has another seed and is never touched. This hook MUST go in first, before the game makes
/// anyone: the method is tiny, and a hook put on once its callers are warm may never run.
/// </summary>
internal static class ColourLock
{
    internal static long Runs;

    internal static MethodBase? Target() => HarmonyLib.AccessTools.Method(
        typeof(World).Assembly.GetType("Meitou.Simulation.Bodies.CharacterAssembly"), "FactionRecord", [typeof(CharacterCold)]);

    public static void Postfix(CharacterCold cold, ref GameRecord? __result)
    {
        if (LookLock.Base is not { } always || cold.IsPlayer || (always.PlayerFaction >= 0 && cold.Faction == always.PlayerFaction)
            || cold.Appearance?.Loadout is not { } look) return;
        if (LookLock.FactionFor(always, cold.RecordId, look.Seed) is not (true, var faction)) return;

        Interlocked.Increment(ref Runs);
        __result = faction is null ? null : always.Db.Find(faction);
    }
}
