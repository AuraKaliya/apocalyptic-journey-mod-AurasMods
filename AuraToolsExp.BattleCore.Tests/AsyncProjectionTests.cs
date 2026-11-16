using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsBattleProbe;

internal static class AsyncProjectionTests
{
    internal static int Run()
    {
        var count = 0; void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); count++; }
        var state = VitalRuleTests.CreateSnapshot().Fork();
        state.Entities[2] = state.Entities[2].WithField("turn/resumeOrder", StateValue.References(new long[] { 5, 6 })).WithField("turn/resumeIndex", StateValue.Int32(0));
        var pool = NativeTaskPool.Create(state, 2, "Delay:Scaled", 64);
        var free = NativeDelayPromise.Create(state, 2, NativeDelayKind.Scaled, 0, version: 4);
        NativeTaskPool.TryPush(state, pool, free);
        var first = NativeAsyncProjection.Project(state.Build());
        NativeTaskCompletion.Reset(state, free);
        var second = NativeAsyncProjection.Project(state.Build());
        Check(first.SequenceEqual(second), "A reset free generation has no live token identity to compare.");
        var task = state.Entities.Keys.Max() + 1; var awaiter = task + 1;
        state.Entities[task] = new StateEntity(task, EntityKind.PendingEffect, NativeCoroutineState.Definition, 2, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["phase"] = StateValue.Text("waiting"), ["blocksDecision"] = StateValue.Boolean(false), ["awaiter"] = StateValue.Reference(awaiter), ["program"] = StateValue.Text(NativeAmbientPrograms.All.Single(p => p.Id == NativeAmbientPrograms.Prefix + "bored-loop").ContinuationKey) });
        state.Entities[awaiter] = new StateEntity(awaiter, EntityKind.PendingEffect, NativeCoroutineState.AwaiterDefinition, task, StateLifetime.Continuation,
            new Dictionary<string, StateValue> { ["source"] = StateValue.Reference(free), ["token"] = StateValue.Int32(4) });
        state.Entities[2] = state.Entities[2].WithField("rule/coroutines", StateValue.References(new[] { task }));
        try { NativeAsyncProjection.Project(state.Build()); throw new Exception("A stale live handle passed."); } catch (InvalidOperationException) { count++; }
        state.Entities[awaiter] = state.Entities[awaiter].WithField("token", StateValue.Int32(NativeTaskCompletion.Version(state, free)));
        try { NativeAsyncProjection.Project(state.Build()); throw new Exception("A free node with a live handle passed."); } catch (InvalidOperationException) { count++; }
        Check(state.Entities[free].Fields[NativeTaskCompletion.Prefix + "version"].AsInt32() == 5, "Projection never rewrites task generations.");
        return count;
    }
}
