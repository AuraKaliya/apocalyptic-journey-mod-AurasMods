using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class PresentationFenceTests
{
    internal static int Run()
    {
        var count = 0; void Check(bool pass, string why) { if (!pass) throw new InvalidOperationException(why); count++; }
        var state = VitalRuleTests.CreateSnapshot().Fork();
        var fence = NativePresentationTimeline.Request(state, 5, "fixture", 0, "");
        state.Entities[5] = state.Entities[5].WithField("test/source", StateValue.Reference(fence));
        var effects = NativePresentationTimeline.Bindings.ToDictionary(p => p.Key, p => p.Value);
        Check(effects["native.presentation.step"](state, new[] { StateValue.Reference(fence), StateValue.Float32(0), StateValue.Float32(0) })!.AsBoolean(), "Zero-duration fence reaches completion without an invented clock advance.");
        effects["native.presentation.complete"](state, new[] { StateValue.Reference(fence) });
        Check(NativePresentationTimeline.Read(state).Count == 0, "Delivered fences leave the active timeline.");
        NativeSnapshotReachability.Collect(state);
        Check(state.Entities.ContainsKey(fence) && NativeTaskCompletion.GetResult(state, fence, 0).Status == NativeTaskStatus.Succeeded, "A retained handle still owns the completed source and can consume its result.");
        var owner = state.Entities[5]; state.Entities[5] = new StateEntity(owner.Id, owner.Kind, owner.Definition, owner.OwnerId, owner.Lifetime, owner.Fields.Where(p => p.Key != "test/source"));
        NativeSnapshotReachability.Collect(state);
        Check(!state.Entities.ContainsKey(fence), "Unreferenced completed presentation state is collected.");
        return count;
    }
}
