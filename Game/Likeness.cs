using System.Globalization;
using System.Text;
using BountyDossiers.Core;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Population;

namespace BountyDossiers.Game;

/// <summary>
/// Part 3 (spec section 5): locking a look, the poster's person, the picture that is sold, and what is drawn (for the pulse). Serial steps only.
/// </summary>
internal static class Likeness
{
    /// <summary>The seed our own call passes. The hook replaces it, so a look that still has it was made without the hook.</summary>
    internal const int UnlockedSeed = 31337;

    /// <summary>
    /// The look the game will make someone with, as it is ROLLED (never a finished person's: finishing rebuilds the look of someone with a replaced
    /// limb, and that one makes another person for 51 of 314). Null when it does not have their identity's seed: the look hook is not working.
    /// </summary>
    internal static Locked? Roll(PopulationData data, Identities who, string id)
    {
        if (!who.All.TryGetValue(id, out var identity) || data.Appearances is not { } source) return null;

        var look = LookLock.Ours(() => source.Create(id, null, UnlockedSeed, who.SquadsOf[id][0]));
        return look?.Loadout is { } l && l.Seed == identity.Seed
            ? new Locked(LookStore.Write(l, look.Shaved, data.Db.Find), l.Seed, l.Faction?.StringId) : null;
    }

    /// <summary>A stored look made again, or null when it cannot be.</summary>
    internal static CharacterAppearance? Rebuild(PopulationData data, string id, byte[] look) =>
        data.Appearances is { } source ? LookLock.Rebuild(source, data.Db, id, look) : null;

    /// <summary>
    /// The person a rolled look becomes: put through the game's own finishing (robot limbs, dyed clothes) on a throwaway person who is never in the
    /// world. The look must be this world's locked one, or have the identity's seed, or the colour hook does not know them.
    /// </summary>
    internal static CharacterCold? Finish(PopulationSystem pop, PopulationData data, Identities who, string id, CharacterAppearance rolled)
    {
        if (Members.MissingForFinishing.Length > 0 || data.Db.Find(id) is not { } record || !who.All.TryGetValue(id, out var identity)) return null;

        var cold = new CharacterCold
        {
            RecordId = id, Name = record.Name, Appearance = rolled, Faction = identity.Faction is { } f ? data.FactionIndex(f) : -1,
        };
        LookLock.Ours<object?>(() =>
        {
            Members.Finish(pop, cold, record);
            return null;
        });
        return cold;
    }

    /// <summary>The picture of someone not made yet: their locked look. Null when it cannot be made.</summary>
    internal static Picture? Before(PopulationSystem pop, PopulationData data, Identities who, string id, Locked locked, int paid, double hours)
    {
        if (Rebuild(data, id, locked.Look) is not { } rolled || Finish(pop, data, who, id, rolled) is not { Appearance: { } shown } cold) return null;

        return new Picture(paid, hours, Rolled: true, locked.Look, 1, BaseBody(data, who, id, cold.Race, shown), Stable.Hash(Drawn(data.Db, shown, inOrder: false)));
    }

    /// <summary>The picture of someone who exists, as they look now. Null when their look cannot be kept.</summary>
    internal static Picture? Now(PopulationData data, string id, PersonParts person, int paid, double hours)
    {
        if (person.Look is not { Animal: null, Loadout: { } loadout } look) return null;

        byte[] bytes = LookStore.Write(loadout, look.Shaved, data.Db.Find);
        string drawn = Drawn(data.Db, look, inOrder: false);
        if (Rebuild(data, id, bytes) is not { } again || Drawn(data.Db, again, inOrder: false) != drawn) return null;   // it would show someone else

        return new Picture(paid, hours, Rolled: false, bytes, 1, BodyOf(person), Stable.Hash(drawn));
    }

    /// <summary>Whether the Update button pulses: <paramref name="person"/> clearly looks different from the picture.</summary>
    internal static bool Differs(PopulationData data, Picture picture, PersonParts person) => person.Look is { Animal: null } look
        && Pulse.Needed(picture.Drawn, Stable.Hash(Drawn(data.Db, look, inOrder: false)), picture.Body, BodyOf(person));

    /// <summary>What a picture is drawn from: the look and the body (null: a robot).</summary>
    internal static (CharacterAppearance Look, Body? Body, float Scale)? Show(PopulationSystem pop, PopulationData data, Identities? who, string id, Picture picture)
    {
        var look = Rebuild(data, id, picture.Look);
        if (picture.Rolled && look is not null) look = who is null ? null : Finish(pop, data, who, id, look)?.Appearance;
        return look is null ? null : (look, picture.Body, picture.Scale);
    }

    #region Bodies

    /// <summary>The body someone is drawn with: their muscle and hunger now, with the bone shape the game fixed when it first drew them.</summary>
    internal static Body? BodyOf(PersonParts p)
    {
        if (p is not { Stats: { } stats, Medical: { } medical, Race: { IsRobot: false }, Look: { Animal: null } look }) return null;

        var live = CharacterShape.BuildFromStats(look.Female, stats, static (x, s) => x.Stored(s), medical.Hunger);
        return Of(live.WithShapeOf(p.Shaped ?? live));
    }

    /// <summary>The body of someone not made yet: their record's stats without the random part, and the hunger they will start with.</summary>
    internal static Body? BaseBody(PopulationData data, Identities who, string id, RaceData? race, CharacterAppearance look)
    {
        if (race is null or { IsRobot: true } || look.Animal is not null || data.Db.Find(id) is not { } record) return null;

        bool hungry = data.Db.Find(who.SquadsOf[id][0])?.GetBool("malnourished") == true;
        return Of(CharacterShape.BuildFromStats(look.Female, BaseStats.Read(data.Db, record).Make(race, 0), static (x, s) => x.Stored(s),
            hungry ? BaseStats.HungryAtStart : MedicalState.MaxHunger));
    }

    static Body Of(BodyBuild b) => new(b.Muscle, b.Definition, b.Starvation, b.ShapeMuscle, b.ShapeStarvation);

    #endregion

    /// <summary>
    /// Everything about a look that is drawn, except the stats' body, as text: race, sex, meshes, textures, face, hair, body values, limbs and worn
    /// things. Never record numbers, names, seeds or where the look came from (a load or a change of gear alters those and not the person), and never
    /// dirt, blood or wounds. <paramref name="inOrder"/>: the parts in the order they are drawn, instead of sorted.
    /// </summary>
    internal static string Drawn(GameDatabase db, CharacterAppearance look, bool inOrder)
    {
        // Saved and compared later, perhaps on a computer set to another language.
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var text = new StringBuilder();
            void Line(string what, params object?[] values) => text.Append(what).Append(": ").AppendJoin('|', values.Select(Shown)).Append('\n');
            void Lines(string what, IEnumerable<object?[]> all)
            {
                var lines = all.Select(v => string.Join('|', v.Select(Shown)));
                foreach (string line in inOrder ? lines : lines.Order(StringComparer.Ordinal)) text.Append(what).Append(": ").Append(line).Append('\n');
            }

            Line("body", look.Race, look.Female, look.BodyMesh, look.BodyTexture, look.BodyNormal, look.BodyNormalStrong, look.BodyNormalSkinny, look.BodyMask,
                look.PartMap, look.SkinToneParameter);
            Line("face", look.Head, look.Hair, look.Beard, look.HairColour, look.Shaved, look.Headless, look.HeadOnly);
            Line("hidden", look.HiddenLimbs, look.HiddenParts, look.HiddenHands);
            var shape = CharacterShape.InputFor(db, look);
            Line("shape", shape.Female, shape.Muscle, shape.Starvation, shape.HideStump, shape.LegRatio, shape.NarrowLeftThigh, shape.NarrowRightThigh,
                string.Join(',', shape.Missing.Order()));
            foreach (var (name, value) in shape.Sliders.OrderBy(s => s.Key, StringComparer.Ordinal)) Line("slider", name, value);
            foreach (var (name, value) in look.PoseWeights.OrderBy(s => s.Key, StringComparer.Ordinal)) Line("pose", name, value);
            foreach (var (name, point) in look.AttachmentPoints.OrderBy(s => s.Key, StringComparer.Ordinal))
                Line("point", name, point.Name, point.Bone, point.Position, point.Rotation);
            Lines("part", look.Parts.Select(p => new object?[]
            {
                p.Record, p.Mesh, p.Field, p.Mode, p.Slot, p.Point, p.PointOffset, p.Local, p.ShownShots, p.Material, p.Colour, p.Shown, p.HideSide,
            }));
            Lines("layer", look.BodyLayers.Select(l => new object?[] { l.Record, l.Diffuse, l.Normal, l.ColourMap, l.Colour }));
            Lines("light", look.Lights.Select(l => new object?[] { l.Bone, l.Light }));
            Lines("tint", look.Tints.Select(t => new object?[] { t.Area, t.Centre, t.Radius, t.Colour, t.Strength, t.Softness, t.MaxLightness, t.Side }));
            return text.ToString();
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }

        static string Shown(object? value) => value switch { null => "-", GameRecord r => r.StringId, _ => value.ToString() ?? "-" };
    }
}

/// <summary>What is known of someone who exists.</summary>
/// <param name="Shaped">The bone shape the game fixed when it first drew them (null: not drawn since they were made or loaded).</param>
/// <param name="Weapons">The weapons on their hip and back, by record id.</param>
internal sealed record PersonParts(RaceData? Race, CharacterStats? Stats, MedicalState? Medical, CharacterAppearance? Look, BodyBuild? Shaped,
    IReadOnlyList<string> Weapons);

/// <summary>A record's own stats, and how far the game's random part can move them (<c>BodyFactory.Create</c>).</summary>
internal sealed record BaseStats(float[] Values, float Randomise)
{
    /// <summary>The hunger someone in a <c>malnourished</c> squad starts with (<c>PopulationSystem</c>).</summary>
    internal const float HungryAtStart = 1.7f;

    internal static BaseStats Read(GameDatabase db, GameRecord record)
    {
        var listed = record.GetReferences("stats").Select(r => db.Find(r.TargetStringId)).FirstOrDefault(r => r is not null);
        float[] values = listed is not null ? StatsData.Read(listed)
            : CharacterStats.FromGroups(record.GetInt("combat stats"), record.GetInt("unarmed stats"), record.GetInt("stealth stats"),
                record.GetInt("ranged stats"), record.GetInt("strength"));
        float n = record.Ints.TryGetValue("stats randomise", out int whole) ? whole : record.GetFloat("stats randomise");
        return new BaseStats(values, float.IsFinite(n) ? MathF.Max(0, n) : 0);
    }

    /// <summary>
    /// The stats with every random roll at <paramref name="roll"/> (-1 lowest, 0 none, 1 highest). The game moves them, never below 0, BEFORE the
    /// race's multipliers.
    /// </summary>
    internal CharacterStats Make(RaceData race, float roll)
    {
        float[] moved = [.. Values];
        if (Randomise > 0 && roll != 0)
            foreach (var s in StatsInfo.RecordStats)
                if ((int)s < moved.Length) moved[(int)s] = MathF.Max(0, moved[(int)s] + roll * Randomise);
        return CharacterStats.Create(moved, race, 0, 0, 0);
    }
}
