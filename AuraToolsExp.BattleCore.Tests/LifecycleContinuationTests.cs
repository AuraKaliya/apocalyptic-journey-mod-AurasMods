using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class LifecycleContinuationTests
{
    private sealed class Host : INativeLifecycleHost
    {
        internal SnapshotBuilder State = null!;
        public NativeDamageType DamageType(string name) => throw new NotSupportedException();
        public void Enqueue(string name, long owner, IReadOnlyDictionary<string, StateValue> fields) => NativeCommandQueue.Enqueue(State, name, owner, fields);
        public void Emit(string name, string type, IReadOnlyDictionary<string, StateValue> fields) => throw new InvalidOperationException("Lifecycle callbacks must use saved programs.");
        public void RolePropertyChanged(string name) => throw new InvalidOperationException();
        public void Resurrect(long owner, int percent) => throw new InvalidOperationException("No synchronous resurrection.");
        public void CheckAllBuff(long owner, string way) => throw new InvalidOperationException();
        public void ScheduleAfterHit(long owner) => throw new InvalidOperationException();
        public void UpdateStatus(long owner) { }
        public void PresentLifecycle(string phase, long owner) { if (State.Entities[owner].Fields["unit/isFightPlayer"].AsBoolean()) throw new NotSupportedException("This test only models enemy presentation."); }
        public string FinalDeathProgram(long owner) => throw new InvalidOperationException("BeforeDead should grant a life before terminal resolution.");
        public void RecordResurrection(long owner) => throw new InvalidOperationException("Enemy resurrection has no player achievement.");
        public RuleProgram ScheduledProgram(string id) => NativeLifecyclePrograms.All.Single(p => p.Id == id);
        public void PublishStatus(long owner, NativeStatusRecord record)
        {
            if (State.Entities[owner].Fields["status/_NetEnqueue"].AsBoolean() || State.Entities[owner].Fields["status/IsApplyingAuthoritativeStatus"].AsBoolean()) throw new InvalidOperationException("Publish must follow the saved finally scope.");
            State.Entities[2] = State.Entities[2].WithField("test/publishedHp", StateValue.Int32(record.Current)).WithField("test/version", StateValue.Int32(record.Version));
        }
    }
    internal static int Run()
    {
        var checks = 0; void Check(bool pass, string why) { if (!pass) throw new InvalidOperationException(why); checks++; }
        var s = VitalRuleTests.CreateSnapshot().Fork();
        s.Entities[2] = s.Entities[2].WithField("fight/present", StateValue.Boolean(true)).WithField("transport/sender", StateValue.Text("p")).WithField("authoritativeStatus/e", StateValue.Reference(100));
        s.Entities[100] = new StateEntity(100, EntityKind.StateBlock, "native:CommandRecord", 2, StateLifetime.Battle, new Dictionary<string, StateValue> {
            ["type"] = StateValue.Text("StatusDataTransfer"), ["StatusDataTransfer/InstanceId"] = StateValue.Text("e"), ["StatusDataTransfer/maxHp"] = StateValue.Int32(1), ["StatusDataTransfer/curHp"] = StateValue.Int32(-5),
            ["StatusDataTransfer/defend"] = StateValue.Int32(0), ["StatusDataTransfer/state"] = StateValue.Int64(0), ["StatusDataTransfer/Version"] = StateValue.Int32(7) });
        var beforeDead = new RuleProgram("test:before-dead-choice", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Constant, "candidates", value: StateValue.References(new long[] { 6 })), new RuleInstruction(RuleCode.Choice, input: "candidates"),
            new RuleInstruction(RuleCode.Constant, "life", value: StateValue.Float32(1)), new RuleInstruction(RuleCode.WriteField, input: "owner", other: "life", key: "status/dynamic/liveCount"), new RuleInstruction(RuleCode.Return) });
        var resurrection = new RuleProgram("test:resurrection-choice", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Constant, "candidates", value: StateValue.References(new long[] { 6 })), new RuleInstruction(RuleCode.Choice, input: "candidates"), new RuleInstruction(RuleCode.Return) });
        var runner=NativePlayerLoop.Create(s,2,"Update");var pool=NativeTaskPool.Create(s,2,"Delay:Scaled",64);
        var programs = NativeLifecyclePrograms.All.Concat(NativeAsyncPrograms.All).Concat(NativeBattleFlowPrograms.All).Concat(NativeVitalPrograms.All).Concat(NativeRoleWatchers.Programs).Concat(new[] { beforeDead, resurrection }).ToArray();
        var primitives = NativeLifecycleRuntime.Bind(state => new Host { State = state }).Concat(NativeVitalRuntime.Bind(state => new Host { State = state })).Concat(NativeAsyncPrograms.Bind(id=>programs.Single(program=>program.Id==id))).Concat(new Dictionary<string,RulePrimitive>{
            ["native.flow.deferred-parameters"]=(state,a)=>{var id=checked(state.Entities.Keys.Max()+1);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,"test:deferred",a[0].AsReference(),StateLifetime.Continuation,new Dictionary<string,StateValue>{["owner"]=a[0],["program"]=a[1],["seconds"]=a[2],["unscaled"]=a[3]});return StateValue.Reference(id);},
            ["native.flow.delay-mode"]=(state,a)=>{if(a[2].AsBoolean())throw new NotSupportedException("Fixture uses scaled delay");var promise=NativePromiseLifetime.RentDelay(state,a[0].AsReference(),pool,NativeDelayKind.Scaled,0,a[1].AsFloat32());NativePlayerLoop.Add(state,runner,promise);return StateValue.Reference(promise);}
        }).ToArray();
        var registry = new EventRegistryState(new[] { ("BeforeDeade", beforeDead), ("Resurrectione", resurrection) }.Select((item, i) => new EventGroupState(item.Item1,
            new[] { new EventOwnerState(6, false, new[] { new EventBodyState(new RuleEventBody(500 + i, item.Item2.ContinuationKey, 0, locals: new Dictionary<string, StateValue> { ["owner"] = StateValue.Reference(6) }), false) }) }, Array.Empty<int>())), Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        EventRuleMachine Drain(EventRuleMachine machine, RuleAdvanceKind expected)
        {
            for (var i = 0; i < 2000; i++)
            {
                var progress = machine.Advance(1);
                if (progress.Kind != RuleAdvanceKind.BudgetIncomplete) { Check(progress.Kind == expected, progress.Kind + ":" + progress.Detail); return machine; }
                machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs, primitives);
            }
            throw new InvalidOperationException("Lifecycle continuation failed to reach its fence.");
        }
        var machine = Drain(EventRuleMachine.StartProgram(s.Build(), registry, programs, NativeLifecyclePrograms.Prefix + "resolve", 6, new[] { StateValue.Reference(6) }, primitives), RuleAdvanceKind.AwaitingSelection);
        var paused = machine.Snapshot().Fork();
        Check(paused.Entities[6].Fields["status/_NetEnqueue"].AsBoolean() && paused.Entities[6].Fields["status/IsApplyingAuthoritativeStatus"].AsBoolean() && paused.Entities[6].Fields["status/_state"].AsInt64() == 2, "Authoritative finally scope survives a death callback choice");
        machine.Resume(machine.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); machine = Drain(machine, RuleAdvanceKind.Completed);
        var after = machine.Snapshot().Fork();
        Check(after.Entities[2].Fields["test/publishedHp"].AsInt32() == 1 && after.Entities[2].Fields["test/version"].AsInt32() == 8, "Revival clamps to one HP AFTER division and publishes original version plus one");
        Check(after.Entities[6].Fields["status/dynamic/liveCount"].AsFloat32() == 0 && after.Entities[6].Fields["status/isResurrecting"].AsBoolean() && NativeCoroutineState.Registered(after).Count == 1, "Granted life is consumed once and owns a pending delayed finish");
        var work=NativeCoroutineState.Registered(after).Single();
        EventRuleMachine Tick(BattleSnapshot snapshot,EventRegistryState events,int frame,float delta,RuleAdvanceKind expected=RuleAdvanceKind.Completed)=>Drain(EventRuleMachine.StartProgram(snapshot,events,programs,NativeAsyncPrograms.Prefix+"runner-tick",2,new[]{StateValue.Reference(runner),StateValue.Int32(frame),StateValue.Float32(delta),StateValue.Float32(delta)},primitives),expected);
        var early=Tick(after.Build(),machine.Registry,1,.199f);
        Check(NativeCoroutineState.Choices(early.Snapshot().Fork()).Count==0&&early.Snapshot().Entities.Single(e=>e.Id==6).Fields["status/isResurrecting"].AsBoolean(),"A sampled frame before the delay cannot run the revival callback.");
        var timed=Tick(early.Snapshot(),early.Registry,2,.002f,RuleAdvanceKind.AwaitingSelection);var timedState=timed.Snapshot().Fork();
        Check(timed.PendingChoice!=null&&!timedState.Entities[6].Fields["status/isResurrecting"].AsBoolean()&&timedState.Entities[6].Fields["status/dynamic/ResurrectionSource"].AsFloat32()==1,"The delay resumes an owned callback and keeps its source until the nested choice finishes.");
        timed=EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(timed.Snapshot())),programs,primitives);timed.Resume(timed.PendingChoice!.Id,SelectionEndReason.UserCancelled,Array.Empty<long>());timed=Drain(timed,RuleAdvanceKind.Completed);
        var complete=timed.Snapshot().Fork();Check(!NativeCoroutineState.HasPending(complete)&&complete.Entities[6].Fields["status/dynamic/ResurrectionSource"].AsFloat32()==0,"Saved delayed lifecycle work drains after the complete callback chain.");
        var stateChange = Drain(EventRuleMachine.StartProgram(complete.Build(), timed.Registry, programs, NativeLifecyclePrograms.Prefix + "set-state-i4", 6,
            new[] { StateValue.Reference(6), StateValue.Int32(1) }, primitives), RuleAdvanceKind.Completed);
        var changed = stateChange.Snapshot().Fork();
        Check(changed.Entities[6].Fields["status/_state"].AsInt64() == 1 && changed.Entities[NativeCommandQueue.Read(changed).Last()].Fields["channel"].AsText() == "origin-ignored-action" && changed.Entities[NativeCommandQueue.Read(changed).Last()].Fields["reliable"].AsBoolean(), "Native enum setters retain i4 CIL input and issue State as a reliable action command");
        var count = NativeCommandQueue.Read(changed).Count;
        var same = Drain(EventRuleMachine.StartProgram(changed.Build(), stateChange.Registry, programs, NativeLifecyclePrograms.Prefix + "set-state-i4", 6,
            new[] { StateValue.Reference(6), StateValue.Int32(1) }, primitives), RuleAdvanceKind.Completed).Snapshot().Fork();
        Check(NativeCommandQueue.Read(same).Count == count, "Setting the same native state does not repeat its command");
        return checks;
    }
}
