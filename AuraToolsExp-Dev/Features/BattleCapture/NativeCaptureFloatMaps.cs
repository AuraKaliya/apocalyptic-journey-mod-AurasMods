using System;
using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CaptureFloatMap(Dictionary<string, float> value, long statusOwner = 0)
    {
        var id = identities.Get(value);
        if (entities.TryGetValue(id, out var old))
        {
            if (statusOwner == 0) return id;
            if (old.Definition != NativeFloatMaps.Definition || old.Fields["valueOwner"].AsReference() != id && old.Fields["valueOwner"].AsReference() != statusOwner)
            { Gap("shared-status-float-map", "entity/" + id, "Multiple statuses share a dynamic dictionary; owner binding is ambiguous."); return id; }
        }
        var ordinal = ReferenceEquals(value.Comparer, EqualityComparer<string>.Default) || ReferenceEquals(value.Comparer, StringComparer.Ordinal);
        var fields = new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(statusOwner == 0 ? id : statusOwner),
            ["prefix"] = StateValue.Text(statusOwner == 0 ? "value/" : "status/dynamic/"), ["comparer"] = StateValue.Text(ordinal ? "ordinal" : "unsupported") };
        if (statusOwner == 0) foreach (var pair in value) fields["value/" + pair.Key] = StateValue.Float32(pair.Value);
        entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeFloatMaps.Definition, statusOwner, StateLifetime.Instance, fields);
        return id;
    }
}
