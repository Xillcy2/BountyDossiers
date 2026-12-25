using BountyDossiers.Core;
using System.Collections;
using System.Reflection;
using Meitou.Data;
using Meitou.Data.Gameplay;
using Meitou.Data.World;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace BountyDossiers.Game;

/// <summary>
/// Every game member used BY NAME, besides the hooks (<see cref="Hooks"/>). A missing one gives no error by itself: each group says what it lacks, and
/// only what needs the group is switched off. All are read in serial steps.
/// </summary>
internal static class Members
{
    const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static readonly Type Pop = typeof(PopulationSystem);

    static FieldInfo? Field(Type? of, string name) => of?.GetField(name, Any);

    #region Towns

    static readonly FieldInfo? PoolsField = Field(Pop, "_townPools"), StatesField = Field(Pop, "_states"), OverridesField = Field(Pop, "_overrides");
    static readonly FieldInfo? StatusField = Field(StatesField?.FieldType.GetElementType(), "Status"),
        RepopulateField = Field(StatesField?.FieldType.GetElementType(), "Repopulate");
    static readonly MethodInfo? ChooseMethod = OverridesField?.FieldType.GetMethod("Choose", Any, [typeof(TownSite), typeof(IWorldStates)]);

    /// <summary>What the town lists need and this game lacks.</summary>
    internal static readonly string[] MissingForTowns = Missing(
        (PoolsField?.FieldType == typeof(SitePools[]), "PopulationSystem._townPools"), (StatesField?.FieldType.IsArray == true, "PopulationSystem._states"),
        (StatusField?.FieldType == typeof(SiteStatus), "SiteState.Status"), (RepopulateField?.FieldType == typeof(bool), "SiteState.Repopulate"),
        (ChooseMethod is not null, "TownOverrides.Choose(site, states)"));

    /// <summary>The towns' pools, or null until the game has made them.</summary>
    internal static SitePools?[]? Pools(PopulationSystem pop, PopulationData data) =>
        PoolsField!.GetValue(pop) is SitePools?[] pools && pools.Length == data.Sites.Count ? pools : null;

    internal static (SiteStatus Status, bool Repopulate) StateOf(PopulationSystem pop, int site)
    {
        object state = ((Array)StatesField!.GetValue(pop)!).GetValue(site)!;
        return ((SiteStatus)StatusField!.GetValue(state)!, (bool)RepopulateField!.GetValue(state)!);
    }

    /// <summary>Whether another version of the town is waiting to take its place. Fills a cache it shares with the game: serial steps only.</summary>
    internal static bool VersionWaiting(PopulationSystem pop, TownSite site) =>
        ChooseMethod!.Invoke(OverridesField!.GetValue(pop), [site, pop.States]) is not null;

    #endregion

    #region The wild

    // Use the same outposts, allied player factions and occupied zones as BuildSector.
    static readonly MethodInfo? SideOf = Pop.GetMethod("SideOf", Any, [typeof(World)]);
    static readonly PropertyInfo? Towns = SideOf?.ReturnType.GetProperty("Towns", Any);
    static readonly PropertyInfo? Zones = SideOf?.ReturnType.GetProperty("TownZones", Any);
    static readonly MethodInfo? IsPlayer = SideOf?.ReturnType.GetMethod("IsPlayer", Any, [typeof(int)]);
    static readonly MethodInfo? OwnNestMethod = Towns is null ? null : Pop.GetMethod("OwnNest", Any,
        [typeof(WildSite), typeof(System.Numerics.Vector2), Towns.PropertyType]);
    static readonly MethodInfo? Nearest = Towns is null ? null : Pop.GetMethod("NearestTown", Any,
        [typeof(PopulationData), typeof(System.Numerics.Vector2), Towns.PropertyType, typeof(float).MakeByRefType()]);
    static readonly PropertyInfo? Owner = Nearest is null ? null : Nullable.GetUnderlyingType(Nearest.ReturnType)?.GetProperty("Faction", Any);

    internal static readonly string[] MissingForRoaming = Missing(
        (OwnNestMethod?.ReturnType == typeof(TownData), "PopulationSystem.OwnNest(sector, centre, towns)"),
        (Zones?.PropertyType == typeof(HashSet<ZoneCoordinate>), "PlayerSide.TownZones"),
        (IsPlayer?.ReturnType == typeof(bool) && Owner?.PropertyType == typeof(int), "NearestTown player ownership"));

    internal static object Side(PopulationSystem pop, World world) => SideOf!.Invoke(pop, [world])!;
    internal static bool Occupied(object side, ZoneCoordinate zone) => ((HashSet<ZoneCoordinate>)Zones!.GetValue(side)!).Contains(zone);
    internal static bool Sends(PopulationSystem pop, PopulationData data, WildSite sector, System.Numerics.Vector2 centre, object side)
    {
        var towns = Towns!.GetValue(side);
        var near = Nearest!.Invoke(null, [data, centre, towns, null]);
        if (near != null && (bool)IsPlayer!.Invoke(side, [Owner!.GetValue(near)])!) return false;
        return OwnNestMethod!.Invoke(pop, [sector, centre, towns]) is not TownData { RoamingSquads.Count: > 0 };
    }

    static readonly FieldInfo? KeptField = Field(Pop, "_keptWild");
    static readonly PropertyInfo? KeptStored = KeptField?.FieldType.GetGenericArguments() is [_, { IsGenericType: true } list]
        ? list.GetGenericArguments()[0].GetProperty("Stored", Any) : null;

    /// <summary>Without it, people left behind in the wild are not found (their trail is cold).</summary>
    internal static readonly string[] MissingForWildPeople = Missing(
        (KeptField is not null && typeof(IDictionary).IsAssignableFrom(KeptField.FieldType), "PopulationSystem._keptWild"),
        (KeptStored?.PropertyType == typeof(StoredSquad), "KeptWild.Stored"));

    /// <summary>The wild squads the game keeps for sites that are not loaded.</summary>
    internal static IEnumerable<StoredSquad> KeptWild(PopulationSystem pop)
    {
        if (MissingForWildPeople.Length > 0) yield break;
        foreach (object? list in ((IDictionary)KeptField!.GetValue(pop)!).Values)
            foreach (object kept in (IEnumerable)list!) yield return (StoredSquad)KeptStored!.GetValue(kept)!;
    }

    #endregion

    #region Beds and cages

    static readonly MethodInfo? HeldFixtureMethod = typeof(Meitou.Simulation.Locks.FixtureRegistry).GetMethod("HeldFixture", Any,
        [typeof(CharacterCold), typeof(string)]);

    /// <summary>Without it, someone in a bed is placed with their squad, as everyone else is.</summary>
    internal static readonly string[] MissingForBeds = Missing((HeldFixtureMethod is not null, "FixtureRegistry.HeldFixture(cold, what)"));

    /// <summary>Whether the game would put someone back in the bed or cage they are in: it knows it now. Else they come back with their squad.</summary>
    internal static bool BackInPlace(World world, CharacterCold held) => MissingForBeds.Length == 0
        && held is { InSomething: not Meitou.Simulation.Locks.HeldState.None, InWhat: { } what } && HeldFixtureMethod!.Invoke(world.Fixtures, [held, what]) is not null;

    #endregion

    #region People known only from the save's data

    static readonly Type? SavedCharacters = typeof(World).Assembly.GetType("Meitou.Simulation.Saving.SavedCharacters");
    static readonly MethodInfo? SavedRead = SavedCharacters?.GetMethods(Any).OnlyOne(m => m.Name == "Read"
        && m.GetParameters().Select(p => p.Name).SequenceEqual(["sc", "platoonName", "data", "appearances", "races", "parts", "note"]));
    static readonly PropertyInfo? PartRace = SavedRead?.ReturnType.GetProperty("Race", Any), PartStats = SavedRead?.ReturnType.GetProperty("Stats", Any),
        PartMedical = SavedRead?.ReturnType.GetProperty("Medical", Any), PartItems = SavedRead?.ReturnType.GetProperty("Items", Any),
        PartLook = SavedRead?.ReturnType.GetProperty("Look", Any);

    internal static readonly string[] MissingForSavedPeople = Missing((SavedRead is not null, "SavedCharacters.Read"),
        (PartRace is not null && PartStats is not null && PartMedical is not null && PartItems is not null && PartLook is not null,
            "SavedParts.Race/Stats/Medical/Items/Look"));

    /// <summary>What the game's own load makes someone from.</summary>
    internal sealed record SavedPerson(Meitou.Data.Gameplay.Bodies.RaceData? Race, Meitou.Simulation.Bodies.CharacterStats? Stats,
        Meitou.Simulation.Bodies.MedicalState? Medical, IReadOnlyList<string> Weapons, Meitou.Data.Characters.CharacterAppearance? Look);

    /// <summary>Someone never loaded since the save was, read as the game's load does (null: their record is gone).</summary>
    internal static SavedPerson? ReadSaved(SavedMember member, SavedPlatoon platoon, PopulationData data)
    {
        var types = SavedRead!.GetParameters();
        object? parts = SavedRead.Invoke(null, [member.Source, platoon.Name, data, data.Appearances, Activator.CreateInstance(types[4].ParameterType),
            Activator.CreateInstance(types[5].ParameterType), null]);
        if (parts is null) return null;

        var worn = ((IEnumerable)PartItems!.GetValue(parts)!).Cast<Meitou.Data.Save.SaveItem>().Where(i => i.Section is "hip" or "back")
            .Select(i => i.BaseId).ToList();
        return new SavedPerson((Meitou.Data.Gameplay.Bodies.RaceData?)PartRace!.GetValue(parts), (Meitou.Simulation.Bodies.CharacterStats?)PartStats!.GetValue(parts),
            (Meitou.Simulation.Bodies.MedicalState?)PartMedical!.GetValue(parts), worn, (Meitou.Data.Characters.CharacterAppearance?)PartLook!.GetValue(parts));
    }

    #endregion

    #region Finishing a look

    static readonly FieldInfo? AssemblyField = Field(Pop, "_assembly");
    static readonly MethodInfo? RaceOfMethod = AssemblyField?.FieldType.GetMethod("RaceOf", Any, [typeof(string), typeof(Meitou.Data.Characters.CharacterAppearance)]);
    static readonly MethodInfo? AttachMethod = AssemblyField?.FieldType.GetMethods(Any).OnlyOne(m => m.Name == "Attach"
        && m.GetParameters().Select(p => p.Name).SequenceEqual(["id", "cold", "hot", "record", "race", "seed", "age"]));

    /// <summary>Without it, nobody can be shown before they are made.</summary>
    internal static readonly string[] MissingForFinishing = Missing((AssemblyField is not null, "PopulationSystem._assembly"),
        (RaceOfMethod?.ReturnType == typeof(GameRecord), "CharacterAssembly.RaceOf(recordId, look)"),
        (AttachMethod is not null, "CharacterAssembly.Attach(id, cold, hot, record, race, seed, age)"));

    /// <summary>The game's own finishing (robot limbs, dyed clothes) on a throwaway person who never enters the world.</summary>
    internal static void Finish(PopulationSystem pop, CharacterCold cold, GameRecord record)
    {
        object assembly = AssemblyField!.GetValue(pop)!;
        var race = (GameRecord?)RaceOfMethod!.Invoke(assembly, [cold.RecordId, cold.Appearance]);
        AttachMethod!.Invoke(assembly, [default(CharacterId), cold, default(CharacterHot), record, race, 424242UL, 1f]);
    }

    #endregion

    static string[] Missing(params (bool There, string Name)[] members) => [.. members.Where(m => !m.There).Select(m => m.Name)];

    /// <summary>The groups and what each lacks, for the log and the offline check.</summary>
    internal static readonly (string Part, string[] Missing)[] Groups =
    [
        ("town leads", MissingForTowns), ("roaming leads", MissingForRoaming), ("people left in the wild", MissingForWildPeople), ("people in bed", MissingForBeds),
        ("people known only from the save", MissingForSavedPeople), ("likeness before they are made", MissingForFinishing),
    ];
}
