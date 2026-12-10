using System.Numerics;
using HarmonyLib;
using Meitou.Game.Host;
using Meitou.Localisation;
using BountyDossiers.Core;
using BountyDossiers.Game;
using BountyDossiers.Ui;
using Meitou.Simulation;

namespace BountyDossiersCheck;

static class RecognitionCheck
{
    internal static void Run()
    {
        Lab.Setup(seen: false);
        using var stage = new BuyingCheck.Stage(661);
        var (world, mod) = (stage.W, stage.Mod);
        var poster = Lab.Catalog.Posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal).First(p =>
            p.Target is { } t && mod.Look(world, t) is { Standing: Standing.Seen, Found.In: KeptIn.World }
            && world.Uniques.Find(t)?.Handle is { IsNone: false });
        string target = poster.Target!;
        var id = world.Uniques.Find(target)!.Handle;
        const string name = "Identically Dressed Stranger";
        var real = Snapshot(id);
        var twin = Snapshot(new CharacterId(id.Slot + 1, id.Generation));
        var reusedSlot = Snapshot(new CharacterId(id.Slot, id.Generation + 1));

        stage.Give(poster.Id);
        stage.Open(poster.Id);
        var changes = new List<bool> { Recognition.Caption(world, real, name) != name };
        foreach (var part in new[] { Part.Location, Part.Strength, Part.Likeness })
        {
            var outcome = stage.Buy(poster.Id, target, part);
            Say.Check(outcome.Refusal == Refusal.None && outcome.Paid > 0, $"{part} is bought while paused");
            changes.Add(Recognition.Caption(world, real, name) != name);
        }
        Say.Check(changes.SequenceEqual(new[] { false, false, false, true }), "only the bought likeness confirms the suspect");
        Say.Check(Recognition.Caption(world, real, name) == $"Wanted: {name}" && Recognition.Caption(world, twin, name) == name
            && Recognition.Caption(world, reusedSlot, name) == name, "identical presentation and a recycled slot cannot match the target");
        Say.Check(Recognition.Caption(world, Snapshot(id, wanted: false), name) == name, "no label when the bounty is gone");
        Say.Check(Recognition.Caption(world, Snapshot(id, inspected: false), name) == name, "no label before inspection");
        Say.Check(Recognition.Caption(world, Snapshot(id, imprisoned: true), name) == name, "no label on a captured suspect");

        var file = stage.File();
        mod.Read(new MemoryStream(file));
        Say.Check(Recognition.Caption(world, real, name) == name, "unpublished save data cannot label anyone");
        mod.Ready(world, true);
        Say.Check(Recognition.Caption(world, real, name) == $"Wanted: {name}", "the saved likeness confirms the suspect when the world is ready");

        CheckGameName(world, real, twin);

        using var other = Lab.MakeWorld(null, 662, mod: true);
        Say.Check(Recognition.Caption(other.World, real, name) == name, "a handle in another world cannot match");
    }

    static void CheckGameName(World world, CharacterSnapshot real, CharacterSnapshot twin)
    {
        using var session = new WorldSession(Vector3.Zero, (-5000, -5000, 5000, 5000), (_, _) => 0, systems: []);
        var worldProperty = typeof(WorldSession).GetProperty(nameof(WorldSession.World))!;
        var originalWorld = session.World;
        var method = Recognition.Target()!;
        var harmony = new Harmony("bountydossiers.recognition.check");
        try
        {
            worldProperty.SetValue(session, world);
            var player = Activator.CreateInstance(method.DeclaringType!, Lab.Any, null,
                [session, (Func<float, float, float>)((_, _) => 0), (Func<CharacterSnapshot, Vector3>)(c => c.Position)], null)!;
            string Name(CharacterSnapshot person, ShownPlace place) => (string)method.Invoke(player, [person, place])!;
            string before = Name(real, ShownPlace.Panel);
            harmony.Patch(method, postfix: new HarmonyMethod(typeof(Recognition), nameof(Recognition.Postfix)));
            Say.Check(Name(real, ShownPlace.Panel) == $"Wanted: {before}" && Name(twin, ShownPlace.Panel) == before
                && Name(real, ShownPlace.Menu) == before, "the game's name renderer labels only the target in the character panel");
        }
        finally
        {
            harmony.UnpatchAll(harmony.Id);
            worldProperty.SetValue(session, originalWorld);
        }
    }

    static CharacterSnapshot Snapshot(CharacterId id, bool wanted = true, bool inspected = true, bool imprisoned = false)
    {
        var person = new CharacterSnapshot(id, null, default, 0, []);
        typeof(CharacterSnapshot).GetProperty(nameof(CharacterSnapshot.Name))!.SetValue(person, "Identically Dressed Stranger");
        typeof(CharacterSnapshot).GetProperty(nameof(CharacterSnapshot.Inspected))!.SetValue(person, inspected);
        typeof(CharacterSnapshot).GetProperty(nameof(CharacterSnapshot.Imprisoned))!.SetValue(person, imprisoned);
        if (wanted)
        {
            Meitou.Simulation.Crime.BountyLine[] bounties = [new("Test faction", 1000, "", 24)];
            typeof(CharacterSnapshot).GetProperty(nameof(CharacterSnapshot.Bounties))!.SetValue(person, bounties);
        }
        return person;
    }
}
