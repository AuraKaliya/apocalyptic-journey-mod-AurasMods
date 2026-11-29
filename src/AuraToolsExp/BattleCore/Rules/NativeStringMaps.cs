using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Captured string dictionaries share their original value owner with config and role mutations.</summary>
public static class NativeStringMaps
{
    public const string Definition = "native:StringMapAlias";
    internal static (StateEntity Owner, string Prefix) Resolve(SnapshotBuilder state, long id)
    {
        if (id == 0) throw new NullReferenceException();
        var row = state.Entities[id];
        if (row.Definition != Definition) return (row, "vars/");
        if (row.Fields["comparer"].AsText() != "ordinal") throw new NotSupportedException("Unsupported native string dictionary comparer.");
        return (state.Entities[row.Fields["valueOwner"].AsReference()], row.Fields["prefix"].AsText());
    }
    internal static bool TryRead(SnapshotBuilder state, long map, string key, out StateValue value)
    {
        var target = Resolve(state, map);
        if (target.Owner.Fields.TryGetValue(target.Prefix + key, out var found)) { value = found; return true; }
        value = StateValue.Reference(0);
        return target.Owner.Fields.TryGetValue(target.Prefix + key + "/isNull", out var marker) && marker.AsBoolean();
    }
    internal static void Write(SnapshotBuilder state, long map, string key, StateValue value)
    {
        var target = Resolve(state, map); var row = target.Owner;
        var fields = row.Fields.Where(p => p.Key != target.Prefix + key && p.Key != target.Prefix + key + "/isNull").ToDictionary(p => p.Key, p => p.Value);
        if (NativeCilPrimitives.Text(value) == null) fields[target.Prefix + key + "/isNull"] = StateValue.Boolean(true);
        else fields[target.Prefix + key] = value;
        state.Entities[row.Id] = new StateEntity(row.Id, row.Kind, row.Definition, row.OwnerId, row.Lifetime, fields);
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] {
        new KeyValuePair<string, RulePrimitive>("native.string-map.special", (s, a) => s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure).Fields["stringMaps/special"])
    };
}
