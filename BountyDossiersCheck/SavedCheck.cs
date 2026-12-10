using System.Collections;
using System.Numerics;
using System.Reflection;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data.Characters;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace BountyDossiersCheck;

/// <summary>
/// Rule 5.7 (bounty-dossier/m1/rules.md), which decides the owner's answer B. Everyone in the save copy's off-screen squads is read as the mod reads
/// them; then the GAME puts those squads in the world (its own Prepare and Spawn), and everything drawn is compared, in order.
/// </summary>
static class SavedCheck
{
    sealed record Before(SavedMember Member, string Drawn, string Sorted, Body? Body, CharacterAppearance Look);

    internal static void Run(string saveCopy)
    {
        Lab.Setup(seen: false);
        using var b = Lab.MakeWorld(saveCopy, 1);
        var (world, data, db) = (b.World, b.Data, Lab.Db);
        var saving = typeof(World).Assembly.GetType("Meitou.Simulation.Saving.SavedCharacters")!;
        var prepare = saving.GetMethods(Lab.Any).Single(m => m.Name == "Prepare");
        var spawn = saving.GetMethods(Lab.Any).Single(m => m.Name == "Spawn" && m.GetParameters().Length == 8);
        object assembly = Lab.Pop.GetField("_assembly", Lab.Any)!.GetValue(b.Population)!;
        var context = world.Saved ?? throw new InvalidOperationException("the copy is not a save");

        // Before any tick: nobody here has been in the world since the load.
        var before = new Dictionary<SavedMember, Before>(ReferenceEqualityComparer.Instance);
        var squads = new List<Platoon>();
        int members = 0, animals = 0, dead = 0, unreadable = 0, loadedBefore = 0;
        foreach (var p in world.Platoons.All.ToList())
        {
            if (p.Saved is not { } saved || p.State != PlatoonState.Unloaded) continue;
            int here = before.Count;
            foreach (var m in saved.Members)
            {
                if (m.Gone || m.Dead) { dead++; continue; }
                members++;
                if (m.Position is not null || m.Cold is not null) { loadedBefore++; continue; }
                var found = new Found(KeptIn.Saved, CharacterId.None, Vector2.Zero, false, false, false, false, true, null, m, saved);
                var parts = found.Parts(data);
                if (parts?.Medical is { Dead: true }) { dead++; continue; }
                if (parts?.Look is not { } look) { unreadable++; continue; }
                if (look.Animal is not null) { animals++; continue; }
                before[m] = new Before(m, Likeness.Drawn(db, look, true), Likeness.Drawn(db, look, false), Likeness.BodyOf(parts), look);
            }

            if (before.Count > here) squads.Add(p);
        }

        Console.WriteLine($"off-screen squads with people: {squads.Count}; living members {members}: people read {before.Count}, animals {animals}, dead or gone {dead}, "
            + $"in the world before {loadedBefore}, not readable {unreadable}");
        Say.Check(Members.MissingForSavedPeople.Length == 0 && unreadable == 0, $"5.7 everyone can be read ({unreadable} cannot)");

        int compared = 0, same = 0, sameSorted = 0, sameBody = 0, notMade = 0, shaved = 0, limbs = 0, targets = 0, pictures = 0, pictured = 0;
        var kinds = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var problems = new List<string>();
        var error = b.Run(w =>
        {
            foreach (var p in squads)
            {
                object built = prepare.Invoke(null, [p.Saved, data, context.Appearances, context])!;
                spawn.Invoke(null, [w, p, p.Saved, built, data, assembly, p.Position, 300f]);
                foreach (var m in p.Saved!.Members)
                {
                    if (!before.TryGetValue(m, out var was)) continue;
                    if (m.Live.IsNone || !w.Characters.TryResolveNext(m.Live, out int slot) || w.Characters.Cold(slot) is not { Appearance: { } now } cold)
                    {
                        notMade++;
                        problems.Add($"{m.Source.Name} ({m.Source.RecordId}) was not made by the game");
                        continue;
                    }

                    compared++;
                    if (cold.Shaved) shaved++;
                    if (now.Loadout?.Limbs.Any(l => l is not null) == true || now.HiddenLimbs != 0) limbs++;
                    if (Lab.Catalog.Targets.Contains(m.Source.RecordId)) targets++;
                    string drawn = Likeness.Drawn(db, now, true);
                    if (drawn == was.Drawn) same++;
                    else
                    {
                        string difference = Lab.FirstDifferences(was.Drawn, drawn);
                        foreach (string line in was.Drawn.Split('\n').Except(drawn.Split('\n')).Concat(drawn.Split('\n').Except(was.Drawn.Split('\n'))))
                            kinds[line.Split(':')[0]] = kinds.GetValueOrDefault(line.Split(':')[0]) + 1;
                        problems.Add($"{m.Source.Name} ({m.Source.RecordId}, shaved {was.Look.Shaved} -> {now.Shaved}/{cold.Shaved}): {difference}");
                    }

                    if (Likeness.Drawn(db, now, false) == was.Sorted) sameSorted++;
                    var parts = new Found(KeptIn.World, m.Live, Vector2.Zero, false, false, false, false, false, cold, null, null).Parts(data)!;
                    if (Likeness.BodyOf(parts) == was.Body) sameBody++;
                    else problems.Add($"{m.Source.Name}: body {was.Body} -> {Likeness.BodyOf(parts)}");

                    // Someone found only in the save: the picture that would be sold, against the person the game then makes.
                    pictures++;
                    var saved = new Found(KeptIn.Saved, CharacterId.None, Vector2.Zero, false, false, false, false, true, null, m, p.Saved);
                    if (was.Look.Loadout is { } loadout && Likeness.Rebuild(data, m.Source.RecordId, LookStore.Write(loadout, was.Look.Shaved, db.Find)) is { } again
                        && Likeness.Drawn(db, again, true) == drawn) pictured++;
                    else problems.Add($"{m.Source.Name} ({m.Source.RecordId}): the stored picture differs from the person");
                }
            }
        });

        foreach (string p in problems.Take(16)) Console.WriteLine("  " + (p.Length > 520 ? p[..520] : p));
        if (kinds.Count > 0) Console.WriteLine($"  what differs, by kind of line: {string.Join(", ", kinds.Select(k => $"{k.Key} {k.Value}"))}");
        Console.WriteLine($"of those compared: {targets} targets, {shaved} shaved, {limbs} with a missing or replaced limb");
        Say.Check(error is null && compared >= 200 && notMade == 0, $"5.7 cover: {compared} people compared (at least 200), {notMade} not made by the game");
        Say.Check(error is null && compared > 0 && same == compared, $"5.7 DECIDES ANSWER B: everything drawn is the same, in order, for {same} of {compared} ({sameSorted} in any order)");
        Say.Check(error is null && compared > 0 && sameBody == compared, $"5.7 the body is the same for {sameBody} of {compared}");
        Say.Check(error is null && pictures > 0 && pictured == pictures, $"5.7 a stored picture of them shows the person the game makes, for {pictured} of {pictures}");

        // Controls: what the comparison must see.
        var some = before.Values.First(x => x.Look.Loadout is { Clothing.Count: > 0 } && x.Look.Parts.Count > 1 && x.Look.Parts.Any(p => p.Colour is not null));
        CharacterAppearance Again() => Likeness.Rebuild(data, some.Member.Source.RecordId, LookStore.Write(some.Look.Loadout!, some.Look.Shaved, db.Find))!;
        var other = db.Records.Values.First(r => r.Type == some.Look.Parts.First(p => p.Colour is not null).Colour!.Type
            && r.StringId != some.Look.Parts.First(p => p.Colour is not null).Colour!.StringId);
        var recoloured = Again();
        int at = recoloured.Parts.FindIndex(p => p.Colour is not null);
        recoloured.Parts[at] = recoloured.Parts[at] with { Colour = other };
        var swapped = Again();
        int first = Enumerable.Range(0, swapped.Parts.Count - 1).First(i => swapped.Parts[i] != swapped.Parts[i + 1]);
        (swapped.Parts[first], swapped.Parts[first + 1]) = (swapped.Parts[first + 1], swapped.Parts[first]);
        var someoneElse = before.Values.First(x => x.Look.Head != some.Look.Head);
        Say.Check(Likeness.Drawn(db, Again(), true) == some.Drawn, "5.7 control set-up: the rebuilt look equals the original");
        Say.Check(Likeness.Drawn(db, recoloured, true) != some.Drawn && Likeness.Drawn(db, recoloured, false) != some.Sorted, "5.7 control: one changed colour is seen");
        Say.Check(Likeness.Drawn(db, swapped, true) != some.Drawn && Likeness.Drawn(db, swapped, false) == some.Sorted,
            "5.7 control: two parts in the wrong order are seen (and the pulse ignores the order)");
        Say.Check(someoneElse.Drawn != some.Drawn, "5.7 control: another person is seen");
    }
}
