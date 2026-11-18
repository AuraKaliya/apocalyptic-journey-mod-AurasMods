using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class FifthRepairTests
{
    internal static int Run(BattleSnapshot input)
    {
        var checks = 0;
        void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); checks++; }
        void Reject<T>(Action action, string why) where T : Exception { try { action(); } catch (T) { checks++; return; } throw new InvalidOperationException(why); }
        var state = input.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        state.Entities[1] = state.Entities[1].WithField("account/runtime", StateValue.Reference(60000)).WithField("account/gain/counter", StateValue.Int32(3));
        state.Entities[60000] = Entity(60000, NativeRuntimeData.Definition, ("stateOwner", StateValue.Reference(1)), ("gain", StateValue.Reference(60001)));
        state.Entities[60001] = Entity(60001, NativeIntegerMaps.Definition, ("valueOwner", StateValue.Reference(1)), ("prefix", StateValue.Text("account/gain/")), ("comparer", StateValue.Text("ordinal")));
        var runtime = NativeRuntimeData.Bindings.ToDictionary(x => x.Key, x => x.Value); var maps = NativeIntegerMaps.Bindings.ToDictionary(x => x.Key, x => x.Value);
        var singleton = runtime["native.runtime.instance"](state, Array.Empty<StateValue>())!; var gain = runtime["native.runtime.gain"](state, new[] { singleton })!;
        Check(singleton.AsReference() != 1 && gain.AsReference() == 60001, "Runtime, role and Gain retain separate CLR identities");
        Reject<NotSupportedException>(() => runtime["native.runtime.instance"](input.Fork(), Array.Empty<StateValue>()), "Legacy diagnostic snapshots require recapture instead of inventing a singleton");
        maps["native.int-map.set"](state, new[] { gain, StateValue.Text("counter"), StateValue.Int32(8) });
        Check(state.Entities[1].Fields["account/gain/counter"].AsInt32() == 8, "Gain alias writes update the existing authoritative account store");
        state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork(); state.Entities[1] = state.Entities[1].WithField("account/gain/counter", StateValue.Int32(-999));
        Check(maps["native.int-map.get"](state, new[] { gain, StateValue.Text("counter") })!.AsInt32() == -999, "Direct account mutations remain visible to restored closures");
        Reject<NullReferenceException>(() => runtime["native.runtime.gain"](state, new[] { StateValue.Reference(0) }), "Null runtime receiver must fault");
        Check(NativeCardRequest.NormalizeId(" *card_2* ") == "card_2" && NativeCardRequest.NormalizeId(null) == null && NativeCardRequest.NormalizeId(" ** ") == "", "Card IDs preserve native null, wildcard removal and whitespace behavior");
        Check(NativeCardRequest.IdRequestTags("A  B|;C").SequenceEqual(new[] { "A", "", "B", "", "C" }), "ID creation preserves empty tag tokens");
        state.Entities[61000] = Entity(61000, "native:CardView", ("config", StateValue.Reference(100)), ("controller", StateValue.Text("CommonCardItem")), ("destroyed", StateValue.Boolean(false)));
        Check(NativeCardRequest.DataUpdateConfig(state, 61000) == 100, "DataUpdate targets the current view config");
        state.Entities[61000] = state.Entities[61000].WithField("controller", StateValue.Text("CustomOverride"));
        Reject<NotSupportedException>(() => NativeCardRequest.DataUpdateConfig(state, 61000), "Unknown virtual overrides reject before base script effects");
        state.Entities[61000] = state.Entities[61000].WithField("destroyed", StateValue.Boolean(true));
        Check(NativeCardRequest.DataUpdateConfig(state, 61000) == 0, "Destroyed view refresh remains an empty native call");

        ContinuationFrame Frame(bool throwing, bool? burning) => new(62000, NativeHandSelectionImport.CapturedProgram, 2, 5, "choice",
            burning.HasValue ? new Dictionary<string, StateValue> { ["throwing"] = StateValue.Boolean(throwing), ["burning"] = StateValue.Boolean(burning.Value) }
                : new Dictionary<string, StateValue> { ["throwing"] = StateValue.Boolean(throwing) }, new Dictionary<string, StateValue>());
        Check(NativeHandSelectionImport.Mode(Frame(true, true)) == "Burn" && NativeHandSelectionImport.Mode(Frame(true, null)) == "Throw" && NativeHandSelectionImport.Mode(Frame(false, null)) == "CardToAction", "Burn capture and legacy hand selection modes stay distinct");
        Reject<NotSupportedException>(() => NativeHandSelectionImport.Mode(Frame(false, true)), "Contradictory selection capture cannot invoke a null callback");

        // The pile is copied when each native loop starts. InitScript may change
        // later piles or suspend; the current loop must retain its original occurrences.
        foreach (var id in new long[] { 100, 101, 103 }) state.Entities[id] = state.Entities[id].WithField("vars/InstanceID", StateValue.Text("same"));
        state.Entities[102] = state.Entities[102].WithField("vars/InstanceID", StateValue.Text("different"));
        SetZone(state, CardZoneKind.Draw, new long[] { 100, 102, 101, 100 }); SetZone(state, CardZoneKind.Discard, new long[] { 101, 102 });
        SetZone(state, CardZoneKind.Hand, Array.Empty<long>()); SetZone(state, CardZoneKind.InPlay, Array.Empty<long>());
        var init = new RuleProgram("fifth:init", new[] { "card" }, new[] {
            new RuleInstruction(RuleCode.Invoke, key: "fifth:init-effect", arguments: new[] { "card" }),
            new RuleInstruction(RuleCode.Constant, "choices", value: StateValue.References(new long[] { 102 })),
            new RuleInstruction(RuleCode.Choice, input: "choices", canCancel: true), new RuleInstruction(RuleCode.Return) });
        var entry = NativeCardObjectPrograms.All.Single(p => p.Id == NativeCardObjectPrograms.Prefix + "burn-by-data");
        var primitives = new Dictionary<string, RulePrimitive> {
            ["native.flow.more"] = (_,a) => StateValue.Boolean(a[1].AsInt32() < a[0].AsReferences().Count),
            ["native.flow.at"] = (_,a) => StateValue.Reference(a[0].AsReferences()[a[1].AsInt32()]),
            ["native.card-object.burn-pile"] = (s,a) => StateValue.References(Zone(s,(CardZoneKind)a[0].AsInt32())),
            ["native.card-object.instance-equal"] = (s,a) => StateValue.Boolean(NativeCardRequest.SameInstance(s,a[0].AsReference(),a[1].AsReference())),
            ["native.skill.conversion-remove-pile"] = (s,a) => { var values=Zone(s,(CardZoneKind)a[1].AsInt32()).ToList(); values.Remove(a[0].AsReference()); SetZone(s,(CardZoneKind)a[1].AsInt32(),values); return null; },
            ["native.extension.ui-present"] = (_,_) => StateValue.Boolean(true),
            ["native.card-object.detached-burn-begin"] = (_,a) => a[0],
            ["native.action.script"] = (_,_) => StateValue.Text(init.Id),
            ["native.card-object.detached-burn-finish"] = (_,_) => null,
            ["native.card-object.matching-view"] = (_,_) => StateValue.Reference(0),
            ["fifth:init-effect"] = (s,a) => {
                var owner=s.Entities[5]; var n=owner.Fields.TryGetValue("test/init",out var old)?old.AsInt32():0;
                s.Entities[5]=owner.WithField("test/init",StateValue.Int32(n+1));
                if(n==0)SetZone(s,CardZoneKind.Draw,Zone(s,CardZoneKind.Draw).Concat(new long[]{103})); return null; }
        };
        var programs = new[] { entry, init };
        var registry = new EventRegistryState(Array.Empty<EventGroupState>(), Array.Empty<KeyValuePair<long,string>>(), Array.Empty<long>());
        var machine=EventRuleMachine.StartProgram(state.Build(),registry,programs,entry.Id,5,new[]{StateValue.Reference(60000),StateValue.Reference(100)},primitives);
        var choices=0; var complete=false;
        for(var i=0;i<500;i++)
        {
            var step=machine.Advance(1);if(step.Kind==RuleAdvanceKind.Completed){complete=true;break;}
            Check(step.Kind is RuleAdvanceKind.BudgetIncomplete or RuleAdvanceKind.AwaitingSelection,step.Detail);
            machine=EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())),programs,primitives);
            if(step.Kind==RuleAdvanceKind.AwaitingSelection){choices++;machine.Resume(machine.PendingChoice!.Id,SelectionEndReason.UserCancelled,Array.Empty<long>());}
        }
        var result=machine.Snapshot().Fork();
        Check(complete&&choices==4&&result.Entities[5].Fields["test/init"].AsInt32()==4,"Every original matching occurrence runs InitScript exactly once through nested selection restoration");
        Check(Zone(result,CardZoneKind.Draw).SequenceEqual(new long[]{102,103})&&Zone(result,CardZoneKind.Discard).SequenceEqual(new long[]{102}),"Current pile additions survive its copied iteration while the next pile sees current state");
        Check(Zone(state,CardZoneKind.Draw).SequenceEqual(new long[]{100,102,101,100}),"Burning never mutates its input snapshot");
        state.Entities[63000]=Entity(63000,NativeHandSelectionPrograms.Definition,("throwing",StateValue.Boolean(true)),("burning",StateValue.Boolean(true)));
        var apply=NativeHandSelectionPrograms.All.Single(p=>p.Id==NativeHandSelectionPrograms.Prefix+"apply");
        var burn=new RuleProgram(NativeTurnCardPrograms.Prefix+"burn",new[]{"card","force"},new[]{new RuleInstruction(RuleCode.Invoke,key:"test:burn",arguments:new[]{"card","force"}),new RuleInstruction(RuleCode.Return)});
        var selectionEffects=new Dictionary<string,RulePrimitive>{
            ["native.hand-selection.discard-order"]=(_,_)=>StateValue.References(new long[]{101,100}),
            ["native.hand-selection.burning"]=(s,a)=>s.Entities[a[0].AsReference()].Fields["burning"],
            ["native.hand-selection.finish"]=(s,_)=>{s.Entities[5]=s.Entities[5].WithField("test/finished",StateValue.Boolean(true));return null;},
            ["native.flow.more"]=primitives["native.flow.more"],["native.flow.at"]=primitives["native.flow.at"],
            ["test:burn"]=(s,a)=>{if(a[1].AsBoolean())throw new InvalidOperationException("Selection must retain the live Froze guard.");var owner=s.Entities[5];var order=owner.Fields.TryGetValue("test/burn-order",out var old)?old.AsReferences():Array.Empty<long>();s.Entities[5]=owner.WithField("test/burn-order",StateValue.References(order.Concat(new[]{a[0].AsReference()})));return null;}
        };
        var selectionPrograms=new[]{apply,burn};var selection=RuleMachine.Start(state.Build(),selectionPrograms,apply.Id,5,new[]{StateValue.Reference(63000)},"burn-selection",selectionEffects);
        for(var i=0;i<100;i++){var step=selection.Advance(1);if(step.Kind==RuleAdvanceKind.Completed)break;Check(step.Kind==RuleAdvanceKind.BudgetIncomplete,step.Detail);selection=RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(selection.Snapshot())),selectionPrograms,selectionEffects);}
        Check(selection.Snapshot().Entities.Single(e=>e.Id==5).Fields["test/burn-order"].AsReferences().SequenceEqual(new long[]{101,100}),"Burn selection routes ordered cards to burn, not discard, across every instruction boundary");
        Check(selection.Snapshot().Entities.Single(e=>e.Id==5).Fields["test/finished"].AsBoolean(),"Burn selection reaches the common selection cleanup");

        state.Entities[64000]=Entity(64000,"native:ScriptExecutor",("status",StateValue.Reference(5)));
        state.Entities[64001]=Entity(64001,"native:ScriptArguments",("0",StateValue.Text("*card_2*")));
        var add=NativeP3OperationPrograms.All.Single(p=>p.Id==NativeP3OperationPrograms.Prefix+"AddCardById-one");
        var addEffects=new Dictionary<string,RulePrimitive>{
            ["native.extension.is-player"]=(_,_)=>StateValue.Boolean(true),
            ["native.p3.add-card-id"]=(s,_)=>{s.Entities[5]=s.Entities[5].WithField("test/appended",StateValue.Boolean(true));return StateValue.Boolean(true);},
            ["native.p3.require-ui"]=(_,_)=>throw new NullReferenceException()
        };
        var addMachine=RuleMachine.Start(state.Build(),new[]{add},add.Id,5,new[]{StateValue.Reference(64000),StateValue.Reference(64001)},"add-no-ui",addEffects);
        var failed=addMachine.Advance(100);
        Check(failed.Kind==RuleAdvanceKind.Faulted&&failed.FaultType==typeof(NullReferenceException).FullName&&addMachine.Snapshot().Entities.Single(e=>e.Id==5).Fields["test/appended"].AsBoolean(),"A missing FightUI faults after the native card append instead of rolling it back or drawing anyway");
        var choiceProgram=new RuleProgram("fifth:owned-choice",Array.Empty<string>(),new[]{new RuleInstruction(RuleCode.Constant,"options",value:StateValue.References(new long[]{100,101})),new RuleInstruction(RuleCode.Choice,input:"options"),new RuleInstruction(RuleCode.Return)});
        var choicePrograms=NativeCoroutinePrograms.All.Concat(NativeAsyncPrograms.All).Append(choiceProgram).GroupBy(p=>p.Id).Select(g=>g.First()).ToArray();
        var task=EventRuleMachine.StartTask(state.Build(),registry,choicePrograms,choiceProgram.Id,5,Array.Empty<StateValue>(),StateValue.Reference(0));
        Check(task.Advance(1000).Kind==RuleAdvanceKind.Completed,"Coroutine selection detaches from the foreground operation");
        var pending=task.Snapshot().Fork();pending.Boundary=DecisionBoundary.Selection;
        var owned=SnapshotCodec.Decode(SnapshotCodec.Encode(pending.Build()));
        Check(owned.Frames.Count==0&&NativeCoroutineState.Choices(owned.Fork()).Count==1,"Selection snapshots accept a registered owned coroutine prompt without duplicating it into the foreground stack");
        var chosen=NativeCoroutineState.Choices(owned.Fork()).Single();
        var foreign=owned.Fork();foreign.Entities[chosen.Task]=foreign.Entities[chosen.Task].WithField("control",StateValue.Text("foreign"));Reject<ArgumentException>(()=>foreign.Build(),"Foreign execution cannot own this selection boundary");
        var orphan=owned.Fork();orphan.Entities[2]=orphan.Entities[2].WithField("rule/coroutines",StateValue.References(Array.Empty<long>()));Reject<ArgumentException>(()=>orphan.Build(),"An orphan prompt cannot authorize a selection boundary");
        var completed=owned.Fork();completed.Entities[chosen.Task]=completed.Entities[chosen.Task].WithField(NativeTaskCompletion.Prefix+"status",StateValue.Symbol(nameof(NativeTaskStatus.Succeeded)));Reject<ArgumentException>(()=>completed.Build(),"A completed task cannot own a pending choice");
        var wrongOwner=owned.Fork();var frameId=wrongOwner.Entities[chosen.Task].Fields["frames"].AsReferences().Last();var frameRow=wrongOwner.Entities[frameId];wrongOwner.Entities[frameId]=new StateEntity(frameId,frameRow.Kind,frameRow.Definition,5,frameRow.Lifetime,frameRow.Fields);Reject<ArgumentException>(()=>wrongOwner.Build(),"Prompt frames must belong to their registered coroutine");
        var resume=EventRuleMachine.StartProgram(owned,task.Registry,choicePrograms,NativeCoroutinePrograms.Select.Id,5,new[]{StateValue.Reference(chosen.Task),StateValue.Int64(chosen.Prompt.Id),StateValue.Int32((int)SelectionEndReason.Confirmed),StateValue.References(new long[]{100})});
        var resumed=resume.Advance(1000);Check(resumed.Kind==RuleAdvanceKind.Completed,resumed.Detail);
        Check(NativeCoroutineState.Choices(resume.Snapshot().Fork()).Count==0,"Consuming the owned prompt transitions out of the selection boundary atomically");
        return checks;
    }
    private static StateEntity Entity(long id,string definition,params (string Key,StateValue Value)[] fields) => new(id,EntityKind.StateBlock,definition,0,StateLifetime.Instance,fields.ToDictionary(p=>p.Key,p=>p.Value));
    private static IReadOnlyList<long> Zone(SnapshotBuilder state,CardZoneKind kind) => state.Zones.Single(z=>z.OwnerId==5&&z.Kind==kind).Cards;
    private static void SetZone(SnapshotBuilder state,CardZoneKind kind,IEnumerable<long> cards)
    { var index=state.Zones.FindIndex(z=>z.OwnerId==5&&z.Kind==kind);var zone=new CardZone(5,kind,cards);if(index<0)state.Zones.Add(zone);else state.Zones[index]=zone; }
}
