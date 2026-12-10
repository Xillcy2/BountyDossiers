using System.Reflection;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace BountyDossiersCheck;

/// <summary>
/// M4: what other mods are told (<see cref="Api"/>). PASS RULE, written before the first run: for every target, at every moment, the answer is null
/// for nobody on our posters, else whether the RUNNING world's dossier has part 1. Each kind of moment is also checked by name.
/// </summary>
static class ApiCheck
{
    static byte[] Empty()
    {
        var stream = new MemoryStream();
        DossierFile.Write(stream, new SortedDictionary<string, Dossier>(StringComparer.Ordinal));
        return stream.ToArray();
    }

    internal static void Run()
    {
        Lab.Setup(seen: false);
        var posters = Lab.Catalog.Posters.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToList();

        // One person's only poster belongs to another mod: the player cannot open it here, so nothing of theirs may be hidden.
        var taken = posters.Where(p => p.Target is not null).GroupBy(p => p.Target!).First(g => g.Count() == 1).Single();
        PosterText.SetOurs(posters.Where(p => p != taken));
        var people = posters.Where(p => p != taken && p.Target is not null).Select(p => p.Target!).ToHashSet();
        var none = Lab.Catalog.Targets.Where(t => !people.Contains(t)).ToList();
        Say.Check(DossierSystem.Current is null && Lab.Catalog.Targets.All(t => Api.LocationKnown(t) is null),
            "14.1 before any world has run (so also when the mod could not start): null for everyone");

        using var s = new BuyingCheck.Stage(661);
        var (w, mod) = (s.W, s.Mod);
        int Wrong(DossierSystem running) =>
            Lab.Catalog.Targets.Count(t => Api.LocationKnown(t) != (people.Contains(t) ? running.Of(t).Lead is not null : null));

        Say.Check(people.Count > 100 && none.Count > 100 && people.All(t => Api.LocationKnown(t) == false) && none.All(t => Api.LocationKnown(t) is null)
            && Api.LocationKnown(taken.Target!) is null,
            $"14.2 people: false for the {people.Count} on our posters, null for the {none.Count} others, one whose poster is another mod's included");
        bool threw = false;
        bool? nobody = null;
        try { nobody = Api.LocationKnown(null!); }
        catch (Exception) { threw = true; }
        Say.Check(!threw && nobody is null && Api.LocationKnown("") is null && Api.LocationKnown("nobody") is null,
            "14.2 no id, an empty one and an unknown one: null");

        var home = posters.First(p => p != taken && p.Target is { } t && mod.Look(w, t).Standing == Standing.Home && Lab.Who.Covered(t));
        string person = home.Target!;
        s.Give(home.Id);
        s.AtBar();
        s.Open(home.Id);
        bool before = Api.LocationKnown(person) == false && Api.DossierPurchased(person) == false;
        long tick = w.Tick;
        s.Buy(home.Id, person, Part.Location);
        Say.Check(before && w.Tick == tick && Api.LocationKnown(person) == true && Api.DossierPurchased(person) == true && Wrong(mod) == 0,
            $"14.3 bought while paused: false with their poster open, then true at once ({Wrong(mod)} wrong)");
        var normal = Options.Current;
        Options.Current = normal with { MapCircles = false };
        Say.Check(Api.LocationKnown(person) == true, "14.3 circles off on the map: the same");
        Options.Current = normal;
        byte[] file = s.File();
        var sold = mod.Of(person);

        using (var other = Lab.MakeWorld(null, 662, mod: true))
        {
            other.Mod!.Read(new MemoryStream(Empty()));
            Say.Check(Api.LocationKnown(person) == true && Wrong(mod) == 0,
                "14.4 another world is built and read, then its load fails: the running world's answers");

            // Any thread may ask while the world changes.
            int bad = 0;
            long asked = 0;
            using var stop = new CancellationTokenSource();
            var asking = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            {
                while (!stop.IsCancellationRequested)
                {
                    if (Api.LocationKnown(person) is null || Api.LocationKnown(none[0]) is not null) Interlocked.Increment(ref bad);
                    Interlocked.Increment(ref asked);
                }
            })).ToArray();
            for (int i = 0; i < 50; i++) { other.Mod.Ready(other.World, false); mod.Ready(w, true); }
            SpinWait.SpinUntil(() => Interlocked.Read(ref asked) > 1000, 5000);
            stop.Cancel();
            Task.WaitAll(asking);
            Say.Check(bad == 0 && asked > 1000, $"14.4 asked {asked} times from 4 threads while the world changed 100 times: {bad} wrong");

            other.Mod.Ready(other.World, false);
            Say.Check(Api.LocationKnown(person) == false && Api.DossierPurchased(person) == false && Wrong(other.Mod) == 0, "14.5 a new game: false again");
        }

        using (var title = Lab.MakeWorld(null, 663, mod: true))
        {
            mod.Ready(w, true);
            bool known = Api.LocationKnown(person) == true;
            title.World.RunTick();   // the main menu's world is never told it is ready
            Say.Check(known && Api.LocationKnown(person) == false && Wrong(title.Mod!) == 0, "14.5 the main menu's world: false");
        }

        mod.Read(new MemoryStream(file));
        mod.Ready(w, true);
        Say.Check(Api.LocationKnown(person) == true && Api.DossierPurchased(person) == true && Wrong(mod) == 0, "14.5 a load with part 1: true, before any step");
        mod.Read(new MemoryStream(Empty()));
        mod.Ready(w, true);
        Say.Check(Api.LocationKnown(person) == false && Wrong(mod) == 0, "14.5 a load without it: false");

        mod.Read(new MemoryStream(file));
        mod.Ready(w, true);
        var pools = Members.Pools(s.B.Population, s.B.Data)!;
        var sites = sold.Lead!.Places.Select(x => s.B.Data.Sites.Single(t => t.InstanceId == x.Id).Index).ToList();
        s.Change(_ => { foreach (int site in sites) pools[site] = new SitePools { Started = true }; });
        s.AtBar();
        s.Open(home.Id);
        Say.Check(mod.View is { News: RumourNews.Refunded } && Api.LocationKnown(person) == false && Api.DossierPurchased(person) == true && Wrong(mod) == 0,
            $"14.6 refunded: false again ({mod.View?.News})");

        var open = typeof(Api).GetMembers(BindingFlags.Public | BindingFlags.Static | BindingFlags.DeclaredOnly);
        Say.Check(open.Length == 2 && open.OfType<MethodInfo>().All(m => m.ReturnType == typeof(bool?)
            && m.GetParameters() is [{ ParameterType: var parameter }] && parameter == typeof(string))
            && open.Select(member => member.Name).ToHashSet().SetEquals(["LocationKnown", "DossierPurchased"])
            && typeof(Api) is { IsPublic: true, FullName: "BountyDossiers.Api" },
            "14.7 other mods receive only location and purchase evidence");
    }
}
