using System.Text;

namespace BountyDossiers.Core;

/// <summary>
/// The saved dossiers, formats 1 and 2. Reading never throws, limits every size, and gives nothing until everything has been read: damaged or newer data
/// is refused whole.
/// </summary>
internal static class DossierFile
{
    internal const byte Format = 2;
    const int MostDossiers = 20000, MostPlaces = 1024, MostNames = 1024, MostText = 4096, MostLook = 1 << 20;

    /// <summary>
    /// Whether the dossier can be read back exactly. Asked before one is kept, because one value the reader refuses would lose them all.
    /// </summary>
    internal static bool CanKeep(string target, Dossier dossier)
    {
        using var stream = new MemoryStream();
        Write(stream, [new(target, dossier)]);
        stream.Position = 0;
        return Read(stream).Dossiers?.GetValueOrDefault(target) == dossier;
    }

    /// <summary>
    /// What goes into the state hash: everything except the pictures' bone shapes. The game fixes those when it first draws someone, which depends on
    /// the frame rate. Only the screens use them, and no decision does.
    /// </summary>
    internal static ulong HashOf(IReadOnlyCollection<KeyValuePair<string, Dossier>> dossiers)
    {
        using var stream = new MemoryStream();
        Write(stream, [.. dossiers.Select(d => d.Value.Picture is { Body: { } body } picture
            ? new KeyValuePair<string, Dossier>(d.Key, d.Value with { Picture = picture with { Body = body with { ShapeMuscle = 0, ShapeStarvation = 0 } } }) : d)]);
        return Stable.Hash(stream.GetBuffer().AsSpan(0, (int)stream.Length));
    }

    internal static void Write(Stream stream, IReadOnlyCollection<KeyValuePair<string, Dossier>> dossiers)
    {
        using var w = new BinaryWriter(stream, Encoding.UTF8, leaveOpen: true);
        void Text(string s) { byte[] b = Encoding.UTF8.GetBytes(s); w.Write(b.Length); w.Write(b); }
        void Bytes(byte[] b) { w.Write(b.Length); w.Write(b); }

        w.Write(Format);
        w.Write(dossiers.Count);
        foreach (var (id, d) in dossiers.OrderBy(d => d.Key, StringComparer.Ordinal))
        {
            Text(id);
            w.Write((byte)((d.Lead is null ? 0 : 1) | (d.Strength is null ? 0 : 2) | (d.Picture is null ? 0 : 4) | (d.Locked is null ? 0 : 8) | (d.Purchased ? 16 : 0)));
            if (d.Lead is { } lead)
            {
                w.Write((byte)lead.Kind);
                w.Write(lead.Paid);
                w.Write(lead.Hours);
                w.Write(lead.MadeSince);
                w.Write(lead.Places.Count);
                foreach (var p in lead.Places) { Text(p.Id); Text(p.Record); w.Write(p.X); w.Write(p.Z); w.Write(p.Radius); }
            }

            if (d.Strength is { } s)
            {
                w.Write(s.Paid);
                w.Write(s.Hours);
                w.Write(s.Real);
                w.Write(s.OneOf);
                foreach (var stat in s.Stats) { w.Write(stat.Low); w.Write(stat.High); }
                w.Write(s.Weapons.Count);
                foreach (string name in s.Weapons) Text(name);
            }

            if (d.Picture is { } pic)
            {
                w.Write(pic.Paid);
                w.Write(pic.Hours);
                w.Write(pic.Rolled);
                Bytes(pic.Look);
                w.Write(pic.Scale);
                w.Write(pic.Body is not null);
                if (pic.Body is { } b) foreach (float v in (float[])[b.Muscle, b.Definition, b.Starvation, b.ShapeMuscle, b.ShapeStarvation]) w.Write(v);
                w.Write(pic.Drawn);
            }

            if (d.Locked is not { } locked) continue;
            Bytes(locked.Look);
            w.Write(locked.Seed);
            w.Write(locked.Faction is not null);
            if (locked.Faction is { } faction) Text(faction);
        }
    }

    /// <summary>The dossiers, or null with the reason.</summary>
    internal static (SortedDictionary<string, Dossier>? Dossiers, string? Problem) Read(Stream stream)
    {
        try
        {
            using var r = new BinaryReader(stream, Encoding.UTF8, leaveOpen: true);
            var utf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
            int Count(int most) => r.ReadInt32() is var n && n >= 0 && n <= most ? n : throw new InvalidDataException($"size {n}");
            byte[] Bytes(int most) => Count(most) is var n && r.ReadBytes(n) is var b && b.Length == n ? b : throw new EndOfStreamException();
            string Text() => utf8.GetString(Bytes(MostText));
            bool Flag() => r.ReadByte() switch { 0 => false, 1 => true, var b => throw new InvalidDataException($"flag {b}") };
            float Number() => r.ReadSingle() is var f && float.IsFinite(f) ? f : throw new InvalidDataException("number");
            double Hours() => r.ReadDouble() is var h && double.IsFinite(h) ? h : throw new InvalidDataException("time");
            int Paid() => r.ReadInt32() is var n and >= 0 ? n : throw new InvalidDataException("price");

            byte format = r.ReadByte();
            if (format is not (1 or Format)) return (null, $"format {format} (this version reads {Format})");

            var all = new SortedDictionary<string, Dossier>(StringComparer.Ordinal);
            for (int n = Count(MostDossiers); n > 0; n--)
            {
                string id = Text();
                int has = r.ReadByte();
                if (has > (format == 1 ? 15 : 31)) throw new InvalidDataException("parts");
                var d = new Dossier { Purchased = (has & 16) != 0 };
                if ((has & 1) != 0)
                {
                    var kind = (LeadKind)r.ReadByte();
                    if (!Enum.IsDefined(kind)) throw new InvalidDataException("lead");
                    var (paid, hours, made) = (Paid(), Hours(), Flag());
                    var places = new List<Place>();
                    for (int k = Count(MostPlaces); k > 0; k--) places.Add(new Place(Text(), Text(), Number(), Number(), Number()));
                    d = d with { Lead = new Lead(kind, paid, hours, places, made) };
                }

                if ((has & 2) != 0)
                {
                    var (paid, hours, real, oneOf) = (Paid(), Hours(), Flag(), Flag());
                    var stats = new Stat[Fighters.Names.Length];
                    for (int k = 0; k < stats.Length; k++) stats[k] = new Stat(Number(), Number());
                    var weapons = new List<string>();
                    for (int k = Count(MostNames); k > 0; k--) weapons.Add(Text());
                    d = d with { Strength = new Strength(paid, hours, stats, weapons, real, oneOf) };
                }

                if ((has & 4) != 0)
                {
                    var (paid, hours, rolled, look, scale) = (Paid(), Hours(), Flag(), Bytes(MostLook), Number());
                    Body? body = Flag() ? new Body(Number(), Number(), Number(), Number(), Number()) : null;
                    d = d with { Picture = new Picture(paid, hours, rolled, look, scale, body, r.ReadUInt64()) };
                }

                if ((has & 8) != 0)
                {
                    var (look, seed) = (Bytes(MostLook), r.ReadInt32());
                    d = d with { Locked = new Locked(look, seed, Flag() ? Text() : null) };
                }

                if (format == 1 && (d.Lead?.Paid > 0 || d.Strength?.Paid > 0 || d.Picture?.Paid > 0))
                    d = d with { Purchased = true };
                if (!all.TryAdd(id, d)) throw new InvalidDataException("a target twice");
            }

            return r.BaseStream.ReadByte() == -1 ? (all, null) : (null, "more data than expected");
        }
        catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException or FormatException or OverflowException or NotSupportedException)
        {
            return (null, Trouble.Of(e));
        }
    }
}
