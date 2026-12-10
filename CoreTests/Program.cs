using System.Numerics;
using BountyDossiers.Core;

// Unit tests of the mod's pure rules. Exit code = the number of failures.
int failures = 0, passed = 0;
void Is<T>(T got, T want, string what)
{
    if (EqualityComparer<T>.Default.Equals(got, want)) { passed++; return; }
    failures++;
    Console.WriteLine($"FAIL {what}: got {got}, want {want}");
}

// --- Posters -------------------------------------------------------------------------------------------------------------------------------------
Is(Posters.IsPoster(13, "WANTED: Bugmaster"), true, "a poster");
Is(Posters.IsPoster(13, "  wanted: x"), true, "a poster in small letters, with spaces");
Is(Posters.IsPoster(13, "Letter To Darkbrow"), false, "a letter has the same item function");
Is(Posters.IsPoster(13, "Bounty Hunter wanted. Discreet matter."), false, "'wanted' elsewhere in the name");
Is(Posters.IsPoster(1, "WANTED: Bugmaster"), false, "another kind of item");
Is(Posters.ShownName(" WANTED:  The Red Bandit "), "The Red Bandit", "the shown name");
Is(Posters.ShownName("wanted: X"), "X", "the shown name in small letters");
Is(Posters.ShownName("WANTED: Moll", "WANTED: Moll"), "Moll", "not translated");
Is(Posters.ShownName("WANTED: Moll", "GESUCHT: Moll die Z\u00E4he"), "Moll die Z\u00E4he", "a translated poster");
Is(Posters.ShownName("WANTED: Moll", "\u901A\u7F09\uFF1A\u83AB\u5C14"), "\u83AB\u5C14", "a translated poster with a wide colon");
Is(Posters.ShownName("WANTED: Moll", "Moll gesucht"), "Moll gesucht", "a translated poster without a colon");
Is(Posters.ShownName("WANTED: Moll", "GESUCHT:"), "GESUCHT:", "a translated poster with nothing after it");
Is(Posters.Normal("The Goblin"), "goblin", "a leading 'the'");
Is(Posters.Normal("Theodore"), "theodore", "'the' inside a word stays");
Is(Posters.Normal("Bathe the cat"), "bathe the cat", "'the' later stays");
Is(Posters.Normal("No-Face"), Posters.Normal("no face"), "a dash is a space");
Is(Posters.Normal("Kral’s  Chosen!"), "krals chosen", "quotes go, spaces collapse");
Is(Posters.Normal("Fog King (?)"), "fog king", "other punctuation goes");
Is(Posters.Normal("X 708"), "x 708", "numbers stay");
Is(Posters.Normal("Élan"), "élan", "letters with accents stay");
Is(Posters.Normal("..."), "", "nothing is left");
Is(Posters.HasToken("High Paladin /HNNAME/"), true, "a token");
Is(Posters.HasToken("Fight and/or flight"), false, "one slash is no token");

var people = new List<Posters.Person>
{
    new("red", "Red", false), new("redbandit", "The Red Bandit", true), new("king1", "Fog King (?)", true), new("king2", "Fog King", true),
    new("solo", "Moll", true), new("plain", "Riptide", false), new("t", "Hill King /NAME/", true), new("d1", "Daniel", true), new("d2", "Daniel", false),
    new("plainboss", "Boss Hill", true), new("56889-Dialogue.mod", "Red Sabre Boss", true),
};
string? Match(string id, string name, Func<Posters.Person, bool>? only = null)
{
    var all = people.Where(p => only is null || only(p)).ToList();
    return Posters.Match(id, name, x => all.Where(p => p.Id == x).Select(p => (Posters.Person?)p).FirstOrDefault(),
        n => [.. all.Where(p => Posters.Normal(p.Name) == n)]);
}

Is(Match("p", "WANTED: The Red Bandit"), "redbandit", "The Red Bandit is never Red");
Is(Match("p", "WANTED: Red"), null, "Red is not a target");
Is(Match("p", "WANTED: Moll"), "solo", "an exact name");
Is(Match("p", "WANTED: moll!"), "solo", "an exact name, other case and punctuation");
Is(Match("p", "WANTED: Fog King"), null, "two people with one name");
Is(Match("p", "WANTED: Daniel"), null, "two people with one name, one a target");
Is(Match("p", "WANTED: Riptide"), null, "someone who is not a target");
Is(Match("p", "WANTED: Hill King"), null, "a token name is another name");
Is(Match("p", "WANTED: Hill King /NAME/"), null, "a token never matches, even an equal one");
Is(Match("p", "WANTED: Hill King Name"), null, "a plain poster never finds a person whose name is random");
Is(Match("p", "WANTED: Boss Hill"), "plainboss", "(the plain name does match)");
Is(Match("p", "WANTED: Boss /HILL/"), null, "a random poster name never finds a plain one");
Is(Match("p", "WANTED: Molly"), null, "never part of a name");
Is(Match("p", "WANTED: "), null, "no name");
Is(Match("56786-Dialogue.mod", "WANTED: The Red Bandit"), "56889-Dialogue.mod", "the table comes first");
Is(Match("56786-Dialogue.mod", "WANTED: The Red Bandit", p => p.Id != "56889-Dialogue.mod"), "redbandit", "a table row whose person is missing is not used");
people[^1] = new("56889-Dialogue.mod", "Red Sabre Boss", false);
Is(Match("56786-Dialogue.mod", "WANTED: Nobody"), null, "a table row whose person is not a target is not used");
Is(PosterTable.Rows.Count, 54, "the table's rows");
Is(PosterTable.Rows.Values.Distinct().Count(), 54, "no two table rows for one person (by hand: none is meant)");

// --- Prices --------------------------------------------------------------------------------------------------------------------------------------
Is(Prices.Of(1, 100, 150000), 1500, "1% of 150,000");
Is(Prices.Of(3, 300, 150000), 4500, "3%");
Is(Prices.Of(5, 500, 150000), 7500, "5%");
Is(Prices.Of(1, 100, 5000), 100, "the minimum");
Is(Prices.Of(1, 100, 10001), 110, "rounded up to 10");
Is(Prices.Of(0.5f, 50, 10000), 50, "half a percent, exactly the minimum");
Is(Prices.Of(0.1f, 0, 100000), 100, "0.1% is not a hair more than 100");
Is(Prices.Of(0.7f, 0, 100000), 700, "0.7% is not a hair more than 700");
Is(Prices.Of(1, 0, 0), 0, "nothing for nothing");
Is(Prices.Of(float.NaN, 100, 5000), 100, "not a number");
Is(Prices.Of(-5, 0, 5000), 0, "never below 0");
Is(Prices.Of(100, 0, 99_000_000_000), int.MaxValue, "never too big");
int off = 0;
for (int tenths = 1; tenths <= 200; tenths++)   // every percent the settings allow (0.1 to 20, steps of 0.1), as the float a slider gives
    for (long cats = 500; cats <= 250000; cats += 500)
        if (Prices.Of(tenths * 0.1f, 0, cats) != (cats * tenths + 9999) / 10000 * 10 && off++ == 0) Is(false, true, $"{tenths * 0.1f}% of {cats}");
Is(off, 0, "every percent the settings allow, over every reward");

// --- Rewards -------------------------------------------------------------------------------------------------------------------------------------
(string, string)[] Two(params string[] names) => [.. names.Select(n => (n, n))];
var fresh = Reward.NotMade(Two("UC", "HN"), 20000, 5000, 100);
Is(fresh.Now, BountyNow.Active, "someone not made, wanted");
Is((fresh.Most, fresh.UpTo, fresh.Rumoured, fresh.Payers.Count), (25000L, true, false, 2), "payers are never added to each other");
Is(Reward.NotMade(Two("UC", "UC", "HN"), 10000, 0, 100).Payers.Single(p => p.Name == "UC").Most, 20000L, "entries under one payer are added");
Is(Reward.NotMade([("1", "Traders"), ("2", "Traders")], 10000, 0, 100).Most, 10000L, "two factions with one name are two payers");
Is(Reward.NotMade(Two("UC"), 10000, 0, 99).Rumoured, true, "a chance under 100");
Is(Reward.NotMade(Two(), 10000, 0, 100).Now, BountyNow.None, "nobody can book it");
Is(Reward.NotMade(Two("UC"), 10000, 0, 0).Now, BountyNow.None, "no chance");
Is(Reward.NotMade(Two("UC"), 10000, -50, 100).Most, 10000L, "a negative range counts as none");
Is(Reward.NotMade(Two("UC"), 25001, 0, 100).MostDead, 12500L, "dead pays half, without the half cat");
Is(Reward.NotMade(Two("UC"), 10000, 0, 100).UpTo, false, "no range");
Reward.Entry E(int amount, bool claimed = false, double since = 1, double life = 100, string by = "UC") => new(by, amount, claimed, since, life);
Is(Reward.Made([E(5000), E(9000, by: "HN")]).Most, 9000L, "the highest payer");
Is(Reward.Made([E(5000, claimed: true), E(900, by: "HN")]).Most, 900L, "a claimed entry does not count");
Is(Reward.Made([E(5000, claimed: true)]).Now, BountyNow.Claimed, "all claimed");
Is(Reward.Made([E(0, claimed: true)]).Now, BountyNow.None, "a claimed 0 is no bounty");
Is(Reward.Made([]).Now, BountyNow.None, "an empty ledger");
Is(Reward.Made([E(5000, since: 101)]).Now, BountyNow.None, "run out");
Is(Reward.Made([E(5000, since: 100)]).Now, BountyNow.Active, "exactly its lifetime still counts, as in the game");
Is(Reward.Made([E(5000, since: -1)]).Now, BountyNow.None, "raised in the future: the game drops it");
Is(Reward.Made([E(5000, since: 1e9, life: double.PositiveInfinity)]).Now, BountyNow.Active, "10,000 and up never runs out");
Is(Reward.Made([E(5000, claimed: true, since: 101), E(20, since: 101)]).Now, BountyNow.None, "a claimed entry that ran out is not 'claimed'");

// --- Where a target stands -----------------------------------------------------------------------------------------------------------------------
(Standing, ClosedWhy) S(Facts f) => Standings.Of(f);
var free = new Facts { Bounty = BountyNow.Active, Towns = 0, Roams = false };
Is(S(free with { Towns = 1 }), (Standing.Home, ClosedWhy.None), "one town");
Is(S(free with { Towns = 4, Roams = true, Raids = true }), (Standing.Home, ClosedWhy.None), "four towns come before roaming and raids");
Is(S(free with { Towns = 5, Roams = true, Raids = true }), (Standing.Cold, ClosedWhy.None), "five towns are no lead");
Is(S(free with { Roams = true, Raids = true }), (Standing.Roams, ClosedWhy.None), "roaming comes before raids");
Is(S(free with { Raids = true }), (Standing.Raids, ClosedWhy.None), "only raids");
Is(S(free), (Standing.Cold, ClosedWhy.None), "no way to appear");
Is(S(free with { Towns = null, Roams = true }), (Standing.CannotTell, ClosedWhy.None), "towns not ready");
Is(S(free with { Roams = null, Raids = true }), (Standing.CannotTell, ClosedWhy.None), "the wild not ready");
Is(S(free with { Towns = 2, Roams = null }), (Standing.Home, ClosedWhy.None), "a town does not wait for the wild");
Is(S(free with { Bounty = BountyNow.None, Towns = 1 }), (Standing.NoBounty, ClosedWhy.None), "nobody can book it");
Is(S(free with { Bounty = null, Towns = 1 }), (Standing.CannotTell, ClosedWhy.None), "the record's bounty cannot be read");
Is(S(free with { Registry = Registry.Dead, Towns = 1 }), (Standing.Closed, ClosedWhy.Dead), "dead on the game's list");
Is(S(free with { Registry = Registry.Imprisoned, Towns = 1 }), (Standing.Home, ClosedWhy.None), "starts as a prisoner, but a town can make them");
Is(S(free with { Registry = Registry.Imprisoned }), (Standing.Closed, ClosedWhy.Caged), "starts as a prisoner, no lead");
Is(S(free with { Claimed = true, Towns = 1 }), (Standing.Cold, ClosedWhy.None), "made but found nowhere, whatever the towns say");
Is(S(free with { Claimed = true, Registry = Registry.Imprisoned }), (Standing.Closed, ClosedWhy.Caged), "made, not found, imprisoned");
var found = new Facts { Found = true, Claimed = true, Bounty = BountyNow.Active };
Is(S(found), (Standing.Seen, ClosedWhy.None), "seen");
Is(S(found with { Claimed = false, Towns = 1 }), (Standing.Seen, ClosedWhy.None), "found counts even if the list lost them");
Is(S(found with { Registry = Registry.Imprisoned }), (Standing.Seen, ClosedWhy.None), "marked imprisoned (carried, or freed in the wild), but not caged");
Is(S(found with { Registry = Registry.Dead }), (Standing.Seen, ClosedWhy.None), "their own state wins over the list");
Is(S(found with { Dead = true, Caged = true, Yours = true }), (Standing.Closed, ClosedWhy.Dead), "dead first");
Is(S(found with { Caged = true, Yours = true }), (Standing.Closed, ClosedWhy.Caged), "caged");
Is(S(found with { Yours = true, Bounty = null }), (Standing.Closed, ClosedWhy.Yours), "in the player's faction");
Is(S(found with { Bounty = BountyNow.Claimed }), (Standing.NoBounty, ClosedWhy.None), "claimed");
Is(S(found with { Bounty = BountyNow.None }), (Standing.NoBounty, ClosedWhy.None), "no bounty (any more)");
Is(S(found with { Bounty = null }), (Standing.CannotTell, ClosedWhy.None), "a ledger that cannot be read");
Is(string.Join(",", Enum.GetValues<Standing>().Where(Standings.Sells)), "Seen,Home,Roams,Raids", "what sells");
Is(Standings.CanUpdate(found with { Bounty = BountyNow.None }), true, "a picture update needs no bounty");
foreach (var (f, why) in new (Facts, string)[] { (found with { Dead = true }, "dead"), (found with { Caged = true }, "caged"),
    (found with { Yours = true }, "yours"), (free with { Towns = 1 }, "not made") })
    Is(Standings.CanUpdate(f), false, "no picture update: " + why);

// --- Buying --------------------------------------------------------------------------------------------------------------------------------------
Is(Sales.Next(false, true, true), Part.Location, "after a refund, part 1 is next and the others stay");
Is(Sales.Next(true, false, true), Part.Strength, "part 2");
Is(Sales.Next(true, true, false), Part.Likeness, "part 3");
Is(Sales.Next(true, true, true), null, "nothing more");
var ok = new Purchase
{
    Buyer = true, Poster = true, Target = true, Asked = Part.Strength, Next = Part.Strength, Standing = Standing.Home, Known = true, Barkeep = true,
    ShownPrice = 4500, Price = 4500, Cats = 4500,
};
Is(Sales.Check(ok), Refusal.None, "exactly enough cats");
Is(Sales.Check(ok with { Cats = 4499 }), Refusal.NoCats, "one cat short");
Is(Sales.Check(ok with { ShownPrice = 4490 }), Refusal.PriceChanged, "another price than the one shown");
Is(Sales.Check(ok with { Barkeep = false, Cats = 0 }), Refusal.NoBarkeep, "no barkeep comes before no cats");
Is(Sales.Check(ok with { Known = false }), Refusal.NotKnown, "a part that cannot be filled in");
Is((Sales.Check(ok with { Known = false, Barkeep = false }), Sales.Check(ok with { Known = false, ShownPrice = ok.Price + 1 }), Sales.Check(ok with { Known = false, Cats = 0 })),
    (Refusal.NoBarkeep, Refusal.PriceChanged, Refusal.NoCats), "whether it can be filled in comes last");
Is(Sales.Check(ok with { Asked = Part.Likeness, Next = Part.Likeness, Known = false }), Refusal.NoDescription, "nobody can describe them yet");
Is(Sales.Check(ok with { Standing = Standing.Cold, Known = false }), Refusal.NotForSale, "a cold trail");
Is(Sales.Check(ok with { Asked = Part.Location }), Refusal.NotNext, "a second click on part 1");
Is(Sales.Check(ok with { Next = null }), Refusal.NothingMore, "all known");
Is(Sales.Check(ok with { Target = false, Next = null }), Refusal.ColdCase, "a cold case");
Is(Sales.Check(ok with { Poster = false }), Refusal.NoPoster, "the poster is gone");
Is(Sales.Check(ok with { Buyer = false, Poster = false }), Refusal.NoBuyer, "nobody to buy");

// --- The free picture update -----------------------------------------------------------------------------------------------------------------------
var update = new PictureUpdate(true, true, true, true, true, true);
Is(update.Check(), Refusal.None, "an update");
Is((update with { Known = false }).Check(), Refusal.NotKnown, "their look cannot be kept");
Is((update with { Around = false, Known = false }).Check(), Refusal.NotAround, "they are not around");
Is((update with { Pictured = false, Around = false }).Check(), Refusal.NoPicture, "part 3 is not known");
Is((update with { Target = false, Pictured = false }).Check(), Refusal.ColdCase, "an update of a cold case");
Is((update with { Poster = false, Target = false }).Check(), Refusal.NoPoster, "an update without the poster");
Is((update with { Buyer = false, Poster = false }).Check(), Refusal.NoBuyer, "nobody to update it");

// --- Wrong rumours -------------------------------------------------------------------------------------------------------------------------------
TownNow[] gone = [TownNow.Out, TownNow.Out];
Is(Rumours.Check(false, false, gone, 0), RumourStep.Refund, "all sold towns out, none left");
Is(Rumours.Check(false, false, gone, 1), RumourStep.Move, "another town");
Is(Rumours.Check(false, false, gone, 4), RumourStep.Move, "four other towns");
Is(Rumours.Check(false, false, gone, 5), RumourStep.Keep, "too many towns to name");
Is(Rumours.Check(false, false, gone, null), RumourStep.Keep, "pools not ready");
Is(Rumours.Check(false, false, [TownNow.Out, TownNow.CannotTell], 0), RumourStep.Keep, "a sold town is loading");
Is(Rumours.Check(false, false, [TownNow.Out, TownNow.Counts], 0), RumourStep.Keep, "a sold town still counts");
Is(Rumours.Check(true, false, gone, 0), RumourStep.Keep, "they were made since, and un-made again");
Is(Rumours.Check(false, true, gone, 0), RumourStep.Keep, "they exist");
Is(Rumours.Check(false, false, [], 0), RumourStep.Keep, "no towns kept");

// --- Circles -------------------------------------------------------------------------------------------------------------------------------------
var at = new Vector2(-51000, 23000);
float least = float.MaxValue, most = 0;
var quarters = new int[4];
for (int i = 0; i < 4000; i++)
{
    var centre = Circles.Centre($"{i}-x.mod", "town" + i % 7, at);
    float away = Vector2.Distance(centre, at);
    (least, most) = (Math.Min(least, away), Math.Max(most, away));
    quarters[(centre.X > at.X ? 1 : 0) + (centre.Y > at.Y ? 2 : 0)]++;
}

Is(most <= Circles.Radius * 0.6f + 1, true, $"the place is always well inside (furthest {most:F0})");
Is(most > Circles.Radius * 0.55f && least < Circles.Radius * 0.05f, true, $"the offsets use the whole range ({least:F0} to {most:F0})");
Is(quarters.All(q => q > 800), true, $"the offsets go every way ({string.Join(", ", quarters)})");
Is(Circles.Centre("a", "town", at), Circles.Centre("a", "town", at), "the same circle again");
Is(Circles.Centre("a", "town", at) - at == Circles.Centre("a", "other", at) - at, false, "another town has another offset");
Is(Circles.Centre("a", "town", at) - at == Circles.Centre("b", "town", at) - at, false, "another person has another offset");
Is(Circles.Radius, 15000f, "1.5 km");

// Someone Seen: everything their circles say, together, is never more than which squares they were in.
var rnd = new Random(7);
float furthest = 0;
for (int i = 0; i < 20000; i++)
{
    var spot = new Vector2((float)(rnd.NextDouble() - 0.5) * 294912, (float)(rnd.NextDouble() - 0.5) * 294912);
    furthest = Math.Max(furthest, Vector2.Distance(Circles.Seen($"{i % 300}-x.mod", spot), spot));
}

Is(furthest <= Circles.Radius * Circles.MostOffset && furthest > Circles.Radius * 0.57f, true, $"someone Seen is always within 0.6 of the radius ({furthest:F0})");
var mid = Circles.Seen("p", at);
bool one = true;
for (int i = 0; i < 4000; i++)
{
    // Anywhere in the square, edges included (by a hair).
    var inside = mid + new Vector2((float)(rnd.NextDouble() - 0.5), (float)(rnd.NextDouble() - 0.5)) * (Circles.Side - 0.1f);
    one &= Circles.Seen("p", inside) == mid;
}

Is(one, true, "anywhere in a square, however often: one circle");
Vector2 a = mid + new Vector2(100, 200), b = a + new Vector2(Circles.Side * 2, 0);
var circles = new HashSet<Vector2>();
for (int i = 0; i < 25; i++) { circles.Add(Circles.Seen("p", a + new Vector2(i, -i))); circles.Add(Circles.Seen("p", b + new Vector2(-i, i))); }
Is(circles.Count, 2, "A to B to A, 25 times: two circles in all");
circles.Clear();
for (int i = 0; i < 400; i++) circles.Add(Circles.Seen("p", mid + new Vector2(Circles.Side / 2 + (i % 2 == 0 ? 5 : -5), i * 10 - 2000)));
Is(circles.Count, 2, "walking along an edge, on both sides of it: two circles in all");
Is(Circles.Seen("p", at + new Vector2(Circles.Side, 0)) - Circles.Seen("p", at) is var step && MathF.Abs(step.X - Circles.Side) < 1 && step.Y == 0, true, "the next square is one side away");
var starts = Enumerable.Range(0, 2000).Select(i => Circles.Seen($"{i}-x.mod", Vector2.Zero)).ToList();
Is(starts.Distinct().Count() > 1990 && new[] { starts.Count(v => v.X > 0), starts.Count(v => v.Y > 0), starts.Count(v => v.X > 0 == v.Y > 0) }.All(n => n is > 900 and < 1100), true, "each person's squares lie differently, both ways");

// Which circles show.
var alive = new Facts();
Is((MapRule.Gone(alive with { Found = true }), MapRule.Gone(alive with { Found = true, Dead = true }), MapRule.Gone(alive with { Found = true, Caged = true }), MapRule.Gone(alive with { Found = true, Yours = true })),
    (false, true, true, true), "found: their own state");
Is(MapRule.Gone(alive with { Found = true, Claimed = true, Registry = Registry.Imprisoned }) || MapRule.Gone(alive with { Found = true, Claimed = true, Registry = Registry.Dead }), false, "found and free: the game's list does not count");
Is((MapRule.Gone(alive with { Claimed = true }), MapRule.Gone(alive with { Claimed = true, Registry = Registry.Imprisoned }), MapRule.Gone(alive with { Claimed = true, Registry = Registry.Dead })),
    (false, true, true), "made, but not found: the game's list");
Is((MapRule.Gone(alive), MapRule.Gone(alive with { Registry = Registry.Imprisoned }), MapRule.Gone(alive with { Registry = Registry.Dead })), (false, false, true), "not made: only dead");
MapCircle Ring(int n, double heard, bool several = false) => new($"t{n:D3}", "Name", heard, n, 0, Circles.Radius, several);
var rings = Enumerable.Range(0, 60).Select(n => Ring(n, n / 2)).ToList();
var picked = MapRule.Pick(rings, c => c.X != 59);
Is(picked.Count, 40, "at most 40");
Is((picked[^1].Target, picked[^2].Target, picked[^3].Target, picked[0].Target), ("t058", "t056", "t057", "t018"), "the newest last (on top), one date by id, and only those in view count");
Is((Ring(1, 0).Label, Ring(1, 0, true).Label), ("Name", "Name?"), "a question mark when the rumour names several places");

// Updating the rumour.
var paid = new RumourUpdate
{
    Buyer = true, Poster = true, Target = true, Heard = 100, ShownHeard = 100, Now = 200, Standing = Standing.Seen, Barkeep = true, ShownPrice = 500, Price = 500, Cats = 500, News = true,
};
Is(paid.Check(), Refusal.None, "an update with everything right");
(RumourUpdate With, Refusal Want)[] inOrder =
[
    (paid with { Buyer = false }, Refusal.NoBuyer), (paid with { Poster = false }, Refusal.NoPoster), (paid with { Target = false }, Refusal.ColdCase), (paid with { Heard = null }, Refusal.NoRumour),
    (paid with { Standing = Standing.Closed }, Refusal.NotForSale), (paid with { ShownHeard = 99 }, Refusal.NotNext), (paid with { Now = 100.5 }, Refusal.JustHeard),
    (paid with { Barkeep = false }, Refusal.NoBarkeep), (paid with { ShownPrice = 490 }, Refusal.PriceChanged), (paid with { Cats = 499 }, Refusal.NoCats), (paid with { News = false }, Refusal.NoNews),
];
foreach (var (with, want) in inOrder) Is(with.Check(), want, $"an update refused: {want}");
var worst = new RumourUpdate
{
    Buyer = false, Poster = false, Target = false, Heard = null, ShownHeard = 99, Now = 100.5, Standing = Standing.Closed, Barkeep = false, ShownPrice = 490, Price = 500, Cats = 0, News = false,
};
Is(string.Join(" ", new[] { worst, worst with { Buyer = true }, worst with { Buyer = true, Poster = true }, worst with { Buyer = true, Poster = true, Target = true } }.Select(x => x.Check())),
    "NoBuyer NoPoster ColdCase NoRumour", "the order of the reasons, first half");
var rest = worst with { Buyer = true, Poster = true, Target = true, Heard = 100 };
var order = new List<Refusal> { rest.Check() };
order.Add((rest = rest with { Standing = Standing.Home }).Check());
order.Add((rest = rest with { ShownHeard = 100 }).Check());
order.Add((rest = rest with { Now = 200 }).Check());
order.Add((rest = rest with { Barkeep = true }).Check());
order.Add((rest = rest with { ShownPrice = 500 }).Check());
order.Add((rest with { Cats = 500 }).Check());
Is(string.Join(" ", order), "NotForSale NotNext JustHeard NoBarkeep PriceChanged NoCats NoNews", "the order of the reasons, second half: newer news is always last");
Is((RumourUpdate.Just(100, 100), RumourUpdate.Just(100, 100.99), RumourUpdate.Just(100, 101), RumourUpdate.Just(100, 99.01), RumourUpdate.Just(100, 99), RumourUpdate.Just(100, 80)),
    (true, true, false, true, false, false), "just heard: less than an hour apart, either way");
Is(RumourUpdate.Just(double.NaN, 100), false, "a date that is no date blocks nothing");
var rumourOffer = new RumourOffer(12, 101.23456789012345, 500);
Is(RumourOffer.Read(rumourOffer.Action), rumourOffer, "the rumour button carries its opening, exact date and price");
Is(RumourOffer.Read(new RumourOffer(12, -0.1, 0).Action)?.Heard, -0.1, "also a date before the start");
Is((RumourOffer.Read("rumour"), RumourOffer.Read(new BuyOffer(1, Part.Location, 5).Action), RumourOffer.Read("rumour:1:2"), RumourOffer.Read("rumour:x:2:3"), RumourOffer.Read("rumour:1:x:3"), RumourOffer.Read("rumour:1:2:-3")),
    ((RumourOffer?)null, (RumourOffer?)null, (RumourOffer?)null, (RumourOffer?)null, (RumourOffer?)null, (RumourOffer?)null), "anything else is no offer");
Is(BuyOffer.Read(rumourOffer.Action), null, "and a rumour button never buys a part");
Is(Stable.Hash("BountyDossiers"), Stable.Hash("BountyDossiers"u8), "text and bytes hash the same");
Is(Stable.Hash(""), 17280346270528514342UL, "the hash itself never changes (saved pictures keep it)");
Is(Stable.Hash("WANTED"), 10387788229080579167UL, "nor for a longer text (worked out separately in Python)");
Is(Stable.Hash("WANTED") == Stable.Hash("WANTEE"), false, "one letter changes it");

// --- The pulse -----------------------------------------------------------------------------------------------------------------------------------
var body = new Body(0.5f, 0.5f, 0.2f, 0.4f, 0.1f);
Is(Pulse.Needed(1, 1, body, body), false, "nothing changed");
Is(Pulse.Needed(1, 2, body, body), true, "something drawn changed");
Is(Pulse.Needed(1, 1, body, body with { Starvation = 0.29f }), false, "a small body change");
Is(Pulse.Needed(1, 1, body, body with { Starvation = 0.31f }), true, "clearly thinner");
Is(Pulse.Needed(1, 1, body, body with { Definition = 0.39f }), true, "clearly less defined");
Is(Pulse.Needed(1, 1, body, body with { ShapeMuscle = 0.51f }), true, "clearly more muscle");
Is(Pulse.Needed(1, 1, body, body with { ShapeStarvation = 0.21f }), true, "clearly another bone shape");
Is(Pulse.Needed(1, 1, body, body with { Muscle = 5 }), false, "the live muscle is not drawn");
Is(Pulse.Needed(1, 1, null, body), false, "no body to compare (a robot)");
Is(Pulse.Needed(1, 2, null, null), true, "a robot's clothes changed");

// --- Strength ------------------------------------------------------------------------------------------------------------------------------------
Stat[] six = [new(40, 60), new(50, 50), new(50, 50), new(50, 50), new(50, 50), new(50, 50)];
Is(Fighters.Compare(six, 50), Against.AboutEven, "a range counts as its middle");
Is(Fighters.Compare(six, 43), Against.Stronger, "7 points stronger");
Is(Fighters.Compare(six, 43.1f), Against.AboutEven, "just under 7");
Is(Fighters.Compare(six, 30), Against.FarStronger, "20 points stronger");
Is(Fighters.Compare(six, 30.1f), Against.Stronger, "just under 20");
Is(Fighters.Compare(six, 57), Against.Weaker, "7 points weaker");
Is(Fighters.Compare(six, 56.9f), Against.AboutEven, "just over -7");
Is(Fighters.Compare(six, 70), Against.FarWeaker, "20 points weaker");
Is(Fighters.Compare(six, 69.9f), Against.Weaker, "just over -20");
Is(Fighters.Compare(six, null), null, "nobody to compare with");
Is(Fighters.Names.Length, 6, "six stats");

// --- The save file -------------------------------------------------------------------------------------------------------------------------------
static byte[] Save(IReadOnlyCollection<KeyValuePair<string, Dossier>> d)
{
    var m = new MemoryStream();
    DossierFile.Write(m, d);
    return m.ToArray();
}

var full = new Dossier
{
    Lead = new Lead(LeadKind.Home, 1500, 1234.5, [new Place("12.3:45", "Shark", 1, 2, 15000), new Place("", "Café 中", -1, -2, 0)], true),
    Strength = new Strength(4500, 2000.25, six, ["Nodachi", "Wakizashi"], true, false),
    Picture = new Picture(7500, 3000, true, [1, 2, 3], 1.5f, body, 0xDEADBEEF12345678),
    Locked = new Locked([9, 8, 7, 6], -5, "204-gamedata.base"),
};
var all = new Dictionary<string, Dossier>
{
    ["b"] = full, ["a"] = new Dossier(), ["gone-from-the-data.mod"] = new Dossier { Locked = new Locked([], 0, null) },
    ["robot"] = new Dossier { Picture = new Picture(0, 0, false, [5], 1, null, 1) },
};
byte[] bytes = Save(all);
var (back, problem) = DossierFile.Read(new MemoryStream(bytes));
Is(problem, null, "a good file");
Is(back?.Count, 4, "all of them, also one whose record is gone");
foreach (var (id, d) in all) Is(back?.GetValueOrDefault(id), d, $"'{id}' comes back the same");
Is(Save(back!).AsSpan().SequenceEqual(bytes), true, "written again: the same bytes");
Is(Save(all.Reverse().ToList()).AsSpan().SequenceEqual(bytes), true, "the order they are kept in does not matter");
Is((back!["b"].Known, back["b"].Next, back["a"].Next), (3, (Part?)null, (Part?)Part.Location), "known and next");
var (other, _) = DossierFile.Read(new MemoryStream(Save(new Dictionary<string, Dossier> { ["b"] = full with { Strength = full.Strength with { Real = false, OneOf = true } } })));
Is((other!["b"].Strength!.Real, other["b"].Strength!.OneOf), (false, true), "'real' and 'one of' are kept apart");
Is(Save(new Dictionary<string, Dossier> { ["b"] = full with { Lead = full.Lead with { MadeSince = false } } })
    .AsSpan().SequenceEqual(Save(new Dictionary<string, Dossier> { ["b"] = full })), false, "'made since' is kept");
int refused = 0, thrown = 0, same = 0;
for (int n = 0; n < bytes.Length; n++)
{
    try { if (DossierFile.Read(new MemoryStream(bytes[..n])).Dossiers is null) refused++; }
    catch { thrown++; }
    foreach (byte change in (byte[])[0xFF, 0x01, 0x80])
    {
        byte[] copy = [.. bytes];
        copy[n] ^= change;
        try { if (DossierFile.Read(new MemoryStream(copy)).Dossiers is { } read && Save(read).AsSpan().SequenceEqual(bytes)) same++; }
        catch { thrown++; }
    }
}

// The last field here is text, so a cut inside it has nothing after it that could fail.
byte[] ending = Save(new Dictionary<string, Dossier> { ["x"] = new Dossier { Locked = new Locked([1], 2, "204-gamedata.base") } });
Is(Enumerable.Range(0, ending.Length).Count(n => DossierFile.Read(new MemoryStream(ending[..n])).Dossiers is not null), 0,
    "a file cut inside its last text is refused");
Is((refused, thrown, same), (bytes.Length, 0, 0), "every cut-short file is refused; a changed byte never throws, and is never read as the original");
Is(DossierFile.Read(new MemoryStream([.. bytes, 0])).Problem, "more data than expected", "extra data is refused");
Is(DossierFile.Read(new MemoryStream([3, .. bytes[1..]])).Problem, "format 3 (this version reads 2)", "a newer format is refused");
Is(DossierFile.CanKeep("x", full), true, "a normal dossier can be kept");
Is(DossierFile.CanKeep("x", new Dossier { Purchased = true }), true, "a zero-cost purchase keeps its provenance");
var oldPaid = Save(new Dictionary<string, Dossier> { ["x"] = full with { Lead = full.Lead! with { Paid = 20 } } });
oldPaid[0] = 1;
Is(DossierFile.Read(new MemoryStream(oldPaid)).Dossiers!["x"].Purchased, true, "old positive payments are purchase evidence");
var oldFree = Save(new Dictionary<string, Dossier> { ["x"] = new() { Lead = full.Lead! with { Paid = 0 } } });
oldFree[0] = 1;
Is(DossierFile.Read(new MemoryStream(oldFree)).Dossiers!["x"].Purchased, false, "a free legacy reveal is not purchase evidence");

Is(DossierFile.CanKeep("x", full with { Strength = full.Strength! with { Stats = [new(float.NaN, 1), .. six[1..]] } }), false, "one with a number the reader refuses cannot");
Is(DossierFile.CanKeep("x", full with { Strength = full.Strength! with { Weapons = [.. Enumerable.Range(0, 1025).Select(n => "w" + n)] } }), false, "nor one over a limit");
Dictionary<string, Dossier> With(Dossier d) => new() { ["x"] = d };
Dossier Shaped(float shape, float definition) => full with { Picture = full.Picture! with { Body = body with { ShapeMuscle = shape, ShapeStarvation = shape, Definition = definition } } };
Is(DossierFile.HashOf(With(Shaped(0.1f, 0.5f))), DossierFile.HashOf(With(Shaped(0.9f, 0.5f))), "the bone shape (set by drawing) is not in the state hash");
Is(DossierFile.HashOf(With(Shaped(0.1f, 0.5f))) == DossierFile.HashOf(With(Shaped(0.1f, 0.6f))), false, "the rest of the body is");
Is(DossierFile.HashOf(With(full)) == DossierFile.HashOf(With(full with { Lead = full.Lead! with { Paid = 1 } })), false, "what was paid is");
Is(DossierFile.Read(new MemoryStream(Save(With(Shaped(0.9f, 0.5f))))).Dossiers!["x"].Picture!.Body!.ShapeMuscle, 0.9f, "the save keeps the bone shape");
byte[] huge = [1, 1, 0, 0, 0, 0xFF, 0xFF, 0xFF, 0x7F];
long before = GC.GetAllocatedBytesForCurrentThread();
Is(DossierFile.Read(new MemoryStream(huge)).Dossiers is null, true, "a huge size is refused");
Is(GC.GetAllocatedBytesForCurrentThread() - before < 100_000, true, "and asks for no memory");

WordsTests.Run(new WordsTests.Tester((ok, got, want, what) =>
{
    if (ok) { passed++; return; }
    failures++;
    Console.WriteLine($"FAIL {what}: got {got}, want {want}");
}));

Console.WriteLine(failures == 0 ? $"ALL PASS ({passed})" : $"{failures} FAILED, {passed} passed");
return failures;
