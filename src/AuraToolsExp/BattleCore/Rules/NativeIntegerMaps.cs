using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Physical integer-map identities with one authoritative value store. Enumeration is a separate capability.</summary>
public static class NativeIntegerMaps
{
    public const string Definition = "native:IntMapAlias";
    private static (StateEntity Owner, string Prefix) Resolve(SnapshotBuilder state, long map)
    {
        if (map == 0) throw new NullReferenceException();
        if (!state.Entities.TryGetValue(map, out var alias) || alias.Definition != Definition) throw new NotSupportedException("Integer dictionary identity is not captured.");
        if (!alias.Fields.TryGetValue("comparer", out var comparer) || comparer.AsText() != "ordinal") throw new NotSupportedException("Unbound integer dictionary comparer.");
        return (state.Entities[alias.Fields["valueOwner"].AsReference()], alias.Fields["prefix"].AsText());
    }
    private static string Key(StateValue value) => NativeCilPrimitives.Text(value) ?? throw new ArgumentNullException("key");
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new Dictionary<string, RulePrimitive> {
        ["native.int-map.new"] = (s, _) => {
            var id = CilHeap.Next(s);
            s.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, 0, StateLifetime.Instance,
                new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(id), ["prefix"] = StateValue.Text("value/"), ["comparer"] = StateValue.Text("ordinal") });
            return StateValue.Reference(id); },
        ["native.int-map.add"] = (s, a) => {
            var map = Resolve(s, a[0].AsReference()); var key = map.Prefix + Key(a[1]);
            if (map.Owner.Fields.ContainsKey(key)) throw new ArgumentException("An item with the same key has already been added.");
            s.Entities[map.Owner.Id] = map.Owner.WithField(key, StateValue.Int32(a[2].AsInt32())); return null; },
        ["native.int-map.skill-time"] = (s, _) => {
            var role = s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
            return role.Fields.TryGetValue("integerMaps/skillTime", out var reference) ? reference : throw new NotSupportedException("SkillTime dictionary identity was not captured."); },
        ["native.int-map.has"] = (s, a) => { var map = Resolve(s, a[0].AsReference()); return StateValue.Boolean(map.Owner.Fields.ContainsKey(map.Prefix + Key(a[1]))); },
        ["native.int-map.get"] = (s, a) => { var map = Resolve(s, a[0].AsReference()); return map.Owner.Fields.TryGetValue(map.Prefix + Key(a[1]), out var value) ? value : throw new KeyNotFoundException(); },
        ["native.int-map.get-or-zero"] = (s, a) => { var map = Resolve(s, a[0].AsReference()); return map.Owner.Fields.TryGetValue(map.Prefix + Key(a[1]), out var value) ? value : StateValue.Int32(0); },
        ["native.int-map.get-or-default"] = (s, a) => { var map = Resolve(s, a[0].AsReference()); return map.Owner.Fields.TryGetValue(map.Prefix + Key(a[1]), out var value) ? value : a[2]; },
        ["native.int-map.set"] = (s, a) => { var map = Resolve(s, a[0].AsReference()); s.Entities[map.Owner.Id] = map.Owner.WithField(map.Prefix + Key(a[1]), StateValue.Int32(a[2].AsInt32())); return null; },
        ["native.int-map.count"] = (s, a) => { var map = Resolve(s, a[0].AsReference()); return StateValue.Int32(map.Owner.Fields.Count(p => p.Key.StartsWith(map.Prefix, StringComparison.Ordinal))); }
    };
}
