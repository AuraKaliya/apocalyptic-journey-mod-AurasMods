using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CaptureRuntimeData(object runtime)
    {
        var id = identities.Get(runtime);
        if (entities.ContainsKey(id)) return id;
        entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeRuntimeData.Definition, 1, StateLifetime.Adventure,
            new Dictionary<string, StateValue> { ["stateOwner"] = StateValue.Reference(1) });
        var gain = ReadField(runtime, "Gain") as Dictionary<string, int>;
        var map = gain == null ? 0 : CaptureIntegerMap(gain);
        entities[id] = entities[id].WithField("gain", StateValue.Reference(map));
        return id;
    }
}
