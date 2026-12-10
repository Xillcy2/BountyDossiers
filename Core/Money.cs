namespace BountyDossiers.Core;

/// <summary>What a part costs (spec section 7).</summary>
internal static class Prices
{
    /// <summary>
    /// The larger of the minimum and the percent of the reward, rounded up to 10 cats. Worked out in decimal, with the percent rounded first: a
    /// setting of 0.1 is a float a hair above it, which would round up to 10 cats too many.
    /// </summary>
    internal static int Of(float percent, int minimum, long reward)
    {
        decimal share = float.IsFinite(percent) && percent > 0 && reward > 0 ? Math.Round((decimal)Math.Min(percent, 100), 3) * reward / 100m : 0;
        decimal rounded = Math.Ceiling(share / 10m) * 10m;
        return (int)Math.Clamp(Math.Max(rounded, minimum), 0, int.MaxValue);
    }
}

/// <summary>Whether there is a bounty to collect.</summary>
internal enum BountyNow
{
    /// <summary>Nobody pays for this person (now).</summary>
    None,
    /// <summary>Somebody did, and every bounty has been collected.</summary>
    Claimed,
    /// <summary>Somebody pays.</summary>
    Active,
}

/// <summary>One payer: from <paramref name="Least"/> to <paramref name="Most"/> cats for the person alive.</summary>
internal sealed record Payer(string Name, long Least, long Most);

/// <summary>
/// The reward as the poster shows it (spec section 1). Payers are never added to each other: the headline is the highest single payer, and a dead
/// person is worth half.
/// </summary>
/// <param name="Rumoured">The person does not exist yet and the game gives them a bounty with a chance under 100.</param>
internal sealed record Reward(BountyNow Now, IReadOnlyList<Payer> Payers, bool Rumoured)
{
    internal static readonly Reward Nothing = new(BountyNow.None, [], false);

    /// <summary>The highest single payer's highest amount: what the price is worked out from.</summary>
    internal long Most => Payers.Count == 0 ? 0 : Payers.Max(p => p.Most);

    /// <summary>The amount is a range, so it is "up to".</summary>
    internal bool UpTo => Payers.Any(p => p.Most != p.Least);

    /// <summary>What the game pays for a dead person (it halves and drops the half cat).</summary>
    internal long MostDead => Most / 2;

    /// <summary>
    /// The reward of someone not made yet, by the game's rule (<c>SpawnBounties.Roll</c>): each listed faction books one roll under its payer
    /// (<paramref name="payers"/>, one entry per listed faction that can book), and entries under one payer are added together: by id, because two
    /// factions can have one name.
    /// </summary>
    internal static Reward NotMade(IEnumerable<(string Id, string Name)> payers, int amount, int fuzz, int chance)
    {
        if (chance <= 0 || amount <= 0) return Nothing;

        long most = (long)amount + Math.Max(0, fuzz);
        var all = payers.GroupBy(p => p.Id, StringComparer.Ordinal)
            .Select(g => new Payer(g.First().Name, (long)amount * g.Count(), most * g.Count())).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        return all.Count == 0 ? Nothing : new Reward(BountyNow.Active, all, chance < 100);
    }

    /// <summary>One entry of a person's ledger. <paramref name="HoursSince"/>: game hours since it was last raised.</summary>
    internal readonly record struct Entry(string Payer, int Amount, bool Claimed, double HoursSince, double Lifetime)
    {
        /// <summary>The game drops an entry past its lifetime, or raised in the future, but only for people who are loaded.</summary>
        internal bool RunOut => !(HoursSince >= 0 && HoursSince <= Lifetime);
    }

    /// <summary>The reward of someone who exists: their unclaimed entries above 0 that have not run out.</summary>
    internal static Reward Made(IEnumerable<Entry> ledger)
    {
        var entries = ledger.Where(e => e.Amount > 0 && !e.RunOut).ToList();
        var open = entries.Where(e => !e.Claimed).Select(e => new Payer(e.Payer, e.Amount, e.Amount)).OrderBy(p => p.Name, StringComparer.Ordinal).ToList();
        return open.Count > 0 ? new Reward(BountyNow.Active, open, false)
            : entries.Count > 0 ? new Reward(BountyNow.Claimed, [], false) : Nothing;
    }
}
