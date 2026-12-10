using System.Collections.Frozen;
using BountyDossiers.Core;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>
/// The mod's part in the simulation. Each world has its own, with that world's dossiers.
/// </summary>
/// <remarks>
/// The game builds a new world, and reads the save into it, BEFORE the load can still fail; when it fails, the old world goes on. So what the hooks
/// and the screens use (<see cref="Publish"/>) changes only when this world runs: in <see cref="Ready"/>, and in <see cref="Inputs"/> for a world
/// that is never told it is ready (the main menu's, a test's). Never in the constructor or in <see cref="Read"/>.
/// </remarks>
internal sealed partial class DossierSystem : ITickSystem, Meitou.Modding.IModSaveData, IStateHashed, IWorldReady, IPausedCommandHandler
{
    /// <summary>The running world's system (null: no world has run yet).</summary>
    internal static volatile DossierSystem? Current;

    readonly PopulationData _data;
    readonly PopulationSystem? _population;
    readonly Catalog _catalog;
    readonly Identities? _who;
    readonly Leads _leads;
    readonly Nearby _nearby;

    /// <summary>This world's dossiers, by target. Changed only in serial steps, each time through <see cref="Set"/>.</summary>
    SortedDictionary<string, Dossier> _dossiers = new(StringComparer.Ordinal);

    /// <summary>The hash of <see cref="_dossiers"/> (null: they changed since).</summary>
    ulong? _hash;

    internal DossierSystem(SystemBuildContext b, Catalog catalog, Identities? who, Leads leads)
    {
        (_data, _population, _catalog, _who) = (b.Data, b.Find<PopulationSystem>(), catalog, who);
        (_leads, _nearby) = (leads, new Nearby(_data));
    }

    internal Dossier Of(string target) => _dossiers.GetValueOrDefault(target) ?? new Dossier();

    void Set(string target, Dossier dossier)
    {
        var before = Of(target);
        bool looks = before.Locked != dossier.Locked, text = (before.Lead is null) != (dossier.Lead is null), places = before.Lead != dossier.Lead;
        _dossiers[target] = dossier;
        _hash = null;
        _waiting = null;
        if (places) PublishCircles();
        if (Current != this) return;

        if (looks) PublishLooks();
        if (text || dossier.Purchased && !before.Purchased) PublishKnown();
    }

    #region Publishing, saving and hashing

    public void Ready(World world, bool fromSave)
    {
        Publish(world);
    }

    /// <summary>Makes this world's dossiers the ones the hooks and the screens use. A load can stay paused, so every circle is checked now.</summary>
    void Publish(World world)
    {
        CheckAllCircles(world);
        PublishLooks();
        PublishKnown();
        PublishRecognition(world);
        Current = this;
    }

    /// <summary>At once, so that a text is never shown for longer than it may be.</summary>
    void PublishKnown()
    {
        PosterText.SetKnown(_dossiers.Where(d => d.Value.Lead is not null).Select(d => d.Key));
        PosterText.SetPurchased(_dossiers.Where(d => d.Value.Purchased).Select(d => d.Key));
    }

    void PublishLooks() => LookLock.Looks = _dossiers.Where(d => d.Value.Locked is not null)
        .ToFrozenDictionary(d => d.Key, d => d.Value.Locked!, StringComparer.Ordinal);

    public void Write(Stream stream) => DossierFile.Write(stream, _dossiers);

    /// <summary>Called only when the save has data for the mod. Never throws: newer or damaged data starts fresh, whole, with a log line.</summary>
    public void Read(Stream stream)
    {
        var (read, problem) = DossierFile.Read(stream);
        if (read is null) BountyDossiersMod.Context?.LogError($"the save's dossiers cannot be used ({problem}): starting fresh");
        _dossiers = read ?? new SortedDictionary<string, Dossier>(StringComparer.Ordinal);
        (_hash, _waiting, _open, View) = (null, null, null, null);
        _gone.Clear();
        _recognition = null;
        OnMap = [];   // until this world runs
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_hash ??= DossierFile.HashOf(_dossiers));
    }

    #endregion
}
