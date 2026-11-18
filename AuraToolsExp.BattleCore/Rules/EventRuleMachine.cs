using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Owns event cursors and callback VMs in one serializable, branch-local continuation.</summary>
public sealed partial class EventRuleMachine
{
    private sealed class Work
    { internal int Depth; internal long Body, Task, Completion; internal bool Nested, ReturnsRoot; internal RuleMachine Machine = null!; }
    private BattleSnapshot world;
    private OrderedEventKernel kernel;
    private readonly IReadOnlyDictionary<string, RuleProgram> programs;
    private readonly RuleProgramSet programSet;
    private readonly KeyValuePair<string, RulePrimitive>[] primitives;
    private readonly List<Work> work = new();
    private readonly string bundle;
    private long nextFrame = 2;
    private RuleAdvanceResult? stopped;
    public StateValue? ReturnValue { get; private set; }
    public long RootTask { get; private set; }
    private const string Header = "aura.event-machine.v2/";
    private const string LegacyHeader = "aura.event-machine.v1/";
    private const string Roots = "rule/event-roots";
    private EventRuleMachine(BattleSnapshot state, OrderedEventKernel kernel, IEnumerable<RuleProgram> programs, IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives)
    {
        world = state; this.kernel = kernel; programSet = RuleProgramSet.Freeze(programs); this.programs = programSet.ById; this.primitives = primitives?.ToArray() ?? Array.Empty<KeyValuePair<string, RulePrimitive>>();
        nextFrame = NativeCoroutineState.MinimumFrameIdentity(state.Fork());
        if (programSet.LegacyEvents)
            throw new NotSupportedException("Legacy event registration must be re-exported as RuleProgram v4 before scheduled execution.");
        var ids = new HashSet<long>(state.Entities.Select(e => e.Id));
        if (kernel.ReferencedEntities.Any(id => !ids.Contains(id))) throw new InvalidOperationException("Event state references an absent entity.");
        // Registry body identities may be supplied before their listener records
        // are materialized. Reserve them before a callback allocates heap objects.
        var reserved = state.Fork();
        CilHeap.ReserveThrough(reserved, kernel.BodyIdentities.DefaultIfEmpty(0).Max());
        world = reserved.Build();
        bundle = programSet.Bundle;
    }
    private static void NoSynchronousCallback(OrderedEventKernel _, RuleEventInvocation __) => throw new InvalidOperationException("Callbacks belong to the saved rule stack.");
    public static EventRuleMachine StartProgram(BattleSnapshot source, EventRegistryState registry, IEnumerable<RuleProgram> programs, string entry, long owner,
        IReadOnlyList<StateValue> arguments, IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives = null)
    {
        if (source.Frames.Count != 0) throw new InvalidOperationException("A pending continuation must be restored.");
        NativeCoroutineState.RequireIdleActivation(source.Fork());
        var kernel = OrderedEventKernel.Restore(registry, NoSynchronousCallback, 1);
        var machine = new EventRuleMachine(source, kernel, programs, primitives);
        var root = RuleMachine.Start(machine.world, machine.programSet, entry, owner, arguments, "event-program:" + entry, machine.primitives, machine.nextFrame);
        machine.nextFrame = root.NextFrameIdentity; machine.work.Add(new Work { Depth = 0, Machine = root, ReturnsRoot = true }); return machine;
    }
    public static EventRuleMachine Start(BattleSnapshot source, EventRegistryState registry, IEnumerable<RuleProgram> programs, string eventName,
        RuleEventPayload? payload = null, long targetOwner = 0, IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives = null)
    {
        if (source.Frames.Count != 0) throw new InvalidOperationException("A pending continuation must be restored, not replaced.");
        NativeCoroutineState.RequireIdleActivation(source.Fork());
        var state = source.Fork(); state.Boundary = DecisionBoundary.PostAction;
        if (payload != null)
        {
            var id = payload.Identity != 0 ? payload.Identity : EventPayloadState.Allocate(state, payload);
            var stored = EventPayloadState.Read(state, id);
            payload = new RuleEventPayload(stored.Type, stored.AssignableTypes, Array.Empty<KeyValuePair<string, StateValue>>(), id);
        }
        var seen = new HashSet<long>();
        registry = new EventRegistryState(registry.Groups.Select(g => new EventGroupState(g.Name, g.Slots.Select(o => o == null ? null : new EventOwnerState(o.Owner, o.Executing, o.Bodies.Select(b => {
            var id = b.Definition.Id;
            if (!seen.Add(id)) throw new NotSupportedException("Aliased event bodies require an explicit native adapter.");
            if (!state.Entities.TryGetValue(id, out var entity) || entity.Kind != EntityKind.Listener) id = CilHeap.Next(state);
            return new EventBodyState(new RuleEventBody(id, b.Definition.Program, b.Definition.Disposal, b.Definition.ArgumentType, b.Definition.Locals), b.Disposed);
        }))), g.FreeSlotsTopFirst)), registry.ScriptEffects, registry.DestroyedOwners);
        var kernel = OrderedEventKernel.Restore(registry, NoSynchronousCallback, 1); kernel.Begin(eventName, payload, targetOwner);
        return new EventRuleMachine(state.Build(), kernel, programs, primitives);
    }
    public SelectionPrompt? PendingChoice => work.Count == 0 ? null : work[work.Count - 1].Machine.PendingChoice;
    public IReadOnlyList<string> Faults => kernel.Faults;
    public EventRegistryState Registry => kernel.CaptureState();
    public IReadOnlyList<NativeCoroutineChoice> CoroutineChoices => NativeCoroutineState.Choices(world.Fork());
    public void Resume(long prompt, SelectionEndReason reason, IEnumerable<long> selected)
    {
        if (stopped != null || work.Count == 0) throw new InvalidOperationException("No event choice can be resumed.");
        work[work.Count - 1].Machine.Resume(prompt, reason, selected);
    }
    public EventRuleMachine Fork() => kernel.DispatchDepth == 0 && work.Count == 0 && stopped == null ? new EventRuleMachine(world, kernel.Fork(NoSynchronousCallback), programSet, primitives) { nextFrame = nextFrame, ReturnValue = ReturnValue, RootTask = RootTask } : Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(Snapshot())), programSet, primitives);
    private void Adopt(RuleMachine machine)
    {
        var snapshot = machine.CopyWorld(); snapshot.Frames.Clear(); snapshot.Boundary = DecisionBoundary.PostAction;
        nextFrame = Math.Max(nextFrame, machine.NextFrameIdentity);
        if (NativeCoroutineState.Registered(snapshot).Count != 0) NativeCoroutineState.ReserveFrames(snapshot, nextFrame);
        world = snapshot.Build();
    }
    private void HoldReferences()
    {
        var state = world.Fork(); var control = state.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
        var frames = work.SelectMany(w => w.Machine.CaptureFrames()).ToArray();
        var ids = frames.SelectMany(f => f.Locals.Values.Concat(f.CommittedEffects.Values)).SelectMany(v => v.Kind == StateValueKind.EntityReference ? new[] { v.AsReference() } : v.Kind == StateValueKind.ReferenceList ? v.AsReferences() : Array.Empty<long>())
            .Concat(frames.Select(f => f.OwnerId)).Concat(kernel.ReferencedEntities).Concat(work.SelectMany(w => new[] { w.Task, w.Completion })).Concat(new[] { RootTask }).Where(id => id != 0).Distinct();
        state.Entities[control.Id] = control.WithField(Roots, StateValue.References(ids)); world = state.Build();
    }
    private void ReleaseReferences()
    {
        var state = world.Fork(); var control = state.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
        state.Entities[control.Id] = new StateEntity(control.Id, control.Kind, control.Definition, control.OwnerId, control.Lifetime, control.Fields.Where(p => p.Key != Roots)); world = state.Build();
    }
    private RuleProgram Program(string key) => programs.Values.SingleOrDefault(p => p.ContinuationKey == key) ?? throw new NotSupportedException("Event body is not bound to frozen program content: " + key);
    // EventCenter permits plain object keys. Such a key owns a registry entry,
    // not a gameplay entity. The kernel retains that identity; the VM uses the
    // battle as its execution lifetime owner and passes actual receivers explicitly.
    private long CallbackFrameOwner(long owner) => world.Entities.Any(e => e.Id == owner) ? owner : world.Entities.Single(e => e.Kind == EntityKind.Battle).Id;
    private void ConfigureNativeOwner(SnapshotBuilder state, long owner)
    {
        if (!state.Entities.TryGetValue(owner, out var executor) || executor.Definition != "native:ScriptExecutor") return;
        var self = executor.Fields["Self"].AsReference();
        kernel.ConfigureOwner(owner, self == 0 ? null : state.Entities[executor.Fields["config"].AsReference()].Fields["definitionId"].AsText() + "_OnTriggerEffect" + state.Entities[self].Fields["unit/InstanceId"].AsText());
    }
    private void StartCallback(RuleEventInvocation invocation)
    {
        var state = world.Fork(); var payload = invocation.Payload?.Identity ?? 0;
        RuleProgram program; IReadOnlyList<StateValue> arguments;
        if (invocation.Body.Locals.TryGetValue("callback", out var reference))
        {
            var bound = CilHeap.Resolve(state, reference.AsReference(), programs); program = bound.Program;
            if (bound.Arity > 1 || bound.Arity == 1 && payload == 0) throw new NotSupportedException("Event delegate payload signature is unbound.");
            arguments = bound.Arguments(bound.Arity == 0 ? Array.Empty<StateValue>() : new[] { StateValue.Reference(payload) });
        }
        else
        {
            program = Program(invocation.Body.Program);
            arguments = program.Parameters.Select(p => p == "payload" ? StateValue.Reference(payload) : invocation.Body.Locals.TryGetValue(p, out var value) ? value : throw new NotSupportedException("Missing event argument: " + p)).ToArray();
        }
        world = state.Build();
        var machine = RuleMachine.Start(world, programSet, program.Id, CallbackFrameOwner(invocation.Owner), arguments, "event:" + invocation.Event, primitives, nextFrame);
        nextFrame = machine.NextFrameIdentity;
        work.Add(new Work { Depth = kernel.DispatchDepth, Body = invocation.Body.Id, Machine = machine });
    }
    private void Request(Work current)
    {
        var request = current.Machine.PendingEvent!; var a = request.Arguments;
        if (RequestTask(current, request)) return;
        if(request.Operation.StartsWith("native-add-payload/",StringComparison.Ordinal)||request.Operation.StartsWith("native-add-temp-payload/",StringComparison.Ordinal))
        {
            var native=world.Fork();var type=request.Operation.Substring(request.Operation.IndexOf('/')+1);var disposal=request.Operation.StartsWith("native-add-temp-",StringComparison.Ordinal)?1:2;
            NativeCilEvents.Register(native,a,disposal,(name,owner,callback,way)=>{var bound=CilHeap.Resolve(native,callback,programs);kernel.Add(name,owner,new RuleEventBody(CilHeap.Next(native),bound.Program.ContinuationKey,way,type,new Dictionary<string,StateValue>{["callback"]=StateValue.Reference(callback)}));ConfigureNativeOwner(native,owner);},true);
            world=native.Build();current.Machine.ReplaceWorld(world,nextFrame);current.Machine.CompleteEvent();return;
        }
        void Count(int n) { if (a.Count != n) throw new InvalidOperationException("Invalid event scheduler request arity."); }
        switch (request.Operation)
        {
            case "call":
                if (a.Count == 0) throw new InvalidOperationException("Scheduled call lacks a program.");
                current.Machine.ReplaceWorld(world, nextFrame); current.Machine.ContinueEventWithProgram(a[0].AsText(), a.Skip(1).ToArray());
                nextFrame = Math.Max(nextFrame, current.Machine.NextFrameIdentity); return;
            case "native-add": case "native-add-temporary": case "native-add-hurt": case "native-add-temp-hurt": case "native-add-action": case "native-add-temp-action":
                var nativeState = world.Fork();
                if (a.Count == 3 && a[2].AsReference() != 0) _ = CilHeap.Resolve(nativeState, a[2].AsReference(), programs);
                var typedHurt = request.Operation.EndsWith("hurt", StringComparison.Ordinal); var typedAction=request.Operation.EndsWith("action",StringComparison.Ordinal);
                NativeCilEvents.Register(nativeState, a, request.Operation == "native-add" || request.Operation == "native-add-hurt" || request.Operation=="native-add-action" ? 2 : 1, (name, owner, callback, disposal) => {
                    var callable = CilHeap.Resolve(nativeState, callback, programs);
                    kernel.Add(name, owner, new RuleEventBody(CilHeap.Next(nativeState), callable.Program.ContinuationKey, disposal, typedHurt ? "HurtData" : typedAction ? "ActionData" : null, new Dictionary<string, StateValue> { ["callback"] = StateValue.Reference(callback) }));
                    ConfigureNativeOwner(nativeState, owner);
                }, typedHurt||typedAction); world = nativeState.Build(); break;
            case "emit":
                Count(3); var payload = a[2].AsReference() == 0 ? null : EventPayloadState.Read(world.Fork(), a[2].AsReference());
                kernel.Begin(a[0].AsText(), payload, a[1].AsReference()); current.Nested = true; return;
            case "add":
                Count(4); var state = world.Fork(); var bound = CilHeap.Resolve(state, a[2].AsReference(), programs);
                if (bound.Arity != 0) throw new NotSupportedException("Use add-typed for a payload callback.");
                kernel.Add(a[0].AsText(), a[1].AsReference(), new RuleEventBody(CilHeap.Next(state), bound.Program.ContinuationKey, a[3].AsInt32(),
                    locals: new Dictionary<string, StateValue> { ["callback"] = a[2] })); ConfigureNativeOwner(state, a[1].AsReference()); world = state.Build(); break;
            case "native-add-global":
                Count(3);
                var global = world.Fork();
                var callbackId = a[1].AsReference();
                var eventOwner = a[2].AsReference();
                var globalCallback = CilHeap.Resolve(global, callbackId, programs);
                if (globalCallback.Arity != 0 || !global.Entities.ContainsKey(eventOwner))
                    throw new NotSupportedException("The native global event needs a concrete owner and a parameterless callback.");
                kernel.Add(a[0].AsText(), eventOwner, new RuleEventBody(CilHeap.Next(global), globalCallback.Program.ContinuationKey, 0,
                    locals: new Dictionary<string, StateValue> { ["callback"] = a[1] }));
                ConfigureNativeOwner(global, eventOwner);
                world = global.Build();
                break;
            case "add-typed":
                Count(5); var typedState = world.Fork(); var typed = CilHeap.Resolve(typedState, a[2].AsReference(), programs);
                if (typed.Arity != 1) throw new NotSupportedException("Typed event callback must take one payload.");
                kernel.Add(a[0].AsText(), a[1].AsReference(), new RuleEventBody(CilHeap.Next(typedState), typed.Program.ContinuationKey, a[3].AsInt32(), a[4].AsText(), new Dictionary<string, StateValue> { ["callback"] = a[2] })); ConfigureNativeOwner(typedState, a[1].AsReference()); world = typedState.Build(); break;
            case "remove": Count(2); kernel.Remove(a[0].AsText(), a[1].AsReference()); break;
            case "clear-owner": Count(1); kernel.ClearOwner(a[0].AsReference()); break;
            case "clear-native-owner": Count(1); kernel.ClearOwner(a[0].AsInt64()); break;
            case "clear-disposal": Count(1); kernel.ClearDisposal(a[0].AsInt32()); break;
            default: throw new NotSupportedException("Unbound event operation: " + request.Operation);
        }
        current.Machine.ReplaceWorld(world, nextFrame); current.Machine.CompleteEvent();
    }
    public RuleAdvanceResult Advance(int budget, Func<bool>? deadlineExpired = null)
    {
        if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget));
        if (stopped != null) return stopped;
        var used = 0;
        try
        {
            while (kernel.DispatchDepth != 0 || work.Count != 0)
            {
                if (used >= budget || deadlineExpired?.Invoke() == true) return new RuleAdvanceResult(RuleAdvanceKind.BudgetIncomplete, used);
                var current = work.LastOrDefault();
                if (current != null && current.Depth == kernel.DispatchDepth)
                {
                    if (current.Nested) { current.Machine.ReplaceWorld(world, nextFrame); current.Machine.CompleteEvent(); current.Nested = false; }
                    if (current.Machine.PendingEvent != null) { HoldReferences(); Request(current); used++; continue; }
                    HoldReferences(); if (!current.Machine.IsStopped) current.Machine.ReplaceWorld(world, nextFrame);
                    var result = current.Machine.Advance(budget - used, deadlineExpired); used += result.Instructions; Adopt(current.Machine);
                    if (result.Kind == RuleAdvanceKind.Completed)
                    {
                        if (current.Task != 0) { CompleteTask(current, NativeTaskStatus.Succeeded, current.Machine.ReturnValue); continue; }
                        if (current.Body != 0) kernel.CompleteInvocation(current.Body);
                        else if (current.ReturnsRoot) ReturnValue = current.Machine.ReturnValue;
                        work.RemoveAt(work.Count - 1); continue;
                    }
                    if (current.Task != 0 && result.Kind == RuleAdvanceKind.AwaitingSelection)
                    { SuspendTask(current, true); continue; }
                    if (current.Task != 0 && result.Kind == RuleAdvanceKind.Faulted && result.NativeFault)
                    { CompleteTask(current, result.FaultType == typeof(OperationCanceledException).FullName ? NativeTaskStatus.Cancelled : NativeTaskStatus.Faulted, null, result.FaultType, result.Detail, result.Cancellation); continue; }
                    if (current.Body != 0 && result.Kind == RuleAdvanceKind.Faulted && (result.NativeFault || RuleMachine.IsNativeFault(result.FaultType)))
                    { kernel.CompleteInvocation(current.Body, result.FaultType + ":" + result.Detail); work.RemoveAt(work.Count - 1); continue; }
                    if (result.Kind == RuleAdvanceKind.AwaitingEvent) continue;
                    if (result.Kind == RuleAdvanceKind.Unsupported || result.Kind == RuleAdvanceKind.Faulted) stopped = result;
                    return new RuleAdvanceResult(result.Kind, used, result.Detail, result.FaultType, result.NativeFault, result.Cancellation);
                }
                var progress = kernel.AdvanceDispatch(1); used++;
                if (progress == EventDispatchProgress.AwaitingCallback) StartCallback(kernel.PendingInvocation!);
            }
            if (work.Count != 0) throw new InvalidOperationException("Event callbacks outlived dispatch ownership.");
            ReleaseReferences(); var completed = world.Fork(); CapturedEventRegistry.WriteRegistry(completed, kernel.CaptureState(), kernel.KnownGroups); world = completed.Build();
            return new RuleAdvanceResult(RuleAdvanceKind.Completed, used);
        }
        catch (RuleBudgetExceededException) { return new RuleAdvanceResult(RuleAdvanceKind.BudgetIncomplete, used); }
        catch (NotSupportedException error) { return stopped = new RuleAdvanceResult(RuleAdvanceKind.Unsupported, used, error.Message); }
        catch (Exception error) { return stopped = new RuleAdvanceResult(RuleAdvanceKind.Faulted, used, error.Message, error.GetType().FullName ?? error.GetType().Name); }
    }
    public BattleSnapshot Snapshot()
    {
        var state = world.Fork(); state.Frames.Clear();
        if (kernel.DispatchDepth == 0 && work.Count == 0 && stopped == null) return state.Build();
        var metadata = new Dictionary<string, StateValue> { ["nextFrame"] = StateValue.Int64(nextFrame), ["workCount"] = StateValue.Int32(work.Count), ["rootTask"] = StateValue.Reference(RootTask) };
        if (ReturnValue != null) metadata["return"] = ReturnValue;
        var bytes = kernel.CaptureContinuation(); var chunks = (bytes.Length + 24575) / 24576; metadata["chunks"] = StateValue.Int32(chunks);
        for (var i = 0; i < chunks; i++) metadata["chunk/" + i] = StateValue.Text(Convert.ToBase64String(bytes, i * 24576, Math.Min(24576, bytes.Length - i * 24576)));
        if (stopped != null) { metadata["halt"] = StateValue.Symbol(stopped.Kind.ToString()); metadata["detail"] = StateValue.Text(stopped.Detail); metadata["faultType"] = StateValue.Text(stopped.FaultType); metadata["nativeFault"] = StateValue.Boolean(stopped.NativeFault); metadata["cancellation"] = StateValue.Reference(stopped.Cancellation); }
        var frames = new List<ContinuationFrame>();
        for (var i = 0; i < work.Count; i++)
        {
            var item = work[i]; var saved = item.Machine.CaptureFrames();
            metadata["work/" + i + "/depth"] = StateValue.Int32(item.Depth); metadata["work/" + i + "/body"] = StateValue.Int64(item.Body);
            metadata["work/" + i + "/nested"] = StateValue.Boolean(item.Nested); metadata["work/" + i + "/count"] = StateValue.Int32(saved.Count); frames.AddRange(saved);
            metadata["work/" + i + "/task"] = StateValue.Reference(item.Task); metadata["work/" + i + "/completion"] = StateValue.Reference(item.Completion);
            metadata["work/" + i + "/returnsRoot"] = StateValue.Boolean(item.ReturnsRoot);
        }
        var root = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle).Id;
        state.Frames.Add(new ContinuationFrame(1, Header + bundle, 0, root, "event-dispatch", metadata, new Dictionary<string, StateValue>())); state.Frames.AddRange(frames);
        state.Boundary = PendingChoice == null ? DecisionBoundary.PostAction : DecisionBoundary.Selection; return state.Build();
    }
    public static EventRuleMachine Restore(BattleSnapshot source, IEnumerable<RuleProgram> programs, IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives = null)
    {
        if (source.Frames.Count == 0 || source.Frames[0].Id != 1 || !source.Frames[0].Program.StartsWith(Header, StringComparison.Ordinal) && !source.Frames[0].Program.StartsWith(LegacyHeader, StringComparison.Ordinal)) throw new InvalidOperationException("No event machine continuation.");
        var header = source.Frames[0]; var m = header.Locals; var count = m["chunks"].AsInt32();
        var legacy = header.Program.StartsWith(LegacyHeader, StringComparison.Ordinal);
        if (count <= 0 || count > 683) throw new InvalidOperationException("Invalid event continuation chunks.");
        var bytes = Enumerable.Range(0, count).SelectMany(i => Convert.FromBase64String(m["chunk/" + i].AsText())).ToArray();
        var state = source.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.PostAction;
        var machine = new EventRuleMachine(state.Build(), OrderedEventKernel.RestoreContinuation(bytes, NoSynchronousCallback), programs, primitives) { nextFrame = m["nextFrame"].AsInt64() };
        if (header.Program != (legacy ? LegacyHeader : Header) + machine.bundle) throw new InvalidOperationException("Frozen event program bundle changed.");
        machine.RootTask = m.TryGetValue("rootTask", out var rootTask) ? rootTask.AsReference() : 0;
        machine.ReturnValue = m.TryGetValue("return", out var returned) ? returned : null;
        var works = m["workCount"].AsInt32(); if (works < 0 || works > 64) throw new InvalidOperationException("Event callback depth exceeded.");
        var offset = 1;
        for (var i = 0; i < works; i++)
        {
            var length = m["work/" + i + "/count"].AsInt32(); if (length <= 0 || offset + length > source.Frames.Count) throw new InvalidOperationException("Invalid callback frame segment.");
            var callbackState = state.Build().Fork(); callbackState.Frames.AddRange(source.Frames.Skip(offset).Take(length));
            callbackState.Boundary = callbackState.Frames.Any(f => f.Prompt != null) ? DecisionBoundary.Selection : DecisionBoundary.PostAction;
            machine.work.Add(new Work { Depth = m["work/" + i + "/depth"].AsInt32(), Body = m["work/" + i + "/body"].AsInt64(), Nested = m["work/" + i + "/nested"].AsBoolean(),
                Task = legacy ? 0 : m["work/" + i + "/task"].AsReference(), Completion = legacy ? 0 : m["work/" + i + "/completion"].AsReference(),
                ReturnsRoot = legacy ? i == 0 && m["work/" + i + "/depth"].AsInt32() == 0 : m["work/" + i + "/returnsRoot"].AsBoolean(),
                Machine = RuleMachine.Restore(callbackState.Build(), machine.programSet, machine.primitives) }); offset += length;
        }
        if (offset != source.Frames.Count || machine.nextFrame == long.MaxValue || machine.nextFrame <= source.Frames.Max(f => Math.Max(f.Id, f.Prompt?.Id ?? 0)) || machine.work.Any(w => w.Depth < 0 || w.Depth > machine.kernel.DispatchDepth) ||
            !machine.work.Select(w => w.Depth).SequenceEqual(machine.work.Select(w => w.Depth).OrderBy(x => x))) throw new InvalidOperationException("Invalid event callback ownership.");
        foreach (var item in machine.work)
        {
            if (item.Task != 0 || item.Completion != 0) { machine.ValidateTaskWork(item); continue; }
            if (item.Body == 0)
            { if (item.Depth != 0 || !item.ReturnsRoot || item != machine.work[0] || item.Nested && item.Machine.PendingEvent?.Operation != "emit") throw new InvalidOperationException("Invalid root program continuation."); continue; }
            var invocation = machine.kernel.WaitingAt(item.Depth);
            if (invocation == null || invocation.Body.Id != item.Body || item.Machine.Snapshot().Frames[0].OwnerId != machine.CallbackFrameOwner(invocation.Owner) ||
                item.ReturnsRoot || item.Nested && item.Machine.PendingEvent?.Operation != "emit")
                throw new InvalidOperationException("Callback continuation does not own the pending invocation.");
        }
        machine.ValidateWorkStack();
        if (m.TryGetValue("halt", out var halt))
        {
            if (!Enum.TryParse<RuleAdvanceKind>(halt.AsText(), out var kind) || kind != RuleAdvanceKind.Unsupported && kind != RuleAdvanceKind.Faulted) throw new InvalidOperationException("Invalid event halt.");
            machine.stopped = new RuleAdvanceResult(kind, 0, m["detail"].AsText(), m["faultType"].AsText(), m.TryGetValue("nativeFault", out var nativeFault) && nativeFault.AsBoolean(), m.TryGetValue("cancellation", out var cancellation) ? cancellation.AsReference() : 0);
        }
        return machine;
    }
}

public static class EventPayloadState
{
    public static long Allocate(SnapshotBuilder state, RuleEventPayload payload)
    {
        var fields = payload.Fields.ToDictionary(p => "field/" + p.Key, p => p.Value, StringComparer.Ordinal);
        fields["type"] = StateValue.Text(payload.Type); fields["typeCount"] = StateValue.Int32(payload.AssignableTypes.Count);
        for (var i = 0; i < payload.AssignableTypes.Count; i++) fields["type/" + i] = StateValue.Text(payload.AssignableTypes[i]);
        var id = CilHeap.Next(state); state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "aura:event-payload/v1", 0, StateLifetime.Continuation, fields); return id;
    }
    public static RuleEventPayload Read(SnapshotBuilder state, long id)
    {
        var entity = state.Entities[id]; if (entity.Definition != "aura:event-payload/v1") throw new NotSupportedException("Unbound event payload representation.");
        var count = entity.Fields["typeCount"].AsInt32(); if (count <= 0 || count > 256) throw new InvalidOperationException("Invalid event payload type inventory.");
        return new RuleEventPayload(entity.Fields["type"].AsText(), Enumerable.Range(0, count).Select(i => entity.Fields["type/" + i].AsText()),
            entity.Fields.Where(p => p.Key.StartsWith("field/", StringComparison.Ordinal)).Select(p => new KeyValuePair<string, StateValue>(p.Key.Substring(6), p.Value)), id);
    }
}
