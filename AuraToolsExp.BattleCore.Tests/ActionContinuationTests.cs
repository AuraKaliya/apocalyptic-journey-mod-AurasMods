using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class ActionContinuationTests
{
    internal static int Run(BattleSnapshot input)
    {
        var checks = 0;
        void Check(bool result, string why) { if (!result) throw new InvalidOperationException(why); checks++; }
        var s = input.Fork(); s.Frames.Clear(); s.Boundary = DecisionBoundary.Action;
        s.Entities[21000] = new StateEntity(21000, EntityKind.StateBlock, "native:ScriptExecutor", 100, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["Target"] = StateValue.Reference(6), ["ObjectList"] = StateValue.Reference(21001) });
        s.Entities[21001] = new StateEntity(21001, EntityKind.StateBlock, NativeStatusLists.Definition, 100, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["items"] = StateValue.References(new long[] { 5, 6 }), ["version"] = StateValue.Int32(0) });
        var content = new RuleProgram("action-test:content", new[] { "config" }, new[] {
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 100 })), new RuleInstruction(RuleCode.Choice, input: "choices"),
            new RuleInstruction(RuleCode.Invoke, key: "test:content"), new RuleInstruction(RuleCode.Return) });
        var programs = NativeActionPrograms.All.Concat(NativeBuffPrograms.All).Concat(NativeCardScriptPrograms.All).Concat(NativeComplexCardPrograms.All).Concat(NativeCombatExtensionPrograms.All).Concat(new[] { content }).ToArray();
        void Count(SnapshotBuilder state, string key)
        { var owner = state.Entities[5]; var previous = owner.Fields.TryGetValue("test/" + key, out var n) ? n.AsInt32() : 0; state.Entities[5] = owner.WithField("test/" + key, StateValue.Int32(previous + 1)); }
        var bindings = new Dictionary<string, RulePrimitive>();
        foreach (var step in new[] { "commit", "check-buffs", "presentation", "commit-finish", "drain", "throw-zone", "throw-finish" }) bindings["native.action." + step] = (state, _) => { Count(state, step); return null; };
        foreach (var step in new[] { "prepare", "no-power", "late", "throw-begin" }) bindings["native.action." + step] = (_, _) => StateValue.Boolean(false);
        bindings["native.action.pay"] = (state, _) => { Count(state, "pay"); return StateValue.Boolean(true); };
        bindings["native.action.repeats"] = (_, _) => StateValue.Int32(2);
        bindings["native.action.repeat-more"] = (_, a) => StateValue.Boolean(a[0].AsInt32() < a[1].AsInt32());
        bindings["native.action.executor"] = (_, _) => StateValue.Reference(21000);
        bindings["native.action.player"] = (_, _) => StateValue.Reference(5);
        bindings["native.buff.check-content"] = (_, _) => StateValue.Boolean(true); bindings["native.buff.check-more"] = (_, _) => StateValue.Boolean(false);
        bindings["native.buff.check-finish"] = (_, _) => null;
        foreach (var step in new[] { "command-next", "resolve-next", "afterhit-next", "destroy-next" }) bindings["native.action." + step] = (_, _) => StateValue.Reference(0);
        bindings["native.action.refresh-needed"] = (_, _) => StateValue.Boolean(false); bindings["native.action.frame-finish"] = (_, _) => null;
        bindings["native.action.pending-work"] = (_, _) => StateValue.Boolean(false);
        bindings["native.buff.transport-begin"] = (_, _) => StateValue.Reference(2); bindings["native.buff.transport-next"] = (_, _) => StateValue.Reference(0);
        bindings["native.buff.nonnull"] = (_, a) => StateValue.Boolean(a[0].AsReference() != 0);
        bindings["native.action.view-owner"] = (_, _) => StateValue.Int64(5);
        bindings["native.action.event-name"] = (_, a) => a[0]; bindings["native.action.event-payload"] = (_, _) => StateValue.Reference(0);
        bindings["native.action.script"] = (_, a) => StateValue.Text(a[1].AsText() == "InitScript" ? NativeActionPrograms.Prefix + "empty" : content.Id);
        bindings["native.action.drop-bind"] = (state, _) => { NativeStatusLists.ReplaceContents(state, 21001, new long[] { 5 }); return null; };
        bindings["native.action.drop-restore"] = (state, a) => { NativeStatusLists.ReplaceContents(state, 21001, a[2].AsReferences()); state.Entities[21000] = state.Entities[21000].WithField("Target", a[1]); return null; };
        bindings["native.action.finish"] = (_, _) => StateValue.Text("finished"); bindings["test:content"] = (state, _) => { Count(state, "content"); return null; };
        foreach(var step in new[]{"callback-plan","pre-use","post-use"})bindings["native.action."+step]=(_,_)=>null;
        bindings["native.action.normal-use"]=(_,_)=>StateValue.Boolean(true);
        foreach(var flag in new[]{"burn","remove","instant","combo","return"})bindings["native.complex-card.flag-"+flag]=(_,_)=>StateValue.Boolean(false);
        bindings["native.complex-card.flag-throw"]=(_,_)=>StateValue.Boolean(true);
        bindings["native.extension.dirty-relic-views"]=(_,_)=>StateValue.References(Array.Empty<long>());
        bindings["native.extension.relic-dirty"]=(_,_)=>StateValue.Boolean(false);
        bindings["native.flow.more"]=(_,a)=>StateValue.Boolean(a[1].AsInt32()<a[0].AsReferences().Count);
        bindings["native.card-script.scope"]=(state,a)=>{var id=checked(state.Entities.Keys.Max()+1);state.Entities[id]=new StateEntity(id,EntityKind.StateBlock,"test:card-scope",100,StateLifetime.Continuation,new Dictionary<string,StateValue>{["items"]=StateValue.References(NativeStatusLists.Read(state,21001)),["target"]=state.Entities[21000].Fields["Target"],["restore"]=StateValue.Boolean(a[1].AsText()=="DropScript")});if(a[1].AsText()=="DropScript")NativeStatusLists.ReplaceContents(state,21001,new long[]{5});return StateValue.Reference(id);};
        bindings["native.card-script.bind-enchantment"]=(_,_)=>StateValue.Reference(0);
        bindings["native.card-script.restore"]=(state,a)=>{var scope=state.Entities[a[0].AsReference()];if(scope.Fields["restore"].AsBoolean()){NativeStatusLists.ReplaceContents(state,21001,scope.Fields["items"].AsReferences());state.Entities[21000]=state.Entities[21000].WithField("Target",scope.Fields["target"]);}return null;};
        var registry = new EventRegistryState(Array.Empty<EventGroupState>(), Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var machine = EventRuleMachine.StartProgram(s.Build(), registry, programs, NativeActionPrograms.Prefix + "play", 5, new[] { StateValue.Reference(100), StateValue.Reference(6) }, bindings);
        var selections = 0; var resumed = 0;
        for (var i = 0; i < 1000; i++)
        {
            var progress = machine.Advance(1); if (progress.Kind == RuleAdvanceKind.Completed) break;
            Check(progress.Kind == RuleAdvanceKind.BudgetIncomplete || progress.Kind == RuleAdvanceKind.AwaitingSelection, progress.Detail);
            machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs, bindings); resumed++;
            if (progress.Kind == RuleAdvanceKind.AwaitingSelection)
            {
                selections++; var control = machine.Snapshot().Entities.Single(e => e.Id == 5);
                Check(control.Fields["test/pay"].AsInt32() == 1, "Payment must remain committed across all nested choices");
                machine.Resume(machine.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>());
            }
        }
        var completed = machine.Snapshot();
        Check(completed.Frames.Count == 0 && selections == 3 && resumed > 30, "Drop and both use repetitions resume on the same outer stack");
        Check(completed.Entities.Single(e => e.Id == 5).Fields["test/content"].AsInt32() == 3 && completed.Entities.Single(e => e.Id == 5).Fields["test/pay"].AsInt32() == 1, "Callbacks are neither repeated nor skipped after cancellation");
        Check(completed.Entities.Single(e => e.Id == 21001).Fields["items"].AsReferences().SequenceEqual(new long[] { 5, 6 }) && machine.ReturnValue!.AsText() == "finished", "Drop finally restores the target list before the outer action returns");
        var externalOwner = new EventRegistryState(new[] { new EventGroupState("plain-owner", new[] {
            new EventOwnerState(99999, false, new[] { new EventBodyState(new RuleEventBody(30000, content.ContinuationKey, 0, locals: new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(100) }), false) }) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var external = EventRuleMachine.Start(s.Build(), externalOwner, programs, "plain-owner", primitives: bindings);
        Check(external.Advance(100).Kind == RuleAdvanceKind.AwaitingSelection, "Plain-object event owners can enter a callback without inventing a gameplay entity");
        external = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(external.Snapshot())), programs, bindings);
        Check(external.Snapshot().Frames.All(f => f.OwnerId == 2), "Non-entity event keys use battle execution lifetime while retaining kernel ownership");
        external.Resume(external.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>());
        Check(external.Advance(100).Kind == RuleAdvanceKind.Completed && external.Registry.Groups.Single().Slots.Single()!.Owner == 99999, "Restoration preserves the actual event owner key");
        var clearKey = new RuleProgram("action-test:clear-native-owner", System.Array.Empty<string>(), new[] {
            new RuleInstruction(RuleCode.Constant, "owner", value: StateValue.Int64(99999)),
            new RuleInstruction(RuleCode.Event, key: "clear-native-owner", arguments: new[] { "owner" }), new RuleInstruction(RuleCode.Return) });
        var cleanupPrograms = programs.Append(clearKey).ToArray();
        var cleanup = EventRuleMachine.StartProgram(s.Build(), external.Registry, cleanupPrograms, clearKey.Id, 2, System.Array.Empty<StateValue>(), bindings);
        Check(cleanup.Advance(1).Kind == RuleAdvanceKind.BudgetIncomplete, "Native subscription key is retained before cleanup");
        cleanup = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(cleanup.Snapshot())), cleanupPrograms, bindings);
        Check(cleanup.Advance(100).Kind == RuleAdvanceKind.Completed && cleanup.Registry.Groups.All(g => g.Slots.All(slot => slot == null || slot.Owner != 99999)), "Native owner cleanup survives serialization without inventing a state entity");
        return checks;
    }
}
