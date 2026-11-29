using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public enum RuleAdvanceKind { Completed, AwaitingSelection, BudgetIncomplete, Unsupported, Faulted, AwaitingEvent }
public sealed class RuleEventRequest
{
    internal RuleEventRequest(string operation, IReadOnlyList<StateValue> arguments) { Operation = operation; Arguments = Array.AsReadOnly(arguments.ToArray()); }
    public string Operation { get; }
    public IReadOnlyList<StateValue> Arguments { get; }
}
public sealed class RuleAdvanceResult
{
    internal RuleAdvanceResult(RuleAdvanceKind kind, int instructions, string detail = "", string faultType = "", bool nativeFault = false, long cancellation = 0)
    { Kind = kind; Instructions = instructions; Detail = detail; FaultType = faultType; NativeFault = nativeFault; Cancellation = cancellation; }
    public RuleAdvanceKind Kind { get; }
    public int Instructions { get; }
    public string Detail { get; }
    public string FaultType { get; }
    public bool NativeFault { get; }
    public long Cancellation { get; }
}

// Registered primitives must be pure: mutate only the supplied branch and return immutable values.
// Native objects, I/O and closures with external mutable state are not permitted.
public delegate StateValue? RulePrimitive(SnapshotBuilder branch, IReadOnlyList<StateValue> arguments);

/// <summary>Typed, bounded rule execution with content-bound continuation snapshots. Not a native coverage certificate.</summary>
public sealed class RuleMachine
{
    private sealed class Frame
    {
        internal long Id, Owner;
        internal RuleProgram Program = null!;
        internal int Pc;
        internal string ReturnTo = "", Action = "";
        internal int CatchTarget = -1;
        internal string FaultOutput = "", FaultMessage = "";
        internal Dictionary<string, StateValue> Locals = new(StringComparer.Ordinal), Committed = new(StringComparer.Ordinal);
        internal SelectionPrompt? Prompt;
        internal RuleEventRequest? Event;
        internal string EventOutput = "";
        internal Frame Copy() => new() { Id = Id, Owner = Owner, Program = Program, Pc = Pc, ReturnTo = ReturnTo, Action = Action, CatchTarget = CatchTarget, FaultOutput = FaultOutput, FaultMessage = FaultMessage,
            Locals = new Dictionary<string, StateValue>(Locals, StringComparer.Ordinal), Committed = new Dictionary<string, StateValue>(Committed, StringComparer.Ordinal), Prompt = Prompt, Event = Event, EventOutput = EventOutput };
    }
    private SnapshotBuilder state;
    private readonly IReadOnlyDictionary<string, RuleProgram> programs;
    private readonly RuleProgramSet programSet;
    private readonly Dictionary<string, RulePrimitive> primitives;
    private readonly IReadOnlyDictionary<string, CilHeapLayout> layouts;
    private readonly List<Frame> stack = new();
    private long nextIdentity = 1;
    private RuleAdvanceResult? stopped;
    public StateValue? ReturnValue { get; private set; }

    private RuleMachine(BattleSnapshot source, IEnumerable<RuleProgram> programs, IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives)
    {
        using var timing = RulePerformance.Measure("vm.construct");
        state = source.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.PostAction;
        programSet = RuleProgramSet.Freeze(programs); this.programs = programSet.ById; layouts = programSet.Layouts;
        this.primitives = (primitives ?? Array.Empty<KeyValuePair<string, RulePrimitive>>()).ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
    }
    public static RuleMachine Start(BattleSnapshot source, IEnumerable<RuleProgram> programs, string entry, long owner,
        IReadOnlyList<StateValue> arguments, string actionId, IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives = null, long minimumFrameIdentity = 1)
    {
        if (source.Frames.Count != 0) throw new InvalidOperationException("A pending native continuation must be explicitly adapted or restored, not overwritten.");
        var machine = new RuleMachine(source, programs, primitives);
        if (minimumFrameIdentity <= 0 || minimumFrameIdentity == long.MaxValue) throw new ArgumentOutOfRangeException(nameof(minimumFrameIdentity));
        machine.nextIdentity = minimumFrameIdentity;
        machine.Push(entry, owner, arguments, actionId, ""); return machine;
    }
    public static RuleMachine Restore(BattleSnapshot source, IEnumerable<RuleProgram> programs,
        IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives = null)
    {
        if (source.Frames.Count == 0) throw new InvalidOperationException("There is no rule continuation to restore.");
        var machine = new RuleMachine(source, programs, primitives);
        var byKey = machine.programSet.ByContinuation;
        foreach (var saved in source.Frames)
        {
            if (!byKey.TryGetValue(saved.Program, out var program)) throw new InvalidOperationException("Continuation program content does not match: " + saved.Program);
            if (saved.Instruction < 0 || saved.Instruction >= program.Instructions.Count) throw new InvalidOperationException("Continuation instruction is invalid.");
            var locals = saved.Locals.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
            if (!locals.TryGetValue("@vmNextId", out var next) || !locals.TryGetValue("@returnTo", out var returnTo)) throw new InvalidOperationException("Continuation metadata is incomplete.");
            machine.nextIdentity = Math.Max(machine.nextIdentity, next.AsInt64());
            locals.Remove("@vmNextId"); locals.Remove("@returnTo");
            if (locals.TryGetValue("@halt", out var halt))
            {
                if (!Enum.TryParse<RuleAdvanceKind>(halt.AsText(), out var kind) || kind != RuleAdvanceKind.Unsupported && kind != RuleAdvanceKind.Faulted)
                    throw new InvalidOperationException("Invalid halted continuation.");
                var savedFaultType = locals.TryGetValue("@faultType", out var faultType) ? faultType.AsText() : "";
                machine.stopped = new RuleAdvanceResult(kind, 0, locals["@haltDetail"].AsText(), savedFaultType,
                    locals.TryGetValue("@nativeFault", out var nativeFault) ? nativeFault.AsBoolean() : IsNativeFault(savedFaultType),
                    locals.TryGetValue("@faultCancellation", out var cancellation) ? cancellation.AsReference() : 0);
                locals.Remove("@halt"); locals.Remove("@haltDetail");
                locals.Remove("@faultType");
                locals.Remove("@nativeFault");
                locals.Remove("@faultCancellation");
            }
            RuleEventRequest? request = null; var eventOutput = "";
            if (locals.TryGetValue("@event/op", out var operation))
            {
                var count = locals["@event/count"].AsInt32(); if (count < 0 || count > 256) throw new InvalidOperationException("Invalid event request arity.");
                var arguments = Enumerable.Range(0, count).Select(i => locals["@event/arg/" + i]).ToArray();
                request = new RuleEventRequest(operation.AsText(), arguments); eventOutput = locals["@event/output"].AsText();
                foreach (var key in locals.Keys.Where(k => k.StartsWith("@event/", StringComparison.Ordinal)).ToArray()) locals.Remove(key);
            }
            ValidateDeferredWrites(locals, machine.state);
            var catchTarget = -1; var faultOutput = ""; var faultMessage = "";
            if (locals.TryGetValue("@catch/target", out var guarded))
            {
                catchTarget = guarded.AsInt32(); faultOutput = locals["@catch/type"].AsText(); faultMessage = locals["@catch/message"].AsText();
                if (machine.stack.Count == 0 || catchTarget < 0 || catchTarget >= machine.stack[machine.stack.Count - 1].Program.Instructions.Count ||
                    string.IsNullOrWhiteSpace(faultOutput) || string.IsNullOrWhiteSpace(faultMessage) || faultOutput.StartsWith("@", StringComparison.Ordinal) || faultMessage.StartsWith("@", StringComparison.Ordinal))
                    throw new InvalidOperationException("Saved native fault handler is invalid.");
                var parent = machine.stack[machine.stack.Count - 1];
                var call = parent.Pc > 0 ? parent.Program.Instructions[parent.Pc - 1] : null;
                if (call == null || call.Code != RuleCode.TryCall || call.Target != catchTarget || call.Other != faultOutput || call.Value!.AsText() != faultMessage ||
                    (call.Input.Length == 0 ? call.Key : parent.Locals[call.Input].AsText()) != program.Id)
                    throw new InvalidOperationException("Saved fault handler differs from its frozen call site.");
                locals.Remove("@catch/target"); locals.Remove("@catch/type"); locals.Remove("@catch/message");
            }
            machine.stack.Add(new Frame { Id = saved.Id, Owner = saved.OwnerId, Program = program, Pc = saved.Instruction, Event = request, EventOutput = eventOutput,
                CatchTarget = catchTarget, FaultOutput = faultOutput, FaultMessage = faultMessage,
                Action = saved.ParentActionId, ReturnTo = returnTo.AsText(), Locals = locals,
                Committed = saved.CommittedEffects.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal), Prompt = saved.Prompt });
        }
        if (machine.nextIdentity == long.MaxValue || machine.nextIdentity <= source.Frames.Max(x => Math.Max(x.Id, x.Prompt?.Id ?? 0)) || machine.stack.Take(machine.stack.Count - 1).Any(x => x.Prompt != null || x.Event != null) || machine.stack.Any(x => x.Prompt != null && x.Event != null))
            throw new InvalidOperationException("Continuation identity or pending-stack order is invalid.");
        return machine;
    }
    private void Push(string programId, long owner, IReadOnlyList<StateValue> values, string actionId, string returnTo)
    {
        if (stack.Count >= 64) throw new InvalidOperationException("Rule call depth limit exceeded.");
        if (!programs.TryGetValue(programId, out var program)) throw new NotSupportedException("Missing rule program: " + programId);
        if (values.Count != program.Parameters.Count || !state.Entities.ContainsKey(owner)) throw new ArgumentException("Rule call arguments or owner are invalid.");
        var frame = new Frame { Id = nextIdentity++, Owner = owner, Program = program, Action = Require.Text(actionId, nameof(actionId)), ReturnTo = returnTo };
        for (var i = 0; i < values.Count; i++) frame.Locals.Add(program.Parameters[i], values[i]);
        stack.Add(frame);
    }
    public SelectionPrompt? PendingChoice => stack.Count == 0 ? null : stack[stack.Count - 1].Prompt;
    public RuleEventRequest? PendingEvent => stack.Count == 0 ? null : stack[stack.Count - 1].Event;
    internal long NextFrameIdentity => nextIdentity;
    internal bool IsStopped => stopped != null;
    internal void ReplaceWorld(BattleSnapshot world, long minimumFrameIdentity)
    {
        if (stopped != null || world.Frames.Count != 0 || !world.Execution.Matches(state.Execution) || world.Rules.UniverseHash != state.Rules.UniverseHash ||
            world.Rules.EncodingHash != state.Rules.EncodingHash || world.Rules.ScenarioHash != state.Rules.ScenarioHash) throw new InvalidOperationException("Invalid event world handoff.");
        state = world.Fork(); state.Boundary = DecisionBoundary.PostAction; nextIdentity = Math.Max(nextIdentity, minimumFrameIdentity);
    }
    public void CompleteEvent(StateValue? result = null)
    {
        if (stopped != null || PendingEvent == null) throw new InvalidOperationException("No event request is pending.");
        var frame = stack[stack.Count - 1];
        if (frame.EventOutput.Length != 0) frame.Locals[frame.EventOutput] = result ?? throw new InvalidOperationException("Event result is missing.");
        frame.Event = null; frame.EventOutput = "";
    }
    internal void CompleteEventFault(string type, string message, long cancellation = 0)
    {
        if (stopped != null || PendingEvent == null) throw new InvalidOperationException("No awaited operation owns this fault.");
        var frame = stack[stack.Count - 1]; frame.Event = null; frame.EventOutput = "";
        if (!UnwindNativeFault(type, message, cancellation)) stopped = new RuleAdvanceResult(RuleAdvanceKind.Faulted, 0, message, type, true, cancellation);
    }
    internal void ContinueEventWithProgram(string program, IReadOnlyList<StateValue> arguments)
    {
        if (stopped != null || PendingEvent == null) throw new InvalidOperationException("No scheduled call is pending.");
        var frame = stack[stack.Count - 1]; var output = frame.EventOutput;
        Push(program, frame.Owner, arguments, frame.Action, output);
        frame.Event = null; frame.EventOutput = "";
    }
    public BattleSnapshot Snapshot()
    {
        var snapshot = state.ValidatedFork(); snapshot.Frames.Clear();
        snapshot.Frames.AddRange(CaptureFrames());
        snapshot.Boundary = PendingChoice == null ? DecisionBoundary.PostAction : DecisionBoundary.Selection;
        return snapshot.Build();
    }
    internal SnapshotBuilder CopyWorld() => state.ValidatedFork();
    internal IReadOnlyList<ContinuationFrame> CaptureFrames()
    {
        var frames = new List<ContinuationFrame>();
        foreach (var frame in stack)
        {
            var locals = new Dictionary<string, StateValue>(frame.Locals, StringComparer.Ordinal)
            { ["@vmNextId"] = StateValue.Int64(nextIdentity), ["@returnTo"] = StateValue.Text(frame.ReturnTo) };
            if (frame.CatchTarget >= 0)
            { locals["@catch/target"] = StateValue.Int32(frame.CatchTarget); locals["@catch/type"] = StateValue.Text(frame.FaultOutput); locals["@catch/message"] = StateValue.Text(frame.FaultMessage); }
            if (frame.Event != null)
            {
                locals["@event/op"] = StateValue.Symbol(frame.Event.Operation); locals["@event/count"] = StateValue.Int32(frame.Event.Arguments.Count); locals["@event/output"] = StateValue.Text(frame.EventOutput);
                for (var i = 0; i < frame.Event.Arguments.Count; i++) locals["@event/arg/" + i] = frame.Event.Arguments[i];
            }
            if (stopped != null) { locals["@halt"] = StateValue.Symbol(stopped.Kind.ToString()); locals["@haltDetail"] = StateValue.Text(stopped.Detail); locals["@faultType"] = StateValue.Text(stopped.FaultType); locals["@nativeFault"] = StateValue.Boolean(stopped.NativeFault); locals["@faultCancellation"] = StateValue.Reference(stopped.Cancellation); }
            frames.Add(new ContinuationFrame(frame.Id, frame.Program.ContinuationKey, frame.Pc, frame.Owner, frame.Action, locals, frame.Committed, frame.Prompt));
        }
        return frames;
    }
    public RuleMachine Fork()
    {
        var copy = new RuleMachine(state.Build(), programSet, primitives) { nextIdentity = nextIdentity, stopped = stopped, ReturnValue = ReturnValue };
        copy.stack.AddRange(stack.Select(x => x.Copy())); return copy;
    }
    public void Resume(long promptId, SelectionEndReason reason, IEnumerable<long> selected)
    {
        if (stopped != null || PendingChoice == null) throw new InvalidOperationException("No resumable rule selection.");
        if (reason != SelectionEndReason.Confirmed && reason != SelectionEndReason.UserCancelled)
            throw new NotSupportedException("A callback that never ran requires an explicit rule branch, not an invented selection result.");
        var result = PendingChoice.Resolve(promptId, reason, selected);
        var frame = stack[stack.Count - 1];
        frame.Locals["@selected"] = StateValue.References(result.Selected);
        frame.Locals["@cancelled"] = StateValue.Boolean(reason == SelectionEndReason.UserCancelled);
        frame.Prompt = null;
    }
    internal void CancelPendingChoice(long cancellation)
    {
        if (stopped != null || PendingChoice == null) throw new InvalidOperationException("No pending selection owns this cancellation.");
        stack[stack.Count - 1].Prompt = null;
        var type = typeof(OperationCanceledException).FullName!; const string message = "The selection owner was destroyed.";
        if (!UnwindNativeFault(type, message, cancellation)) stopped = new RuleAdvanceResult(RuleAdvanceKind.Faulted, 0, message, type, true, cancellation);
    }
    internal void ClosePendingChoice(long prompt)
    {
        if (stopped != null || PendingChoice == null || PendingChoice.Id != prompt) throw new InvalidOperationException("The closing native window no longer owns this prompt.");
        var frame = stack[stack.Count - 1]; frame.Locals["@selected"] = StateValue.References(PendingChoice.Selected);
        frame.Locals["@cancelled"] = StateValue.Boolean(false); frame.Locals["@selectionEndReason"] = StateValue.Symbol("native-window-closed"); frame.Prompt = null;
    }
    public RuleAdvanceResult Advance(int instructionBudget, Func<bool>? deadlineExpired = null)
    {
        if (instructionBudget <= 0) throw new ArgumentOutOfRangeException(nameof(instructionBudget));
        if (stopped != null) return new RuleAdvanceResult(stopped.Kind, 0, stopped.Detail, stopped.FaultType, stopped.NativeFault, stopped.Cancellation);
        if (PendingChoice != null) return new RuleAdvanceResult(RuleAdvanceKind.AwaitingSelection, 0);
        if (PendingEvent != null) return new RuleAdvanceResult(RuleAdvanceKind.AwaitingEvent, 0);
        var executed = 0;
        while (stack.Count > 0)
        {
            if (executed >= instructionBudget || deadlineExpired?.Invoke() == true) return new RuleAdvanceResult(RuleAdvanceKind.BudgetIncomplete, executed);
            var frame = stack[stack.Count - 1]; var previousPc = frame.Pc;
            try
            {
                var instruction = frame.Program.Instructions[frame.Pc];
                frame.Pc++; executed++;
                Execute(frame, instruction);
                if (PendingChoice != null) return new RuleAdvanceResult(RuleAdvanceKind.AwaitingSelection, executed);
                if (PendingEvent != null) return new RuleAdvanceResult(RuleAdvanceKind.AwaitingEvent, executed);
            }
            catch (RuleBudgetExceededException)
            { frame.Pc = previousPc; return new RuleAdvanceResult(RuleAdvanceKind.BudgetIncomplete, executed, "Atomic primitive budget incomplete."); }
            catch (NotSupportedException error)
            { frame.Pc = previousPc; stopped = new RuleAdvanceResult(RuleAdvanceKind.Unsupported, executed, error.Message); return stopped; }
            catch (Exception error)
            {
                frame.Pc = previousPc;
                if (IsNativeFault(error.GetType().FullName ?? ""))
                {
                    try
                    {
                        if (UnwindNativeFault(NativeFaultType(error), error.Message, error is NativeRuleFaultException native ? native.Cancellation : 0)) continue;
                    }
                    catch (Exception cleanup) { stopped = new RuleAdvanceResult(cleanup is NotSupportedException ? RuleAdvanceKind.Unsupported : RuleAdvanceKind.Faulted, executed, "Scope cleanup: " + cleanup.Message, cleanup.GetType().FullName ?? cleanup.GetType().Name); return stopped; }
                }
                stopped = new RuleAdvanceResult(RuleAdvanceKind.Faulted, executed, error.Message, NativeFaultType(error), IsNativeFault(error.GetType().FullName ?? ""), error is NativeRuleFaultException cancelled ? cancelled.Cancellation : 0); return stopped;
            }
        }
        return new RuleAdvanceResult(RuleAdvanceKind.Completed, executed);
    }
    // Only native faults unwind gameplay scopes. Unsupported bindings and interrupted budgets
    // preserve the pending scope so an incomplete simulation cannot masquerade as native cleanup.
    internal static bool IsNativeFault(string type) => type == typeof(NullReferenceException).FullName || type == typeof(DivideByZeroException).FullName ||
        type == typeof(OverflowException).FullName || type == typeof(FormatException).FullName || type == typeof(ArgumentNullException).FullName ||
        type == typeof(ArgumentOutOfRangeException).FullName || type == typeof(IndexOutOfRangeException).FullName || type == typeof(KeyNotFoundException).FullName || type == typeof(OperationCanceledException).FullName || type == typeof(NativeRuleFaultException).FullName;
    private static string NativeFaultType(Exception error) => error is NativeRuleFaultException native && native.NativeExceptionType != null ? native.NativeExceptionType : error.GetType().FullName ?? error.GetType().Name;
    private bool UnwindNativeFault(string type, string message, long cancellation = 0)
    {
        var handler = stack.FindLastIndex(active => active.CatchTarget >= 0);
        for (var i = stack.Count - 1; i >= Math.Max(0, handler); i--) CompleteDeferredWrites(stack[i]);
        if (handler < 0) return false;
        var guarded = stack[handler]; stack.RemoveRange(handler, stack.Count - handler);
        var caller = stack[stack.Count - 1]; caller.Pc = guarded.CatchTarget;
        caller.Locals[guarded.FaultOutput] = StateValue.Text(type); caller.Locals[guarded.FaultMessage] = StateValue.Text(message);
        caller.Locals["@caughtCancellation"] = StateValue.Reference(cancellation);
        return true;
    }
    private static void ValidateDeferredWrites(Dictionary<string, StateValue> locals, SnapshotBuilder state)
    {
        var count = locals.TryGetValue("@finally/count", out var value) ? value.AsInt32() : 0;
        if (count < 0 || count > 64)
            throw new InvalidOperationException("Invalid deferred field-write inventory.");
        var expected = count == 0 && value == null ? 0 : 1;
        for (var i = 0; i < count; i++)
        {
            var prefix = "@finally/" + i + "/";
            if (locals.TryGetValue(prefix + "invoke", out var invocation))
            {
                var argc = locals[prefix + "argc"].AsInt32();
                if (string.IsNullOrWhiteSpace(invocation.AsText()) || argc < 0 || argc > 8) throw new InvalidOperationException("Invalid deferred atomic invocation.");
                for (var j = 0; j < argc; j++) if (!locals.ContainsKey(prefix + "arg/" + j)) throw new InvalidOperationException("Incomplete deferred argument inventory.");
                expected += 2 + argc; continue;
            }
            var id = locals[prefix + "entity"].AsReference(); var key = locals[prefix + "key"].AsText(); expected += 3;
            if (id == 0 || string.IsNullOrWhiteSpace(key) || !state.Entities.ContainsKey(id) || !locals.ContainsKey(prefix + "value"))
                throw new InvalidOperationException("Invalid deferred field-write target.");
        }
        if (locals.Keys.Count(k => k.StartsWith("@finally/", StringComparison.Ordinal)) != expected) throw new InvalidOperationException("Unexpected deferred scope metadata.");
    }
    private void CompleteDeferredWrites(Frame frame)
    {
        var count = frame.Locals.TryGetValue("@finally/count", out var value) ? value.AsInt32() : 0;
        for (var i = count - 1; i >= 0; i--)
        {
            var prefix = "@finally/" + i + "/";
            if (frame.Locals.TryGetValue(prefix + "invoke", out var invocation))
            {
                if (!primitives.TryGetValue(invocation.AsText(), out var primitive)) throw new NotSupportedException("Unbound deferred atomic cleanup.");
                var argc = frame.Locals[prefix + "argc"].AsInt32(); var branch = state.ValidatedFork();
                primitive(branch, Enumerable.Range(0, argc).Select(j => frame.Locals[prefix + "arg/" + j]).ToArray());
                if (branch.Frames.Count != 0 || !branch.Execution.Matches(state.Execution) || branch.Rules.UniverseHash != state.Rules.UniverseHash ||
                    branch.Rules.EncodingHash != state.Rules.EncodingHash || branch.Rules.ScenarioHash != state.Rules.ScenarioHash || branch.Boundary != state.Boundary)
                    throw new InvalidOperationException("Deferred cleanup rewrote interpreter identity.");
                branch.Validate(); state = branch;
            }
            else
            {
            var id = frame.Locals[prefix + "entity"].AsReference();
            state.Entities[id] = state.Entities[id].WithField(frame.Locals[prefix + "key"].AsText(), frame.Locals[prefix + "value"]);
            }
            // Removing each completed cleanup makes repeated fault observation idempotent.
            foreach (var key in frame.Locals.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray()) frame.Locals.Remove(key);
            frame.Locals["@finally/count"] = StateValue.Int32(i);
        }
        foreach (var key in frame.Locals.Keys.Where(k => k.StartsWith("@finally/", StringComparison.Ordinal)).ToArray()) frame.Locals.Remove(key);
    }
    private void Execute(Frame frame, RuleInstruction instruction)
    {
        StateValue Local(string name) => frame.Locals.TryGetValue(name, out var value) ? value : throw new InvalidOperationException("Missing rule local: " + name);
        void Store(StateValue value)
        {
            if (string.IsNullOrWhiteSpace(instruction.Output)) throw new InvalidOperationException("Instruction output is missing.");
            if (frame.Locals.Count >= 1024 && !frame.Locals.ContainsKey(instruction.Output)) throw new InvalidOperationException("Rule local limit exceeded.");
            frame.Locals[instruction.Output] = value;
        }
        StateEntity Entity() => state.Entities[Local(instruction.Input).AsReference()];
        switch (instruction.Code)
        {
            case RuleCode.DeferInvoke:
                if (!primitives.ContainsKey(instruction.Key)) throw new NotSupportedException("Unknown deferred primitive: " + instruction.Key);
                if (instruction.Arguments.Count > 8) throw new InvalidOperationException("Deferred argument limit exceeded.");
                var deferredArguments = instruction.Arguments.Select(Local).ToArray();
                var invokeCount = frame.Locals.TryGetValue("@finally/count", out var invokeCountValue) ? invokeCountValue.AsInt32() : 0;
                if (invokeCount >= 64) throw new InvalidOperationException("Deferred write limit exceeded.");
                var invokePrefix = "@finally/" + invokeCount + "/";
                frame.Locals[invokePrefix + "invoke"] = StateValue.Text(instruction.Key); frame.Locals[invokePrefix + "argc"] = StateValue.Int32(deferredArguments.Length);
                for (var i = 0; i < deferredArguments.Length; i++) frame.Locals[invokePrefix + "arg/" + i] = deferredArguments[i];
                frame.Locals["@finally/count"] = StateValue.Int32(invokeCount + 1); break;
            case RuleCode.DeferFieldWrite:
                var deferredId = Local(instruction.Input).AsReference();
                if (!state.Entities.ContainsKey(deferredId) || string.IsNullOrWhiteSpace(instruction.Key)) throw new InvalidOperationException("Invalid deferred write target.");
                var deferredValue = Local(instruction.Other);
                var deferredCount = frame.Locals.TryGetValue("@finally/count", out var countValue) ? countValue.AsInt32() : 0;
                if (deferredCount >= 64) throw new InvalidOperationException("Deferred write limit exceeded.");
                var deferredPrefix = "@finally/" + deferredCount + "/";
                frame.Locals[deferredPrefix + "entity"] = StateValue.Reference(deferredId); frame.Locals[deferredPrefix + "key"] = StateValue.Text(instruction.Key);
                frame.Locals[deferredPrefix + "value"] = deferredValue; frame.Locals["@finally/count"] = StateValue.Int32(deferredCount + 1); break;
            case RuleCode.Event:
                if (instruction.Arguments.Count > 256) throw new InvalidOperationException("Event argument limit exceeded.");
                frame.Event = new RuleEventRequest(instruction.Key, instruction.Arguments.Select(Local).ToArray()); frame.EventOutput = instruction.Output; break;
            case RuleCode.Constant: Store(instruction.Value!); break;
            case RuleCode.Copy: Store(Local(instruction.Input)); break;
            case RuleCode.Scalar: Store(CilScalar.Evaluate(instruction.Key, instruction.Arguments.Select(Local).ToArray())); break;
            case RuleCode.HeapNew: Store(StateValue.Reference(CilHeap.Allocate(state, layouts[instruction.Value!.AsText()]))); break;
            case RuleCode.HeapRead: Store(CilHeap.Read(state, Local(instruction.Arguments[0]).AsReference(), layouts[instruction.Value!.AsText()], instruction.Key)); break;
            case RuleCode.HeapWrite: CilHeap.Write(state, Local(instruction.Arguments[0]).AsReference(), layouts[instruction.Value!.AsText()], instruction.Key, Local(instruction.Arguments[1])); break;
            case RuleCode.BindDelegate:
                if (!programs.TryGetValue(instruction.Key, out var callback)) throw new NotSupportedException("Missing delegate program: " + instruction.Key);
                var delegateId = CilHeap.CreateDelegate(state, callback, Local(instruction.Arguments[0]).AsReference(), instruction.Minimum);
                if (instruction.Value != null) state.Entities[delegateId] = state.Entities[delegateId].WithField("delegateType", instruction.Value);
                Store(StateValue.Reference(delegateId)); break;
            case RuleCode.CallDelegate:
                var callable = CilHeap.Resolve(state, Local(instruction.Arguments[0]).AsReference(), programs);
                Push(callable.Program.Id, frame.Owner, callable.Arguments(instruction.Arguments.Skip(1).Select(Local).ToArray()), frame.Action, instruction.Output); break;
            case RuleCode.ReadField: Store(Entity().Fields[instruction.Key]); break;
            case RuleCode.ReadFieldOr:
                Store(Entity().Fields.TryGetValue(instruction.Key, out var optional) ? optional : instruction.Value ?? throw new InvalidOperationException("An explicit missing-field default is required.")); break;
            case RuleCode.WriteField:
                var entity = Entity(); state.Entities[entity.Id] = entity.WithField(instruction.Key, Local(instruction.Other)); break;
            case RuleCode.AddInt32: Store(StateValue.Int32(unchecked(Local(instruction.Input).AsInt32() + Local(instruction.Other).AsInt32()))); break;
            case RuleCode.SubtractInt32: Store(StateValue.Int32(unchecked(Local(instruction.Input).AsInt32() - Local(instruction.Other).AsInt32()))); break;
            case RuleCode.Equal: Store(StateValue.Boolean(Equal(Local(instruction.Input), Local(instruction.Other)))); break;
            case RuleCode.ReadZone:
                Store(StateValue.References(state.Zones.Single(x => x.OwnerId == Local(instruction.Input).AsReference() && x.Kind == instruction.Zone).Cards)); break;
            case RuleCode.WriteZone:
                var owner = Local(instruction.Input).AsReference();
                var index = state.Zones.FindIndex(x => x.OwnerId == owner && x.Kind == instruction.Zone);
                if (index < 0) throw new InvalidOperationException("Rule zone does not exist.");
                state.Zones[index] = new CardZone(owner, instruction.Zone, Local(instruction.Other).AsReferences()); break;
            case RuleCode.CountReferences: Store(StateValue.Int32(Local(instruction.Input).AsReferences().Count)); break;
            case RuleCode.Jump: frame.Pc = instruction.Target; break;
            case RuleCode.Branch: if (Local(instruction.Input).AsBoolean()) frame.Pc = instruction.Target; break;
            case RuleCode.Call: Push(instruction.Key, frame.Owner, instruction.Arguments.Select(Local).ToArray(), frame.Action, instruction.Output); break;
            case RuleCode.TryCall:
                Push(instruction.Input.Length == 0 ? instruction.Key : Local(instruction.Input).AsText(), frame.Owner, instruction.Arguments.Select(Local).ToArray(), frame.Action, instruction.Output);
                var guardedFrame = stack[stack.Count - 1]; guardedFrame.CatchTarget = instruction.Target;
                guardedFrame.FaultOutput = instruction.Other; guardedFrame.FaultMessage = instruction.Value!.AsText(); break;
            case RuleCode.StaticRead: Store(CilStaticCells.Read(state, instruction.Value!.AsText())); break;
            case RuleCode.StaticWrite: CilStaticCells.Write(state, instruction.Value!.AsText(), Local(instruction.Arguments[0])); break;
            case RuleCode.Choice:
                var maximum = instruction.Other.Length == 0 ? instruction.Maximum : Local(instruction.Other).AsInt32();
                var minimum = instruction.Key.Length == 0 ? instruction.Minimum : Local(instruction.Key).AsInt32();
                frame.Prompt = new SelectionPrompt(nextIdentity++, Local(instruction.Input).AsReferences(), minimum, maximum, instruction.Ordered, instruction.CanCancel); break;
            case RuleCode.SelectionValues: Store(Local("@selected")); break;
            case RuleCode.SelectionCancelled: Store(Local("@cancelled")); break;
            case RuleCode.RecordCommitted: frame.Committed[Require.Text(instruction.Key, "ledger key")] = Local(instruction.Input); break;
            case RuleCode.Invoke:
                using (RulePerformance.Measure("vm.atomic-invoke"))
                {
                if (!primitives.TryGetValue(instruction.Key, out var primitive)) throw new NotSupportedException("Unknown rule primitive: " + instruction.Key);
                var branch = state.ValidatedFork();
                var control = branch.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
                var held = stack.SelectMany(f => f.Locals.Values.Concat(f.Committed.Values)).SelectMany(v => v.Kind == StateValueKind.EntityReference ? new[] { v.AsReference() } : v.Kind == StateValueKind.ReferenceList ? v.AsReferences() : Array.Empty<long>())
                    .Concat(stack.Select(f => f.Owner)).Where(id => id != 0).Distinct();
                branch.Entities[control.Id] = control.WithField("rule/vm-roots", StateValue.References(held));
                var result = primitive(branch, instruction.Arguments.Select(Local).ToArray());
                control = branch.Entities[control.Id];
                branch.Entities[control.Id] = new StateEntity(control.Id, control.Kind, control.Definition, control.OwnerId, control.Lifetime, control.Fields.Where(p => p.Key != "rule/vm-roots"));
                if (branch.Frames.Count != 0 || !branch.Execution.Matches(state.Execution) || branch.Rules.UniverseHash != state.Rules.UniverseHash ||
                    branch.Rules.EncodingHash != state.Rules.EncodingHash || branch.Rules.ScenarioHash != state.Rules.ScenarioHash || branch.Boundary != state.Boundary)
                    throw new InvalidOperationException("A primitive cannot rewrite rule identity, execution identity or interpreter frames.");
                branch.Validate(); // Validate all changed edges before committing the atomic primitive.
                if (instruction.Output.Length > 0) Store(result ?? throw new InvalidOperationException("Primitive did not return its required result."));
                state = branch;
                }
                break;
            case RuleCode.Return:
                var returned = instruction.Input.Length == 0 ? null : Local(instruction.Input);
                if (stack.Count > 1 && frame.ReturnTo.Length > 0 && returned == null)
                    throw new InvalidOperationException("Called program did not return a value.");
                CompleteDeferredWrites(frame); stack.RemoveAt(stack.Count - 1);
                if (stack.Count == 0) ReturnValue = returned;
                else if (frame.ReturnTo.Length > 0) stack[stack.Count - 1].Locals[frame.ReturnTo] = returned ?? throw new InvalidOperationException("Called program did not return a value.");
                break;
            case RuleCode.Unsupported: throw new NotSupportedException(instruction.Key.Length > 0 ? instruction.Key : "Unadapted rule operation.");
            default: throw new NotSupportedException("Unknown instruction.");
        }
    }
    private static bool Equal(StateValue left, StateValue right)
    {
        if (left.Kind != right.Kind) throw new InvalidOperationException("Rule equality requires explicit matching types.");
        return left.Kind switch
        {
            StateValueKind.Boolean => left.AsBoolean() == right.AsBoolean(), StateValueKind.Int32 => left.AsInt32() == right.AsInt32(),
            StateValueKind.Int64 => left.AsInt64() == right.AsInt64(), StateValueKind.Float32 => left.AsFloat32() == right.AsFloat32(),StateValueKind.Float64=>left.AsFloat64()==right.AsFloat64(),
            StateValueKind.Text or StateValueKind.Symbol => left.AsText() == right.AsText(),
            StateValueKind.EntityReference => left.AsReference() == right.AsReference(),
            StateValueKind.ReferenceList => left.AsReferences().SequenceEqual(right.AsReferences()),
            _ => throw new NotSupportedException("Rule equality type is unsupported.")
        };
    }
}
