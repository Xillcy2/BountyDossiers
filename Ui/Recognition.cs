using System.Reflection;
using BountyDossiers.Game;
using HarmonyLib;
using Meitou.Game.Host;
using Meitou.Localisation;
using Meitou.Simulation;

namespace BountyDossiers.Ui;

/// <summary>Confirm a bought likeness where the player inspects a character.</summary>
internal static class Recognition
{
    static readonly Type? Interface = AccessTools.TypeByName("Meitou.Game.PlayerInterface");
    /// <summary>Internal <c>PlayerInterface.Session</c>, a <see cref="ClientSession"/> since Meitou 0.28 (a local game's <see cref="WorldSession"/>, or a
    /// multiplayer client's replica without a world, where nothing is marked).</summary>
    static readonly PropertyInfo? Session = Interface is null ? null : AccessTools.Property(Interface, "Session");

    internal static MethodBase? Target() => Interface is null ? null
        : AccessTools.Method(Interface, "ShownName", [typeof(CharacterSnapshot), typeof(ShownPlace)]);

    internal static string? Missing() => Session?.PropertyType == typeof(ClientSession) ? null : "PlayerInterface.Session";

    internal static void Postfix(object __instance, CharacterSnapshot __0, ShownPlace __1, ref string __result)
    {
        if (__1 != ShownPlace.Panel || !CanMark(__0) || Session?.GetValue(__instance) is not WorldSession session) return;

        __result = Caption(session.World, __0, __result);
    }

    internal static string Caption(World world, CharacterSnapshot person, string name) =>
        CanMark(person) && DossierSystem.Current?.Recognises(world, person.Id) == true ? $"Wanted: {name}" : name;

    static bool CanMark(CharacterSnapshot person) =>
        person.Inspected && !person.IsPlayer && !person.Imprisoned && person.Body is not { Dead: true } && person.Bounties.Count > 0;
}
