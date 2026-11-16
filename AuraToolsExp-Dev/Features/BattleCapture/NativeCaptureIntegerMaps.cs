using System;
using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CaptureIntegerMap(Dictionary<string, int> value)
    {
        var id = identities.Get(value); if (entities.ContainsKey(id)) return id;
        var skillTime = ReferenceEquals(value, ReadField(RoleTable.Instance, "SkillTime"));
        var ordinal = ReferenceEquals(value.Comparer, EqualityComparer<string>.Default) || ReferenceEquals(value.Comparer, StringComparer.Ordinal);
        var fields = new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(skillTime ? 1 : id), ["prefix"] = StateValue.Text(skillTime ? "skillTime/" : "value/"), ["comparer"] = StateValue.Text(ordinal ? "ordinal" : "unsupported") };
        if (!skillTime) foreach (var entry in value) fields["value/" + entry.Key] = StateValue.Int32(entry.Value);
        entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeIntegerMaps.Definition, skillTime ? 1 : 0, StateLifetime.Instance, fields);
        return id;
    }
}
