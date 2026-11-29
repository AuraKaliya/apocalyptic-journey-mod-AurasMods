using System;
using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Witch;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CaptureIntegerMap(Dictionary<string, int> value)
    {
        var id = identities.Get(value); if (entities.ContainsKey(id)) return id;
        var skillTime = ReferenceEquals(value, ReadField(RoleTable.Instance, "SkillTime"));
        var runtime = ReadField(typeof(Singleton<GameRuntimeData>), "Instance");
        var gain = runtime != null && ReferenceEquals(value, ReadField(runtime, "Gain"));
        var shared = skillTime || gain;
        var prefix = skillTime ? "skillTime/" : gain ? "account/gain/" : "value/";
        var ordinal = ReferenceEquals(value.Comparer, EqualityComparer<string>.Default) || ReferenceEquals(value.Comparer, StringComparer.Ordinal);
        var fields = new Dictionary<string, StateValue> { ["valueOwner"] = StateValue.Reference(shared ? 1 : id), ["prefix"] = StateValue.Text(prefix), ["comparer"] = StateValue.Text(ordinal ? "ordinal" : "unsupported") };
        if (!shared) foreach (var entry in value) fields["value/" + entry.Key] = StateValue.Int32(entry.Value);
        entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeIntegerMaps.Definition, shared ? 1 : 0, StateLifetime.Instance, fields);
        return id;
    }
}
