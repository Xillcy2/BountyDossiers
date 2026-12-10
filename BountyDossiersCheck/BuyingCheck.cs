using System.Numerics;
using System.Reflection;
using BountyDossiers;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data.Gameplay;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace BountyDossiersCheck;

/// <summary>
/// Step 7 (bounty-dossier/m1/rules.md): a script in a real world, with the mod's own system in the game's own order. The buyer is a person the game
/// made, given to the player, beside a barkeep the game made. Each part runs in its own process.
/// </summary>
static class BuyingCheck
{
    internal sealed class Stage : IDisposable
    {
        internal readonly Lab.Bench B;
        internal readonly CharacterId Buyer, Keeper, Stranger;
        internal readonly Vector3 Bar;
        internal World W => B.World;
        internal DossierSystem Mod => B.Mod!;

        internal Stage(ulong seed, int threads = 1, long cats = 1_000_000, string? save = null)
        {
            B = Lab.MakeWorld(save, seed, threads, mod: true);
            B.EnsurePools();
            Lab.Pop.GetMethod("EnsureWild", Lab.Any)!.Invoke(B.Population, [W]);
            CharacterId keeper = CharacterId.None, buyer = CharacterId.None, stranger = CharacterId.None;
            Vector3 bar = default;
            var error = B.Run(w =>
            {
                w.Player.Faction = B.Data.PlayerFaction;
                w.Player.Money = cats;
                var nearby = new Nearby(B.Data);
                int towns = 0;
                foreach (var site in B.Data.Sites)
                {
                    if (towns >= 8 && !keeper.IsNone) break;
                    if (Lab.Predict(B, site).People.Count == 0) continue;
                    Lab.LoadTown.Invoke(B.Population, [w, site, B.StateOf(site.Index)]);
                    towns++;
                    if (!keeper.IsNone) continue;
                    foreach (var squad in w.Squads.All.Where(s => s.HomeBuilding is not null && w.Characters.TryResolveNext(s.Leader, out _)))
                    {
                        var at = w.Characters.Next[squad.Leader.Slot].Position;
                        if (!nearby.Barkeep(w, at, 0.5f)) continue;
                        (keeper, bar) = (squad.Leader, at);
                        break;
                    }
                }

                // Two ordinary people of the game's own: one becomes the player's, one stays a stranger.
                for (int slot = 0; slot < w.Characters.HighWater && stranger.IsNone; slot++)
                {
                    var id = new CharacterId(slot, w.Characters.Next[slot].Generation);
                    if (id == keeper || !w.Characters.Next[slot].Alive || w.Characters.Cold(slot) is not { Animal: null, Inventory: not null, Medical: { Incapacitated: false },
                        InSomething: HeldState.None } c || Lab.Catalog.Targets.Contains(c.RecordId) || w.Squads.Find(c.SquadId)?.Leader == id) continue;
                    if (!buyer.IsNone) { stranger = id; continue; }
                    (buyer, c.IsPlayer, c.Faction) = (id, true, B.Data.PlayerFaction);
                }
            });
            if (error is not null || keeper.IsNone || stranger.IsNone) throw new InvalidOperationException($"INVALID: the stage was not set (keeper {keeper}, buyer {buyer}): {error?.Message}");
            (Keeper, Buyer, Stranger, Bar) = (keeper, buyer, stranger, bar);
            AtBar();
        }

        public void Dispose() => B.Dispose();

        internal void AtBar() => Place(Bar + new Vector3(40, 0, 0));

        /// <summary>Puts the buyer at a place and the barkeep behind their bar (they may have walked).</summary>
        internal void Place(Vector3 at) => Change(w =>
        {
            w.Characters.Next[Buyer.Slot].Position = at;
            w.Characters.Next[Keeper.Slot].Position = Bar;
        });

        internal void Change(Action<World> work)
        {
            if (B.Run(work) is { } error) throw new InvalidOperationException($"INVALID: a change failed: {error.Message}");
        }

        internal Meitou.Simulation.CharacterCold Cold(CharacterId id) => W.Characters.Cold(id.Slot)!;

        internal void Give(string poster) => Change(_ => Cold(Buyer).Inventory!.Items.Add(B.Data.Items.Create(poster) ?? throw new InvalidOperationException("no item " + poster)));
        internal void Take(string poster) => Change(_ => Cold(Buyer).Inventory!.Items.RemoveAll(i => i.Record == poster));

        /// <summary>Sends a command as the window will (the current tick) while the game is paused, and gives back the answer.</summary>
        internal Outcome Paused(SimCommand command)
        {
            long serial = Mod.Last?.Serial ?? 0;
            W.Commands.Enqueue(command);
            W.ApplyPausedInterfaceCommands();
            return Mod.Last is { } last && last.Serial > serial ? last : new Outcome(-1, "nothing happened", Refusal.None, 0);
        }

        internal Outcome Open(string poster) => Paused(new OpenPoster(poster, Buyer) { Tick = W.Tick });
        internal Outcome Buy(string poster, string target, Part part, int? price = null) =>
            Paused(new BuyPart(target, part, price ?? Price(target, part), Buyer, poster) { Tick = W.Tick });
        internal Outcome Update(string poster, string target) => Paused(new UpdatePicture(target, Buyer, poster) { Tick = W.Tick });
        internal int Price(string target, Part part) => Options.Current.Of(part).Of(Mod.Look(W, target).Reward!.Most);

        internal byte[] File()
        {
            var m = new MemoryStream();
            Mod.Write(m);
            return m.ToArray();
        }
    }

    static List<Poster> Posters => [.. Lab.Catalog.Posters.Values.Where(p => p.Target is not null).OrderBy(p => p.Id, StringComparer.Ordinal)];

    /// <summary>The world's state hash, part by part.</summary>
    static Dictionary<string, ulong> Parts(World w)
    {
        var names = (IReadOnlyList<string>)typeof(World).GetProperty("StatePartNames", Lab.Any)!.GetValue(null)!;
        var hash = typeof(World).GetMethod("StatePartHash", Lab.Any)!;
        var parts = Enumerable.Range(0, names.Count).ToDictionary(i => $"{i} {names[i]}", i => (ulong)hash.Invoke(w, [i])!);
        foreach (var (system, i) in w.Systems.OfType<IStateHashed>().Select((x, i) => (x, i)))
        {
            var one = new StateHasher();
            system.Hash(ref one);
            parts[$"system {i} {system.GetType().Name}"] = one.Value;
        }

        return parts;
    }

    /// <summary>A paused command no system handles: what the game's own paused step does by itself.</summary>
    internal sealed record Nothing : SimCommand, IPausedCommand;

    /// <summary>A command that must be refused: the reason is right, and the cats, the dossiers and the whole world's state are the same as before.</summary>
    static readonly HashSet<Refusal> s_tested = [];

    internal static void Refused(Stage s, Refusal want, string what, Func<Outcome> act)
    {
        // The game's own paused step can settle something by itself (once, CombatSystem after the buyer was moved): that comes first, so what is
        // compared is the command alone.
        s.W.Commands.Enqueue(new Nothing { Tick = s.W.Tick });
        s.W.ApplyPausedInterfaceCommands();
        long cats = s.W.Player.Money;
        byte[] file = s.File();
        ulong hash = s.W.StateHash();
        var parts = Parts(s.W);
        var got = act();
        if (s.W.StateHash() != hash)
            Console.WriteLine($"  parts of the world that changed: {string.Join(", ", Parts(s.W).Where(x => parts[x.Key] != x.Value).Select(x => x.Key))}");
        if (got.Refusal == want) s_tested.Add(want);
        Say.Check(got.Refusal == want && got.Serial > 0 && got.Paid == 0 && s.W.Player.Money == cats && s.File().AsSpan().SequenceEqual(file) && s.W.StateHash() == hash,
            $"7.1 {want}, {what}: {got.What} -> {got.Refusal}, paid {got.Paid}, cats {cats} -> {s.W.Player.Money}, the world is {(s.W.StateHash() == hash ? "the same" : "CHANGED")}");
    }

    #region 7.1 and 7.2

    internal static void Buying()
    {
        Lab.Setup(seen: false);
        using var s = new Stage(651);
        var (w, mod) = (s.W, s.Mod);
        Standing Stands(Poster p) => mod.Look(w, p.Target!).Standing;
        var home = Posters.Where(p => Stands(p) == Standing.Home && Lab.Who.Covered(p.Target!)).DistinctBy(p => p.Target).ToList();
        var seen = Posters.Where(p => Stands(p) == Standing.Seen).DistinctBy(p => p.Target).ToList();
        Say.Check(home.Count >= 4 && seen.Count >= 3, $"7 set-up: the buyer stands at a real bar; {home.Count} posters of people not made (4), {seen.Count} of people here (3)");
        var (a, b, c) = (home[0], home[1], seen[0]);
        foreach (var p in (Poster[])[a, b, home[2], home[3], c, seen[1], seen[2]]) s.Give(p.Id);

        // 7.2, someone not made yet. Everything happens while the game is paused.
        long tick = w.Tick;
        Say.Check(s.Open(a.Id) is { Refusal: Refusal.None } && mod.View is { } v0 && v0.Poster == a && v0.Standing == Standing.Home && v0.Next == Part.Location
            && v0.Button == Refusal.None && v0.Reward!.Most > 0 && mod.Of(a.Target!).Locked is not null,
            $"7.2 opening {a.Name}'s poster: {mod.View?.Standing}, next {mod.View?.Next} for {mod.View?.Price} (button {mod.View?.Button}), their look is locked");
        Refused(s, Refusal.NotNext, "part 2 before part 1", () => s.Buy(a.Id, a.Target!, Part.Strength));
        int spent = 0;
        foreach (var part in (Part[])[Part.Location, Part.Strength, Part.Likeness])
        {
            int price = s.Price(a.Target!, part);
            var (percent, least) = part switch { Part.Location => (1, 100), Part.Strength => (3, 300), _ => (5, 500) };
            long most = mod.Look(w, a.Target!).Reward!.Most;
            long byHand = Math.Max(least, (most * percent + 999) / 1000 * 10);
            long cats = w.Player.Money;
            var got = s.Buy(a.Id, a.Target!, part);
            spent += price;
            var d = mod.Of(a.Target!);
            int paid = part switch { Part.Location => d.Lead?.Paid, Part.Strength => d.Strength?.Paid, _ => d.Picture?.Paid } ?? -1;
            Say.Check(got is { Refusal: Refusal.None } && got.Paid == price && price == byHand && w.Player.Money == cats - price && paid == price && d.Known == (int)part,
                $"7.2 not made, {part}: {price} of a reward of {most} (by hand {byHand}); cats {cats} -> {w.Player.Money}; {d.Known} of 3 known");
        }

        Say.Check(w.Tick == tick, $"7.2 all of that happened while paused (tick {tick} and {w.Tick})");
        var done = mod.Of(a.Target!);
        var towns = mod.Look(w, a.Target!).Towns;
        Say.Check(done.Lead is { Kind: LeadKind.Home, MadeSince: false } lead && lead.Hours == w.GameHours
            && lead.Places.Select(p => p.Id).SequenceEqual(towns.Select(t => s.B.Data.Sites[t].InstanceId))
            && lead.Places.Zip(towns).All(x => Vector2.Distance(new Vector2(x.First.X, x.First.Z), new Vector2(s.B.Data.Sites[x.Second].Position.X, s.B.Data.Sites[x.Second].Position.Z)) <= x.First.Radius * 0.6f + 1),
            $"7.2 not made: part 1 names every town ({string.Join(", ", done.Lead?.Places.Select(p => Lab.Db.Find(p.Record)?.Name) ?? [])}), each inside its circle");
        Say.Check(done.Strength is { Real: false, OneOf: false, Stats.Count: 6 } && done.Picture is { Rolled: true } && done.Locked is not null
            && done.Picture.Look.AsSpan().SequenceEqual(done.Locked.Look), $"7.2 not made: part 2 is a range ({done.Strength?.Stats[0].Low} to {done.Strength?.Stats[0].High}; {string.Join(", ", done.Strength?.Weapons ?? [])}), part 3 is the locked look");
        Refused(s, Refusal.NothingMore, "all three known", () => s.Buy(a.Id, a.Target!, Part.Likeness));
        Refused(s, Refusal.NotAround, "updating the picture of someone not made", () => s.Update(a.Id, a.Target!));

        // 7.2, someone who is here.
        s.Open(c.Id);
        foreach (var part in (Part[])[Part.Location, Part.Strength, Part.Likeness])
        {
            int price = s.Price(c.Target!, part);
            long cats = w.Player.Money;
            var got = s.Buy(c.Id, c.Target!, part);
            Say.Check(got is { Refusal: Refusal.None } && w.Player.Money == cats - price && got.Paid == price, $"7.2 here, {part}: {price}; cats {cats} -> {w.Player.Money}");
        }

        var here = mod.Of(c.Target!);
        var found = mod.Look(w, c.Target!).Found!;
        var real = found.Parts(s.B.Data)!;
        Say.Check(here.Lead is { Kind: LeadKind.Seen, Places: [{ } circle] } && Vector2.Distance(new Vector2(circle.X, circle.Z), found.At) <= circle.Radius * 0.6f + 1,
            $"7.2 here: they are inside the circle ({Lab.Db.Find(here.Lead?.Places.FirstOrDefault()?.Record ?? "")?.Name})");
        Say.Check(here.Strength is { Real: true } strong && strong.Stats.Select(x => x.Low).SequenceEqual(Fight.Six.Select(x => real.Stats!.Stored(x))) && strong.Stats.All(x => x.Low == x.High),
            "7.2 here: part 2 is their own stats");
        Say.Check(here.Picture is { Rolled: false } shown && !Likeness.Differs(s.B.Data, shown, real) && mod.View is { Pulse: false, Update: Refusal.None },
            $"7.2 here: part 3 is them, and Update does not pulse (update {mod.View?.Update}, pulse {mod.View?.Pulse})");

        // The free update: it pulses for lost clothes, and costs nothing.
        var who = s.Cold(found.Id);
        s.Change(x =>
        {
            who.Inventory!.Items.RemoveAll(i => i.Section != "main");
            object assembly = Lab.Pop.GetField("_assembly", Lab.Any)!.GetValue(s.B.Population)!;
            assembly.GetType().GetMethod("RefreshLook", Lab.Any)!.Invoke(assembly, [who]);
        });
        s.AtBar();
        s.Open(c.Id);
        bool pulsed = mod.View!.Pulse;
        long before = w.Player.Money;
        int paidBefore = mod.Of(c.Target!).Picture!.Paid;
        var updated = s.Update(c.Id, c.Target!);
        Say.Check(pulsed && updated is { Refusal: Refusal.None, Paid: 0 } && w.Player.Money == before && mod.View is { Pulse: false } && mod.Of(c.Target!).Picture!.Paid == paidBefore
            && mod.Of(c.Target!).Picture != here.Picture, $"7.2 Update: it pulsed once their clothes were gone ({pulsed}), was free, and stopped pulsing");

        // Update needs no barkeep and no bounty.
        s.Place(s.Bar + new Vector3(3000, 0, 0));
        s.Change(_ => who.Bounties = null);
        s.Open(c.Id);
        Say.Check(mod.View is { Standing: Standing.NoBounty, Update: Refusal.None } && s.Update(c.Id, c.Target!).Refusal == Refusal.None,
            $"7.2 Update works with no barkeep near and no bounty left ({mod.View?.Standing})");
        s.AtBar();

        // 7.2 a double click, and a click stamped for the next tick (the control).
        int first = s.Price(b.Target!, Part.Location);
        long had = w.Player.Money;
        long answers = mod.Last!.Serial;
        s.Open(b.Id);
        w.Commands.Enqueue(new BuyPart(b.Target!, Part.Location, first, s.Buyer, b.Id) { Tick = w.Tick });
        w.Commands.Enqueue(new BuyPart(b.Target!, Part.Location, first, s.Buyer, b.Id) { Tick = w.Tick });
        w.ApplyPausedInterfaceCommands();
        Say.Check(w.Player.Money == had - first && mod.Last is { Refusal: Refusal.NotNext } && mod.Last.Serial == answers + 3 && mod.Of(b.Target!).Known == 1,
            $"7.2 a double click: {had} -> {w.Player.Money} (one price is {first}); the second click: {mod.Last?.Refusal}");
        int second = s.Price(b.Target!, Part.Strength);
        had = w.Player.Money;
        long serial = mod.Last!.Serial;
        w.Commands.Enqueue(new BuyPart(b.Target!, Part.Strength, second, s.Buyer, b.Id) { Tick = w.Tick + 1 });
        w.ApplyPausedInterfaceCommands();
        bool waited = mod.Last!.Serial == serial && w.Player.Money == had && mod.Of(b.Target!).Known == 1;
        w.RunTick();
        w.RunTick();
        Say.Check(waited && mod.Of(b.Target!).Known == 2 && w.Player.Money == had - second, $"7.2 control: stamped for the next tick, it waits while paused ({waited}) and is done once the game runs");

        // 7.1, the rest of the refusals.
        s.AtBar();
        var (d1, d2) = (home[2], home[3]);
        s.Open(d1.Id);
        string t1 = d1.Target!;
        Refused(s, Refusal.PriceChanged, "another price", () => s.Buy(d1.Id, t1, Part.Location, s.Price(t1, Part.Location) - 10));
        s.Change(_ => w.Player.Money = s.Price(t1, Part.Location) - 1);
        Refused(s, Refusal.NoCats, "one cat short", () => s.Buy(d1.Id, t1, Part.Location));
        s.Change(_ => w.Player.Money = 1_000_000);
        Refused(s, Refusal.NoBuyer, "a stranger", () => s.Paused(new BuyPart(t1, Part.Location, s.Price(t1, Part.Location), s.Stranger, d1.Id) { Tick = w.Tick }));
        s.Change(_ => s.Cold(s.Buyer).InSomething = HeldState.Bed);
        Refused(s, Refusal.NoBuyer, "asleep in a bed", () => s.Buy(d1.Id, t1, Part.Location));
        s.Change(_ => s.Cold(s.Buyer).InSomething = HeldState.None);
        s.AtBar();
        var unconscious = typeof(Meitou.Simulation.Bodies.MedicalState).GetProperty("Unconscious")!;
        s.Change(_ => unconscious.SetValue(s.Cold(s.Buyer).Medical, true));
        Refused(s, Refusal.NoBuyer, "knocked out", () => s.Buy(d1.Id, t1, Part.Location));
        s.Change(_ => unconscious.SetValue(s.Cold(s.Buyer).Medical, false));
        s.AtBar();
        s.Take(d1.Id);
        Refused(s, Refusal.NoPoster, "the poster is gone", () => s.Buy(d1.Id, t1, Part.Location));
        Refused(s, Refusal.NoPoster, "opening a poster nobody carries", () => s.Open(d1.Id));
        s.Give(d1.Id);
        s.AtBar();
        Refused(s, Refusal.ColdCase, "another person's poster", () => s.Buy(d1.Id, d2.Target!, Part.Location));
        var coldCase = Lab.Catalog.Posters.Values.First(p => p.Target is null);
        s.Give(coldCase.Id);
        s.AtBar();
        Refused(s, Refusal.ColdCase, "a cold case", () => s.Paused(new BuyPart(t1, Part.Location, s.Price(t1, Part.Location), s.Buyer, coldCase.Id) { Tick = w.Tick }));
        Say.Check(s.Open(coldCase.Id).Refusal == Refusal.None && mod.View is { Standing: Standing.Cold, Button: Refusal.ColdCase, Reward: null }, "7.1 a cold case opens, with nothing to buy");

        // In a bag, the poster counts; the barkeep must be near, alive, awake and friendly.
        s.Open(d1.Id);
        s.Place(s.Bar + new Vector3(301, 0, 0));
        Refused(s, Refusal.NoBarkeep, "just out of range (301 units)", () => s.Buy(d1.Id, t1, Part.Location));
        s.Place(s.Bar + new Vector3(299, 0, 0));
        Say.Check(new Nearby(s.B.Data).Barkeep(w, w.Characters.Previous[s.Buyer.Slot].Position, 300), "7.1 control: 299 units is in range");
        s.AtBar();
        s.Change(_ => unconscious.SetValue(s.Cold(s.Keeper).Medical, true));
        Refused(s, Refusal.NoBarkeep, "the barkeep is knocked out", () => s.Buy(d1.Id, t1, Part.Location));
        s.Change(_ => unconscious.SetValue(s.Cold(s.Keeper).Medical, false));
        s.AtBar();
        int keeperFaction = s.Cold(s.Keeper).Faction;
        s.Change(_ => s.Cold(s.Keeper).IsPlayer = true);
        Refused(s, Refusal.NoBarkeep, "the barkeep is the player's", () => s.Buy(d1.Id, t1, Part.Location));
        s.Change(_ => s.Cold(s.Keeper).IsPlayer = false);
        s.AtBar();
        s.Change(_ => s.Cold(s.Keeper).Faction = s.B.Data.PlayerFaction);
        Refused(s, Refusal.NoBarkeep, "the barkeep is in the player's faction", () => s.Buy(d1.Id, t1, Part.Location));
        s.Change(_ => s.Cold(s.Keeper).Faction = keeperFaction);
        s.AtBar();
        int hostile = Enumerable.Range(0, s.B.Data.Factions.Count).First(f => f != s.B.Data.PlayerFaction && s.B.Data.Relations.Contains(f) && s.B.Data.Relations.IsHostile(s.B.Data.PlayerFaction, f));
        s.Change(_ => s.Cold(s.Keeper).Faction = hostile);
        Refused(s, Refusal.NoBarkeep, "the barkeep is hostile", () => s.Buy(d1.Id, t1, Part.Location));
        s.Change(_ => s.Cold(s.Keeper).Faction = keeperFaction);
        s.AtBar();

        // Buy anywhere skips the barkeep.
        var normal = Options.Current;
        s.Place(s.Bar + new Vector3(5000, 0, 0));
        Options.Current = normal with { BuyAnywhere = true };
        var anywhere = s.Buy(d1.Id, t1, Part.Location);
        Options.Current = normal;
        Say.Check(anywhere.Refusal == Refusal.None, $"7.2 Buy anywhere needs no barkeep ({anywhere.Refusal})");
        s.AtBar();

        // No picture; nobody can describe them; a part that cannot be filled in; nothing for sale.
        Refused(s, Refusal.NoPicture, "updating a picture nobody bought", () => s.Update(d1.Id, t1));
        s.Buy(d1.Id, t1, Part.Strength);
        foreach (string alone in (string[])[Hooks.ColourLock, Hooks.LookLock])
        {
            bool both = LookLock.TurnOn(Lab.Db, Lab.Base.PlayerFaction, Lab.Who, [alone]);
            Refused(s, Refusal.NoDescription, $"someone not made, whose look is locked, with only the {alone} in", () => s.Buy(d1.Id, t1, Part.Likeness));
            Say.Check(!both && LookLock.Base is null, $"7.1 with only the {alone} in, neither hook does anything");
        }

        Lab.Lock(true);
        Say.Check(mod.Of(t1).Locked is not null && LookLock.Base is not null, "7.1 (the look was locked all along, and both hooks are back)");
        var uncovered = Posters.FirstOrDefault(p => Lab.Who.All.ContainsKey(p.Target!) && !Lab.Who.Covered(p.Target!) && Stands(p) == Standing.Home);
        if (uncovered is null) Console.WriteLine("7.1 NOT TESTED: no poster here is about someone in a town who can never be shown before they are made");
        else
        {
            s.Give(uncovered.Id);
            s.AtBar();
            s.Open(uncovered.Id);
            s.Buy(uncovered.Id, uncovered.Target!, Part.Location);
            s.Buy(uncovered.Id, uncovered.Target!, Part.Strength);
            Refused(s, Refusal.NoDescription, $"{uncovered.Name}, who can never be shown before they are made", () => s.Buy(uncovered.Id, uncovered.Target!, Part.Likeness));
        }

        var e1 = seen[1];
        s.Open(e1.Id);
        s.Buy(e1.Id, e1.Target!, Part.Location);
        var his = mod.Look(w, e1.Target!).Found!;
        var platoon = new Platoon { Id = w.Platoons.NextId(), Origin = 0, TemplateId = "x", Faction = 0, Key = 5, ReplacedHome = true };
        int squadPlatoon = w.Squads.Find(s.Cold(his.Id).SquadId)!.PlatoonId;
        s.Change(x => { x.Platoons.Add(platoon); x.Squads.Find(s.Cold(his.Id).SquadId)!.PlatoonId = platoon.Id; });
        Refused(s, Refusal.NotKnown, "strength, in a squad that will be made again", () => s.Buy(e1.Id, e1.Target!, Part.Strength));
        s.Change(x => { x.Squads.Find(s.Cold(his.Id).SquadId)!.PlatoonId = squadPlatoon; x.Platoons.Remove(platoon.Id); });
        s.AtBar();
        var f1 = seen[2];
        s.Open(f1.Id);
        s.Change(x => mod.Look(x, f1.Target!).Found!.Cold!.Medical!.Kill());
        s.AtBar();
        int anyPrice = s.Price(f1.Target!, Part.Location);
        Refused(s, Refusal.NotForSale, "they are dead", () => s.Buy(f1.Id, f1.Target!, Part.Location, anyPrice));
        var untested = Enum.GetValues<Refusal>().Where(r => r is not (Refusal.None or Refusal.Failed or Refusal.NoRumour or Refusal.JustHeard or Refusal.NoNews) && !s_tested.Contains(r)).ToList();   // Failed: mode review, 8.5; the rumour's three: mode rumour
        Say.Check(untested.Count == 0, $"7.1 every reason was set up for real and refused: {s_tested.Count}; NOT TESTED: {(untested.Count == 0 ? "none" : string.Join(", ", untested))}");

        // While it stays open, the view follows the world: an older one never sticks.
        s.Open(e1.Id);
        bool seenFirst = mod.View is { Standing: Standing.Seen };
        s.Change(x => mod.Look(x, e1.Target!).Found!.Cold!.Medical!.Kill());
        for (int i = 0; i < 20; i++) w.RunTick();
        Say.Check(seenFirst && mod.View is { Standing: Standing.Closed, Why: ClosedWhy.Dead }, $"7.2 the open poster follows the world: {mod.View?.Standing} {mod.View?.Why}");
        s.Paused(new ClosePoster { Tick = w.Tick });
        Say.Check(mod.View is null, "7.2 closing the poster");
    }

    #endregion

    #region 7.3 and 7.4

    internal static void Refunds()
    {
        Lab.Setup(seen: false);
        using var s = new Stage(652);
        var (w, mod, data) = (s.W, s.Mod, s.B.Data);
        var pools = Members.Pools(s.B.Population, data)!;
        var homes = Posters.DistinctBy(p => p.Target).Where(p => Lab.Who.Covered(p.Target!) && mod.Look(w, p.Target!) is { Standing: Standing.Home } now
            && now.Towns.All(t => pools[t] is null && data.Sites[t].InstanceId.Length > 0)).ToList();
        var p = homes.First(h => mod.Look(w, h.Target!).Towns.Count == 1);
        string target = p.Target!;
        Say.Check(homes.Count >= 2, $"7.3 set-up: {homes.Count} people not made, whose towns are not made (2)");
        s.Give(p.Id);
        s.AtBar();
        s.Open(p.Id);
        foreach (var part in (Part[])[Part.Location, Part.Strength, Part.Likeness]) s.Buy(p.Id, target, part);
        var sold = mod.Of(target);
        int site = mod.Look(w, target).Towns[0];
        int paid = sold.Lead!.Paid;
        Say.Check(sold.Known == 3 && sold.Lead.Places.Count == 1, $"7.3 {p.Name}: all three parts bought, part 1 for {paid} ({Lab.Db.Find(sold.Lead.Places[0].Record)?.Name})");

        // The prices change after the sale: the refund is what was paid.
        var normal = Options.Current;
        Options.Current = normal with { Location = new Price(20, 5000) };

        // Each "can't tell" keeps everything. Each is set up for real and put back.
        object state = s.B.StateOf(site);
        FieldInfo Field(string name) => state.GetType().GetField(name, Lab.Any)!;
        var original = sold.Lead;
        void Keeps(string what, Action<World> set, Action<World> undo, bool madeNow = false)
        {
            // Once they exist, the sale must note it (checked after this), and nothing else may change.
            var want = madeNow ? original with { MadeSince = true } : original;
            s.Change(set);
            s.AtBar();
            long cats = w.Player.Money;
            s.Open(p.Id);
            Say.Check(mod.View is { News: RumourNews.None } && w.Player.Money == cats && mod.Of(target).Lead == want, $"7.3 nothing happens while {what} (rumour {mod.View?.News}, cats {cats} -> {w.Player.Money})");
            s.Change(undo);
        }

        Keeps("the town can still make them", _ => { }, _ => { });
        Keeps("the town is loading", _ => Field("Status").SetValue(state, SiteStatus.Loading), _ => Field("Status").SetValue(state, SiteStatus.Unloaded));
        Keeps("the town is loaded but not made yet", _ => Field("Status").SetValue(state, SiteStatus.Loaded), _ => Field("Status").SetValue(state, SiteStatus.Unloaded));
        Keeps("the town waits for new people, though it was made", _ => { pools[site] = new SitePools { Started = true }; Field("Repopulate").SetValue(state, true); },
            _ => { pools[site] = null; Field("Repopulate").SetValue(state, false); });
        Keeps("they exist (claimed)", x => { pools[site] = new SitePools { Started = true }; x.Uniques.TryClaim(target); }, x => { pools[site] = null; x.Uniques.Release(target); }, madeNow: true);

        // Claimed for one moment, then forgotten: they were made since the sale, so the rumour was right.
        Say.Check(mod.Of(target).Lead!.MadeSince, "7.3 once they are claimed, the sale remembers it, even after the game forgets them");
        original = original with { MadeSince = true };
        Keeps("they were made since the sale, and forgotten again", _ => pools[site] = new SitePools { Started = true }, _ => pools[site] = null);

        // Put the sale back as it was, through a save: the world was not told about the claim in that one.
        mod.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { [target] = sold })));
        original = sold.Lead;
        mod.Ready(w, true);
        var unmade = new Platoon { Id = w.Platoons.NextId(), Origin = -1, TemplateId = Lab.Who.SquadsOf[target][0], Faction = 0, Key = 9, Unmade = true };
        Keeps("a squad the save has not made yet could be theirs", x => { pools[site] = new SitePools { Started = true }; x.Platoons.Add(unmade); },
            x => { pools[site] = null; x.Platoons.Remove(unmade.Id); });
        var elsewhere = sold with { Lead = sold.Lead with { Places = [sold.Lead.Places[0] with { Id = "a-town-of-a-removed-mod" }] } };
        mod.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { [target] = elsewhere })));
        original = elsewhere.Lead!;
        mod.Ready(w, true);
        Keeps("a sold town is gone from the data", _ => pools[site] = new SitePools { Started = true }, _ => pools[site] = null);
        mod.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { [target] = sold })));
        mod.Ready(w, true);

        // A town with no placement id, or a shared one, cannot be told from another.
        var ids = data.Sites.GroupBy(x => x.InstanceId, StringComparer.Ordinal).ToList();
        var holding = Leads.Holding(w);
        Say.Check(Leads.StateOfSold(s.B.Population, data, "", holding, []) == TownNow.CannotTell,
            $"7.3 a sold town with no placement id cannot be told ({data.Sites.Count(x => x.InstanceId.Length == 0)} of {data.Sites.Count} towns have none, {ids.Count(g => g.Key.Length > 0 && g.Count() > 1)} ids are shared)");
        foreach (var shared in ids.Where(g => g.Key.Length > 0 && g.Count() > 1).Take(1))
            Say.Check(Leads.StateOfSold(s.B.Population, data, shared.Key, holding, []) == TownNow.CannotTell, "7.3 a sold town whose id is shared cannot be told");

        // The refund: once.
        s.Change(_ => pools[site] = new SitePools { Started = true });
        s.AtBar();
        long had = w.Player.Money;
        s.Open(p.Id);
        var after = mod.Of(target);
        Say.Check(mod.View is { News: RumourNews.Refunded } view && view.Refunded == paid && w.Player.Money == had + paid && after.Lead is null && after.Next == Part.Location
            && after.Strength == sold.Strength && after.Picture == sold.Picture && after.Locked == sold.Locked,
            $"7.3 the town was made without them: {w.Player.Money - had} back ({paid} was paid; the price now would be {s.Price(target, Part.Location)}); parts 2, 3, the picture and the locked look stay; next is {after.Next}");
        had = w.Player.Money;
        w.Commands.Enqueue(new OpenPoster(p.Id, s.Buyer) { Tick = w.Tick });
        w.Commands.Enqueue(new OpenPoster(p.Id, s.Buyer) { Tick = w.Tick });
        w.ApplyPausedInterfaceCommands();
        Say.Check(w.Player.Money == had && mod.View is { News: RumourNews.None }, "7.3 opening it twice more, in one step: no more cats");

        // 7.4, through the game's own mod save file.
        var file = typeof(Meitou.Modding.ModContext).Assembly.GetType("Meitou.Modding.ModSaveFile") ?? typeof(Meitou.Modding.ModContext).Assembly.GetTypes().Single(t => t.Name == "ModSaveFile");
        byte[] bytes = s.File();
        byte[] packed = (byte[])file.GetMethod("Write", Lab.Any)!.Invoke(null, [new List<(string, byte[])> { ("dossiers", bytes) }])!;
        var entries = (Dictionary<string, byte[]>)file.GetMethod("Read", Lab.Any)!.Invoke(null, [packed])!;
        ulong mine = HashOf(mod);
        mod.Read(new MemoryStream(entries["dossiers"], writable: false));
        mod.Ready(w, true);
        Say.Check(s.File().AsSpan().SequenceEqual(bytes) && HashOf(mod) == mine && mod.View is null,
            $"7.4 saved and loaded through the game's mod save file: the same {bytes.Length} bytes and the same state hash; no poster is open");
        had = w.Player.Money;
        s.Open(p.Id);
        Say.Check(w.Player.Money == had && mod.View is { News: RumourNews.None } && mod.Of(target).Lead is null, "7.3 after saving and loading, opening it gives nothing more");
        Options.Current = normal;

        // A lead that moves for free.
        var q = homes.Where(h => h.Target != target).Select(h => (Poster: h, Now: mod.Look(w, h.Target!))).First(x => x.Now is { Standing: Standing.Home, Towns.Count: >= 2 });
        int gone = q.Now.Towns[0];
        s.Give(q.Poster.Id);
        s.AtBar();
        s.Open(q.Poster.Id);
        s.Buy(q.Poster.Id, q.Poster.Target!, Part.Location);
        var moving = mod.Of(q.Poster.Target!);
        var oneTown = moving with { Lead = moving.Lead! with { Places = [moving.Lead.Places[0]], Hours = moving.Lead.Hours - 50 } };
        mod.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { [q.Poster.Target!] = oneTown })));
        mod.Ready(w, true);
        s.Change(_ => pools[gone] = new SitePools { Started = true });
        s.AtBar();
        had = w.Player.Money;
        s.Open(q.Poster.Id);
        var moved = mod.Of(q.Poster.Target!).Lead;
        Say.Check(mod.View is { News: RumourNews.Moved } && w.Player.Money == had && moved is not null && moved.Paid == oneTown.Lead.Paid && moved.Hours == w.GameHours
            && moved.Places.Select(x => x.Id).SequenceEqual(q.Now.Towns.Skip(1).Select(t => data.Sites[t].InstanceId)),
            $"7.3 the sold town was made without them, but {moved?.Places.Count} other(s) count: moved for free, with today's date ({string.Join(", ", moved?.Places.Select(x => Lab.Db.Find(x.Record)?.Name) ?? [])})");
    }

    static byte[] Save(IReadOnlyCollection<KeyValuePair<string, Dossier>> dossiers)
    {
        var m = new MemoryStream();
        DossierFile.Write(m, dossiers);
        return m.ToArray();
    }

    static ulong HashOf(DossierSystem system)
    {
        var h = new StateHasher();
        system.Hash(ref h);
        return h.Value;
    }

    #endregion

    #region 7.5

    /// <summary>The same 660 ticks of buying, with the whole world's state hash at every 60th.</summary>
    static (List<ulong> Hashes, string What) Script(int threads, long cats)
    {
        using var s = new Stage(653, threads, cats);
        var (w, mod) = (s.W, s.Mod);
        // Three people who are here and three who are not made, so real stats, real pictures and free updates are compared too.
        var sellable = Posters.DistinctBy(p => p.Target).Select(p => (Poster: p, mod.Look(w, p.Target!).Standing)).ToList();
        var posters = sellable.Where(x => x.Standing == Standing.Seen).Take(3).Concat(sellable.Where(x => x.Standing == Standing.Home).Take(3)).Select(x => x.Poster).ToList();
        foreach (var p in posters) s.Give(p.Id);
        s.AtBar();
        var hashes = new List<ulong>();
        int done = 0, refused = 0, people = 0;
        long end = w.Tick + 660, start = w.Tick;
        while (w.Tick < end)
        {
            int t = (int)(w.Tick - start);
            if (t % 30 == 0)
            {
                var p = posters[t / 30 % posters.Count];
                w.Commands.Enqueue(new OpenPoster(p.Id, s.Buyer) { Tick = w.Tick });
                if (mod.Of(p.Target!).Next is { } next)
                    w.Commands.Enqueue(new BuyPart(p.Target!, next, s.Price(p.Target!, next), s.Buyer, p.Id) { Tick = w.Tick });
                if (mod.Of(p.Target!).Lead is { } lead)
                {
                    // Two hours on first, so it can be bought again.
                    w.GameHours += 2;
                    w.Commands.Enqueue(new UpdateRumour(p.Target!, lead.Hours, Options.Current.Rumour.Of(mod.Look(w, p.Target!).Reward!.Most), s.Buyer, p.Id) { Tick = w.Tick });
                }

                w.Commands.Enqueue(new UpdatePicture(p.Target!, s.Buyer, p.Id) { Tick = w.Tick });
            }

            long serial = mod.Last?.Serial ?? 0;
            w.RunTick();
            if (mod.Last is { } last && last.Serial > serial) { if (last.Refusal == Refusal.None) done++; else refused++; }
            if ((w.Tick - start) % 60 == 0) hashes.Add(w.StateHash());
        }

        people = w.Characters.Count;
        int parts = posters.Sum(p => mod.Of(p.Target!).Known);
        int real = posters.Count(p => mod.Of(p.Target!).Strength is { Real: true }), expected = posters.Count(p => mod.Of(p.Target!).Strength is { Real: false });
        return (hashes, $"{people} people, {posters.Count} posters, {real} bought as real people, {expected} as not made, {parts} parts known, {posters.Count(p => mod.Of(p.Target!).Lead is { Kind: LeadKind.Seen } l && l.Paid == Options.Current.Rumour.Of(mod.Look(w, p.Target!).Reward!.Most))} rumours updated, {w.Player.Money} cats left; the last answer of each round: done {done}, refused {refused}");
    }

    internal static void Threads()
    {
        Lab.Setup(seen: false);
        var runs = new List<(int Threads, List<ulong> Hashes, string What)>();
        foreach (int threads in (int[])[1, 1, 4, 4])
        {
            var (hashes, what) = Script(threads, 1_000_000);
            runs.Add((threads, hashes, what));
            Console.WriteLine($"{threads} thread(s): {hashes.Count} hashes, the last {hashes[^1]:x16}; {what}");
        }

        Say.Check(runs.All(r => r.Hashes.Count == 11) && runs.All(r => r.Hashes.SequenceEqual(runs[0].Hashes)) && runs.All(r => r.What == runs[0].What),
            "7.5 1, 1, 4 and 4 threads: the same state at all 11 points over 660 ticks, and the same outcome");
        Say.Check(runs[0].What.Contains(" parts known") && !runs[0].What.Contains(" 0 parts known"), $"7.5 the script really bought: {runs[0].What}");
        Say.Check(System.Text.RegularExpressions.Regex.IsMatch(runs[0].What, " [1-9][0-9]* bought as real people, [1-9][0-9]* as not made,") && !runs[0].What.Contains("done 0,"),
            "7.5 cover: both kinds of purchase, and free updates that worked (the last answer of a round is its update)");
        Say.Check(System.Text.RegularExpressions.Regex.IsMatch(runs[0].What, " [1-9][0-9]* rumours updated,"), "7.5 cover: rumours were updated");
        var (other, _) = Script(4, 1_000_001);
        Say.Check(!other.SequenceEqual(runs[0].Hashes) && other[0] != runs[0].Hashes[0], "7.5 control: one cat more is seen at the first point");
    }

    #endregion
}
