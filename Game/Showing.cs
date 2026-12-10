using BountyDossiers.Core;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Localisation;
using Meitou.Simulation;

namespace BountyDossiers.Game;

/// <summary>
/// Who the figure shows. Never changed, and a look of our own (never the one a living person wears), so the window thread may draw it.
/// </summary>
internal sealed record Subject(CharacterAppearance Look, Body? Body, float Scale);

internal sealed partial class DossierSystem
{
    /// <summary>A record's name as the game shows it ("" without one).</summary>
    string NameOf(string record) => record.Length > 0 && _data.Db.Find(record) is { } r ? ShownText.Record(r.StringId, r.Name) : "";

    List<string> Names(IEnumerable<string> records) => [.. records.Select(NameOf).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)];

    /// <summary>
    /// What the window is made from. Nothing about a part goes in before that part is known, so no word, size or smudge can give it away.
    /// </summary>
    PageFacts Facts(World world, Opened open, Dossier dossier, PosterView v)
    {
        bool target = open.Poster.Target is not null;
        bool hidden = Hiding.Window(target, dossier.Lead is not null, v.Standing);
        return new PageFacts
        {
            Name = open.Poster.Name, Target = target, Standing = v.Standing, Why = v.Why, Reward = v.Reward,
            Place = dossier.Lead is { } lead ? new KnownPlace(lead.Kind, lead.Hours, Names(lead.Places.Select(p => p.Record))) : null,
            Fight = dossier.Strength is { } s ? new KnownFight(s.Hours, s.Stats, Names(s.Weapons), s.Real, s.OneOf, v.Against) : null,
            Looks = dossier.Picture is null ? null : open.Looks,
            // Not GetShownString: that asks our own source, which may hide it.
            Text = hidden ? "" : _data.Db.Find(open.Poster.Id)?.GetString("description") ?? "",
            Next = target ? dossier.Next : null, Price = v.Price, Button = v.Button, Update = v.Update, Pulse = v.Pulse, Rumour = v.Rumour, RumourPrice = v.RumourPrice, Found = open.Now?.Found is not null,
            OnMap = _options.MapCircles && dossier.Lead?.Places.Any(p => p.Radius > 0) == true,
            Moved = v.News == RumourNews.Moved, Wrong = v.News == RumourNews.Refunded, Refunded = v.Refunded, Figure = open.Subject is not null, Hours = world.GameHours,
        };
    }

    /// <summary>
    /// Who to draw (owner's answer B). With part 3, the poster's picture. Before it, the locked look while there is one, else how they looked when
    /// the poster opened, if they were alive then. It is worked out when the poster opens and when the picture changes, and never in between:
    /// new clothes, a lost limb or suddenly existing would show in the outline.
    /// </summary>
    void ChooseSubject(World world, Opened open, string target, Situation now)
    {
        var dossier = Of(target);
        if (open.Chosen && ReferenceEquals(open.ShownPicture, dossier.Picture)) return;

        (open.Chosen, open.ShownPicture, open.Subject, open.Looks) = (true, dossier.Picture, null, null);
        var picture = dossier.Picture ?? (_population is { } pop && _who is { } who ? Try("a figure", () => Unsold(world, pop, who, target, dossier, now)) : null);
        if (picture is null) return;

        // What was bought is shown, even when there is nobody to draw.
        var shown = _population is { } population ? SubjectOf(population, target, picture) : null;
        open.Subject = shown;
        if (dossier.Picture is not { } sold) return;

        var loadout = shown?.Look.Loadout;
        bool guess = sold.Rolled && _data.Db.Find(target) is { } record && BaseStats.Read(_data.Db, record).Randomise > 0;
        open.Looks = new KnownLooks(sold.Hours, loadout is null ? "" : NameOf(loadout.Race.StringId), loadout?.Female,
            loadout is null ? null : Names(loadout.Clothing.Select(c => c.Record.StringId)), guess);
    }

    /// <summary>The renderer keeps every look it has drawn until the game closes, so the same picture is always the same object.</summary>
    readonly Dictionary<string, Subject> _subjects = new(StringComparer.Ordinal);

    internal Subject? SubjectOf(Meitou.Simulation.Population.PopulationSystem pop, string target, Picture picture)
    {
        string key = $"{target}|{picture.Rolled}|{picture.Scale:R}|{picture.Body}|{Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(picture.Look))}";
        if (_subjects.TryGetValue(key, out var kept)) return kept;

        var made = Try("a figure", () => Likeness.Show(pop, _data, _who, target, picture) is var (look, body, scale) ? new Subject(look, body, scale) : null);
        if (made is not null) _subjects[key] = made;
        return made;
    }

    /// <summary>What is drawn (black or blurred) before part 3 is known, or null: nobody.</summary>
    Picture? Unsold(World world, Meitou.Simulation.Population.PopulationSystem pop, Identities who, string target, Dossier dossier, Situation now)
    {
        if (dossier.Locked is { } locked && Likeness.Before(pop, _data, who, target, locked, 0, 0) is { } before) return before;

        return now.Found is { Dead: false, Remade: false } found && found.Parts(_data) is { } person ? Likeness.Now(_data, target, person, 0, 0) : null;
    }
}
