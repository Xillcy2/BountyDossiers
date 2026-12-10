using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Reflection;
using System.Text.Json;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using HarmonyLib;
using Meitou.Data.Characters;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace BountyDossiersTest;

/// <summary>A sold poster's person against the real one, the first time they are published (before hunger, training or a fight changes them).</summary>
internal static class People
{
    internal sealed record Kept(string Print, Body? Body, float Randomise, (int Looks, int Colours) Runs);
    internal sealed record Seen(CharacterId Id, long Tick, string Print, BodyBuild? Build, (int Looks, int Colours) Runs);

    /// <summary>One world's: another world's people must never be compared with this one's posters.</summary>
    internal sealed class Records
    {
        internal readonly ConcurrentDictionary<string, Kept> Sold = new(StringComparer.Ordinal);
        internal readonly ConcurrentDictionary<string, Seen> First = new(StringComparer.Ordinal);
    }

    static readonly ConditionalWeakTable<World, Records> s_worlds = [];

    internal static Records In(World world) => s_worlds.GetValue(world, static _ => new Records());

    internal static MethodBase? PublishTarget() => AccessTools.Method(typeof(World), "FillBody");

    public static void AfterBody(World __instance, CharacterSnapshot s, int i)
    {
        if (LookLock.Base is not { } always || Jobs.Current is not { } jobs || __instance.Characters.Cold(i) is not { } cold
            || !always.Identities.ContainsKey(cold.RecordId) || In(__instance).First.ContainsKey(cold.RecordId)) return;

        string print;
        try { print = Of(cold, jobs.Data); }
        catch (Exception e) { print = "ERROR " + e.GetBaseException().Message; }
        In(__instance).First.TryAdd(cold.RecordId, new Seen(s.Id, __instance.Tick, print, s.Build, Runs.Of(cold.RecordId)));
    }

    internal static string Of(CharacterCold c, PopulationData data)
    {
        string faction = (uint)c.Faction < (uint)data.Factions.Count ? data.Factions[c.Faction].Id : "-";
        return $"race={c.Race?.StringId} female={c.Appearance?.Female} seed={c.Appearance?.Loadout?.Seed} faction={faction}\n" + Print.Finished(c);
    }

    /// <summary>Keeps what the SOLD picture shows, to compare with the real person later. Refused when they already exist: that would prove nothing.</summary>
    internal static string Keep(World world, PopulationSystem pop, PopulationData data, string id)
    {
        if (BountyDossiersMod.Who is not { } who || DossierSystem.Current is not { } mod) return Json(new { kept = false, why = "not ready" });
        if (In(world).First.ContainsKey(id) || BountyDossiers.Game.People.Find(world, pop, data, id) is not null) return Json(new { kept = false, why = "already made" });
        if (mod.View?.Dossier is not { Picture: { Rolled: true } picture } || mod.View.Poster.Target != id) return Json(new { kept = false, why = "open their poster with part 3 sold" });
        if (Likeness.Rebuild(data, id, picture.Look) is not { } rolled || Likeness.Finish(pop, data, who, id, rolled) is not { } cold) return Json(new { kept = false, why = "cannot be made again" });

        float randomise = data.Db.Find(id) is { } record ? BaseStats.Read(data.Db, record).Randomise : 0;
        var kept = In(world).Sold[id] = new Kept(Of(cold, data), picture.Body, randomise, Runs.Of(id));
        return Json(new { kept = true, name = cold.Name, lookRuns = kept.Runs.Looks, colourRuns = kept.Runs.Colours, lines = kept.Print.Split('\n').Length, body = picture.Body?.ToString(), randomise });
    }

    internal static string Compare(World world, string id)
    {
        var records = In(world);
        if (!records.Sold.TryGetValue(id, out var sold)) return Json(new { kept = false });
        if (!records.First.TryGetValue(id, out var real)) return Json(new { kept = true, made = false });

        string[] a = sold.Print.Split('\n'), b = real.Print.Split('\n');
        return Json(new
        {
            kept = true, made = true, character = real.Id.ToString(), tick = real.Tick, same = sold.Print == real.Print, lines = a.Length,
            onlyPoster = a.Except(b).Take(8), onlyReal = b.Except(a).Take(8), posterBody = sold.Body?.ToString(), realBody = real.Build?.ToString(), randomise = sold.Randomise,
            lookRuns = real.Runs.Looks - sold.Runs.Looks, colourRuns = real.Runs.Colours - sold.Runs.Colours,
        });
    }

    internal static string Where(World world, PopulationSystem pop, PopulationData data, string id) =>
        BountyDossiers.Game.People.Find(world, pop, data, id) is not { } f ? Json(new { found = false, tick = world.Tick })
            : Json(new { found = true, kept = f.In.ToString(), id = f.Id.ToString(), x = f.At.X, z = f.At.Y, f.Dead, f.Caged, f.Yours, f.Remade, tick = world.Tick });

    static string Json(object o) => JsonSerializer.Serialize(o);
}
