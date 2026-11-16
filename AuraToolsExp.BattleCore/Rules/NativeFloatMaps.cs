using System;
using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Float dictionary references point to one authoritative owner/prefix, including closure aliases.</summary>
public static class NativeFloatMaps
{
    public const string Definition = "native:FloatMapAlias";
    public static long BindNewStatus(SnapshotBuilder state, long owner)
    {
        if (state.Entities[owner].Fields.ContainsKey("status/dynamicMap")) throw new InvalidOperationException("Status dictionary is already bound.");
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, Definition, owner, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(owner), ["prefix"] = StateValue.Text("status/dynamic/"), ["comparer"] = StateValue.Text("ordinal") });
        state.Entities[owner] = state.Entities[owner].WithField("status/dynamicMap", StateValue.Reference(id)); return id;
    }
    private static (StateEntity Owner, string Prefix) Resolve(SnapshotBuilder s, long id)
    {
        if (id == 0) throw new NullReferenceException();
        var map = s.Entities[id];
        if (map.Definition != Definition || map.Fields["comparer"].AsText() != "ordinal") throw new NotSupportedException("Unbound float dictionary identity/comparer.");
        return (s.Entities[map.Fields["valueOwner"].AsReference()], map.Fields["prefix"].AsText());
    }
    public static StateValue Get(SnapshotBuilder s, long id, StateValue key, StateValue? fallback = null)
    {
        var map = Resolve(s, id); var name = NativeCilPrimitives.Key(key);
        return map.Owner.Fields.TryGetValue(map.Prefix + name, out var value) ? value : fallback ?? throw new KeyNotFoundException();
    }
    public static bool Contains(SnapshotBuilder s, long id, StateValue key)
    { var map = Resolve(s, id); return map.Owner.Fields.ContainsKey(map.Prefix + NativeCilPrimitives.Key(key)); }
    public static void Set(SnapshotBuilder s, long id, StateValue key, StateValue value)
    { var map = Resolve(s, id); s.Entities[map.Owner.Id] = map.Owner.WithField(map.Prefix + NativeCilPrimitives.Key(key), StateValue.Float32(value.AsFloat32())); }
}
