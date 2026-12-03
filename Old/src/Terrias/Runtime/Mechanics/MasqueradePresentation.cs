using Terrias.Dll.Infrastructure;
using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System;
using System.Linq;
using System.Text;
using Terrias.Dll.Contracts;

namespace Terrias.Dll.Mechanics;

public static class MasqueradePresentation
{
    public static string Text(string name) => TerriasTextCatalog.Get("masquerade." + name);
    public static string FieldName(MasqueradeFields field) => Text(field.ToString().ToLowerInvariant());
    public static string Number(int? value) => value.HasValue ? value.Value.ToString() : Text("unrecorded");

    public static string FieldValue(MasqueradeSnapshot snapshot, MasqueradeFields field)
    {
        if (field == MasqueradeFields.Health) return Number(snapshot.Health);
        if (field == MasqueradeFields.Power) return Number(snapshot.Power);
        if (field == MasqueradeFields.Shield) return Number(snapshot.Shield);
        if (!snapshot.BuffsRecorded) return Text("unrecorded");
        var buffs = snapshot.Buffs.Values.Where(buff => buff.Level > 0).OrderBy(buff => buff.Id, StringComparer.Ordinal)
            .Select(buff => buff.Name + " ×" + buff.Level).ToArray();
        return buffs.Length == 0 ? Text("none") : string.Join(TextCatalog.Text("、"), buffs);
    }

    public static string Query(MasqueradeState? state)
    {
        if (state == null) return Text("record_title") + "\n" + Text("unrecorded");
        var text = new StringBuilder();
        text.AppendLine(Text("record_title"));
        text.AppendLine(Text("range_header"));
        foreach (var field in new[] { MasqueradeFields.Health, MasqueradeFields.Power, MasqueradeFields.Shield })
            text.AppendLine(FieldName(field) + ": " + FieldValue(state.Record, field)
                + (state.Record.Has(field) ? " / " + FieldValue(state.Minimum, field) + " / " + FieldValue(state.Maximum, field) : ""));
        text.AppendLine(Text("buff_count") + ": " + (state.Record.BuffsRecorded ? state.Record.BuffCount.ToString() : Text("unrecorded")));
        foreach (var id in state.Record.Buffs.Keys.Union(state.Maximum.Buffs.Keys).OrderBy(id => id, StringComparer.Ordinal))
        {
            var buff = state.Record.Buffs.TryGetValue(id, out var saved) ? saved : state.Maximum.Buffs[id];
            text.AppendLine(buff.Name + ": " + state.Record.BuffLevel(id)
                + " / " + (state.Minimum.BuffsRecorded ? state.Minimum.BuffLevel(id).ToString() : Text("unrecorded"))
                + " / " + (state.Maximum.BuffsRecorded ? state.Maximum.BuffLevel(id).ToString() : Text("unrecorded")));
        }
        return text.ToString().TrimEnd();
    }

    public static string Preview(MasqueradeSnapshot current, MasqueradeSnapshot record, MasqueradeFields fields)
    {
        var text = new StringBuilder();
        foreach (var field in new[] { MasqueradeFields.Health, MasqueradeFields.Power, MasqueradeFields.Shield, MasqueradeFields.Buffs })
            if (fields.HasFlag(field))
                text.AppendLine(FieldName(field) + "\n" + Text("current") + ": " + FieldValue(current, field)
                    + "\n" + Text("record") + ": " + FieldValue(record, field));
        return text.ToString();
    }
}
