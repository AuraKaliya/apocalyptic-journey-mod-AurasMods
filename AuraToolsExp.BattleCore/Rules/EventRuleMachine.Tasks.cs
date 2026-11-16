using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class EventRuleMachine
{
    public static EventRuleMachine StartTask(BattleSnapshot source, EventRegistryState registry, IEnumerable<RuleProgram> programs,
        string entry, long owner, IReadOnlyList<StateValue> arguments, StateValue defaultResult,
        IEnumerable<KeyValuePair<string, RulePrimitive>>? primitives = null, bool blocksDecision = true, NativeCoroutineDomain domain = NativeCoroutineDomain.Inline)
    {
        if (source.Frames.Count != 0) throw new InvalidOperationException("Resume the active world operation before starting a coroutine.");
        NativeCoroutineState.RequireIdleActivation(source.Fork());
        var kernel = OrderedEventKernel.Restore(registry, NoSynchronousCallback, 1);
        var machine = new EventRuleMachine(source, kernel, programs, primitives);
        machine.RootTask = machine.SpawnTask(entry, owner, arguments, defaultResult, 0, blocksDecision, domain);
        machine.ReturnValue = StateValue.Reference(machine.RootTask); return machine;
    }

    private long SpawnTask(string entry, long owner, IReadOnlyList<StateValue> arguments, StateValue defaultResult, long parent, bool blocksDecision, NativeCoroutineDomain domain)
    {
        if (work.Count >= 64) throw new InvalidOperationException("Coroutine activation depth limit exceeded.");
        if (!programs.TryGetValue(entry, out var program) || program.Parameters.Count != arguments.Count)
            throw new NotSupportedException("Coroutine entry is absent or its signature changed.");
        RequireTaskProgram(NativeCoroutinePrograms.Resume);
        RequireTaskProgram(NativeAsyncPrograms.All.Single(p => p.Id == NativeAsyncPrograms.Prefix + "completion"));
        var state = world.Fork(); var task = NativeCoroutineState.Create(state, owner, program.ContinuationKey, bundle, defaultResult, parent, blocksDecision, domain);
        world = state.Build();
        var body = RuleMachine.Start(world, programSet, entry, owner, arguments, "coroutine:" + task, primitives, nextFrame);
        nextFrame = body.NextFrameIdentity;
        work.Add(new Work { Depth = kernel.DispatchDepth, Task = task, Machine = body });
        return task;
    }
    private void RequireTaskProgram(RuleProgram expected)
    {
        if (!programs.TryGetValue(expected.Id, out var program) || program.Fingerprint != expected.Fingerprint)
            throw new NotSupportedException("Frozen coroutine framework program is absent or changed: " + expected.Id);
    }
    private bool RequestTask(Work current, RuleEventRequest request)
    {
        var a = request.Arguments;
        switch (request.Operation)
        {
            case "task-spawn":
            case "task-spawn-inline":
            case "task-spawn-unity":
                if (a.Count < 4) throw new InvalidOperationException("Coroutine spawn requires entry, owner, default result and decision ownership.");
                var parent = current.Task != 0 ? current.Task : work.LastOrDefault(w => w.Task != 0)?.Task ?? 0;
                var domain = request.Operation == "task-spawn-inline" || parent == 0 ? NativeCoroutineDomain.Inline :
                    (NativeCoroutineDomain)Enum.Parse(typeof(NativeCoroutineDomain), NativeCoroutineState.Read(world.Fork(), parent).Fields["wakeDomain"].AsText());
                if (request.Operation == "task-spawn-unity") domain = NativeCoroutineDomain.Unity;
                var task = SpawnTask(a[0].AsText(), a[1].AsReference(), a.Skip(4).ToArray(), a[2], parent, a[3].AsBoolean(), domain);
                current.Machine.ReplaceWorld(world, nextFrame); current.Machine.CompleteEvent(StateValue.Reference(task));
                return true;
            case "task-await":
                if (a.Count != 2 || current.Task == 0 || current.Body != 0 || current.Nested)
                    throw new NotSupportedException("Await requires an explicit coroutine owner; synchronous event dispatch cannot be detached.");
                var source = a[0].AsReference(); var token = checked((short)a[1].AsInt32());
                var waiting = world.Fork();
                NativeTaskStatus status;
                try { status = NativeTaskCompletion.Status(waiting, source, token); }
                catch (InvalidOperationException error)
                { DeliverTaskResult(current, new NativeTaskResult(NativeTaskStatus.Faulted, StateValue.Reference(0), typeof(InvalidOperationException).FullName!, error.Message, 0)); return true; }
                if (status != NativeTaskStatus.Pending)
                {
                    var result = NativePromiseLifetime.GetResult(waiting, source, token); world = waiting.Build(); DeliverTaskResult(current, result); return true;
                }
                var awaiter = NativeCoroutineState.CreateAwaiter(waiting, current.Task, source, token);
                var callback = NativeTaskCompletion.CreateCallback(waiting, awaiter, NativeCoroutinePrograms.Resume);
                long immediate;
                try
                {
                    immediate = NativeTaskCompletion.OnCompleted(waiting, source, token, callback);
                }
                catch (InvalidOperationException error)
                {
                    waiting.Entities[current.Task] = waiting.Entities[current.Task].WithField("awaiter", StateValue.Reference(0));
                    waiting.Entities[awaiter] = waiting.Entities[awaiter].WithField("consumed", StateValue.Boolean(true));
                    world = waiting.Build();
                    DeliverTaskResult(current, new NativeTaskResult(NativeTaskStatus.Faulted, StateValue.Reference(0), typeof(InvalidOperationException).FullName!, error.Message, 0)); return true;
                }
                if (immediate != 0) throw new InvalidOperationException("A single-threaded await cannot race within one scheduler operation.");
                world = waiting.Build(); SuspendTask(current, false); return true;
            case "task-resume":
                if (a.Count != 1) throw new InvalidOperationException("Coroutine resume requires its owned awaiter.");
                ResumeTask(current, a[0].AsReference()); return true;
            case "task-dispatch-unity":
                if (a.Count != 1) throw new InvalidOperationException("Unity coroutine dispatch requires its saved awaiter.");
                ResumeTask(current, a[0].AsReference(), true); return true;
            case "task-select":
                if (a.Count != 4) throw new InvalidOperationException("Coroutine choice requires task, prompt, reason and values.");
                ResumeTaskChoice(current, a[0].AsReference(), a[1].AsInt64(), (SelectionEndReason)a[2].AsInt32(), a[3].AsReferences()); return true;
            case "task-dispatch-unity-choice":
                var choiceState=world.Fork();var choiceBody=LoadTask(choiceState,a[0].AsReference(),false);choiceBody.ReplaceWorld(choiceState.Build(),nextFrame);Adopt(choiceBody);
                current.Machine.ReplaceWorld(world,nextFrame);current.Machine.CompleteEvent();var activation=new Work{Depth=kernel.DispatchDepth,Task=a[0].AsReference(),Machine=choiceBody};work.Add(activation);
                var choiceOwner=choiceState.Entities[choiceState.Entities[a[0].AsReference()].OwnerId];var choiceToken=choiceOwner.Fields["flow/destroyToken"].AsReference();
                if(choiceToken!=0&&choiceState.Entities[choiceToken].Fields["requested"].AsBoolean())CompleteTask(activation,NativeTaskStatus.Cancelled,null,typeof(OperationCanceledException).FullName!,"The hand selection owner was destroyed.",choiceToken);
                return true;
            case "task-cancel-choice":
                if (a.Count != 2) throw new InvalidOperationException("Selection destruction requires its task and cancellation source.");
                var cancelledState = world.Fork(); var cancelledBody = LoadTask(cancelledState, a[0].AsReference(), true);
                cancelledBody.ReplaceWorld(cancelledState.Build(), nextFrame); cancelledBody.CancelPendingChoice(a[1].AsReference()); Adopt(cancelledBody);
                current.Machine.ReplaceWorld(world, nextFrame); current.Machine.CompleteEvent();
                work.Add(new Work { Depth = kernel.DispatchDepth, Task = a[0].AsReference(), Machine = cancelledBody }); return true;
            case "task-close-choice":
                if (a.Count != 2 || work.Count >= 64) throw new InvalidOperationException("Native window closure requires its task and owned prompt.");
                var closingState = world.Fork(); var closingBody = LoadTask(closingState, a[0].AsReference(), true);
                closingBody.ReplaceWorld(closingState.Build(), nextFrame); closingBody.ClosePendingChoice(a[1].AsInt64()); Adopt(closingBody);
                current.Machine.ReplaceWorld(world, nextFrame); current.Machine.CompleteEvent();
                work.Add(new Work { Depth = kernel.DispatchDepth, Task = a[0].AsReference(), Machine = closingBody }); return true;
            default: return false;
        }
    }
    private void DeliverTaskResult(Work target, NativeTaskResult result)
    {
        target.Machine.ReplaceWorld(world, nextFrame);
        if (result.Status == NativeTaskStatus.Succeeded) target.Machine.CompleteEvent(result.Value);
        else if (result.Status == NativeTaskStatus.Faulted || result.Status == NativeTaskStatus.Cancelled)
            target.Machine.CompleteEventFault(result.ErrorType, result.ErrorMessage, result.Cancellation);
        else throw new InvalidOperationException("A pending task cannot deliver a result.");
        Adopt(target.Machine);
    }
    private void SuspendTask(Work current, bool selection)
    {
        if (work.Last() != current || current.Task == 0 || current.Depth != kernel.DispatchDepth || current.Body != 0 || current.Nested)
            throw new InvalidOperationException("Coroutine suspension cannot capture another event owner's stack.");
        var saved = current.Machine.Snapshot(); var state = world.Fork();
        NativeCoroutineState.Suspend(state, current.Task, saved.Frames, selection, nextFrame);
        world = state.Build(); work.RemoveAt(work.Count - 1);
    }
    private RuleMachine LoadTask(SnapshotBuilder state, long task, bool selection)
    {
        var frames = NativeCoroutineState.ReadFrames(state, task);
        var owner = NativeCoroutineState.Read(state, task);
        if (frames[0].Program != owner.Fields["program"].AsText() || frames[0].OwnerId != owner.OwnerId)
            throw new InvalidOperationException("Suspended coroutine entry or owner changed.");
        var loaded = state.Build().Fork(); loaded.Frames.AddRange(frames);
        loaded.Boundary = selection ? DecisionBoundary.Selection : DecisionBoundary.PostAction;
        var machine = RuleMachine.Restore(loaded.Build(), programSet, primitives);
        if (machine.IsStopped) throw new InvalidOperationException("A halted rule stack is not a suspended coroutine.");
        nextFrame = Math.Max(nextFrame, machine.NextFrameIdentity);
        NativeCoroutineState.Activate(state, task, bundle, selection);
        return machine;
    }
    private void ResumeTask(Work caller, long awaiter, bool fromUnity = false)
    {
        if (work.Count >= 64) throw new InvalidOperationException("Coroutine activation depth limit exceeded.");
        var state = world.Fork(); var registration = state.Entities[awaiter];
        if (registration.Definition != NativeCoroutineState.AwaiterDefinition || registration.Fields["consumed"].AsBoolean())
            throw new InvalidOperationException("Coroutine awaiter is stale or already consumed.");
        var task = registration.OwnerId; var row = NativeCoroutineState.Read(state, task);
        if (row.Fields["awaiter"].AsReference() != awaiter || registration.Fields["taskVersion"].AsInt32() != NativeTaskCompletion.Version(state, task))
            throw new InvalidOperationException("Completion belongs to another coroutine generation.");
        var source = registration.Fields["source"].AsReference(); var token = checked((short)registration.Fields["token"].AsInt32());
        if (!fromUnity && row.Fields["wakeDomain"].AsText() == nameof(NativeCoroutineDomain.Unity))
        {
            NativeUnityCoroutineQueue.Enqueue(state, awaiter, NativePromiseLifetime.GetResult(state, source, token)); world = state.Build();
            caller.Machine.ReplaceWorld(world, nextFrame); caller.Machine.CompleteEvent(); return;
        }
        var body = LoadTask(state, task, false);
        var pending = body.PendingEvent;
        if (pending?.Operation != "task-await" || pending.Arguments.Count != 2 || pending.Arguments[0].AsReference() != source || pending.Arguments[1].AsInt32() != token)
            throw new InvalidOperationException("Saved await instruction and continuation source differ.");
        var result = fromUnity ? NativeUnityCoroutineQueue.Take(state, awaiter) : NativePromiseLifetime.GetResult(state, source, token);
        state.Entities[awaiter] = registration.WithField("consumed", StateValue.Boolean(true)); world = state.Build();
        caller.Machine.ReplaceWorld(world, nextFrame); caller.Machine.CompleteEvent();
        var activation = new Work { Depth = kernel.DispatchDepth, Task = task, Machine = body };
        DeliverTaskResult(activation, result); work.Add(activation);
    }
    private void ResumeTaskChoice(Work caller, long task, long prompt, SelectionEndReason reason, IReadOnlyList<long> selected)
    {
        if (work.Count >= 64) throw new InvalidOperationException("Coroutine activation depth limit exceeded.");
        var state = world.Fork(); var body = LoadTask(state, task, true);
        var hand=state.Entities[state.Entities[task].OwnerId].Definition==NativeHandSelectionPrograms.Definition;
        if(hand){if(reason!=SelectionEndReason.Confirmed)throw new InvalidOperationException("A hand selection closes through native confirmation or owner destruction.");NativeHandSelectionState.Confirm(state,task,body.PendingChoice!,selected);}
        body.ReplaceWorld(state.Build(), nextFrame);
        if (reason == SelectionEndReason.UserCancelled && selected.Count == 0 && state.Entities[state.Entities[task].OwnerId].Definition == NativeSkillSelection.Definition) body.ClosePendingChoice(prompt);
        else body.Resume(prompt, reason, selected);
        Adopt(body);
        if(hand){var queued=world.Fork();NativeCoroutineState.Suspend(queued,task,body.Snapshot().Frames,false,nextFrame);NativeUnityCoroutineQueue.EnqueueChoice(queued,task);world=queued.Build();caller.Machine.ReplaceWorld(world,nextFrame);caller.Machine.CompleteEvent();return;}
        caller.Machine.ReplaceWorld(world, nextFrame); caller.Machine.CompleteEvent();
        work.Add(new Work { Depth = kernel.DispatchDepth, Task = task, Machine = body });
    }
    private void CompleteTask(Work current, NativeTaskStatus status, StateValue? value, string error = "", string message = "", long cancellation = 0)
    {
        if (work.Last() != current || current.Depth != kernel.DispatchDepth || current.Body != 0 || current.Nested)
            throw new InvalidOperationException("Coroutine completion lost its execution owner.");
        var state = world.Fork(); var invocation = NativeCoroutineState.Complete(state, current.Task, status, value, error, message, cancellation);
        NativeCoroutineState.ReserveFrames(state, nextFrame); world = state.Build(); work.RemoveAt(work.Count - 1);
        if (invocation == 0) return;
        var entry = NativeAsyncPrograms.All.Single(p => p.Id == NativeAsyncPrograms.Prefix + "completion"); RequireTaskProgram(entry);
        var body = RuleMachine.Start(world, programSet, entry.Id, invocation, new[] { StateValue.Reference(invocation) }, "task-completion:" + invocation, primitives, nextFrame);
        nextFrame = body.NextFrameIdentity;
        work.Add(new Work { Depth = kernel.DispatchDepth, Completion = invocation, Machine = body });
    }
    private void ValidateTaskWork(Work item)
    {
        if (item.Body != 0 || item.ReturnsRoot || item.Task != 0 && item.Completion != 0 || item.Nested && item.Machine.PendingEvent?.Operation != "emit")
            throw new InvalidOperationException("Invalid coroutine activation ownership.");
        var frame = item.Machine.Snapshot().Frames[0]; var state = world.Fork();
        if (item.Task != 0)
        {
            var row = NativeCoroutineState.Read(state, item.Task);
            if (row.Fields["phase"].AsText() != "running" || row.Fields["bundle"].AsText() != bundle ||
                row.Fields["program"].AsText() != frame.Program || row.OwnerId != frame.OwnerId || row.Fields["frames"].AsReferences().Count != 0)
                throw new InvalidOperationException("Active coroutine and saved program disagree.");
        }
        else if (!NativeTaskCompletion.PendingInvocations(state).Contains(item.Completion) || frame.OwnerId != item.Completion ||
            frame.Program != programs[NativeAsyncPrograms.Prefix + "completion"].ContinuationKey || frame.Locals["invocation"].AsReference() != item.Completion)
            throw new InvalidOperationException("Completion trampoline does not own its saved invocation.");
    }
    private void ValidateWorkStack()
    {
        if (work.Where(w => w.Body != 0).Select(w => w.Depth).Distinct().Count() != work.Count(w => w.Body != 0) ||
            work.Where(w => w.Task != 0).Select(w => w.Task).Distinct().Count() != work.Count(w => w.Task != 0) || work.Count(w => w.ReturnsRoot) > 1)
            throw new InvalidOperationException("An event or coroutine has multiple active owners.");
        for (var i = 0; i + 1 < work.Count; i++)
            if (work[i + 1].Depth > work[i].Depth && !work[i].Nested)
                throw new InvalidOperationException("An event entered without its suspended caller.");
        if (RootTask != 0) NativeCoroutineState.Read(world.Fork(), RootTask);
    }
}
