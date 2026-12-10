using System.Collections;
using System.Numerics;
using System.Reflection;
using System.Runtime.Loader;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data;
using Meitou.Simulation;

namespace BountyDossiersCheck;

/// <summary>
/// M4: Quest Log's real DLL and tracker in a real world beside this mod, in a load context of its own as in the game (only the game's DLLs are
/// shared), so nothing here references it. PASS RULE, written before the first run: at each of its updates, the people whose places it hides are
/// exactly those <see cref="Api"/> answers false for, and it has no position for any of them. Control: with its link off, it shows those places.
/// </summary>
static class LinkCheck
{
    sealed class Apart() : AssemblyLoadContext("mod QuestLog") { protected override Assembly? Load(AssemblyName name) => null; }

    internal static void Run(string dll)
    {
        var questLog = new Apart().LoadFromAssemblyPath(dll);
        Type Of(string name) => questLog.GetType("QuestLog." + name, throwOnError: true)!;
        object? Get(object? of, string name) => of?.GetType().GetProperty(name)!.GetValue(of);

        Lab.Setup(seen: false);
        PosterText.SetOurs(Lab.Catalog.Posters.Values);
        var store = Of("Data.CatalogStore");
        string problem = "";
        store.GetMethod("Start")!.Invoke(null, [Lab.Db, (Action<string>)(_ => { }), (Action<string>)(e => problem = e)]);
        object? Entries() => store.GetProperty("Current")!.GetValue(null);
        SpinWait.SpinUntil(() => Entries() is not null || problem.Length > 0, 60000);
        var catalog = Entries() ?? throw new InvalidOperationException("INVALID: Quest Log's list was not built: " + problem);
        var bounties = ((IEnumerable)Get(catalog, "Entries")!).Cast<object>().Where(e => ((string)Get(e, "Id")!).StartsWith("Bounties:", StringComparison.Ordinal))
            .ToDictionary(e => (string)Get(e, "Subject")!, StringComparer.Ordinal);

        Lab.Other = b => (ITickSystem)Activator.CreateInstance(Of("Live.Tracker"), b)!;
        using var s = new BuyingCheck.Stage(661);
        Lab.Other = null;
        var (w, mod) = (s.W, s.Mod);
        var published = Of("Live.Tracker").GetField("Published")!;
        var position = Of("Live.QuestSnapshot").GetMethod("PositionOf", [Of("Data.QuestEntry")])!;
        object Snap() => published.GetValue(null)!;
        long TickOf(object snap) => (long)Get(snap, "Tick")!;
        HashSet<string> Hidden(object snap) => [.. (IEnumerable<string>)Get(snap, "HiddenPlaces")!];
        Vector3? Place(object snap, string person) => (Vector3?)position.Invoke(snap, [bounties[person]]);
        bool Loaded(object snap, string person) => ((IEnumerable)Get(Get(snap, "Loaded"), "Values")!).Cast<object>().Any(n => (string)Get(n, "RecordId")! == person);

        // Quest Log updates on its own beat. Nothing is compared before it has.
        int Update()
        {
            long from = TickOf(Snap());
            int ticks = 0;
            while (TickOf(Snap()) == from && ticks < 400) { w.RunTick(); ticks++; }
            if (TickOf(Snap()) == from) throw new InvalidOperationException("INVALID: Quest Log did not update");
            return ticks;
        }

        List<string> Wrong(object snap)
        {
            var hidden = Hidden(snap);
            return [.. bounties.Keys.Where(p => hidden.Contains(p) != (Api.LocationKnown(p) == false) || (hidden.Contains(p) && Place(snap, p) is not null))];
        }

        Update();
        var first = Snap();
        var of = Lab.Catalog.Posters.Values.Select(p => p.Target).OfType<string>().ToHashSet();
        int open = bounties.Keys.Count(p => !of.Contains(p) && Place(first, p) is not null);
        Say.Check(Hidden(first).SetEquals(of) && of.Count > 100 && Wrong(first).Count == 0 && open > 100,
            $"15.1 nothing bought: all {of.Count} people on posters are hidden, {Wrong(first).Count} of {bounties.Count} bounties wrong, {open} others still have a place");

        var poster = Lab.Catalog.Posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal)
            .First(p => p.Target is { } t && bounties.ContainsKey(t) && Loaded(first, t) && mod.Look(w, t).Standing == Standing.Seen);
        string person = poster.Target!;
        s.Give(poster.Id);
        s.AtBar();
        s.Open(poster.Id);
        s.Buy(poster.Id, person, Part.Location);
        bool waits = Api.LocationKnown(person) == true && Hidden(Snap()).Contains(person) && Place(Snap(), person) is null;
        Say.Check(waits, "15.2 bought while paused, someone here: Bounty Dossiers knows at once, Quest Log still hides it until its next update");
        int ticks = Update();
        var bought = Snap();
        Say.Check(ticks <= 151 && Place(bought, person) is { } at && Loaded(bought, person) && mod.Look(w, person).Found is { } found
            && Vector3.Distance(at, w.Characters.Next[found.Id.Slot].Position) < 100 && Wrong(bought).Count == 0 && Hidden(bought).Count == of.Count - 1,
            $"15.2 after {ticks} ticks (at most 5 seconds): their exact place shows, and the other {Hidden(bought).Count} stay hidden ({Wrong(bought).Count} wrong)");

        byte[] file = s.File();
        mod.Read(new MemoryStream(Empty()));
        mod.Ready(w, true);
        Update();
        Say.Check(Hidden(Snap()).SetEquals(of) && Wrong(Snap()).Count == 0, "15.3 a load without part 1: hidden again at the next update");
        mod.Read(new MemoryStream(file));
        mod.Ready(w, true);
        Update();
        Say.Check(Place(Snap(), person) is not null && Wrong(Snap()).Count == 0, "15.3 a load with it: shown");

        // The control: the same check with Quest Log's link off must see places it would have missed.
        mod.Read(new MemoryStream(Empty()));
        mod.Ready(w, true);
        Of("Live.PlaceLink").GetField("ask", BindingFlags.Static | BindingFlags.NonPublic)!.SetValue(null, null);
        Update();
        Say.Check(Hidden(Snap()).Count == 0 && Place(Snap(), person) is not null && Wrong(Snap()).Count > 100,
            $"15.4 control: with the link off, {of.Count(p => bounties.ContainsKey(p) && Place(Snap(), p) is not null)} of their places show, and this check sees {Wrong(Snap()).Count} wrong");
    }

    static byte[] Empty()
    {
        var stream = new MemoryStream();
        DossierFile.Write(stream, new SortedDictionary<string, Dossier>(StringComparer.Ordinal));
        return stream.ToArray();
    }
}
