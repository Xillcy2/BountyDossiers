using BountyDossiers.Core;
using Meitou.Simulation;

namespace BountyDossiers.Game;

/// <summary>
/// The circles on the map. Only for the screens: no decision reads them, so they are neither saved nor hashed. They come from the known rumours
/// alone, without those of people who are dead, locked up or the player's (owner's answer C).
/// </summary>
internal sealed partial class DossierSystem
{
    /// <summary>Every circle is looked at again within this many ticks (20 seconds of play), a few people every <see cref="CircleEvery"/>.</summary>
    internal const int CirclesWithin = 600;
    const int CircleEvery = 5;

    /// <summary>The people with circles, in order, and who was looked at last (by id: the list can change in between, and nobody may be skipped).</summary>
    List<string> _circled = [];
    string _lastCircle = "";

    /// <summary>Those of them whose circles are gone.</summary>
    readonly HashSet<string> _gone = new(StringComparer.Ordinal);

    /// <summary>The circles the map shows, never changed. Any thread may read it.</summary>
    internal volatile IReadOnlyList<MapCircle> OnMap = [];

    double _hours;

    /// <summary>This world's time, for how old a rumour is. Any thread.</summary>
    internal double Hours => Volatile.Read(ref _hours);

    void PublishCircles()
    {
        _circled = [.. _dossiers.Where(d => d.Value.Lead?.Places.Any(p => p.Radius > 0) == true).Select(d => d.Key)];
        _gone.IntersectWith(_circled);
        OnMap = [.. from target in _circled
                      where !_gone.Contains(target) && _catalog.NameOf(target) is not null
                      let lead = _dossiers[target].Lead!
                      from p in lead.Places
                      where p.Radius > 0
                      select new MapCircle(target, _catalog.NameOf(target)!, lead.Hours, p.X, p.Z, p.Radius, lead.Places.Count > 1)];
    }

    void CheckAllCircles(World world)
    {
        Volatile.Write(ref _hours, world.GameHours);
        PublishCircles();
        bool changed = false;
        foreach (string target in _circled) changed |= CheckCircle(world, target);
        if (changed) PublishCircles();
    }

    /// <summary>In a serial step, every tick.</summary>
    void CheckSomeCircles(World world)
    {
        if (world.Tick % CircleEvery != 0) return;

        Volatile.Write(ref _hours, world.GameHours);
        bool changed = false;
        for (int n = (_circled.Count * CircleEvery + CirclesWithin - 1) / CirclesWithin; n > 0; n--)
        {
            int at = _circled.BinarySearch(_lastCircle, StringComparer.Ordinal);
            int next = at < 0 ? ~at : at + 1;
            _lastCircle = _circled[next < _circled.Count ? next : 0];
            changed |= CheckCircle(world, _lastCircle);
        }

        if (changed) PublishCircles();
    }

    /// <summary>Whether someone's circles come or go. When it cannot be read, nothing changes.</summary>
    bool CheckCircle(World world, string target)
    {
        try
        {
            return Note(target, MapRule.Gone(WhereNow(world, target, out _)));
        }
        catch (Exception e)
        {
            if (Interlocked.Exchange(ref s_circleWarned, 1) == 0) BountyDossiersMod.Context?.LogError($"a circle could not be checked: {Trouble.Of(e)}");
            return false;
        }
    }

    static int s_circleWarned;

    bool Note(string target, bool gone) => gone ? _gone.Add(target) : _gone.Remove(target);

    /// <summary>Found or not, with their own state and the game's list: all a circle needs, without bounties and town lists.</summary>
    Facts WhereNow(World world, string target, out Found? found)
    {
        found = _population is { } pop ? People.Find(world, pop, _data, target) : null;
        var entry = world.Uniques.Find(target);
        var registry = entry?.State switch
        {
            Meitou.Simulation.Factions.UniqueState.Dead => Registry.Dead,
            Meitou.Simulation.Factions.UniqueState.Imprisoned => Registry.Imprisoned,
            _ => Registry.Alive,
        };
        var facts = new Facts { Claimed = entry is { Claimed: true }, Registry = registry };
        return found is null ? facts : facts with { Found = true, Dead = found.Dead, Caged = found.Caged, Yours = found.Yours };
    }
}
