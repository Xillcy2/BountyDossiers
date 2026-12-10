using System.Collections;
using System.Reflection;
using System.Text;
using Meitou.Data;
using Meitou.Data.Characters;
using Meitou.Data.Fcs;
using Meitou.Simulation;

namespace BountyDossiersTest;

/// <summary>
/// Everything about a person as text, for comparing: the whole Loadout by reading every public property (so a field nobody thought of counts), what is
/// drawn, and what they wear. This is M0's comparison, unchanged; the mod's own <see cref="Likeness.Drawn"/> is compared beside it.
/// </summary>
internal static class Print
{
    internal static string Look(CharacterAppearance? look)
    {
        if (look is null) return "(no look)";
        if (look.Loadout is null) return "(no loadout)";
        var text = new StringBuilder($"shaved={look.Shaved}\n");
        Write(text, "", look.Loadout, 0, new HashSet<object>(ReferenceEqualityComparer.Instance));
        return text.ToString();
    }

    internal static string Finished(CharacterCold c)
    {
        var text = new StringBuilder(Look(c.Appearance));
        if (c.Appearance is { } look)
        {
            foreach (string line in look.Parts.Select(p => $"drawn {p.Record.StringId} {p.Mesh} {p.Field} colour={p.Colour?.StringId} level=")
                .Concat(look.BodyLayers.Select(b => $"drawn layer {b.Record.StringId} {b.Diffuse} colour={b.Colour?.StringId} level=")).Order(StringComparer.Ordinal))
                text.Append(line).Append('\n');
            foreach (var (name, value) in new (string, object?)[]
            {
                ("head", look.Head?.StringId), ("hair", look.Hair?.StringId), ("beard", look.Beard?.StringId), ("mesh", look.BodyMesh),
                ("texture", look.BodyTexture), ("normal", look.BodyNormal), ("strong", look.BodyNormalStrong), ("skinny", look.BodyNormalSkinny),
                ("mask", look.BodyMask), ("part map", look.PartMap), ("skin", look.SkinToneParameter), ("hidden limbs", look.HiddenLimbs),
                ("hidden parts", look.HiddenParts),
                ("pose", string.Join(";", look.PoseWeights.OrderBy(w => w.Key, StringComparer.Ordinal).Select(w => $"{w.Key}={w.Value:R}"))),
            }) text.Append("drawn body ").Append(name).Append(" colour=").Append(value).Append(" level=\n");
            text.Append("hair colour ").Append(look.HairColour).Append(" tints ").Append(string.Join(";", look.Tints)).Append('\n');
        }

        text.Append("cold shaved=").Append(c.Shaved).Append('\n');
        foreach (var i in (c.Inventory?.Items ?? []).Where(i => i.Section != "main")
            .OrderBy(i => i.Section, StringComparer.Ordinal).ThenBy(i => i.Y).ThenBy(i => i.Record, StringComparer.Ordinal))
            text.Append($"item {i.Section} {i.Record} colour={i.ColourId} level={i.Level} material={i.MaterialId} maker={i.CompanyId}\n");
        return text.ToString();
    }

    static void Write(StringBuilder to, string path, object? value, int depth, HashSet<object> open)
    {
        switch (value)
        {
            case null: to.Append(path).Append("=null\n"); return;
            case GameRecord r: to.Append(path).Append('=').Append(r.StringId).Append('\n'); return;
            case string or Enum: to.Append(path).Append('=').Append(value).Append('\n'); return;
            case float f: to.Append(path).Append('=').Append(f.ToString("R", System.Globalization.CultureInfo.InvariantCulture)).Append('\n'); return;
            case IFormattable v when v.GetType().IsValueType:
                to.Append(path).Append('=').Append(v.ToString(null, System.Globalization.CultureInfo.InvariantCulture)).Append('\n'); return;
        }

        var type = value.GetType();
        if (type.IsPrimitive) { to.Append(path).Append('=').Append(value).Append('\n'); return; }
        if (depth > 8) throw new InvalidOperationException($"look print too deep at {path}");
        if (!type.IsValueType && !open.Add(value)) return;

        if (value is IDictionary map)
        {
            foreach (var key in map.Keys.Cast<object>().OrderBy(k => k.ToString(), StringComparer.Ordinal))
                Write(to, $"{path}[{key}]", map[key], depth + 1, open);
        }
        else if (value is IEnumerable list)
        {
            int i = 0;
            foreach (var item in list) Write(to, $"{path}[{i++}]", item, depth + 1, open);
            to.Append(path).Append(".count=").Append(i).Append('\n');
        }
        else
        {
            foreach (var p in type.GetProperties(BindingFlags.Instance | BindingFlags.Public).OrderBy(p => p.Name, StringComparer.Ordinal))
            {
                if (p.GetIndexParameters().Length > 0 || (value is Loadout && p.Name is nameof(Loadout.Seed) or nameof(Loadout.Notes))) continue;
                Write(to, path.Length == 0 ? p.Name : $"{path}.{p.Name}", p.GetValue(value), depth + 1, open);
            }
        }

        if (!type.IsValueType) open.Remove(value);
    }
}
