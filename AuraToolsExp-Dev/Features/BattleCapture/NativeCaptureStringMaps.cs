using System;
using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private readonly Dictionary<object, long> configVariableOwners = new();
    private long CaptureStringMap(IDictionary<string, string> values)
    {
        var id = identities.Get(values); if (entities.ContainsKey(id)) return id;
        var special = ReferenceEquals(values, ReadField(global::RoleTable.Instance, "SpecialVarMap"));
        var owner = special ? 1 : configVariableOwners.TryGetValue(values, out var config) ? config : id;
        var prefix = special ? "role/special/" : owner == id ? "value/" : "vars/";
        var comparer = values is Dictionary<string, string> dictionary && (dictionary.Comparer == StringComparer.Ordinal || dictionary.Comparer == EqualityComparer<string>.Default);
        var fields = new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(owner), ["prefix"] = StateValue.Text(prefix), ["comparer"] = StateValue.Text(comparer ? "ordinal" : "unsupported") };
        if (owner == id) foreach (var pair in values) { if (pair.Value == null) fields[prefix + pair.Key + "/isNull"] = StateValue.Boolean(true); else fields[prefix + pair.Key] = StateValue.Text(pair.Value); }
        entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeStringMaps.Definition, owner == id ? 0 : owner, StateLifetime.Instance, fields); return id;
    }
}
