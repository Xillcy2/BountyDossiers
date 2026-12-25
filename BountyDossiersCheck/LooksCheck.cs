using System.Collections;
using System.Collections.Frozen;
using System.Reflection;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Data.Save;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;
using Meitou.Simulation.Saving;

namespace BountyDossiersCheck;

/// <summary>Step 5 (bounty-dossier/m1/rules.md), on the mod's own code. Each part runs in its own process.</summary>
static class LooksCheck
{
    static string Squad(string id) => Lab.Who.SquadsOf[id][0];
    static int FactionOf(PopulationData data, string id) => Lab.Who.All[id].Faction is { } f ? data.FactionIndex(f) : -1;
    static List<string> Covered => [.. Lab.Who.All.Keys.Where(Lab.Who.Covered).Order(StringComparer.Ordinal)];

    /// <summary>A look put through the game's own finishing on a throwaway person in <paramref name="faction"/>.</summary>
    static CharacterCold Finish(Lab.Bench b, string id, CharacterAppearance? look, int faction)
    {
        var record = Lab.Db.Find(id)!;
        var cold = new CharacterCold { RecordId = id, Name = record.Name, Appearance = look, Faction = faction };
        Members.Finish(b.Population, cold, record);
        return cold;
    }

    static CharacterAppearance Rolled(Lab.Bench b, string id) => b.Data.Appearances!.Create(id, null, Likeness.UnlockedSeed, Squad(id))!;

    /// <summary>The poster's person, by M0's way: the look the hook gives, finished in the identity's faction.</summary>
    static CharacterCold PosterOf(Lab.Bench b, string id) => Finish(b, id, Rolled(b, id), FactionOf(b.Data, id));

    static string NoFaction(string text) => string.Join('\n', text.Split('\n').Where(l => !l.StartsWith("Faction=", StringComparison.Ordinal)));

    #region 5.1 Both hooks

    internal static void Hooks(string saveCopy)
    {
        Lab.Setup(seen: false);
        using var b = Lab.MakeWorld(null, 605);
        var data = b.Data;
        string? player = data.PlayerFaction >= 0 ? data.Factions[data.PlayerFaction].Id : null;
        var dyed = data.Factions.Where(f => f.Id != player && Lab.Db.Find(f.Id)?.ReferenceCount("color") > 0).Select(f => f.Id).Take(4).ToList();

        // First of all, while the game's code is cold. Then warm rounds. The control is last.
        (int Same, int All) Others()
        {
            int same = 0, all = 0;
            foreach (string id in Lab.Who.All.Keys)
            {
                string want = NoFaction(Print.Finished(PosterOf(b, id)));
                foreach (string f in dyed.Where(f => f != Lab.Who.All[id].Faction))
                {
                    all++;
                    if (want == NoFaction(Print.Finished(Finish(b, id, data.Appearances!.Create(id, f, 99, Squad(id)), data.FactionIndex(f))))) same++;
                }
            }

            return (same, all);
        }

        var cold = Others();
        Say.Check(cold.Same == cold.All && cold.All > 0, $"5.1 other factions, cold: {cold.Same} of {cold.All}");
        for (int round = 1; round <= 6; round++)
        {
            Thread.Sleep(400);
            var warm = Others();
            Say.Check(warm.Same == warm.All, $"5.1 other factions, warm round {round}: {warm.Same} of {warm.All}");
        }

        Say.Check(LookLock.GameRuns > 0 && ColourLock.Runs > 0, $"5.1 both hooks really ran (look {LookLock.GameRuns}, colour {ColourLock.Runs} times)");

        // The colour hook's control: the same calls with the hook told it knows nobody.
        var on = LookLock.Base!;
        (int Same, int All) WithoutColours()
        {
            int same = 0, all = 0;
            foreach (string id in Lab.Who.All.Keys)
            {
                string want = NoFaction(Print.Finished(PosterOf(b, id)));
                foreach (string f in dyed.Where(f => f != Lab.Who.All[id].Faction))
                {
                    var look = data.Appearances!.Create(id, f, 99, Squad(id));
                    LookLock.Base = null;
                    string got = NoFaction(Print.Finished(Finish(b, id, look, data.FactionIndex(f))));
                    LookLock.Base = on;
                    all++;
                    if (want == got) same++;
                }
            }

            return (same, all);
        }

        var without = WithoutColours();
        Say.Check(without.All - without.Same >= without.All / 10, $"5.1 control without the colour hook: {without.All - without.Same} of {without.All} differ (at least 10%)");

        var factions = data.Factions.Where((_, i) => i % Math.Max(1, data.Factions.Count / 9) == 0).Take(9).Select(f => f.Id).ToList();
        int One()
        {
            int one = 0;
            foreach (var (id, squads) in Lab.Who.SquadsOf)
            {
                var looks = new HashSet<string>(StringComparer.Ordinal);
                int seed = 1;
                foreach (string t in squads)
                    foreach (string f in factions) looks.Add(Print.Look(data.Appearances!.Create(id, f, seed++ * 7919, t)));
                if (looks.Count == 1 && looks.First().StartsWith("shaved", StringComparison.Ordinal)) one++;
            }

            return one;
        }

        int locked = One();
        Say.Check(locked == Lab.Who.All.Count && locked > 300, $"5.1 one person over every squad x {factions.Count} factions: {locked} of {Lab.Who.All.Count}");
        var others = Lab.Db.OfType(FcsRecordType.SquadTemplate).OrderBy(t => t.StringId, StringComparer.Ordinal)
            .SelectMany(t => Identities.PeopleOf(t).Select(p => (p.Person, Squad: t.StringId)))
            .Where(p => !Lab.Catalog.Targets.Contains(p.Person) && Lab.Db.Find(p.Person)?.Type == FcsRecordType.Character).DistinctBy(p => p.Person)
            .Where((_, i) => i % 50 == 0).Take(30).ToList();
        var bare = Lab.Who.All.Keys.Where((_, i) => i % 10 == 0).Take(30).ToList();
        List<string> Untouched() => [.. others.Select(o => Print.Look(data.Appearances!.Create(o.Person, null, 77, o.Squad))),
            .. bare.Select(x => Print.Look(data.Appearances!.Create(x, null, 77)))];
        var reader = SavedReader(saveCopy, data, [.. Lab.Who.All.Keys.Order(StringComparer.Ordinal).Where((_, i) => i % 15 == 0).Take(20)]);
        var untouchedOn = Untouched();
        var savedOn = reader();
        Lab.Lock(false);
        int loose = One();
        Say.Check(Lab.Who.All.Count - loose >= Lab.Who.All.Count * 9 / 10, $"5.1 control without the look hook: {Lab.Who.All.Count - loose} of {Lab.Who.All.Count} vary (at least 90%)");
        var untouchedOff = Untouched();
        Say.Check(others.Count >= 20 && bare.Count >= 20 && untouchedOn.SequenceEqual(untouchedOff),
            $"5.1 unchanged: {others.Count} unlisted people and {bare.Count} calls without a template");
        var savedOff = reader();
        Say.Check(savedOn.Count == 80 && savedOn.SequenceEqual(savedOff) && savedOn.Distinct().Count() > 20,
            $"5.1 saved people: {savedOn.Zip(savedOff).Count(x => x.First == x.Second)} of {savedOn.Count} looks the same with both hooks on and off ({savedOn.Distinct().Count()} different looks)");
        Lab.Lock(true);

        // The colour hook answers as the game does for another seed and for the player's faction.
        object assembly = Lab.Pop.GetField("_assembly", Lab.Any)!.GetValue(b.Population)!;
        GameRecord? Answer(CharacterCold c) => (GameRecord?)ColourLock.Target()!.Invoke(assembly, [c]);
        int asked = 0, right = 0, theirs = 0;
        foreach (string id in bare)
        {
            int wrong = data.FactionIndex(dyed.First(f => f != Lab.Who.All[id].Faction));
            var saved = new CharacterCold { RecordId = id, Faction = wrong, Appearance = data.Appearances!.Create(id, null, 5) };
            var joined = new CharacterCold { RecordId = id, Faction = data.PlayerFaction, Appearance = data.Appearances.Create(id, null, 5, Squad(id)) };
            var made = new CharacterCold { RecordId = id, Faction = wrong, Appearance = data.Appearances.Create(id, null, 5, Squad(id)) };
            asked += 2;
            if (Answer(saved)?.StringId == data.Factions[wrong].Id) right++;
            if (Answer(joined)?.StringId == player) right++;
            if (Answer(made)?.StringId == Lab.Who.All[id].Faction) theirs++;
        }

        Say.Check(asked > 0 && right == asked && theirs == bare.Count,
            $"5.1 colour hook: the game's own answer for {right} of {asked} (another seed, player's faction); the identity's for {theirs} of {bare.Count} of its own people");

        var rolledFeatures = new List<string>();
        var madeFeatures = new HashSet<string>(StringComparer.Ordinal);
        foreach (string id in Lab.Who.All.Keys)
        {
            var look = data.Appearances!.Create(id, null, 1, Squad(id))!.Loadout!;
            if (look.Generated) rolledFeatures.Add(Identities.Features(look));
            else madeFeatures.Add(Identities.Features(look));
        }

        Say.Check(Lab.Who.Separated.Stuck.Count == 0 && rolledFeatures.Distinct().Count() == rolledFeatures.Count && !rolledFeatures.Any(madeFeatures.Contains),
            $"5.1 looking different: {rolledFeatures.Distinct().Count()} of {rolledFeatures.Count} rolled people differ; moved to another seed: {Lab.Names(Lab.Who.Separated.Moved)}");

        // 5.4: our own calls do not count as the game's.
        long before = LookLock.GameRuns;
        int rolls = Covered.Count(id => Likeness.Roll(data, Lab.Who, id) is not null);
        long afterOurs = LookLock.GameRuns;
        foreach (string id in bare) data.Appearances!.Create(id, null, 5, Squad(id));
        Say.Check(rolls == Covered.Count && afterOurs == before && LookLock.GameRuns == before + bare.Count,
            $"5.4 the counter: {rolls} of our own calls added {afterOurs - before}; {bare.Count} of the game's added {LookLock.GameRuns - afterOurs}");
    }

    /// <summary>The looks of 80 saved people (20 targets x 4 kinds), read by the game's own reader.</summary>
    static Func<List<string>> SavedReader(string saveCopy, PopulationData data, List<string> targets)
    {
        var save = SaveGame.Load(SaveFolder.Open(saveCopy));
        var read = typeof(World).Assembly.GetType("Meitou.Simulation.Saving.SavedCharacters")!.GetMethods(Lab.Any)
            .Single(m => m.Name == "Read" && m.GetParameters().Length == 7);
        var types = read.GetParameters().Select(p => p.ParameterType).ToArray();
        var model = save.Characters.First(c => c.Appearance is not null && c.Inventory is not null && Lab.Db.Find(c.RecordId)?.Type == FcsRecordType.Character);
        var (inventory, appearance, recordId) = (model.Inventory, model.Appearance, model.RecordId);
        return () =>
        {
            var looks = new List<string>();
            foreach (string t in targets)
            {
                model.RecordId = t;
                foreach (var (inv, app) in ((FcsRecord?, FcsRecord?)[])[(null, null), (inventory, null), (null, appearance), (inventory, appearance)])
                {
                    (model.Inventory, model.Appearance) = (inv, app);
                    object? parts = read.Invoke(null, [model, "check", data, data.Appearances, Activator.CreateInstance(types[4]), Activator.CreateInstance(types[5]), null]);
                    looks.Add(parts is null ? "(not read)" : Print.Look((CharacterAppearance?)Lab.Get(parts, "Look")));
                }
            }

            (model.Inventory, model.Appearance, model.RecordId) = (inventory, appearance, recordId);
            return looks;
        };
    }

    #endregion

    #region 5.2 Saved looks, and 5.5 locking

    internal static void SavedLooks()
    {
        Lab.Setup(seen: false);
        using var b = Lab.MakeWorld(null, 604);
        var (data, db) = (b.Data, Lab.Db);
        var covered = Covered;
        var want = new Dictionary<string, string>(StringComparer.Ordinal);
        var looks = new Dictionary<string, CharacterAppearance>(StringComparer.Ordinal);
        var stores = new Dictionary<string, Locked>(StringComparer.Ordinal);
        long bytes = 0;
        foreach (string id in covered)
        {
            looks[id] = data.Appearances!.Create(id, null, 5, Squad(id))!;
            if (Likeness.Roll(data, Lab.Who, id) is not { } locked) { Say.Check(false, $"5.5 {Lab.Names([id])} cannot be locked"); continue; }
            stores[id] = locked;
            bytes += locked.Look.Length;
            want[id] = Print.Finished(PosterOf(b, id));
        }

        Say.Check(covered.Count == 392 && stores.Count == covered.Count, $"5.5 with the hook on, {stores.Count} of {covered.Count} covered targets can be locked (392 in base game 0.43.3)");

        // 5.5: without the hook nobody is locked.
        Lab.Lock(false);
        int lockedOff = covered.Count(id => Likeness.Roll(data, Lab.Who, id) is not null);
        Lab.Lock(true);
        Say.Check(lockedOff == 0, $"5.5 with the hook off, {lockedOff} of {covered.Count} are locked");

        // 5.2, new: the poster's person straight from the saved look is the one the hook makes, and so is the picture.
        int direct = 0, pictured = 0, sameDrawn = 0;
        foreach (string id in covered)
        {
            var person = Likeness.Rebuild(data, id, stores[id].Look) is { } r ? Likeness.Finish(b.Population, data, Lab.Who, id, r) : null;
            if (person is not null && Print.Finished(person) == want[id]) direct++;
            else Console.WriteLine($"  differs: {Lab.Names([id])}: {(person is null ? "not made" : Lab.FirstDifferences(want[id], Print.Finished(person)))}");
            if (Likeness.Before(b.Population, data, Lab.Who, id, stores[id], 5, 6) is not { } picture) continue;
            pictured++;
            if (Likeness.Show(b.Population, data, Lab.Who, id, picture) is { } shown && person is not null
                && Likeness.Drawn(db, shown.Look, true) == Likeness.Drawn(db, person.Appearance!, true)
                && picture.Drawn == Stable.Hash(Likeness.Drawn(db, person.Appearance!, false))) sameDrawn++;
        }

        Say.Check(direct == covered.Count, $"5.2 the poster's person straight from the saved look is the hook's: {direct} of {covered.Count}");
        Say.Check(pictured == covered.Count && sameDrawn == covered.Count, $"5.2 pictures made {pictured}, and drawn again the same {sameDrawn}, of {covered.Count}");

        string? Part(string id, string part) => looks[id].Loadout!.Appearance.Record.Strings.TryGetValue(part, out var v) && v.Length > 0 ? v : null;

        // (a) and (b).
        var always = LookLock.Base!;
        LookLock.Base = always with { Identities = Lab.Who.All.ToDictionary(i => i.Key, i => i.Value with { Seed = i.Value.Seed ^ 0x2AAAAAAA }).ToFrozenDictionary(StringComparer.Ordinal) };
        int changed = covered.Count(id => Print.Finished(PosterOf(b, id)) != want[id]);
        Say.Check(changed >= covered.Count * 9 / 10, $"5.2a control, seeds changed and no saved look: {changed} of {covered.Count} differ (at least 90%)");
        var refused = covered.Where(id => LookStore.Read(stores[id].Look, db.Find) is null).ToList();
        Say.Check(refused.Count == 0, $"5.2a no look refused: {refused.Count} refused {Lab.Names(refused.Take(8))}");
        LookLock.Looks = stores.ToFrozenDictionary(StringComparer.Ordinal);
        var bad = covered.Where(id => Print.Finished(PosterOf(b, id)) != want[id]).ToList();
        foreach (string id in bad.Take(8)) Console.WriteLine($"  saved look differs: {Lab.Names([id])}: {Lab.FirstDifferences(want[id], Print.Finished(PosterOf(b, id)))}");
        Say.Check(bad.Count == 0, $"5.2a the saved look is the person made: {covered.Count - bad.Count} of {covered.Count} ({bytes / covered.Count} bytes each)");
        LookLock.Looks = FrozenDictionary<string, Locked>.Empty;
        LookLock.Base = always;
        var already = covered.Where(id => LookStore.Parts.Any(p => Part(id, p) is { } v && db.Find(v) is null)).ToList();
        Say.Check(already.Count >= 7 && !already.Any(bad.Contains) && !already.Any(refused.Contains),
            $"5.2b looks that already name a missing part: {already.Count} (at least 7), all equal: {Lab.Names(already)}");

        // (c) and (d).
        CharacterCold Made(string id, LookStore.Stored stored) =>
            Finish(b, id, data.Appearances!.Create(id, stored.Loadout, stored.Shaved), FactionOf(data, id));
        static string NoPartText(string text, string part)
        {
            string[] leave = [$"Appearance.Record.Strings[{part}]=", part switch { "head" => "Appearance.HeadId=", "beard" => "Appearance.BeardId=", _ => "Appearance.HairId=" }];
            return string.Join('\n', text.Split('\n').Where(l => !leave.Any(x => l.StartsWith(x, StringComparison.Ordinal))));
        }

        var goneLooks = new HashSet<string>(StringComparer.Ordinal);
        var (gone, goneRefused, later, laterSame, shows, showsDiffer) = (new Dictionary<string, int>(), 0, 0, 0, new Dictionary<string, int>(), 0);
        var problems = new List<string>();
        foreach (string id in covered)
            foreach (string part in LookStore.Parts)
            {
                if (Part(id, part) is not { } v || db.Find(v) is null) continue;

                gone[part] = gone.GetValueOrDefault(part) + 1;
                goneLooks.Add(id);
                if (LookStore.Read(stores[id].Look, x => x == v ? null : db.Find(x)) is null) goneRefused++;
                else problems.Add($"(c) not refused: {Lab.Names([id])} {part}");

                later++;
                var kept = LookStore.Read(LookStore.Write(looks[id].Loadout!, looks[id].Shaved, x => x == v ? null : db.Find(x)), db.Find);
                var reference = LookStore.Read(stores[id].Look, db.Find);
                var normal = LookStore.Read(stores[id].Look, db.Find);
                if (kept is null || reference is null || normal is null) { problems.Add($"(d) refused: {Lab.Names([id])} {part}"); continue; }
                reference.Loadout.Appearance.Record.Strings[part] = "no-such-part-bountydossiers";
                string keptText = NoPartText(Print.Finished(Made(id, kept)), part);
                string referenceText = NoPartText(Print.Finished(Made(id, reference)), part);
                if (keptText == referenceText) laterSame++;
                else problems.Add($"(d) differs: {Lab.Names([id])} {part}: {Lab.FirstDifferences(referenceText, keptText)}");

                var made = Made(id, normal);
                var drawn = made.Appearance!;
                var shown = part switch { "head" => drawn.Head, "beard" => drawn.Beard, _ => drawn.Hair };
                var firstHead = part != "head" ? null : drawn.Race.GetReferences($"heads {(drawn.Female ? "female" : "male")}")
                    .Select(h => db.Find(h.TargetStringId)).FirstOrDefault(h => h is not null);
                if (shown?.StringId != v || part == "head" && firstHead?.StringId == v) continue;
                shows[part] = shows.GetValueOrDefault(part) + 1;
                if (NoPartText(Print.Finished(made), part) != keptText) showsDiffer++;
                else problems.Add($"(d) control shows no difference: {Lab.Names([id])} {part}");
            }

        foreach (string p in problems.Take(8)) Console.WriteLine("  " + (p.Length > 360 ? p[..360] : p));
        string Counts(Dictionary<string, int> c) => string.Join(", ", LookStore.Parts.Select(p => $"{p} {c.GetValueOrDefault(p)}"));
        int goneAll = gone.Values.Sum(), showAll = shows.Values.Sum();
        Say.Check(goneAll > 0 && goneRefused == goneAll && goneLooks.Count >= 100 && LookStore.Parts.All(p => gone.GetValueOrDefault(p) >= 1),
            $"5.2c a part goes missing later: {goneRefused} of {goneAll} refused ({Counts(gone)}; {goneLooks.Count} looks)");
        Say.Check(later > 0 && laterSame == later, $"5.2d a missing part appears later: {laterSame} of {later} drawn as saved");
        Say.Check(showAll > 0 && showsDiffer == showAll && LookStore.Parts.All(p => shows.GetValueOrDefault(p) >= 1),
            $"5.2d control: where the part shows, the person with it differs for {showsDiffer} of {showAll} ({Counts(shows)})");

        // (e).
        int items = 0, itemsRefused = 0, racesRefused = 0;
        foreach (string id in covered.Where(id => looks[id].Loadout!.Clothing.Count > 0).Where((_, i) => i % 5 == 0).Take(40))
        {
            items++;
            string item = looks[id].Loadout!.Clothing[0].Record.StringId, race = looks[id].Loadout!.Race.StringId;
            if (LookStore.Read(stores[id].Look, x => x == item ? null : db.Find(x)) is null) itemsRefused++;
            if (LookStore.Read(stores[id].Look, x => x == race ? null : db.Find(x)) is null) racesRefused++;
        }

        Say.Check(items >= 20 && itemsRefused == items && racesRefused == items, $"5.2e a missing item refused {itemsRefused} of {items}, a missing race {racesRefused} of {items} (at least 20)");

        // (f).
        byte[] sample = stores[covered[0]].Look;
        var lengths = Enumerable.Range(0, 250).Select(k => (int)((long)k * sample.Length / 250)).Distinct().ToList();
        int cut = lengths.Count(n => LookStore.Read(sample[..n], db.Find) is null), flips = 0;
        for (int i = 0; i < sample.Length; i++)
        {
            byte[] copy = [.. sample];
            copy[i] ^= 0xFF;
            try { LookStore.Read(copy, db.Find); flips++; }
            catch (Exception e) { Console.WriteLine($"  byte {i}: {e.GetType().Name}"); }
        }

        byte[] old = [.. sample];
        old[0] = 1;
        Say.Check(lengths.Count >= 200 && cut == lengths.Count && flips == sample.Length && LookStore.Read([], db.Find) is null && LookStore.Read(old, db.Find) is null,
            $"5.2f damaged: {cut} of {lengths.Count} cut short refused (200), {flips} of {sample.Length} one-byte changes read without an exception, empty and another format refused");

        // A look that cannot be rebuilt is not used by the hook: the identity is.
        long notRebuilt = LookLock.NotRebuilt;
        LookLock.Looks = new Dictionary<string, Locked> { [covered[0]] = stores[covered[0]] with { Look = old } }.ToFrozenDictionary(StringComparer.Ordinal);
        string fallback = Print.Finished(PosterOf(b, covered[0]));
        LookLock.Looks = FrozenDictionary<string, Locked>.Empty;
        Say.Check(fallback == want[covered[0]] && LookLock.NotRebuilt > notRebuilt, "5.2f the hook falls back to the identity when the saved look cannot be rebuilt, and counts it");

        // The text is the same whatever language the computer uses (the hash is kept in the save).
        var here = System.Globalization.CultureInfo.CurrentCulture;
        var hash = new HashSet<ulong>();
        foreach (string language in (string[])["en-US", "de-DE", "fr-FR", "ar-SA"])
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo(language);
            hash.Add(Stable.Hash(string.Concat(covered.Take(40).Select(id => Likeness.Drawn(db, looks[id], false)))));
        }

        string german = 1.5f.ToString(new System.Globalization.CultureInfo("de-DE"));
        System.Globalization.CultureInfo.CurrentCulture = here;
        Say.Check(hash.Count == 1 && german == "1,5", $"what is drawn is the same text in 4 languages ({hash.Count} different; control: German writes 1.5 as {german})");
    }

    #endregion

    #region 5.3 Finished people

    internal static void People(ulong seed)
    {
        Lab.Setup();
        using var b = Lab.MakeWorld(null, seed);
        b.EnsurePools();
        var (data, db) = (b.Data, Lab.Db);
        var todo = data.Sites.Where(s => Lab.Predict(b, s).People.Count > 0).Select(s => s.Index).ToList();
        var (residents, bars, coloured) = (new HashSet<string>(), new HashSet<string>(), new HashSet<string>());
        int compared = 0, equal = 0, notCovered = 0, pulses = 0, kept = 0, shown = 0;
        var problems = new List<string>();
        var error = b.Run(w =>
        {
            foreach (int index in todo)
            {
                Seen.Reset(true);
                Lab.LoadTown.Invoke(b.Population, [w, data.Sites[index], b.StateOf(index)]);
                Seen.On = false;
                var planned = new HashSet<object>(Seen.Plans, ReferenceEqualityComparer.Instance);
                foreach (var (_, built, squad) in Seen.Made.Where(m => planned.Contains(m.Plan)))
                    foreach (var id in squad.Members)
                    {
                        if (w.Characters.Cold(id.Slot) is not { } c || !Lab.Who.All.ContainsKey(c.RecordId)) continue;
                        if (!Lab.Who.Covered(c.RecordId)) { notCovered++; continue; }
                        compared++;
                        (Lab.Get(built, "Home") is null ? bars : residents).Add(c.RecordId);
                        if (db.Find(data.Factions[c.Faction].Id)?.ReferenceCount("color") > 0) coloured.Add(c.RecordId);
                        var poster = PosterOf(b, c.RecordId);
                        string want = Print.Finished(poster), real = Print.Finished(c);
                        if (want == real) equal++;
                        else problems.Add($"{Lab.Names([c.RecordId])} in {data.Sites[index].Record.Name}: {Lab.FirstDifferences(want, real)}");

                        // The mod's own list: the poster's picture does not pulse for the person it becomes (gear, face, limbs).
                        if (Likeness.Drawn(db, poster.Appearance!, false) != Likeness.Drawn(db, c.Appearance!, false)) pulses++;

                        // A picture of someone who exists shows exactly them.
                        var found = new Found(KeptIn.World, id, default, false, false, false, false, false, c, null, null);
                        if (Likeness.Now(data, c.RecordId, found.Parts(data)!, 1, 2) is not { } picture) { problems.Add($"no picture of {Lab.Names([c.RecordId])}"); continue; }
                        kept++;
                        if (Likeness.Show(b.Population, data, Lab.Who, c.RecordId, picture) is { } again
                            && Likeness.Drawn(db, again.Look, true) == Likeness.Drawn(db, c.Appearance!, true)
                            && !Likeness.Differs(data, picture, found.Parts(data)!)) shown++;
                        else problems.Add($"the picture of {Lab.Names([c.RecordId])} differs from them");
                    }
            }
        });
        Seen.On = false;
        foreach (string p in problems.Take(8)) Console.WriteLine("  " + (p.Length > 420 ? p[..420] : p));
        Say.Check(error is null && equal == compared && compared > 0,
            $"5.3 world {seed}: the finished person equals the poster for {equal} of {compared} covered people ({todo.Count} towns made; not covered and left out: {notCovered})");
        Say.Check(error is null && compared > 0 && pulses == 0, $"5.3 world {seed}: {pulses} of {compared} would pulse on the day they are made");
        Say.Check(error is null && compared > 0 && kept == compared && shown == compared,
            $"5.3 world {seed}: pictures of the real people made {kept}, and drawn again exactly the same {shown}, of {compared}");
        Say.Check(compared >= 200 && residents.Count >= 20 && bars.Count >= 20 && coloured.Count >= 3,
            $"5.3 world {seed} cover: {compared} (200), {residents.Count} residents (20), {bars.Count} bar (20), {coloured.Count} in a faction with colours (3)");
    }

    #endregion

    #region 5.6 A failed load

    internal static void FailedLoad()
    {
        Lab.Setup(seen: false);
        var ids = Covered.Take(2).ToList();
        using var a = Lab.MakeWorld(null, 606, mod: true);
        var looks = ids.Select(id => Likeness.Roll(a.Data, Lab.Who, id)!).ToList();

        // Two different saves: each has a look for the same person, told apart by its seed.
        byte[] File(int mark) => Bytes(new Dictionary<string, Dossier> { [ids[0]] = new Dossier { Locked = looks[0] with { Seed = mark } } });
        int? Used() => LookLock.Looks.GetValueOrDefault(ids[0])?.Seed;

        a.Mod!.Read(new MemoryStream(File(111)));
        Say.Check(Used() is null, "5.6 reading a save alone gives the hook nothing");
        a.Mod.Ready(a.World, true);
        Say.Check(Used() == 111 && DossierSystem.Current == a.Mod, $"5.6 world A runs: the hook uses its look ({Used()})");

        using (var b = Lab.MakeWorld(null, 607, mod: true))
        {
            b.Mod!.Read(new MemoryStream(File(222)));
            byte[] saved = Bytes(a.Mod);
            Say.Check(Used() == 111 && DossierSystem.Current == a.Mod && saved.AsSpan().SequenceEqual(File(111)),
                $"5.6 world B is built and read, then its load fails: the hook still uses A's look ({Used()}), and A saves the same {saved.Length} bytes");

            // The control: M0's way gives A the other save's look.
            typeof(DossierSystem).GetMethod("PublishLooks", Lab.Any)!.Invoke(b.Mod, null);
            bool caught = Used() != 111;
            a.Mod.Ready(a.World, true);
            Say.Check(caught && Used() == 111, "5.6 control: publishing while reading (M0's way) is seen as wrong");
        }

        using var c = Lab.MakeWorld(null, 608, mod: true);
        c.Mod!.Read(new MemoryStream(File(333)));
        c.Mod.Ready(c.World, true);
        Say.Check(Used() == 333 && DossierSystem.Current == c.Mod, $"5.6 world C is told it is ready: the hook uses C's ({Used()})");

        using var d = Lab.MakeWorld(null, 609, mod: true);
        Say.Check(Used() == 333, "5.6 a world with no save data, not running yet, changes nothing");
        d.World.RunTick();
        Say.Check(Used() is null && DossierSystem.Current == d.Mod, "5.6 a world never told it is ready publishes on its first tick, and has no looks of its own");
        a.World.RunTick();
        Say.Check(Used() == 111 && DossierSystem.Current == a.Mod, "5.6 back in world A: its own look again");

        // A bad save starts fresh, and never throws.
        a.Mod.Read(new MemoryStream([9, 9, 9]));
        Say.Check(Bytes(a.Mod).AsSpan().SequenceEqual(Bytes(new Dictionary<string, Dossier>())), "5.6 damaged data starts fresh without throwing");
    }

    static byte[] Bytes(IReadOnlyCollection<KeyValuePair<string, Dossier>> dossiers)
    {
        var m = new MemoryStream();
        DossierFile.Write(m, dossiers);
        return m.ToArray();
    }

    static byte[] Bytes(DossierSystem system)
    {
        var m = new MemoryStream();
        system.Write(m);
        return m.ToArray();
    }

    #endregion
}
