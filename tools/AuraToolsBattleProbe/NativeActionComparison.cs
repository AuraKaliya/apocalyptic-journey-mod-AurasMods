using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
namespace AuraToolsBattleProbe;
internal static partial class NativeActionComparison
{
    // Normalize only newly allocated immutable status records and slot pages by
    // their logical owner. All other fields, zones, aliases and RNG bytes compare.
    internal static SortedDictionary<string, string> Project(BattleSnapshot snapshot, BattleSnapshot? source = null, IReadOnlyList<RuleProgram>? programs = null)
    {
        if (programs != null) snapshot = NormalizeExecutableCallbacks(snapshot, programs);
        var entities = snapshot.Entities.ToDictionary(e => e.Id); var names = entities.Keys.ToDictionary(id => id, id => "id/" + id);
        var battle = snapshot.Entities.Single(e => e.Kind == EntityKind.Battle);
        foreach (var field in battle.Fields.Where(p => p.Key.StartsWith("authoritativeStatus/", StringComparison.Ordinal))) names[field.Value.AsReference()] = field.Key;
        foreach (var group in snapshot.Entities.Where(e => e.Definition == "native:EventRegistryGroup"))
            foreach (var page in group.Fields["freePages"].AsReferences()) names[page] = "event-free/" + group.Fields["event"].AsText() + "/" + entities[page].Fields["start"].AsInt32();
        foreach (var function in snapshot.Entities.Where(e => e.Definition == "native:Delegate" && e.Fields["static"].AsBoolean() && e.Fields["assembly"].AsText() == "AllScripts"))
            names[function.Id] = "native-function/" + function.Fields["method"].AsText();
        var normalizedViews = new HashSet<long>();
        void ViewShape(long id, string path)
        {
            if (id == 0 || !entities.TryGetValue(id, out var entity) || (entity.Kind != EntityKind.Listener && entity.Definition != "native:Delegate" && entity.Definition != "native:Closure") || !normalizedViews.Add(id)) return;
            names[id] = path;
            foreach (var field in entity.Fields.OrderBy(f => f.Key, StringComparer.Ordinal))
                if (field.Value.Kind == StateValueKind.EntityReference) ViewShape(field.Value.AsReference(), path + "/" + field.Key);
        }
        // These native localized-view callbacks are replaced on every text refresh.
        // Compare their complete closure graphs and alias structure by the stable
        // KeywordDisplay owner; do not drop their methods or captured values.
        foreach (var listener in snapshot.Entities.Where(e => e.Kind == EntityKind.Listener && e.Fields["assembly"].AsText() == "Witch" &&
            (e.Fields["event"].AsText() == "LanguageChange" && e.Fields["method"].AsText() == "Witch.UI.KeywordDisplay+<>c__DisplayClass21_0.<SetLocalizedText>b__0" ||
             e.Fields["event"].AsText() == "OnCameraMove" && e.Fields["method"].AsText() == "StatusManager.UpdateObjPos"))
            .OrderBy(e => e.Fields["ownerIdentity"].AsInt64()))
            ViewShape(listener.Id, "view-callback/" + listener.Fields["event"].AsText() + "/" + listener.Fields["ownerIdentity"].AsInt64());
        if (source != null) NameNewEntities(snapshot, source, names);
        if (names.Values.Distinct(StringComparer.Ordinal).Count() != names.Count) throw new InvalidOperationException("Ambiguous comparison identity would hide an alias.");
        var oldIds = source == null ? new HashSet<long>(entities.Keys) : new HashSet<long>(source.Entities.Select(e => e.Id));
        var identities = entities.Values.Where(e => !oldIds.Contains(e.Id) && e.Fields.TryGetValue("vars/InstanceID", out var identity) && identity.Kind == StateValueKind.Text)
            .ToDictionary(e => e.Fields["vars/InstanceID"].AsText(), e => "instance:" + names[e.Id], StringComparer.Ordinal);
        string Text(string value) { foreach (var identity in identities) if (identity.Key.Length != 0) value = value.Replace(identity.Key, identity.Value); return value; }
        string Ref(long id) => id == 0 ? "null" : names.TryGetValue(id, out var name) ? name : "external/" + id;
        string Value(StateValue value) => value.Kind switch {
            StateValueKind.Boolean => "bool:" + value.AsBoolean(), StateValueKind.Int32 => "i4:" + value.AsInt32(), StateValueKind.Int64 => "i8:" + value.AsInt64(),
            StateValueKind.Float64=>"f8:"+value.AsFloat64Bits(), StateValueKind.Float32 => "f4:" + value.AsFloat32Bits(), StateValueKind.Text => "text:" + Text(value.AsText()), StateValueKind.Symbol => "symbol:" + value.AsText(),
            StateValueKind.EntityReference => "ref:" + Ref(value.AsReference()), StateValueKind.ReferenceList => "refs:" + string.Join(",", value.AsReferences().Select(Ref)),
            _ => throw new NotSupportedException("Unmapped projection value") };
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var entity in snapshot.Entities)
        {
            var prefix = Ref(entity.Id) + "/"; result[prefix + "kind"] = entity.Kind.ToString(); result[prefix + "definition"] = entity.Definition; result[prefix + "owner"] = Ref(entity.OwnerId);
            // The VM allocates explicit event payloads that the CLR keeps on its stack.
            // Its monotonic allocation cursor is not a native gameplay field; all live
            // objects and their alias relationships remain in the comparison.
            foreach (var pair in entity.Fields.Where(p => (entity.Kind != EntityKind.ControlBudget || p.Key != "cil/nextObject") && !RenderGeometryField(p.Key)))
                result[prefix + "field/" + Text(pair.Key)] = pair.Value.Kind == StateValueKind.Int64 && (pair.Key == "ownerIdentity" || pair.Key.EndsWith("/owner", StringComparison.Ordinal)) &&
                    entities.TryGetValue(pair.Value.AsInt64(), out var owner) && (owner.Definition == "native:ScriptExecutor" || owner.Kind == EntityKind.Unit)
                    ? "owner:" + Ref(owner.Id) : Value(pair.Value);
        }
        foreach (var zone in snapshot.Zones) result["zone/" + zone.Kind + "/" + Ref(zone.OwnerId)] = string.Join(",", zone.Cards.Select(Ref));
        foreach (var alias in snapshot.RandomAliases)
        {
            var stream = snapshot.RandomStreams.Single(s => s.Id == alias.Value);
            result["random/" + alias.Key] = stream.Algorithm + ":" + Convert.ToBase64String(stream.State.ToArray());
        }
        result["pending-frames"] = snapshot.Frames.Count.ToString(); return result;
    }

    private static bool RenderGeometryField(string key) => key == "presentation/statusBar/x" || key == "presentation/statusBar/y";
    internal sealed class RenderGeometryDifference
    {
        public long Entity; public string Field = ""; public float Expected, Actual, Delta;
        public bool WithinTolerance;
    }
    // Camera interpolation changes screen-space coordinates after a hit. They are
    // retained in raw captures and command payloads, but have no gameplay reader.
    // This is a separate, bounded rendering comparison, never a rule-state waiver.
    internal static RenderGeometryDifference[] CompareRenderGeometry(BattleSnapshot predicted, BattleSnapshot actual)
    {
        var actualEntities = actual.Entities.ToDictionary(e => e.Id);
        return predicted.Entities.SelectMany(e => e.Fields.Where(p => RenderGeometryField(p.Key)).Select(p => {
            var present = actualEntities.TryGetValue(e.Id, out var target) && target.Fields.ContainsKey(p.Key);
            var expectedValue = p.Value.AsFloat32(); var actualValue = present ? target!.Fields[p.Key].AsFloat32() : float.NaN;
            var delta = Math.Abs(expectedValue - actualValue);
            return new RenderGeometryDifference { Entity = e.Id, Field = p.Key, Expected = expectedValue, Actual = actualValue, Delta = delta, WithinTolerance = present && delta <= 1f };
        })).ToArray();
    }
}
