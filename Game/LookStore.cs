using System.Numerics;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;

namespace BountyDossiers.Game;

/// <summary>
/// A whole look (the Loadout and the shave) as bytes, and back. Records are kept by id and found again in the merged data; a look whose race, gear
/// or faction is gone is refused (null), never drawn as something else. The three parts a body names by id (head, hair style, beard) may already be
/// missing when the look is saved (a hand-made face from a mod that is not installed): that is kept, see <see cref="Read"/>.
/// </summary>
internal static class LookStore
{
    const byte Format = 2;   // 1 was the test mod's first try
    const int MaxEntries = 4096;   // more than any look has: a damaged count cannot ask for memory

    /// <summary>The body's parts that are records (CharacterAppearance reads no other).</summary>
    internal static readonly string[] Parts = ["head", "hair style", "beard"];

    /// <summary>Added to the id of a part that was missing when the look was saved and exists now, so it stays undrawn. No record has such an id.</summary>
    internal const string StillMissing = "#missing-when-saved";

    internal sealed record Stored(Loadout Loadout, bool Shaved);

    internal static byte[] Write(Loadout l, bool shaved, Func<string, GameRecord?> find)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream);
        void Rec(GameRecord? r) => w.Write(r?.StringId ?? "");
        void Map<T>(IReadOnlyCollection<KeyValuePair<string, T>> map, Action<T> one)
        {
            w.Write(map.Count);
            foreach (var (k, v) in map) { w.Write(k); one(v); }
        }

        void Item(LoadoutItem i) { Rec(i.Record); w.Write(i.Quality); Rec(i.Material); Rec(i.Colour); w.Write(i.Section ?? ""); }
        void Weapon(LoadoutWeapon x) { Rec(x.Weapon); Rec(x.Manufacturer); Rec(x.Model); w.Write(x.Level); w.Write(x.Section); w.Write(x.Row); }

        w.Write(Format);
        w.Write(shaved);
        w.Write(l.Seed); Rec(l.Character); Rec(l.Faction); Rec(l.Race); w.Write(l.Female); w.Write(l.Generated); w.Write(l.MorphIndex);
        var a = l.Appearance.Record;
        w.Write(a.Type); w.Write(a.Name); w.Write(a.StringId); w.Write(a.Id); w.Write(a.Flags); w.Write(a.ByteSize);
        foreach (string part in Parts) w.Write(a.Strings.TryGetValue(part, out var id) && id.Length > 0 && find(id) is not null);
        Map(a.Bools, w.Write); Map(a.Floats, w.Write); Map(a.Ints, w.Write);
        Map(a.Vector3S, v => { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); });
        Map(a.Vector4S, v => { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); w.Write(v.W); });
        Map(a.Strings, w.Write); Map(a.Filenames, w.Write);
        Map(a.References, list =>
        {
            w.Write(list.Count);
            foreach (var r in list) { w.Write(r.TargetStringId); w.Write(r.Value0); w.Write(r.Value1); w.Write(r.Value2); }
        });
        w.Write(l.Clothing.Count); foreach (var i in l.Clothing) Item(i);
        w.Write(l.Backpack is not null); if (l.Backpack is { } pack) Item(pack);
        w.Write(l.Carried.Count); foreach (var i in l.Carried) Item(i);
        w.Write(l.Crossbow is not null); if (l.Crossbow is { } bow) Weapon(bow);
        w.Write(l.Weapons.Count); foreach (var x in l.Weapons) Weapon(x);
        foreach (var limb in l.Limbs)
        {
            w.Write(limb is not null);
            if (limb is null) continue;
            w.Write(limb.State); Rec(limb.Prosthetic); w.Write(limb.Level); Rec(limb.Colour);
        }

        w.Write(l.Decapitated);
        w.Flush();
        return stream.ToArray();
    }

    /// <summary>
    /// The look, made new each time (a Loadout can be changed by its owner); null when damaged, of another format, or when something it was saved
    /// with is gone. A part that was already missing stays missing: kept as it is, or marked (<see cref="StillMissing"/>) when a mod has added it since.
    /// </summary>
    internal static Stored? Read(byte[] bytes, Func<string, GameRecord?> find)
    {
        try
        {
            using var r = new BinaryReader(new MemoryStream(bytes, writable: false));
            bool missing = false;
            GameRecord? Rec()
            {
                string id = r.ReadString();
                if (id.Length == 0) return null;
                var found = find(id);
                if (found is null) missing = true;
                return found;
            }

            int Count() => r.ReadInt32() is >= 0 and <= MaxEntries and var n ? n : throw new InvalidDataException("count");
            void Map<T>(OrderedDictionary<string, T> to, Func<T> one)
            {
                for (int n = Count(); n > 0; n--) { string k = r.ReadString(); to[k] = one(); }
            }

            LoadoutItem? Item()
            {
                var (record, quality, material, colour, section) = (Rec(), r.ReadInt32(), Rec(), Rec(), r.ReadString());
                return record is null ? null : new LoadoutItem(record) { Quality = quality, Material = material, Colour = colour, Section = section.Length > 0 ? section : null };
            }

            LoadoutWeapon? Weapon()
            {
                var (weapon, maker, model, level, section, row) = (Rec(), Rec(), Rec(), r.ReadInt32(), r.ReadString(), r.ReadInt32());
                return weapon is null ? null : new LoadoutWeapon(weapon) { Manufacturer = maker, Model = model, Level = level, Section = section, Row = row };
            }

            if (r.ReadByte() != Format) return null;
            bool shaved = r.ReadBoolean();
            var (seed, character, faction, race, female, generated, morph) =
                (r.ReadInt32(), Rec(), Rec(), Rec(), r.ReadBoolean(), r.ReadBoolean(), r.ReadInt32());
            var a = new FcsRecord
            {
                Type = r.ReadInt32(), Name = r.ReadString(), StringId = r.ReadString(), Id = r.ReadInt32(), Flags = r.ReadUInt32(),
                ByteSize = r.ReadUInt32(),
            };
            bool[] existed = [.. Parts.Select(_ => r.ReadBoolean())];
            Map(a.Bools, r.ReadBoolean); Map(a.Floats, r.ReadSingle); Map(a.Ints, r.ReadInt32);
            Map(a.Vector3S, () => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            Map(a.Vector4S, () => new Vector4(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle()));
            Map(a.Strings, r.ReadString); Map(a.Filenames, r.ReadString);
            Map(a.References, () =>
            {
                var list = new List<FcsReference>();
                for (int n = Count(); n > 0; n--) list.Add(new FcsReference(r.ReadString(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()));
                return list;
            });

            for (int k = 0; k < Parts.Length; k++)
            {
                if (!a.Strings.TryGetValue(Parts[k], out var id) || id.Length == 0) continue;
                bool exists = find(id) is not null;
                if (existed[k] && !exists) return null;   // it was drawn, and cannot be now
                if (!existed[k] && exists) a.Strings[Parts[k]] = id + StillMissing;
            }

            if (race is null) return null;

            var l = new Loadout
            {
                Seed = seed, Character = character, Faction = faction, Race = race, Female = female, Appearance = new AppearanceFile { Record = a },
                Generated = generated, MorphIndex = morph,
            };
            for (int n = Count(); n > 0; n--) if (Item() is { } i) l.Clothing.Add(i);
            if (r.ReadBoolean()) l.Backpack = Item();
            for (int n = Count(); n > 0; n--) if (Item() is { } i) l.Carried.Add(i);
            if (r.ReadBoolean()) l.Crossbow = Weapon();
            for (int n = Count(); n > 0; n--) if (Weapon() is { } x) l.Weapons.Add(x);
            for (int k = 0; k < l.Limbs.Length; k++)
                if (r.ReadBoolean()) l.Limbs[k] = new LoadoutLimb(r.ReadInt32(), Rec(), r.ReadInt32(), Rec());
            l.Decapitated = r.ReadBoolean();
            return missing || r.BaseStream.Position != r.BaseStream.Length ? null : new Stored(l, shaved);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or FormatException)
        {
            return null;
        }
    }
}
