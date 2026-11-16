using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class CilEventBindingTests
{
    internal static int Run(BattleSnapshot snapshot)
    {
        var checks = 0;
        void Check(bool valid, string reason) { if (!valid) throw new InvalidOperationException(reason); checks++; }
        var state = snapshot.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        var callback = new RuleProgram("test:event-choice", new[] { "self" }, new[] {
            new RuleInstruction(RuleCode.Constant, "candidates", value: StateValue.References(new long[] { 100, 101 })),
            new RuleInstruction(RuleCode.Choice, input: "candidates", minimum: 1, maximum: 1, canCancel: true),
            new RuleInstruction(RuleCode.SelectionCancelled, "cancelled"), new RuleInstruction(RuleCode.Return, input: "cancelled") });
        const long firstOwner = 20000, secondOwner = 20001, thirdOwner = 20002, list = 20003;
        state.Entities[5] = state.Entities[5].WithField("unit/InstanceId", StateValue.Text("player")).WithField("status/isNull", StateValue.Boolean(false));
        state.Entities[list] = new StateEntity(list, EntityKind.StateBlock, NativeStatusLists.Definition, 5, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["items"] = StateValue.References(new long[] { 5 }), ["version"] = StateValue.Int32(0) });
        foreach (var id in new[] { firstOwner, secondOwner, thirdOwner })
            state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:ScriptExecutor", 5, StateLifetime.Instance, new Dictionary<string, StateValue> {
                ["status"] = StateValue.Reference(0), ["Self"] = StateValue.Reference(5), ["ObjectList"] = StateValue.Reference(list) });
        var stored = CilHeap.CreateDelegate(state, callback, 5, 0);
        void Add(long owner) => NativeCilEvents.Register(state, new[] { StateValue.Reference(owner), StateValue.Text("Action"), StateValue.Reference(stored) }, 2,
            (name, actualOwner, callbackId, disposal) => CapturedEventRegistry.AddDelegate(state, name, actualOwner, callbackId, disposal));
        Add(firstOwner); Add(secondOwner); Add(firstOwner);
        var group = CapturedEventRegistry.ReadGroup(state, "Actionplayer");
        Check(group.Slots.Select(s => s?.Owner).SequenceEqual(new long?[] { firstOwner, secondOwner }) && group.Slots[0]!.Bodies.Count == 2, "Appending a callback preserves native owner-slot order");
        Check(state.Entities[firstOwner].Fields["status"].AsReference() == 0 && group.Slots.SelectMany(s => s!.Bodies).All(b => b.Definition.Disposal == 2), "ForEachObjectNative restores context and retains OnFightEnd disposition");
        CapturedEventRegistry.ClearOwner(state, firstOwner); Add(thirdOwner);
        group = CapturedEventRegistry.ReadGroup(state, "Actionplayer");
        Check(group.Slots.Select(s => s?.Owner).SequenceEqual(new long?[] { thirdOwner, secondOwner }) && group.FreeSlotsTopFirst.Count == 0, "New owners reuse the native free-list slot");
        var capturedGroup = state.Entities[state.Entities[2].Fields["eventRegistry/Actionplayer"].AsReference()];
        Check(capturedGroup.Fields["freePages"].AsReferences().Count == 0 && state.Entities.Values.All(e => e.OwnerId != capturedGroup.Id || e.Definition != "native:EventRegistryFreeSlots"),
            "Reusing the last vacant slot removes obsolete captured free-list pages");
        state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
        var entry = new RuleProgram("test:call-stored-event", new[] { "callback" }, new[] {
            new RuleInstruction(RuleCode.CallDelegate, "result", arguments: new[] { "callback" }), new RuleInstruction(RuleCode.Return, input: "result") });
        var programs = new[] { entry, callback };
        var machine = RuleMachine.Start(state.Build(), programs, entry.Id, thirdOwner, new[] { StateValue.Reference(stored) }, "event-choice");
        Check(machine.Advance(100).Kind == RuleAdvanceKind.AwaitingSelection && machine.Snapshot().Frames.Count == 2, "A stored event callback uses the parent VM stack and can suspend for choice");
        foreach (var cancel in new[] { false, true })
        {
            var resumed = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs);
            resumed.Resume(resumed.PendingChoice!.Id, cancel ? SelectionEndReason.UserCancelled : SelectionEndReason.Confirmed, cancel ? Array.Empty<long>() : new long[] { 101 });
            Check(resumed.Advance(100).Kind == RuleAdvanceKind.Completed && resumed.ReturnValue!.AsBoolean() == cancel, "Callback confirmation/cancellation resumes its caller without replaying allocation");
        }
        Check(machine.PendingChoice != null, "Independent callback branches preserve the original prompt");
        var getBuff = NativeCilPrimitives.Bindings.Single(p => p.Key == "native.cil.get-buff").Value;
        var refused = false;
        try { getBuff(state, new[] { StateValue.Reference(5), StateValue.Text("unknown") }); } catch (NotSupportedException) { refused = true; }
        Check(refused, "Uncaptured BUFF bar lifetime cannot be interpreted as an empty dictionary");
        state.Entities[5] = state.Entities[5].WithField("buffBar/isDirty", StateValue.Boolean(false)).WithField("buffs", StateValue.References(Array.Empty<long>()));
        Check(getBuff(state, new[] { StateValue.Reference(5), StateValue.Text("unknown") })!.AsReference() == 0, "A present empty BUFF dictionary returns null");
        refused = false;
        try { getBuff(state, new[] { StateValue.Reference(5), StateValue.Reference(0) }); } catch (ArgumentNullException) { refused = true; }
        Check(refused, "A null BUFF key preserves native dictionary failure");
        return checks;
    }
}
