using System.Collections.Concurrent;
using BountyDossiers.Game;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace BountyDossiersTest;

/// <summary>How often each hook answered the GAME for each person. The mod's own counters are for everyone together, and its own calls are in the colour one.</summary>
internal static class Runs
{
    static readonly ConcurrentDictionary<string, int> s_looks = new(StringComparer.Ordinal), s_colours = new(StringComparer.Ordinal);

    internal static (int Looks, int Colours) Of(string id) => (s_looks.GetValueOrDefault(id), s_colours.GetValueOrDefault(id));

    /// <summary>Harmony runs this whether or not the mod's prefix skipped the game's own code.</summary>
    public static void AfterLook(string recordId, string? templateId, Meitou.Data.Characters.CharacterAppearance? __result)
    {
        if (!LookLock.IsOurs && templateId is not null && LookLock.Base is { } always && __result?.Loadout is { } look && LookLock.FactionFor(always, recordId, look.Seed).Theirs)
            s_looks.AddOrUpdate(recordId, 1, (_, n) => n + 1);
    }

    public static void AfterColour(CharacterCold cold)
    {
        if (!LookLock.IsOurs && !cold.IsPlayer && LookLock.Base is { } always && cold.Appearance?.Loadout is { } look && LookLock.FactionFor(always, cold.RecordId, look.Seed).Theirs)
            s_colours.AddOrUpdate(cold.RecordId, 1, (_, n) => n + 1);
    }
}
