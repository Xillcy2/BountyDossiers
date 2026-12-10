using BountyDossiers.Core;
using Meitou.Simulation;

namespace BountyDossiers.Game;

// Every command works while the game is paused. Send it stamped with the CURRENT tick (Tick = context.Tick): one stamped with the next tick waits
// until the game runs on.

/// <summary>The player opens a poster someone carries (<see cref="CharacterId.None"/>: whoever carries it).</summary>
internal sealed record OpenPoster(string Poster, CharacterId Carrier) : SimCommand, IPausedCommand;

/// <summary>The player closes the poster (<paramref name="Opening"/>: only that opening of it, 0: any), so a late one never closes the next.</summary>
internal sealed record ClosePoster(long Opening = 0) : SimCommand, IPausedCommand;

/// <summary>Looks at the open poster again: a setting changed while the game may be paused, when nothing else runs.</summary>
internal sealed record RefreshPoster : SimCommand, IPausedCommand;

/// <summary>The player buys a part, at the price they were shown.</summary>
internal sealed record BuyPart(string Target, Part Part, int ShownPrice, CharacterId Carrier, string Poster) : SimCommand, IPausedCommand;

/// <summary>The player brings the picture up to date (free).</summary>
internal sealed record UpdatePicture(string Target, CharacterId Carrier, string Poster) : SimCommand, IPausedCommand;

/// <summary>The player pays to hear again where someone is. <paramref name="Heard"/>: when the rumour they were shown was heard, so one click never pays twice.</summary>
internal sealed record UpdateRumour(string Target, double Heard, int ShownPrice, CharacterId Carrier, string Poster) : SimCommand, IPausedCommand;

/// <summary>What the last command did. <paramref name="Serial"/> counts them, so the same answer twice is two answers.</summary>
internal sealed record Outcome(long Serial, string What, Refusal Refusal, int Paid)
{
    /// <summary>A purchase or an update, so the player is told why it was refused.</summary>
    internal bool Asked { get; init; }
}

/// <summary>What happened to a rumour when the poster opened.</summary>
internal enum RumourNews { None, Moved, Refunded }

/// <summary>The open poster as the screens show it: never changed, so any thread may read it.</summary>
internal sealed record PosterView(Poster Poster, CharacterId Carrier, Standing Standing, ClosedWhy Why, Reward? Reward, Dossier Dossier, int Price,
    Refusal Button, Refusal Update, bool Pulse, Against? Against, RumourNews News, int Refunded, double Hours)
{
    /// <summary>Which opening this is: never the same twice in a session, whatever the world.</summary>
    internal long Opening { get; init; }
    /// <summary>What the window may show.</summary>
    internal PageFacts Facts { get; init; } = new() { Name = "", Target = false };
    /// <summary>Who to draw (null: nobody).</summary>
    internal Subject? Subject { get; init; }
    /// <summary>UPDATE RUMOUR's price, and why it is grey.</summary>
    internal int RumourPrice { get; init; }
    internal Refusal Rumour { get; init; } = Refusal.NoRumour;
    internal Part? Next => Dossier.Next;
}

internal sealed partial class DossierSystem
{
    /// <summary>Ticks between looking again at the open poster, and at whether its picture still shows its target (half a second, and two).</summary>
    const int RefreshEvery = 15, PulseEvery = 60;

    /// <summary>The poster the player has open. Only for the screens: no decision reads it, so it is not saved or hashed.</summary>
    sealed class Opened
    {
        internal required Poster Poster { get; init; }
        internal required long Opening { get; init; }
        /// <summary>Follows the poster to another living person of the player's.</summary>
        internal required CharacterId Carrier { get; set; }
        /// <summary>The player's best fighter when it opened.</summary>
        internal float? Best { get; init; }
        internal RumourNews News { get; set; }
        internal int Refunded { get; set; }
        /// <summary>What the last look at the poster saw of the player's side.</summary>
        internal Watched Seen { get; set; }
        internal Situation? Now { get; set; }
        /// <summary>The next part can be filled in (with the situation it was worked out for).</summary>
        internal bool Known { get; set; }
        internal bool Pulse { get; set; }
        /// <summary>Who is drawn was worked out, for this picture (null: before part 3).</summary>
        internal bool Chosen { get; set; }
        internal Picture? ShownPicture { get; set; }
        internal Subject? Subject { get; set; }
        internal KnownLooks? Looks { get; set; }
    }

    /// <summary>Only tells one opening from another on the screen, so it is not part of any world's state.</summary>
    static long s_openings;

    Options _options = Options.Current;
    Opened? _open;
    long _serial;

    /// <summary>The open poster (null: none). Any thread may read it.</summary>
    internal volatile PosterView? View;

    /// <summary>What the last command did (null: none yet). Any thread may read it.</summary>
    internal volatile Outcome? Last;

    /// <summary>The targets whose Home rumour is watched until they are made (null: to be listed again).</summary>
    List<string>? _waiting;

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        // A world that is never told it is ready (the main menu's, a test's) publishes here, before its first commands.
        if (Current != this) Publish(world);
        bool look = !ReferenceEquals(_options, Options.Current), other = false;
        _options = Options.Current;

        foreach (var command in commands)
        {
            try
            {
                switch (command)
                {
                    case OpenPoster c: Open(world, c.Poster, c.Carrier); break;
                    case ClosePoster c: if (c.Opening == 0 || c.Opening == _open?.Opening) (_open, View) = (null, null); break;
                    case RefreshPoster: look = true; break;
                    default: other = true; break;
                    case BuyPart c:
                        Buy(world, c);
                        if (c.Part == Part.Likeness) PublishRecognition(world);
                        break;
                    case UpdatePicture c: Update(world, c); break;
                    case UpdateRumour c: Hear(world, c); break;
                }
            }
            catch (Exception e)
            {
                // Each action changes everything it changes at its end, so nothing was taken.
                Done(command.GetType().Name, Refusal.Failed, 0, command is BuyPart or UpdatePicture or UpdateRumour);
                BountyDossiersMod.Context?.LogError($"{command.GetType().Name} failed, and nothing was changed: {Trouble.Of(e)}");
            }
        }

        // Paused, only this step runs, and any command may have dropped or given the poster or spent cats. While the game runs, some commands (the
        // camera's) come every tick. So after others' commands, only what they can change is compared, which is quick.
        if (_open is { } open && (look || (other && open.Seen != Watch(world, open)))) Shown(world, full: false);
    }

    /// <summary>What another command can change about the open poster on the player's side.</summary>
    readonly record struct Watched(Nearby.Holder Holder, Meitou.Simulation.Items.HeldItem? Held, long Cats);

    /// <summary>Not where the holder is: they walk all the time, and the regular look sees that.</summary>
    static Watched Watch(World world, Opened open) =>
        new(Nearby.Find(world, open.Carrier, open.Poster.Id) with { At = default }, world.Player.Held, world.Player.Money);

    /// <summary>A right click on a poster, in a serial step (the game calls it). Never throws.</summary>
    internal void Clicked(World world, string poster, CharacterId holder)
    {
        if (Current != this) Publish(world);
        _options = Options.Current;
        try
        {
            Open(world, poster, holder);
        }
        catch (Exception e)
        {
            Done(nameof(OpenPoster), Refusal.Failed, 0);
            BountyDossiersMod.Context?.LogError($"opening a poster failed, and nothing was changed: {Trouble.Of(e)}");
        }
    }

    public void SlowWorld(World world)
    {
        // A Home rumour was right once they are made, even if the game forgets them again later.
        _waiting ??= [.. _dossiers.Where(d => d.Value.Lead is { Kind: LeadKind.Home, MadeSince: false }).Select(d => d.Key)];
        if (_waiting.Count > 0)
            foreach (string target in _waiting.Where(world.Uniques.IsClaimed).ToList())
                Set(target, Of(target) with { Lead = Of(target).Lead! with { MadeSince = true } });

        CheckSomeCircles(world);
        if (world.Tick % RefreshEvery == 0) PublishRecognition(world);
        if (_open is not null && world.Tick % RefreshEvery == 0) Shown(world, full: false);
    }

    /// <summary>Refreshes the open poster. When that fails, the poster closes, and nothing that was done is undone.</summary>
    void Shown(World world, bool full)
    {
        try
        {
            Refresh(world, full);
        }
        catch (Exception e)
        {
            (_open, View) = (null, null);
            BountyDossiersMod.Context?.LogError($"the open poster could not be refreshed, so it was closed: {Trouble.Of(e)}");
        }
    }

    void Done(string what, Refusal refusal, int paid, bool asked = false) => Last = new Outcome(++_serial, what, refusal, paid) { Asked = asked };

    /// <summary>
    /// Opening, in one serial step: locks the target's look, checks a sold rumour (and refunds or moves it), and writes down the free part 1 of someone
    /// who only leads raids.
    /// </summary>
    void Open(World world, string id, CharacterId carrier)
    {
        (_open, View) = (null, null);
        var holder = Nearby.Find(world, carrier, id);
        if (_catalog.Find(id) is not { } poster || !holder.Carries)
        {
            Done("open", _catalog.Find(id) is null ? Refusal.ColdCase : Refusal.NoPoster, 0);
            return;
        }

        var (news, refunded) = (RumourNews.None, 0);
        Situation? now = null;
        if (poster.Target is { } target)
        {
            var towns = new TownsNow(this, world);
            now = Read(world, target, towns);
            LockLook(target, now);
            (news, refunded) = CheckRumour(world, target, now, towns);
            if (now.Standing == Standing.Raids && Of(target).Lead is null && LeadNow(world, target, now) is { Places.Count: > 0 } free
                && DossierFile.CanKeep(target, Of(target) with { Lead = free })) Set(target, Of(target) with { Lead = free });
        }

        _open = new Opened { Poster = poster, Opening = Interlocked.Increment(ref s_openings), Carrier = holder.Id, Best = Fight.Best(world), News = news, Refunded = refunded, Now = now };
        Done("open", Refusal.None, 0);
        Shown(world, full: true);
    }

    /// <summary>A sold Home rumour that turns out wrong: moved to other towns for free, or paid back, once. Anything uncertain changes nothing.</summary>
    (RumourNews News, int Refunded) CheckRumour(World world, string target, Situation now, TownsNow towns)
    {
        if (_population is not { } pop || Of(target) is not { Lead: { Kind: LeadKind.Home, MadeSince: false } lead } dossier) return default;

        // Dead on the game's list: they were made. A squad it still has to make from the save could be theirs.
        bool exists = now.Found is not null || now.Facts.Claimed || now.Facts.Registry == Registry.Dead;
        if (exists || _leads.UnmadeCouldMake(world, target) || towns.Of(target) is not { } counting) return default;

        var holding = Leads.Holding(world);
        var sold = lead.Places.Select(p => Leads.StateOfSold(pop, _data, p.Id, holding, counting)).ToList();
        switch (Rumours.Check(lead.MadeSince, exists, sold, counting.Count))
        {
            case RumourStep.Move:
                Set(target, dossier with { Lead = HomeLead(world, target, counting) with { Paid = lead.Paid } });
                return (RumourNews.Moved, 0);
            case RumourStep.Refund:
                Set(target, dossier with { Lead = null });
                world.Player.Money += lead.Paid;
                return (RumourNews.Refunded, lead.Paid);
            default:
                return default;
        }
    }

    void Buy(World world, BuyPart c)
    {
        var holder = Nearby.Find(world, c.Carrier, c.Poster);
        bool target = _catalog.Find(c.Poster)?.Target == c.Target;
        var dossier = Of(c.Target);
        var now = target ? Read(world, c.Target, new TownsNow(this, world)) : null;

        // Worked out only when the sale could still go through: a look takes a while to make.
        Dossier? sold = null;
        int price = now is null ? 0 : PriceOf(dossier.Next, now);
        if (now is not null && holder is { Able: true, Carries: true } && dossier.Next == c.Part && Standings.Sells(now.Standing))
            sold = Filled(world, c.Target, dossier, now, price);

        var refusal = Sales.Check(new Purchase
        {
            Buyer = holder.Able, Poster = holder.Carries, Target = target, Asked = c.Part, Next = dossier.Next, Standing = now?.Standing ?? Standing.Cold,
            Known = sold is not null, Barkeep = _options.BuyAnywhere || _nearby.Barkeep(world, holder.At, _options.BarkeepRange),
            ShownPrice = c.ShownPrice, Price = price, Cats = world.Player.Money,
        });

        if (refusal == Refusal.None && sold is not null)
        {
            // Together, and last: nothing after this can fail.
            Set(c.Target, sold with { Purchased = true });
            world.Player.Money -= price;
            if (c.Part == Part.Location && _open is { } open && open.Poster.Target == c.Target) (open.News, open.Refunded) = (RumourNews.None, 0);   // about the old one
        }

        AfterAction(world, c.Poster, "buy " + c.Part, refusal, refusal == Refusal.None ? price : 0);
    }

    int PriceOf(Part? part, Situation now) => part is { } p && now.Reward is { } reward ? _options.Of(p).Of(reward.Most) : 0;

    /// <summary>
    /// The dossier with its next part filled in as of now, or null when that part cannot be filled in, or could not be read back from a save.
    /// </summary>
    Dossier? Filled(World world, string target, Dossier dossier, Situation now, int price)
    {
        var filled = Try("a part", () => dossier.Next switch
        {
            // Free, and written down when the poster opens.
            Part.Location when now.Standing == Standing.Raids => null,
            Part.Location => LeadNow(world, target, now) is { Places.Count: > 0 } lead ? dossier with { Lead = lead with { Paid = price } } : null,
            Part.Strength => StrengthNow(world, target, now) is { } strength ? dossier with { Strength = strength with { Paid = price } } : null,
            Part.Likeness => PictureNow(world, target, now) is { } picture ? dossier with { Picture = picture with { Paid = price } } : null,
            _ => null,
        });
        return filled is not null && DossierFile.CanKeep(target, filled) ? filled : null;
    }

    void Update(World world, UpdatePicture c)
    {
        var holder = Nearby.Find(world, c.Carrier, c.Poster);
        bool target = _catalog.Find(c.Poster)?.Target == c.Target;
        var dossier = Of(c.Target);
        var now = target && dossier.Picture is not null ? Read(world, c.Target, new TownsNow(this, world)) : null;
        var picture = now is { CanUpdate: true } && holder is { Able: true, Carries: true } ? Try("a picture", () => PictureNow(world, c.Target, now)) : null;
        var updated = picture is null ? null : dossier with { Picture = picture with { Paid = dossier.Picture!.Paid } };
        if (updated is not null && !DossierFile.CanKeep(c.Target, updated)) updated = null;
        var refusal = new PictureUpdate(holder.Able, holder.Carries, target, dossier.Picture is not null, now?.CanUpdate == true, updated is not null).Check();
        if (refusal == Refusal.None && updated is not null) Set(c.Target, updated);

        AfterAction(world, c.Poster, "update", refusal, 0);
    }

    /// <summary>What an update of the rumour is checked against, for the button and again when it is paid.</summary>
    RumourUpdate AskRumour(World world, Nearby.Holder holder, bool target, Dossier dossier, Situation? now, double shownHeard, int? shownPrice, bool news)
    {
        int price = RumourPriceOf(now);
        return new RumourUpdate
        {
            Buyer = holder.Able, Poster = holder.Carries, Target = target, Heard = dossier.Lead?.Hours, ShownHeard = shownHeard, Now = world.GameHours,
            Standing = now?.Standing ?? Standing.Cold, Barkeep = _options.BuyAnywhere || _nearby.Barkeep(world, holder.At, _options.BarkeepRange),
            ShownPrice = shownPrice ?? price, Price = price, Cats = world.Player.Money, News = news,
        };
    }

    int RumourPriceOf(Situation? now) => now?.Reward is { } reward ? _options.Rumour.Of(reward.Most) : 0;

    /// <summary>The paid update of the rumour: where they are now, whatever kind of rumour it was. It cannot be refunded (only rumoured towns can).</summary>
    void Hear(World world, UpdateRumour c)
    {
        var holder = Nearby.Find(world, c.Carrier, c.Poster);
        bool target = _catalog.Find(c.Poster)?.Target == c.Target;
        var dossier = Of(c.Target);
        var now = target && dossier.Lead is not null ? Read(world, c.Target, new TownsNow(this, world)) : null;
        int price = RumourPriceOf(now);
        var heard = now is { Standing: Standing.Seen } ? Try("a rumour", () => LeadNow(world, c.Target, now)) : null;
        var updated = heard is { Places.Count: > 0 } ? dossier with { Lead = heard with { Paid = price } } : null;
        if (updated is not null && !DossierFile.CanKeep(c.Target, updated)) updated = null;

        var refusal = AskRumour(world, holder, target, dossier, now, c.Heard, c.ShownPrice, updated is not null).Check();
        if (refusal == Refusal.None && updated is not null)
        {
            // Together, and last: nothing after this can fail.
            Set(c.Target, updated);
            world.Player.Money -= price;
            if (_open is { } open && open.Poster.Target == c.Target) (open.News, open.Refunded) = (RumourNews.None, 0);   // about the rumour before
        }

        AfterAction(world, c.Poster, "hear", refusal, refusal == Refusal.None ? price : 0);
    }

    /// <summary>Shows what an action did, if its poster is the open one.</summary>
    void AfterAction(World world, string poster, string what, Refusal refusal, int paid)
    {
        // The answer first: a screen that cannot be refreshed must not turn a sale that was made into one that "failed".
        Done(what, refusal, paid, asked: true);
        if (_open?.Poster.Id == poster) Shown(world, full: true);
    }

    /// <summary>
    /// The open poster again. Reading the town lists and working out the next part are too slow to do all the time, so they are only done
    /// (<paramref name="full"/>) when the poster opens and after an action, or when the target has been made, found or lost since.
    /// </summary>
    void Refresh(World world, bool full)
    {
        if (_open is not { } open) return;

        // Owner's answer D: the window follows the poster to another living person of the player's, and closes when nobody has it. While it is being
        // dragged it stays: where it is put down decides.
        open.Seen = Watch(world, open);
        var holder = Nearby.Find(world, open.Carrier, open.Poster.Id);
        if (!holder.Carries && Nearby.Lifted(world, open.Carrier, open.Poster.Id) is { } lifted) holder = lifted;
        if (!holder.Carries) holder = Nearby.Find(world, CharacterId.None, open.Poster.Id);
        if (!holder.Carries)
        {
            (_open, View) = (null, null);
            return;
        }

        if (open.Carrier != holder.Id)
        {
            open.Carrier = holder.Id;
            open.Seen = Watch(world, open);
        }

        if (open.Poster.Target is not { } target)
        {
            Show(world, open, new Dossier(), new PosterView(open.Poster, open.Carrier, Standing.Cold, ClosedWhy.None, null, new Dossier(), 0, Refusal.ColdCase,
                Refusal.ColdCase, false, null, RumourNews.None, 0, world.GameHours));
            return;
        }

        var before = open.Now;
        var now = before;
        if (full || now is null || now.Found is not null || now.Facts.Claimed || world.Uniques.IsClaimed(target))
            now = Read(world, target, new TownsNow(this, world));

        if (!ReferenceEquals(now, before) && _circled.Contains(target) && Note(target, MapRule.Gone(now.Facts))) PublishCircles();   // at once, also while paused
        if (before is not null && (before.Standing, before.Why) != (now.Standing, now.Why)) (open.News, open.Refunded) = (RumourNews.None, 0);   // newer news

        var dossier = Of(target);
        int price = PriceOf(dossier.Next, now);
        if (full || before is null || (before.Standing, before.Found is null, before.Found?.Remade) != (now.Standing, now.Found is null, now.Found?.Remade))
            open.Known = Standings.Sells(now.Standing) && Filled(world, target, dossier, now, price) is not null;
        if (full || world.Tick % PulseEvery == 0)
            open.Pulse = dossier.Picture is { } picture && now.CanUpdate && Try("the pulse", () => now.Found!.Parts(_data)) is { } person
                && Likeness.Differs(_data, picture, person);
        open.Now = now;
        ChooseSubject(world, open, target, now);

        var button = Sales.Check(new Purchase
        {
            Buyer = holder.Able, Poster = holder.Carries, Target = true, Asked = dossier.Next ?? Part.Location, Next = dossier.Next, Standing = now.Standing,
            Known = open.Known, Barkeep = _options.BuyAnywhere || _nearby.Barkeep(world, holder.At, _options.BarkeepRange), ShownPrice = price, Price = price,
            Cats = world.Player.Money,
        });
        var update = new PictureUpdate(holder.Able, holder.Carries, true, dossier.Picture is not null, now.CanUpdate, true).Check();
        Show(world, open, dossier, new PosterView(open.Poster, open.Carrier, now.Standing, now.Why, now.Reward, dossier, price, button, update, open.Pulse && update == Refusal.None,
            dossier.Strength is { } known ? Fighters.Compare(known.Stats, open.Best) : null, open.News, open.Refunded, world.GameHours)
        {
            RumourPrice = RumourPriceOf(now),
            Rumour = AskRumour(world, holder, true, dossier, now, dossier.Lead?.Hours ?? 0, null, now.Standing == Standing.Seen).Check(),
        });
    }

    void Show(World world, Opened open, Dossier dossier, PosterView v) =>
        View = v with { Opening = open.Opening, Facts = Facts(world, open, dossier, v), Subject = open.Subject };

    /// <summary>For the test-only mod: it names who the poster is about. Any thread.</summary>
    internal string Status()
    {
        string last = Last is { } l ? $"last: {l.What}, {(l.Refusal == Refusal.None ? "done" : "refused: " + l.Refusal)}, paid {l.Paid}" : "nothing done yet";
        return View is not { } v ? last : $"{last}; open: {v.Poster.Name} ({v.Poster.Target ?? "cold case"}), {v.Standing}"
            + $"{(v.Why == ClosedWhy.None ? "" : " " + v.Why)}, {v.Dossier.Known} of 3 known, next {v.Next?.ToString() ?? "none"} for {v.Price} (button {v.Button}), "
            + $"update {v.Update}{(v.Pulse ? ", pulsing" : "")}{(v.News == RumourNews.None ? "" : $", rumour {v.News} {v.Refunded}")}";
    }
}
