using System.Reflection;
using BountyDossiers.Core;
using BountyDossiers.Game;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Data.Save;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Locks;

namespace BountyDossiersCheck;

/// <summary>
/// Step 1 of M3 (plan-m3.md): someone carried, in a cage (or pole or peeler) or playing dead can show a poster but not buy. Each state is made by the
/// game's own code: its carry link, its cages and its medical step.
/// </summary>
static class HolderCheck
{
    static readonly MethodInfo s_link = typeof(CarrySystem).GetMethod("Link", Lab.Any)!, s_unlink = typeof(CarrySystem).GetMethod("Unlink", Lab.Any)!;

    /// <summary>A state: how the game makes and ends it, and whether it holds now (a set-up that did not happen is INVALID).</summary>
    sealed record State(string Name, Action<World> Start, Action<World> End, Func<bool> Holds, bool CanBuy = false);

    /// <summary>As with an enemy near: the game's own test says it is not safe to get up, so playing dead lasts while the game runs.</summary>
    static bool s_enemyNear;

    public static void Safe(ref bool __result) => __result &= !s_enemyNear;

    internal static void Run(string saveCopy)
    {
        // Before any world: a patch put on a warm method may never run.
        new HarmonyLib.Harmony("bountydossiers.holders").Patch(typeof(BodySystem).GetMethod("SafeToGetUp", Lab.Any)!, postfix: new HarmonyLib.HarmonyMethod(typeof(HolderCheck), nameof(Safe)));
        Lab.Setup(seen: false);
        using (var s = new BuyingCheck.Stage(671)) States(s);
        Loaded(saveCopy);
    }

    static MedicalContext Context(BuyingCheck.Stage s, CharacterCold c, bool playDead) =>
        new(s.B.Data.Bodies.Constants, s.B.Data.Bodies.Options, c.Race!) { PlayDead = playDead };

    static void States(BuyingCheck.Stage s)
    {
        var (w, mod) = (s.W, s.Mod);
        var buyer = s.Cold(s.Buyer);
        var posters = Lab.Catalog.Posters.Values.Where(p => p.Target is not null && mod.Look(w, p.Target) is { Standing: Standing.Seen, CanUpdate: true })
            .OrderBy(p => p.Id, StringComparer.Ordinal).DistinctBy(p => p.Target).ToList();
        if (posters.Count < 2) { Say.Check(false, $"9.1 INVALID: {posters.Count} posters of people here (2)"); return; }

        // One fully bought (for the picture update), one with nothing bought.
        var (full, fresh) = (posters[0], posters[1]);
        s.Give(full.Id);
        s.Give(fresh.Id);
        s.AtBar();
        s.Open(full.Id);
        foreach (var part in (Part[])[Part.Location, Part.Strength, Part.Likeness]) s.Buy(full.Id, full.Target!, part);
        if (mod.Of(full.Target!).Known != 3) { Say.Check(false, "9.1 INVALID: the poster for the picture update was not bought"); return; }

        var carry = w.SystemOf<CarrySystem>()!;
        bool In(bool restrains) => buyer is { IsImprisoned: true, InWhat: { } id } && w.Fixtures.Find(id)?.Restrains == restrains;
        Action<World> Lock(bool restrains) => x =>
        {
            foreach (var f in x.Fixtures.All.Where(f => f.Kind == FixtureKind.Cage && f.Restrains == restrains && FixtureRegistry.IsFree(x.Characters, f)).ToList())
                if (x.Fixtures.Imprison(x, s.Buyer, f)) return;
        };
        void Free(World x) => x.Fixtures.ReleaseHeld(x, s.Buyer);
        var leg = buyer.Medical!.Parts.First(p => p.IsLeg);
        float whole = leg.Flesh;
        List<State> states =
        [
            new("carried awake", x => s_link.Invoke(null, [x.Characters, s.Stranger.Slot, s.Buyer.Slot]),
                x => s_unlink.Invoke(carry, [x, s.Stranger.Slot, s.Buyer.Slot, true, false]),
                () => buyer is { Medical.Incapacitated: false, CarriedBy.IsNone: false, InSomething: HeldState.None }),
            new("in a cage", Lock(false), Free, () => buyer is { Medical.Incapacitated: false, CarriedBy.IsNone: true } && In(false)),
            new("on a pole or peeler", Lock(true), Free, () => buyer is { Medical.Incapacitated: false, CarriedBy.IsNone: true } && In(true)),
            new("playing dead", _ =>
                {
                    s_enemyNear = true;
                    buyer.Medical.KnockOut(0.01f);
                    buyer.Medical.Tick(0.1f, Context(s, buyer, playDead: true));
                }, _ => { s_enemyNear = false; buyer.Medical.WakeUp(); }, () => buyer is { Medical: { PlayingDead: true, Dead: false }, CarriedBy.IsNone: true, InSomething: HeldState.None }),
            new("crawling", _ =>
                {
                    leg.Flesh = -leg.MaxHp * 0.9f;
                    buyer.Medical.Tick(0.001f, Context(s, buyer, playDead: false));
                    buyer.Medical.WakeUp();   // a leg going down knocks them out first
                }, _ => { leg.Flesh = whole; buyer.Medical.WakeUp(); }, () => buyer.Medical is { Crawling: true, Incapacitated: false }, CanBuy: true),
        ];

        // Shackles keep nobody from buying (default 1): a pair the game's own data makes, worn and locked.
        var shackles = Lab.Db.Records.Values.Where(r => r.Type == Meitou.Data.Fcs.FcsRecordType.Armour).OrderBy(r => r.StringId, StringComparer.Ordinal)
            .Select(r => s.B.Data.Items.Create(r.StringId)).FirstOrDefault(i => i?.Lock is { EffectivelyLocked: true });
        if (shackles is null) Say.Check(false, "9.1 INVALID: no shackles in the data");
        else
            states.Add(new("in shackles", _ =>
                {
                    shackles.Section = "boots";
                    buyer.Inventory!.Items.Add(shackles);
                }, _ => buyer.Inventory!.Items.Remove(shackles), () => LockSystem.WornShackles(buyer) == shackles && buyer is { IsImprisoned: false, CarriedBy.IsNone: true }, CanBuy: true));

        foreach (var state in states)
            foreach (bool running in (bool[])[false, true])
                One(s, state, running, full, fresh);
    }

    static void One(BuyingCheck.Stage s, State state, bool running, Poster full, Poster fresh)
    {
        var (w, mod) = (s.W, s.Mod);
        string how = $"9.1 {state.Name}, {(running ? "running" : "paused")}";
        Outcome Ask(SimCommand command)
        {
            if (!running) return s.Paused(command);
            long serial = mod.Last?.Serial ?? 0;
            w.Commands.Enqueue(command);
            s.Change(_ => { });
            return mod.Last is { } last && last.Serial > serial ? last : new Outcome(-1, "nothing happened", Refusal.None, 0);
        }

        // The state starts while the window is open.
        s.AtBar();
        s.Open(fresh.Id);
        bool before = mod.View is { Button: Refusal.None } v && v.Carrier == s.Buyer;
        s.Change(state.Start);
        bool holds = state.Holds();
        if (!before || !holds) { Say.Check(false, $"{how}: INVALID (could buy before: {before}, the state holds: {holds}; {mod.View?.Button})"); s.Change(state.End); return; }

        if (running) { for (int i = 0; i < 16 && state.Holds(); i++) s.Change(_ => { }); }
        else Ask(new BuyingCheck.Nothing { Tick = w.Tick });
        holds = state.Holds();
        // Out of the barkeep's range they would be refused anyway, for another reason: only the holder's own reason counts.
        var shown = mod.View?.Button;
        long cats = w.Player.Money;
        int known = mod.Of(fresh.Target!).Known;
        var update = Ask(new UpdatePicture(full.Target!, s.Buyer, full.Id) { Tick = w.Tick });
        bool opens = Ask(new OpenPoster(fresh.Id, s.Buyer) { Tick = w.Tick }).Refusal == Refusal.None && mod.View is { } open && open.Carrier == s.Buyer && open.Poster == fresh;
        if (state.CanBuy) s.AtBar();   // they may have moved, and a barkeep must be near
        var buy = Ask(new BuyPart(fresh.Target!, Part.Location, s.Price(fresh.Target!, Part.Location), s.Buyer, fresh.Id) { Tick = w.Tick });
        holds &= state.Holds();
        if (!holds) Say.Check(false, $"{how}: INVALID: the state ended by itself");
        else if (state.CanBuy)
            Say.Check(shown != Refusal.NoBuyer && update.Refusal == Refusal.None && buy.Refusal == Refusal.None && mod.Of(fresh.Target!).Known == known + 1 && w.Player.Money < cats && opens,
                $"{how}: they can still buy ({buy.Refusal}, cats {cats} -> {w.Player.Money}) and update ({update.Refusal}; button {shown}), and show the poster ({opens})");
        else
            Say.Check(shown == Refusal.NoBuyer && buy.Refusal == Refusal.NoBuyer && update.Refusal == Refusal.NoBuyer && opens && w.Player.Money == cats && mod.Of(fresh.Target!).Known == known,
                $"{how}: the open window's button {shown}, buying {buy.Refusal}, updating {update.Refusal}, the poster still shows ({opens}), cats {cats} -> {w.Player.Money}");

        s.Change(state.End);
        s.AtBar();
        Reset();
        s.Open(fresh.Id);
        var again = Ask(new BuyPart(fresh.Target!, Part.Location, s.Price(fresh.Target!, Part.Location), s.Buyer, fresh.Id) { Tick = w.Tick });
        Say.Check(again.Refusal == Refusal.None && mod.Of(fresh.Target!).Known == 1, $"{how}: once it ends, they buy again ({again.Refusal})");
        Reset();

        void Reset() => s.Change(_ => typeof(DossierSystem).GetMethod("Set", Lab.Any)!.Invoke(mod, [fresh.Target!, mod.Of(fresh.Target!) with { Lead = null }]));
    }

    /// <summary>
    /// A real load of someone who was being carried. The save names both people; the game links them only once it runs. Nothing is written to the copy.
    /// </summary>
    static void Loaded(string saveCopy)
    {
        // The player's person, and someone of a saved squad that the game's own load step brings in.
        Hand body = Hand.Null, carrier = Hand.Null;
        System.Numerics.Vector2 at = default;
        static IEnumerable<CharacterCold> People(World w) => Enumerable.Range(0, w.Characters.HighWater).Where(i => w.Characters.Previous[i].Alive).Select(w.Characters.Cold).OfType<CharacterCold>()
            .Where(c => c is { Animal: null, Save: not null, Medical: { Incapacitated: false }, InSomething: HeldState.None } && c.CarriedBy.IsNone && c.Carrying.IsNone && c.Save!.CarryPartner.IsNull);
        List<System.Numerics.Vector2> places;
        using (var first = Lab.MakeWorld(saveCopy, 1))
            places = [.. first.World.Platoons.All.Where(p => p is { Saved: not null, State: Meitou.Simulation.Factions.PlatoonState.Unloaded }).OrderBy(p => p.Id).Select(p => p.Position).Distinct().Take(12)];
        foreach (var place in places)
        {
            using var tried = Lab.MakeWorld(saveCopy, 1);
            if (!MarkedCheck.Load(tried, place)) continue;
            var here = People(tried.World).ToList();
            if (here.FirstOrDefault(c => c.IsPlayer) is not { } mine || here.FirstOrDefault(c => !c.IsPlayer && !c.Save!.Source.Handle.IsNull) is not { } other) continue;
            (body, carrier, at) = (mine.Save!.Source.Handle, other.Save!.Source.Handle, place);
            break;
        }

        if (carrier.IsNull) { Say.Check(false, $"9.2 INVALID: nobody of a saved squad came in at {places.Count} places"); return; }

        string poster = Lab.Catalog.Posters.Values.Where(p => p.Target is not null).Select(p => p.Id).Order(StringComparer.Ordinal).First();
        foreach (bool mutual in (bool[])[true, false])
        {
            using var b = Lab.MakeWorld(saveCopy, 1, mod: true, edit: save =>
            {
                Say.Check(save.Characters.Count(c => c.Handle == body) == 1 && save.Characters.Count(c => c.Handle == carrier) == 1, "9.2 set-up: both are in the save once");
                Write(save, body, carrier, false);
                if (mutual) Write(save, carrier, body, true);
            });
            var w = b.World;
            if (!MarkedCheck.Load(b, at)) { Say.Check(false, "9.2 INVALID: the load step did not get ready"); return; }
            Say.Check(Enumerable.Range(0, w.Characters.HighWater).Count(i => w.Characters.Previous[i].Alive && w.Characters.Cold(i)?.Save?.Source.Handle == carrier) == 1, "9.2 set-up: the other person is in the world");
            int slot = Enumerable.Range(0, w.Characters.HighWater).Single(i => w.Characters.Cold(i)?.Save?.Source.Handle == body);
            var c = w.Characters.Cold(slot)!;
            c.Inventory!.Items.Add(b.Data.Items.Create(poster)!);
            Nearby.Holder holder = default;

            // Paused: no tick has run since the load.
            // Opened as a player does it; a holder who cannot buy is the first reason a button gives.
            long tick = w.Tick;
            w.Commands.Enqueue(new OpenPoster(poster, new CharacterId(slot, w.Characters.Previous[slot].Generation)) { Tick = w.Tick });
            w.ApplyPausedInterfaceCommands();
            bool unlinked = w.Tick == tick && c.CarriedBy.IsNone && !c.Save!.CarryPartner.IsNull;
            bool shows = b.Mod!.View is { } view && view.Carrier.Slot == slot, able = b.Mod.View?.Button != Refusal.NoBuyer;
            string kind = mutual ? "the save names both" : "only one side in the save";
            Say.Check(unlinked && shows && able == !mutual, $"9.2 {kind}, loaded and still paused: not linked yet ({unlinked}), shows the poster ({shows}), could buy: {able} ({b.Mod.View?.Button})");

            // Running, until the game has looked at the saved links.
            int ticks = 0, wrong = 0;
            for (; ticks < 60 && !c.Save!.CarryPartner.IsNull; ticks++)
            {
                if (b.Run(x => holder = Nearby.Find(x, new CharacterId(slot, x.Characters.Next[slot].Generation), poster)) is not null) { wrong++; break; }
                if (holder.Able == mutual) wrong++;
            }

            bool settled = c.Save!.CarryPartner.IsNull && c.CarriedBy.IsNone == !mutual;
            b.Run(x => holder = Nearby.Find(x, new CharacterId(slot, x.Characters.Next[slot].Generation), poster));
            Say.Check(settled && wrong == 0 && holder.Able == !mutual,
                $"9.2 {kind}, running: the game settled it as expected after {ticks} ticks ({settled}); wrong answers before that: {wrong}; can buy afterwards: {holder.Able}");
        }
    }

    static void Write(SaveGame save, Hand whose, Hand partner, bool carries)
    {
        var state = save.Characters.Single(c => c.Handle == whose).GameState!;
        partner.Write(state, "carrying");
        state.Bools["carrying"] = carries;
    }
}
