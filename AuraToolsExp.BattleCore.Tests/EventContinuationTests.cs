using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using System.Text.Json.Nodes;

internal static class EventContinuationTests
{
    internal static int Run(BattleSnapshot input)
    {
        var checks = 0;
        void Check(bool condition, string reason) { if (!condition) throw new InvalidOperationException(reason); checks++; }
        var kernel = new OrderedEventKernel((_, _) => throw new InvalidOperationException("Unexpected synchronous callback"), 1);
        kernel.Add("event", 5, new RuleEventBody(1, "remove-and-replace", 0)); kernel.Add("event", 5, new RuleEventBody(2, "detached-tail", 0));
        kernel.Add("event", 6, new RuleEventBody(3, "later", 0)); kernel.Begin("event");
        var log = new List<string>(); var changed = false;
        while (kernel.DispatchDepth > 0)
        {
            var progress = kernel.AdvanceDispatch(1);
            kernel = OrderedEventKernel.RestoreContinuation(kernel.CaptureContinuation(), (_, _) => throw new InvalidOperationException());
            if (progress != EventDispatchProgress.AwaitingCallback) continue;
            var invocation = kernel.PendingInvocation!; log.Add(invocation.Body.Program);
            if (!changed)
            {
                changed = true; kernel.Remove("event", 5); kernel.Add("event", 5, new RuleEventBody(4, "replacement", 0));
                kernel = OrderedEventKernel.RestoreContinuation(kernel.CaptureContinuation(), (_, _) => throw new InvalidOperationException());
            }
            kernel.CompleteInvocation(invocation.Body.Id);
        }
        Check(log.SequenceEqual(new[] { "remove-and-replace", "detached-tail", "later" }), "A removed entry retains its original live callback list across restoration");
        Check(kernel.BodyOrder("event", 5).SequenceEqual(new long[] { 4 }), "The replacement is a different entry and is not overwritten by old-entry cleanup");
        var malformed = JsonNode.Parse(kernel.CaptureContinuation())!;
        malformed["entries"]![0]!["executing"] = true;
        var rejected = false; try { OrderedEventKernel.RestoreContinuation(System.Text.Encoding.UTF8.GetBytes(malformed.ToJsonString()), (_, _) => { }); } catch (System.IO.InvalidDataException) { rejected = true; }
        Check(rejected, "An executing entry without a dispatch owner cannot be restored");

        var state = input.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        var ids = state.Zones.First(z => z.Kind == CardZoneKind.Draw).Cards.Take(2).ToArray();
        var node = state.Entities[5].WithField("event/value", StateValue.Int32(0)); state.Entities[5] = node;
        RuleInstruction C(string name, StateValue value) => new(RuleCode.Constant, name, value: value);
        RuleInstruction AddValue(int increment) => new(RuleCode.Constant, "delta", value: StateValue.Int32(increment));
        var outer = new RuleProgram("event:outer", new[] { "self" }, new[] {
            C("nested", StateValue.Text("nested")), C("target", StateValue.Reference(0)), C("none", StateValue.Reference(0)),
            new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "nested", "target", "none" }),
            C("choices", StateValue.References(ids)), new RuleInstruction(RuleCode.Choice, input: "choices", canCancel: true),
            new RuleInstruction(RuleCode.SelectionCancelled, "cancelled"), new RuleInstruction(RuleCode.WriteField, input: "self", other: "cancelled", key: "event/cancelled"),
            new RuleInstruction(RuleCode.Return) });
        var child = new RuleProgram("event:child", new[] { "self" }, new[] {
            C("parent", StateValue.Text("outer")), C("target", StateValue.Reference(0)), C("none", StateValue.Reference(0)),
            new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "parent", "target", "none" }),
            new RuleInstruction(RuleCode.ReadField, "old", "self", key: "event/value"), AddValue(7), new RuleInstruction(RuleCode.AddInt32, "next", "old", "delta"),
            new RuleInstruction(RuleCode.WriteField, input: "self", other: "next", key: "event/value"), new RuleInstruction(RuleCode.Return) });
        var tail = new RuleProgram("event:tail", new[] { "self" }, new[] { new RuleInstruction(RuleCode.ReadField, "old", "self", key: "event/value"), AddValue(2),
            new RuleInstruction(RuleCode.AddInt32, "next", "old", "delta"), new RuleInstruction(RuleCode.WriteField, input: "self", other: "next", key: "event/value"), new RuleInstruction(RuleCode.Return) });
        EventBodyState Body(long id, RuleProgram program, int disposal = 0) => new(new RuleEventBody(id, program.ContinuationKey, disposal, locals: new Dictionary<string, StateValue> { ["self"] = StateValue.Reference(5) }), false);
        var registry = new EventRegistryState(new[] {
            new EventGroupState("outer", new[] { new EventOwnerState(5, false, new[] { Body(1, outer, 1), Body(2, tail) }) }, Array.Empty<int>()),
            new EventGroupState("nested", new[] { new EventOwnerState(5, false, new[] { Body(3, child) }) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var programs = new[] { outer, child, tail }.Select(p => RuleProgramJson.Decode(RuleProgramJson.Encode(p))).ToArray();
        var machine = EventRuleMachine.Start(state.Build(), registry, programs, "outer"); var pauses = 0;
        while (true)
        {
            var result = machine.Advance(1); if (result.Kind == RuleAdvanceKind.AwaitingSelection) break;
            Check(result.Kind == RuleAdvanceKind.BudgetIncomplete, result.Kind + ":" + result.Detail);
            machine = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(machine.Snapshot())), programs);
            if (++pauses > 500) throw new InvalidOperationException("Nested event did not reach the choice.");
        }
        Check(machine.Snapshot().Entities.Single(e => e.Id == 5).Fields["event/value"].AsInt32() == 7, "Nested self-emission is guarded; the child effect executes exactly once before selection");
        foreach (var cancel in new[] { false, true })
        {
            var branch = machine.Fork(); branch.Resume(branch.PendingChoice!.Id, cancel ? SelectionEndReason.UserCancelled : SelectionEndReason.Confirmed, cancel ? Array.Empty<long>() : new[] { ids[1] });
            var progress = branch.Advance(1000);
            Check(progress.Kind == RuleAdvanceKind.Completed, progress.Detail);
            var result = branch.Snapshot(); var player = result.Entities.Single(e => e.Id == 5);
            Check(result.Frames.Count == 0 && player.Fields["event/value"].AsInt32() == 9 && player.Fields["event/cancelled"].AsBoolean() == cancel,
                "Selection resumes its event owner tail without replaying nested effects");
            Check(CapturedEventRegistry.ReadGroup(result.Fork(), "outer").Slots.Single()!.Bodies.Count == 1, "OnTrigger disposal is persisted into the battle registry");
        }
        Check(machine.PendingChoice != null && state.Entities[5].Fields["event/value"].AsInt32() == 0, "Event search branches preserve the original choice and source");
        var altered = new RuleProgram(tail.Id, tail.Parameters, new[] { new RuleInstruction(RuleCode.Return) }); rejected = false;
        try { EventRuleMachine.Restore(machine.Snapshot(), new[] { outer, child, altered }); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "Changing a not-yet-invoked callback also invalidates the frozen event bundle");
        var forged = machine.Snapshot().Fork(); var savedHeader = forged.Frames[0]; var forgedLocals = savedHeader.Locals.ToDictionary(p => p.Key, p => p.Value);
        forgedLocals["work/0/body"] = StateValue.Int64(forgedLocals["work/0/body"].AsInt64() + 100);
        forged.Frames[0] = new ContinuationFrame(savedHeader.Id, savedHeader.Program, savedHeader.Instruction, savedHeader.OwnerId, savedHeader.ParentActionId, forgedLocals, savedHeader.CommittedEffects);
        rejected = false; try { EventRuleMachine.Restore(forged.Build(), programs); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "A callback frame cannot claim a different pending event body after restore");
        EventRuleMachine Finish(EventRuleMachine current, RuleProgram[] definitions, RuleAdvanceKind expectedKind)
        {
            for (var i = 0; i < 500; i++)
            {
                var result = current.Advance(1);
                if (result.Kind != RuleAdvanceKind.BudgetIncomplete) { Check(result.Kind == expectedKind, result.Kind + ":" + result.Detail); return current; }
                current = EventRuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(current.Snapshot())), definitions);
            }
            throw new InvalidOperationException("Event continuation did not drain.");
        }
        var fault = new RuleProgram("event:fault", new[] { "self" }, new[] { C("one", StateValue.Int32(1)), C("zero", StateValue.Int32(0)),
            new RuleInstruction(RuleCode.WriteField, input: "self", other: "one", key: "event/value"),
            new RuleInstruction(RuleCode.Scalar, "bad", key: "i4.div", arguments: new[] { "one", "zero" }), new RuleInstruction(RuleCode.Return) });
        var faultRegistry = new EventRegistryState(new[] { new EventGroupState("fault", new[] {
            new EventOwnerState(5, false, new[] { Body(1, fault, 1), Body(2, tail) }), new EventOwnerState(6, false, new[] { Body(3, tail) }) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var faulted = Finish(EventRuleMachine.Start(state.Build(), faultRegistry, new[] { fault, tail }, "fault"), new[] { fault, tail }, RuleAdvanceKind.Completed);
        Check(faulted.Faults.Count == 1 && faulted.Snapshot().Entities.Single(e => e.Id == 5).Fields["event/value"].AsInt32() == 3,
            "A native callback fault keeps its prefix, skips that owner's tail, and continues later owners");
        Check(faulted.Registry.Groups.Single().Slots[0]!.Bodies.Count == 2 && !faulted.Registry.Groups.Single().Slots[0]!.Bodies[0].Disposed,
            "A throwing OnTrigger callback has not reached its disposal statement");
        var unknown = new RuleProgram("event:unknown", new[] { "self" }, new[] { new RuleInstruction(RuleCode.Unsupported, key: "missing-rule"), new RuleInstruction(RuleCode.Return) });
        var unknownRegistry = new EventRegistryState(new[] { new EventGroupState("unknown", new[] { new EventOwnerState(5, false, new[] { Body(1, unknown), Body(2, tail) }) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var unsupported = Finish(EventRuleMachine.Start(state.Build(), unknownRegistry, new[] { unknown, tail }, "unknown"), new[] { unknown, tail }, RuleAdvanceKind.Unsupported);
        Check(EventRuleMachine.Restore(unsupported.Snapshot(), new[] { unknown, tail }).Advance(100).Kind == RuleAdvanceKind.Unsupported && unsupported.Faults.Count == 0,
            "Missing rules are not swallowed as native callback exceptions, including after restore");
        var payloadWrite = new RuleProgram("event:payload-write", new[] { "self", "payload" }, new[] { C("value", StateValue.Int32(42)),
            new RuleInstruction(RuleCode.WriteField, input: "payload", other: "value", key: "field/value"), new RuleInstruction(RuleCode.Return) });
        var payloadRead = new RuleProgram("event:payload-read", new[] { "self", "payload" }, new[] { new RuleInstruction(RuleCode.ReadField, "value", "payload", key: "field/value"),
            new RuleInstruction(RuleCode.WriteField, input: "self", other: "value", key: "event/value"), new RuleInstruction(RuleCode.Return) });
        var payloadRegistry = new EventRegistryState(new[] { new EventGroupState("payload", new[] { new EventOwnerState(5, false, new[] { Body(1, payloadWrite), Body(2, payloadRead) }) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>());
        var payloadMachine = Finish(EventRuleMachine.Start(state.Build(), payloadRegistry, new[] { payloadWrite, payloadRead }, "payload",
            new RuleEventPayload("data", Array.Empty<string>(), new Dictionary<string, StateValue> { ["value"] = StateValue.Int32(3) })), new[] { payloadWrite, payloadRead }, RuleAdvanceKind.Completed);
        Check(payloadMachine.Snapshot().Entities.Single(e => e.Id == 5).Fields["event/value"].AsInt32() == 42 && payloadMachine.Snapshot().Entities.Count(e => e.Definition == "aura:event-payload/v1") == 1,
            "All callbacks share the same mutable payload object through serialization");
        var rootState = state.Build().Fork(); var storedTail = CilHeap.CreateDelegate(rootState, tail, 5, 0);
        var rootProgram = new RuleProgram("event:root-program", Array.Empty<string>(), new[] {
            C("name", StateValue.Text("root-event")), C("owner", StateValue.Reference(5)), C("callback", StateValue.Reference(storedTail)), C("disposal", StateValue.Int32(1)), C("none", StateValue.Reference(0)),
            new RuleInstruction(RuleCode.Event, key: "add", arguments: new[] { "name", "owner", "callback", "disposal" }),
            new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "name", "none", "none" }), new RuleInstruction(RuleCode.Return) });
        var rootDefinitions = new[] { rootProgram, tail };
        var rootMachine = Finish(EventRuleMachine.StartProgram(rootState.Build(), new EventRegistryState(Array.Empty<EventGroupState>(), Array.Empty<KeyValuePair<long, string>>(), Array.Empty<long>()),
            rootDefinitions, rootProgram.Id, 5, Array.Empty<StateValue>()), rootDefinitions, RuleAdvanceKind.Completed);
        Check(rootMachine.Snapshot().Entities.Single(e => e.Id == 5).Fields["event/value"].AsInt32() == 2 && rootMachine.Registry.Groups.Single().Slots.Single()!.Bodies.Count == 0,
            "A root program can register and trigger callbacks through the same durable scheduler");
        return checks;
    }
}
