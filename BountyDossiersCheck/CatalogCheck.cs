using BountyDossiers.Game;
using Meitou.Content;
using Meitou.Data;

namespace BountyDossiersCheck;

/// <summary>
/// Step 4: the catalog against the lists a separate Python reader made from the same files (<c>bounty-dossier/m1/posters-*.tsv</c>).
/// PASS RULE, written before the first run: for each list, the same posters and the same person (or none) for every one of them; 24 of 30 posters
/// (base game) and 112 of 142 (the owner's list) have a person; every checked table row whose poster and person are in the owner's list is used.
/// CONTROLS: a catalog with one row changed, and one with a row missing, must not compare equal.
/// </summary>
static class CatalogCheck
{
    internal static void Run(string folder)
    {
        var install = GameInstall.Locate() ?? throw new DirectoryNotFoundException("Kenshi folder not found");
        List(LoadOrder.BaseGame(install), Path.Combine(folder, "posters-vanilla.tsv"), "base game", 24, 30, null);
        List(LoadOrder.FromInstall(install), Path.Combine(folder, "posters-owner.tsv"), "owner's list", 112, 142, 111);
    }

    static void List(LoadOrder order, string file, string title, int withPerson, int all, int? people)
    {
        var want = File.ReadAllLines(file).Select(l => l.Split('\t')).ToDictionary(p => p[0], p => p[1], StringComparer.Ordinal);
        var db = GameDatabase.Load(order);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var catalog = Catalog.Build(db);
        double ms = watch.Elapsed.TotalMilliseconds;
        var got = catalog.Posters.Values.ToDictionary(p => p.Id, p => p.Target ?? "-", StringComparer.Ordinal);
        var differences = Differences(want, got);
        foreach (string d in differences.Take(12)) Console.WriteLine("  " + d);
        Say.Check(want.Count == all && differences.Count == 0, $"{title}: {got.Count} posters, {differences.Count} rows differ from the separate list of {want.Count} ({ms:F0} ms to build)");
        int found = got.Values.Count(t => t != "-");
        int different = got.Values.Where(t => t != "-").Distinct().Count();
        Say.Check(found == withPerson && got.Count == all && (people is null || different == people),
            $"{title}: {found} of {got.Count} posters have a person ({withPerson} of {all}), {different} different people; {catalog.Targets.Count} targets in all");

        var usable = BountyDossiers.Core.PosterTable.Rows.Where(r => got.ContainsKey(r.Key) && catalog.Targets.Contains(r.Value)).ToList();
        Say.Check(usable.Count > 0 && usable.All(r => got[r.Key] == r.Value),
            $"{title}: {usable.Count} of {BountyDossiers.Core.PosterTable.Rows.Count} checked rows are in this list, {usable.Count(r => got[r.Key] == r.Value)} used");

        string some = got.First(g => g.Value != "-").Key;
        var changed = new Dictionary<string, string>(got, StringComparer.Ordinal) { [some] = "someone-else" };
        var missing = new Dictionary<string, string>(got, StringComparer.Ordinal);
        missing.Remove(some);
        Say.Check(Differences(want, changed).Count == differences.Count + 1 && Differences(want, missing).Count == differences.Count + 1,
            $"{title}: controls, one changed row and one missing row are both seen");
    }

    /// <summary>
    /// Found by the review: the game translates record names. With each of Kenshi's own translation files loaded by the game, the catalog must find the
    /// same people, and the identities, locked looks, leads and strengths must be the same data. CONTROL: the translation really renamed the posters.
    /// </summary>
    internal static void Languages()
    {
        Lab.Setup(seen: false);
        string Text()
        {
            var catalog = Catalog.Build(Lab.Db);
            var who = Identities.Build(Lab.Base, catalog.Targets, Lab.Install.Root);
            var text = new System.Text.StringBuilder();
            foreach (var p in catalog.Posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal)) text.Append(p.Id).Append('>').Append(p.Target).Append('\n');
            foreach (var (id, i) in who.All.OrderBy(i => i.Key, StringComparer.Ordinal))
            {
                text.Append(id).Append(' ').Append(i.Seed).Append(' ').Append(i.Faction).Append(' ').Append(who.Covered(id)).Append('\n');
                if (!who.Covered(id) || Likeness.Roll(Lab.Base, who, id) is not { } locked || Likeness.Rebuild(Lab.Base, id, locked.Look) is not { } look) continue;
                var strength = Fight.Expected(Lab.Base, Lab.Db.Find(id)!, look, [Lab.Base.Bodies.Race(look.Race)], 0, 0)!;
                text.Append("look ").Append(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(locked.Look))).Append(' ')
                    .Append(string.Join(",", strength.Weapons)).Append('\n').Append("drawn ").Append(BountyDossiers.Core.Stable.Hash(Likeness.Drawn(Lab.Db, look, false))).Append('\n');
            }

            return text.ToString();
        }

        string english = Text();
        var wanted = Catalog.Build(Lab.Db).Posters.Values.ToDictionary(p => p.Id, p => p.Name, StringComparer.Ordinal);
        Say.Check(english.Split('\n').Count(l => l.StartsWith("look ", StringComparison.Ordinal)) == 314, "languages set-up: 314 looks in English");
        int languages = 0;
        foreach (string folder in Directory.GetDirectories(Path.Combine(Lab.Install.Root, "locale")).Order(StringComparer.Ordinal))
        {
            string code = Path.GetFileName(folder), file = Path.Combine(folder, code + ".translation");
            if (code == "en_GB" || !File.Exists(file)) continue;
            Lab.Db.LoadTranslation(file);
            languages++;
            var renamed = Lab.Db.OfType(Meitou.Data.Fcs.FcsRecordType.Item).Count(r => BountyDossiers.Core.Posters.IsPoster(Catalog.Number(r, "item function"), r.BaseName)
                && !BountyDossiers.Core.Posters.IsPoster(Catalog.Number(r, "item function"), r.Name));
            string text = Text();
            var posters = Catalog.Build(Lab.Db).Posters;
            string example = posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal).Where(p => p.Name != wanted[p.Id]).Select(p => $"{wanted[p.Id]} is shown as {p.Name}").FirstOrDefault() ?? "";
            Say.Check(renamed >= 20 && text == english && posters.Values.All(p => p.Name.Length > 0),
                $"{code}: {renamed} posters renamed by the translation (control, 20); the same data as in English: {text == english} ({example})");
            if (text != english) Console.WriteLine("  " + Lab.FirstDifferences(english, text));
        }

        Say.Check(languages >= 8, $"languages: {languages} of Kenshi's translations loaded (8)");
    }

    static List<string> Differences(Dictionary<string, string> want, Dictionary<string, string> got) =>
        [.. want.Keys.Union(got.Keys).Where(k => want.GetValueOrDefault(k) != got.GetValueOrDefault(k)).Order(StringComparer.Ordinal)
            .Select(k => $"{k}: separate list {want.GetValueOrDefault(k) ?? "(no such poster)"}, catalog {got.GetValueOrDefault(k) ?? "(no such poster)"}")];
}
