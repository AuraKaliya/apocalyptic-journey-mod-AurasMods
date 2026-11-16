using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class VitalContinuationTests
{
    private sealed class Effects : INativeVitalEffects
    {
        internal SnapshotBuilder State = null!;
        public void Enqueue(string command, long owner, IReadOnlyDictionary<string, StateValue> fields) => NativeCommandQueue.Enqueue(State, command, owner, fields);
        public NativeDamageType DamageType(string name) => name switch { "Normal" => new(false, true, name), "True" or "Dot" or "Heal" => new(true, false, name), _ => throw new NotSupportedException() };
        public void Emit(string name, string type, IReadOnlyDictionary<string, StateValue> payload) => throw new InvalidOperationException("Events must use the saved scheduler.");
        public void RolePropertyChanged(string property) => throw new InvalidOperationException("Notifications must use the saved program.");
        public void UpdateStatus(long owner) => throw new InvalidOperationException("Unexpected UI refresh.");
        public void Resurrect(long owner, int percent) => throw new NotSupportedException();
        public void ScheduleAfterHit(long owner)
        { var battle = State.Entities[2]; var ids = battle.Fields.TryGetValue("test/afterHit", out var value) ? value.AsReferences() : Array.Empty<long>(); State.Entities[2] = battle.WithField("test/afterHit", StateValue.References(ids.Concat(new[] { owner }))); }
        public void CheckAllBuff(long owner, string reduction) => throw new NotSupportedException();
    }
    internal static int Run()
    {
        var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        var source = VitalRuleTests.CreateSnapshot().Fork(); source.Entities[2] = source.Entities[2].WithField("transport/sender", StateValue.Text("p"));
        var callback = new RuleProgram("vital-test:overflow", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 6 })), new RuleInstruction(RuleCode.Choice, input: "choices"),
            new RuleInstruction(RuleCode.Constant, "maximum", value: StateValue.Int32(120)), new RuleInstruction(RuleCode.WriteField, input: "owner", other: "maximum", key: "status/maxHp"), new RuleInstruction(RuleCode.Return) });
        var programs = NativeVitalPrograms.All.Concat(NativeRoleWatchers.Programs).Concat(NativeAsyncPrograms.All).Append(callback).ToArray();
        var primitives = NativeVitalRuntime.Bind(s => new Effects { State = s }).Concat(NativeHitRuntime.Bind(s => new Effects { State = s })).Concat(NativeRoleWatchers.Bindings).Concat(NativeAsyncPrograms.Bind(id => programs.Single(p => p.Id == id))).ToArray();
        var registry = new EventRegistryState(new[] { new EventGroupState("HealOute", new[] { new EventOwnerState(6, false, new[] {
            new EventBodyState(new RuleEventBody(30000, callback.ContinuationKey, 0, locals: new Dictionary<string, StateValue> { ["owner"] = StateValue.Reference(6) }), false) }) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        EventRuleMachine Drain(EventRuleMachine machine, bool selection)
        {
            for (var i = 0; i < 1000; i++)
            {
                var result = machine.Advance(1);
                if (result.Kind != RuleAdvanceKind.BudgetIncomplete) { Check(result.Kind == (selection ? RuleAdvanceKind.AwaitingSelection : RuleAdvanceKind.Completed), result.Kind + ":" + result.Detail); return machine; }
                machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs, primitives);
            }
            throw new InvalidOperationException("Vital continuation did not reach its boundary.");
        }
        var machine = Drain(EventRuleMachine.StartProgram(source.Build(), registry, programs, NativeVitalPrograms.Prefix + "hp", 6, new[] { StateValue.Reference(6), StateValue.Int32(110) }, primitives), true);
        Check(machine.Snapshot().Entities.Single(e => e.Id == 6).Fields["status/curHp"].AsInt32() == 100, "Overflow selection precedes the HP write");
        machine.Resume(machine.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); machine = Drain(machine, false);
        var after = machine.Snapshot().Fork();
        Check(after.Entities[6].Fields["status/curHp"].AsInt32() == 120 && after.Entities[NativeCommandQueue.Read(after).Single()].Fields["payload/value"].AsInt32() == 20,
            "HP setter rereads callback-modified maximum and issues the exact later delta");
        source.Entities[21000] = new StateEntity(21000, EntityKind.StateBlock, "native:TopBarUI", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["destroyed"] = StateValue.Boolean(false), ["ConnectMode"] = StateValue.Boolean(false), ["sanDirty"] = StateValue.Boolean(false), ["relicDirty"] = StateValue.Boolean(false),
            ["moneyDirty"] = StateValue.Boolean(false), ["varsDirty"] = StateValue.Boolean(false), ["topBarRefreshScheduled"] = StateValue.Boolean(false) });
        source.Entities[21001] = new StateEntity(21001, EntityKind.StateBlock, "native:Delegate", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["assembly"] = StateValue.Text("Witch"), ["method"] = StateValue.Text("Witch.UI.Window.TopBarUI.OnRoleTableChanged"), ["static"] = StateValue.Boolean(false), ["target"] = StateValue.Reference(21000) });
        source.Entities[21002] = new StateEntity(21002, EntityKind.StateBlock, NativeRoleWatchers.HandlerDefinition, 1, StateLifetime.Instance, new Dictionary<string, StateValue> { ["callback"] = StateValue.Reference(21001) });
        source.Entities[1] = source.Entities[1].WithField(NativeRoleWatchers.Subscriptions, StateValue.References(new long[] { 21002 }));
        var runner = NativePlayerLoop.Create(source, 2, "Update"); var pool = NativeTaskPool.Create(source, 2, "Delay:NextFrame", 64);
        source.Entities[2] = source.Entities[2].WithField("clock/frame", StateValue.Int32(10)).WithField("flow/updateRunner", StateValue.Reference(runner)).WithField("flow/pool/NextFrame", StateValue.Reference(pool));
        var empty = new EventRegistryState(Array.Empty<EventGroupState>(), Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var local = Drain(EventRuleMachine.StartProgram(source.Build(), empty, programs, NativeVitalPrograms.Prefix + "hp", 5, new[] { StateValue.Reference(5), StateValue.Int32(70) }, primitives), false).Snapshot().Fork();
        Check(local.Entities[1].Fields["role/san"].AsInt32() == 70 && local.Entities[21000].Fields["sanDirty"].AsBoolean() && local.Entities[21000].Fields["topBarRefreshScheduled"].AsBoolean(),
            "Local HP updates role health and owns the deferred native top-bar refresh");
        EventRuleMachine Tick(BattleSnapshot value, int frame) => Drain(EventRuleMachine.StartProgram(value, empty, programs, NativeAsyncPrograms.Prefix + "runner-tick", 2,
            new[] { StateValue.Reference(runner), StateValue.Int32(frame), StateValue.Float32(.1f), StateValue.Float32(.1f) }, primitives), false);
        local = Tick(local.Build(), 10).Snapshot().Fork();
        Check(local.Entities[21000].Fields["sanDirty"].AsBoolean() && local.Entities[pool].Fields["size"].AsInt32() == 0, "TopBar cannot flush in its scheduling frame.");
        local = Tick(local.Build(), 11).Snapshot().Fork();
        Check(!local.Entities[21000].Fields["sanDirty"].AsBoolean() && !local.Entities[21000].Fields["topBarRefreshScheduled"].AsBoolean(), "The native UI successor drains after property notification");
        Check(local.Entities[pool].Fields["size"].AsInt32() == 1, "Completed TopBar refresh returns its NextFrame promise to the native pool.");
        var hitSource = VitalRuleTests.CreateSnapshot().Fork(); hitSource.Entities[2] = hitSource.Entities[2].WithField("transport/sender", StateValue.Text("p"));
        hitSource.Entities[6] = hitSource.Entities[6].WithField("presentation/statusBar/x", StateValue.Float32(10)).WithField("presentation/statusBar/y", StateValue.Float32(20));
        var hurt = new RuleProgram("vital-test:hurt", new[] { "owner" }, new[] { new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 6 })), new RuleInstruction(RuleCode.Choice, input: "choices"), new RuleInstruction(RuleCode.Return) });
        programs = programs.Append(hurt).ToArray();
        var hurtRegistry = new EventRegistryState(new[] { new EventGroupState("Hurte", new[] { new EventOwnerState(6, false, new[] {
            new EventBodyState(new RuleEventBody(30001, hurt.ContinuationKey, 0, "HurtData", new Dictionary<string, StateValue> { ["owner"] = StateValue.Reference(6) }), false) }) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var hit = Drain(EventRuleMachine.StartProgram(hitSource.Build(), hurtRegistry, programs, NativeVitalPrograms.Prefix + "hit", 6,
            new[] { StateValue.Reference(6), StateValue.Int32(30), StateValue.Text("Normal"), StateValue.Text("card"), StateValue.Text("p") }, primitives), true);
        var paused = hit.Snapshot().Fork();
        Check(paused.Entities[6].Fields["status/curHp"].AsInt32() == 80 && paused.Entities[6].Fields["status/defend"].AsInt32() == 0 && NativeCommandQueue.Read(paused).Count == 2,
            "Hurt selection occurs after shield/HP mutation and before popup and wire delivery");
        hit.Resume(hit.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); hit = Drain(hit, false);
        var finishedHit = hit.Snapshot().Fork();
        Check(NativeCommandQueue.Read(finishedHit).Select(id => finishedHit.Entities[id].Fields["command"].AsText()).SequenceEqual(new[] { "Defend", "CurHp", "DamagePopup", "DamageTextWire" }) &&
            finishedHit.Entities[2].Fields["test/afterHit"].AsReferences().SequenceEqual(new long[] { 6 }), "Resumed hit preserves local-popup/wire ordering and owns its end-of-frame BUFF check");
        return checks;
    }
}
