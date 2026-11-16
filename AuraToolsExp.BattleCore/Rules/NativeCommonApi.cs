using System;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeCommonApi
{
    public static int RepeatCount(SnapshotBuilder state, long executor, StateValue buffId, StateValue callback)
    {
        var self = state.Entities[executor].Fields["Self"].AsReference();
        if (self == 0) return 0;
        var buff = NativeCilPrimitives.Bindings.Single(p => p.Key == "native.cil.get-buff").Value(state, new[] { StateValue.Reference(self), buffId })!.AsReference();
        return buff == 0 || callback.AsReference() == 0 ? 0 : Math.Max(1, state.Entities[buff].Fields["level"].AsInt32());
    }
    public static void ChangeMaximumPower(SnapshotBuilder state, long player, int delta)
    {
        var before = state.Entities[player];
        var maximum = unchecked(before.Fields["player/maxPowerCount"].AsInt32() + delta);
        // Native setter directly changes the backing current value before clamping
        // the maximum; it neither clamps current power nor increments TotalCost.
        state.Entities[player] = before.WithField("player/curPowerCount", StateValue.Int32(unchecked(before.Fields["player/curPowerCount"].AsInt32() + delta)))
            .WithField("player/maxPowerCount", StateValue.Int32(Math.Max(0, maximum)));
    }
}
