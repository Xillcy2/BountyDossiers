using System.Collections.Frozen;
using Meitou.Simulation;

namespace BountyDossiers.Game;

internal sealed partial class DossierSystem
{
    sealed record RecognitionView(World World, FrozenSet<CharacterId> Known);

    volatile RecognitionView? _recognition;
    readonly HashSet<CharacterId> _knownFaces = [];

    /// <summary>Publish exact live handles for bought likenesses. The HUD never reads the mutable world tables.</summary>
    void PublishRecognition(World world)
    {
        _knownFaces.Clear();
        foreach (var (target, dossier) in _dossiers)
        {
            if (dossier.Picture is null || world.Uniques.Find(target)?.Handle is not { IsNone: false } id) continue;
            if (world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot)?.RecordId == target)
                _knownFaces.Add(id);
        }

        if (_recognition is not { } prior || !ReferenceEquals(prior.World, world) || !prior.Known.SetEquals(_knownFaces))
            _recognition = new(world, _knownFaces.ToFrozenSet());
    }

    internal bool Recognises(World world, CharacterId id) =>
        _recognition is { } shown && ReferenceEquals(shown.World, world) && shown.Known.Contains(id);
}
