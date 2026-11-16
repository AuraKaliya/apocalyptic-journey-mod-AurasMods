using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class BuffProgramTests
{
    private sealed class Host : INativeBuffRuntimeHost
    {
        public string ResolveScript(SnapshotBuilder state, long config, string phase) => "test:buff/" + phase;
        private static void Record(SnapshotBuilder state, string name)
        {
            var control = state.Entities[4]; var count = control.Fields.TryGetValue("test/" + name, out var value) ? value.AsInt32() : 0;
            state.Entities[4] = control.WithField("test/" + name, StateValue.Int32(count + 1));
        }
        public void PrepareCreate(SnapshotBuilder state, long owner, NativeBuffDefinition definition) => Record(state, "create");
        public void Present(SnapshotBuilder state, string phase, long buff) => Record(state, phase);
        public void Enqueue(SnapshotBuilder state, string command, long owner, IReadOnlyDictionary<string, StateValue> fields) => Record(state, command);
        public void ClearWatchers(SnapshotBuilder state, long executor)
        { if (state.Entities[executor].Fields["handlers/count"].AsInt32() != 0) throw new NotSupportedException("Watchers are unbound."); Record(state, "clear-watchers"); }
        public void ScheduleDestroy(SnapshotBuilder state, long buff) => Record(state, "destroy-queued");
    }
    internal static int Run(BattleSnapshot source)
    {
        var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        var state = source.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        state.Entities[1] = state.Entities[1].WithField(NativeDifficultyPrograms.CultureField, StateValue.Text("en-US")).WithField("native/language", StateValue.Text("zh-CN"));
        state.Entities[2] = state.Entities[2].WithField("statusOrder", StateValue.References(new long[] { 5 })).WithField("roster/enemies", StateValue.References(Array.Empty<long>()))
            .WithField("roster/players", StateValue.References(new long[] { 5 })).WithField("roster/partners", StateValue.References(Array.Empty<long>()));
        var fields = state.Entities[5].Fields.ToDictionary(p => p.Key, p => p.Value);
        foreach (var flag in new[] { "unit/isEnemy", "unit/isPartner", "unit/isOtherPlayer", "unit/isOtherObj", "unit/destroyed", "status/isNull", "buffBar/isDisplay" }) fields[flag] = StateValue.Boolean(false);
        fields["unit/isFightPlayer"] = StateValue.Boolean(true); fields["unit/enabled"] = StateValue.Boolean(true); fields["buffBar/available"] = StateValue.Boolean(true);
        fields["unit/InstanceId"] = StateValue.Text("player"); fields["status/_state"] = StateValue.Int64(0); fields["effects"] = StateValue.References(Array.Empty<long>());
        fields["buffs"] = StateValue.References(Array.Empty<long>()); fields["buffBar/dictionary"] = StateValue.Reference(20000);
        state.Entities[5] = new StateEntity(5, EntityKind.Unit, "native:FightPlayer", 0, StateLifetime.Battle, fields);
        state.Entities[20000] = new StateEntity(20000, EntityKind.StateBlock, NativeBuffDictionary.Definition, 5, StateLifetime.Battle, NativeBuffDictionary.Fields(Array.Empty<string?>(), Array.Empty<int>()));
        var definition = new NativeBuffDefinition(new string('a', 64), new Dictionary<string, string> {
            ["Id"] = "buff_test", ["UpperBound"] = "10", ["ReducePerTurn"] = "2", ["ReducePerUse"] = "0", ["ReducePerAttacked"] = "0", ["Type"] = "正面", ["ClearScript"] = "clear", ["Tag"] = "Buff" }, new Dictionary<string, string>());
        var catalogue = new NativeBuffCatalogue(new[] { definition }); var runtime = new NativeBuffRuntime(catalogue, new Host());
        var apply = new RuleProgram("test:buff/ApplyScript", new[] { "config" }, new[] {
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 100 })),
            new RuleInstruction(RuleCode.Choice, input: "choices", canCancel: true), new RuleInstruction(RuleCode.Return) });
        var late = new RuleProgram("test:buff/late", new[] { "config" }, new[] { new RuleInstruction(RuleCode.Return) });
        var clear = new RuleProgram("test:buff/ClearScript", new[] { "config" }, new[] {
            new RuleInstruction(RuleCode.ReadField, "executor", "config", key: "executor"), new RuleInstruction(RuleCode.ReadField, "owner", "executor", key: "Self"),
            new RuleInstruction(RuleCode.Constant, "definition", value: StateValue.Text("buff_test")),
            new RuleInstruction(RuleCode.Invoke, "buff", key: "native.cil.get-buff", arguments: new[] { "owner", "definition" }),
            new RuleInstruction(RuleCode.Call, key: NativeBuffPrograms.Prefix + "clear", arguments: new[] { "buff" }),
            new RuleInstruction(RuleCode.BindDelegate, "callback", key: late.Id, arguments: new[] { "config" }, minimum: 0, target: 1),
            new RuleInstruction(RuleCode.Constant, "name", value: StateValue.Text("late")), new RuleInstruction(RuleCode.Constant, "disposal", value: StateValue.Int32(2)),
            new RuleInstruction(RuleCode.Event, key: "add", arguments: new[] { "name", "executor", "callback", "disposal" }), new RuleInstruction(RuleCode.Return) });
        var sourceEvent = new RuleProgram("test:buff/source", new[] { "payload" }, new[] {
            new RuleInstruction(RuleCode.Constant, "control", value: StateValue.Reference(4)),
            new RuleInstruction(RuleCode.WriteField, input: "control", other: "payload", key: "source-payload"),
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 100 })),
            new RuleInstruction(RuleCode.Choice, input: "choices"), new RuleInstruction(RuleCode.Return) });
        var transport = new NativeBuffTransport(new Dictionary<string, string> { ["buff_test"] = "{}" });
        var programs = NativeBuffPrograms.All.Concat(new[] { apply, clear, late, sourceEvent }).ToArray(); var primitives = NativeScalarPrimitives.All.Concat(runtime.Bindings).Concat(new NativeScriptBuffRuntime(catalogue, transport).Bindings).Concat(transport.Bindings).ToArray();
        var input = state.Build();
        EventRuleMachine Start(BattleSnapshot snapshot, string operation, params StateValue[] args) => EventRuleMachine.StartProgram(snapshot, CapturedEventRegistry.ReadAll(snapshot.Fork()), programs, NativeBuffPrograms.Prefix + operation, 5, args, primitives);
        EventRuleMachine Drain(EventRuleMachine machine, bool expectChoice = false)
        {
            for (var i = 0; i < 1000; i++)
            {
                var result = machine.Advance(1);
                if (result.Kind == RuleAdvanceKind.Completed || result.Kind == RuleAdvanceKind.AwaitingSelection)
                { Check((result.Kind == RuleAdvanceKind.AwaitingSelection) == expectChoice, "Unexpected BUFF boundary: " + result.Kind); return machine; }
                if (result.Kind != RuleAdvanceKind.BudgetIncomplete) throw new InvalidOperationException(result.Kind + ":" + result.Detail);
                machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs, primitives);
            }
            throw new InvalidOperationException("BUFF program did not drain.");
        }
        var create = Drain(Start(input, "status-add", StateValue.Reference(5), StateValue.Text("buff_test"), StateValue.Int32(20)), true);
        var pending = create.Snapshot(); var buff = pending.Entities.Single(e => e.Kind == EntityKind.Buff && e.Definition == "native:BuffItem");
        var config = pending.Entities.Single(e => e.Id == buff.Fields["config"].AsReference()); var executor = pending.Entities.Single(e => e.Id == config.Fields["executor"].AsReference());
        Check(buff.Fields["level"].AsInt32() == 10 && config.Fields["vars/stack"].AsText() == "10" && pending.Entities.Single(e => e.Id == executor.Fields["ObjectList"].AsReference()).Fields["version"].AsInt32() == 5,
            "New BUFF clamps initial backing field and preserves native target-list mutation order");
        Check(!pending.Entities.Single(e => e.Id == 4).Fields.ContainsKey("test/UpdateBuff"), "Creation paused in Apply has not sent the final update command");
        create.Resume(create.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); create = Drain(create);
        var created = create.Snapshot(); var control = created.Entities.Single(e => e.Id == 4);
        Check(control.Fields["test/create"].AsInt32() == 1 && control.Fields["test/init-finish"].AsInt32() == 1 && control.Fields["test/UpdateBuff"].AsInt32() == 1,
            "Resuming creation does not repeat allocation or skip post-Apply work");
        var merged = Drain(Start(created, "status-add", StateValue.Reference(5), StateValue.Text("buff_test"), StateValue.Int32(5))).Snapshot();
        Check(merged.Entities.Single(e => e.Id == 4).Fields["test/create"].AsInt32() == 1 && merged.Entities.Single(e => e.Id == buff.Id).Fields["level"].AsInt32() == 10,
            "Merging at the cap retains the original physical BUFF");
        var reduced = Drain(Start(merged, "reduce", StateValue.Reference(buff.Id), StateValue.Text("ReducePerTurn"))).Snapshot();
        Check(reduced.Entities.Single(e => e.Id == buff.Id).Fields["level"].AsInt32() == 8, "Reduction runs through the saved level-setter program");
        var scriptState = reduced.Fork(); scriptState.Entities[2] = scriptState.Entities[2].WithField("transport/playerManagerPresent", StateValue.Boolean(true));
        scriptState.Entities[5] = scriptState.Entities[5].WithField("status/roleControlled", StateValue.Boolean(true));
        CapturedEventRegistry.WriteGroup(scriptState, new EventGroupState("AddBuffplayer", new[] {
            new EventOwnerState(5, false, new[] { new EventBodyState(new RuleEventBody(30000, sourceEvent.ContinuationKey, 0, "AddBuffData"), false) }) }, Array.Empty<int>()));
        var script = Drain(Start(scriptState.Build(), "script-add", StateValue.Reference(executor.Id), StateValue.Text("buff_test"), StateValue.Text("-2")), true);
        var sourcePending = script.Snapshot(); var sourcePayload = sourcePending.Entities.Single(e => e.Id == sourcePending.Entities.Single(e => e.Id == 4).Fields["source-payload"].AsReference());
        Check(sourcePayload.Fields["field/data"].AsReference() != config.Id && sourcePayload.Fields["field/fromId"].AsText() == "player" && sourcePayload.Fields["field/dataFromid"].AsText() == "buff_test",
            "AddBuff source event owns a separate fresh configuration and exact source identity");
        Check(sourcePending.Entities.Single(e => e.Id == buff.Id).Fields["level"].AsInt32() == 8 && sourcePending.Entities.Single(e => e.Id == executor.Id).Fields["status"].AsReference() == 5,
            "Source selection precedes level mutation and keeps the wrapper's target live");
        script.Resume(script.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); script = Drain(script);
        Check(script.Snapshot().Entities.Single(e => e.Id == buff.Id).Fields["level"].AsInt32() == 6 && script.Snapshot().Entities.Single(e => e.Id == executor.Id).Fields["status"].AsReference() == 0,
            "Source event continuation applies once and the enclosing ForEachObject scope clears status");
        var directState = reduced.Fork(); directState.Entities[executor.Id] = directState.Entities[executor.Id].WithField("status", StateValue.Reference(5));
        var direct = Drain(Start(directState.Build(), "script-add", StateValue.Reference(executor.Id), StateValue.Text("buff_test"), StateValue.Text("-2")));
        Check(direct.Snapshot().Entities.Single(e => e.Id == executor.Id).Fields["status"].AsReference() == 5, "Direct AddBuff preserves caller-owned status and does not require transport capture");
        var routedState = reduced.Fork(); routedState.Entities[2] = routedState.Entities[2].WithField("transport/playerManagerPresent", StateValue.Boolean(true)).WithField("transport/sender", StateValue.Text("player"));
        foreach (var queue in new[] { "eventList", "targetList", "processingEventList", "processingTargetList" })
            routedState.Entities[2] = routedState.Entities[2].WithField("pending/" + queue + "/records", StateValue.References(Array.Empty<long>())).WithField("pending/" + queue + "/count", StateValue.Int32(0));
        routedState.Entities[5] = routedState.Entities[5].WithField("status/roleControlled", StateValue.Boolean(false)).WithField("transport/receiverCount", StateValue.Int32(1))
            .WithField("transport/receiver/0/local", StateValue.Boolean(true)).WithField("status/mirrorConfig", StateValue.Reference(config.Id));
        var incomplete = routedState.Build().Fork(); var incompleteOwner = incomplete.Entities[5];
        incomplete.Entities[5] = new StateEntity(5, incompleteOwner.Kind, incompleteOwner.Definition, incompleteOwner.OwnerId, incompleteOwner.Lifetime, incompleteOwner.Fields.Where(p => p.Key != "transport/receiverCount"));
        var rejected = Start(incomplete.Build(), "script-add", StateValue.Reference(executor.Id), StateValue.Text("buff_test"), StateValue.Text("-2"));
        Check(rejected.Advance(1000).Kind == RuleAdvanceKind.Unsupported && rejected.Faults.Count == 0,
            "Missing transport capture is unsupported, never swallowed as a native dictionary exception");
        var queued = Drain(Start(routedState.Build(), "script-add", StateValue.Reference(executor.Id), StateValue.Text("buff_test"), StateValue.Text("-2"))).Snapshot();
        Check(queued.Entities.Single(e => e.Id == buff.Id).Fields["level"].AsInt32() == 8 && queued.Entities.Single(e => e.Id == 2).Fields["pending/targetList/count"].AsInt32() == 1,
            "Sending AddBuff creates a durable successor command without claiming the effect has occurred");
        var delivered = Drain(Start(queued, "transport-drain")).Snapshot();
        Check(delivered.Entities.Single(e => e.Id == buff.Id).Fields["level"].AsInt32() == 6 && delivered.Entities.Single(e => e.Id == 2).Fields["pending/processingTargetList/count"].AsInt32() == 0 &&
            delivered.Entities.Single(e => e.Id == 2).Fields["pending/targetList/count"].AsInt32() == 0, "Receiver executes AddBuff exactly once and drains both queue stages");
        Check(delivered.Entities.Single(e => e.Id == executor.Id).Fields["status"].AsReference() == 0 &&
            delivered.Entities.Single(e => e.Id == executor.Fields["ObjectList"].AsReference()).Fields["version"].AsInt32() == reduced.Entities.Single(e => e.Id == executor.Fields["ObjectList"].AsReference()).Fields["version"].AsInt32() + 4,
            "Receiver restores caller status and list contents with native mutation versions");
        var faultSource = queued.Fork(); faultSource.Entities[executor.Id] = faultSource.Entities[executor.Id].WithField("Self", StateValue.Reference(0));
        var faultMachine = Start(faultSource.Build(), "transport-drain");
        for (var attempt = 0; ; attempt++)
        {
            var progress = faultMachine.Advance(1);
            if (progress.Kind == RuleAdvanceKind.Faulted) break;
            Check(progress.Kind == RuleAdvanceKind.BudgetIncomplete && attempt < 300, "Unexpected receiver fault boundary: " + progress.Detail);
            faultMachine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(faultMachine.Snapshot())), programs, primitives);
        }
        var failedDelivery = faultMachine.Snapshot();
        Check(failedDelivery.Entities.Single(e => e.Id == executor.Id).Fields["status"].AsReference() == 0 && failedDelivery.Entities.Single(e => e.Id == 2).Fields["pending/processingTargetList/count"].AsInt32() == 0,
            "Native receiver faults restore the borrowed executor and clear the processing queue through both enclosing finally scopes");
        faultMachine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(failedDelivery)), programs, primitives);
        Check(faultMachine.Advance(100).Kind == RuleAdvanceKind.Faulted && SnapshotCodec.SemanticFingerprint(faultMachine.Snapshot()) == SnapshotCodec.SemanticFingerprint(failedDelivery),
            "Restoring a receiver fault does not repeat its cleanup or retry an already executed command");
        var removed = Drain(Start(reduced, "status-add", StateValue.Reference(5), StateValue.Text("buff_test"), StateValue.Int32(-20))).Snapshot();
        Check(removed.Entities.Single(e => e.Id == buff.Id).Fields["HasClear"].AsBoolean() && removed.Entities.Single(e => e.Id == 5).Fields["buffs"].AsReferences().Count == 0,
            "Negative merge reaches clear and removes the dictionary key");
        Check(CapturedEventRegistry.ReadGroup(removed.Fork(), "late").Slots.Single()!.Bodies.Count == 1 && removed.Entities.Single(e => e.Id == 4).Fields["test/destroy-queued"].AsInt32() == 1,
            "ClearScript reentry is guarded and its newly registered callback survives until destruction");
        var destroyed = Drain(Start(removed, "destroy", StateValue.Reference(buff.Id))).Snapshot();
        Check(destroyed.Entities.Single(e => e.Id == 4).Fields["test/clear-watchers"].AsInt32() == 2 && destroyed.Entities.Single(e => e.Id == buff.Id).Fields["destroyed"].AsBoolean(),
            "Deferred destruction repeats executor cleanup");
        Check(CapturedEventRegistry.ReadGroup(destroyed.Fork(), "late").Slots.All(o => o == null), "Deferred destruction removes the late ClearScript listener");
        Check(input.Entities.Single(e => e.Id == 5).Fields["buffs"].AsReferences().Count == 0, "BUFF execution does not mutate its captured source");
        return checks;
    }
}
