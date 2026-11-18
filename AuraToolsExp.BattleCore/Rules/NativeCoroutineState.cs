using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public enum NativeCoroutineDomain { Inline, Unity }

/// <summary>Suspended rule stacks share the live branch's entities; no coroutine owns a copied world or event registry.</summary>
public static class NativeCoroutineState
{
    public const string Definition = "aura:rule-coroutine/v1";
    public const string AwaiterDefinition = "aura:rule-coroutine-awaiter/v1";
    private const string FrameDefinition = "aura:rule-coroutine-frame/v1";
    private const string Registry = "rule/coroutines";
    private const string NextFrame = "rule/coroutine-next-frame";

    internal static long Create(SnapshotBuilder state, long owner, string program, string bundle, StateValue defaultResult, long parent, bool blocksDecision, NativeCoroutineDomain domain)
    {
        if (!state.Entities.ContainsKey(owner)) throw new ArgumentException("Coroutine owner is absent.");
        if (parent != 0) Read(state, parent);
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, Definition, owner, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["run"] = StateValue.Text(state.Execution.RunId), ["battle"] = StateValue.Text(state.Execution.BattleId), ["control"] = StateValue.Text(state.Execution.ControlSessionId),
            ["universe"] = StateValue.Text(state.Rules.UniverseHash), ["encoding"] = StateValue.Text(state.Rules.EncodingHash), ["scenario"] = StateValue.Text(state.Rules.ScenarioHash),
            ["program"] = StateValue.Symbol(program), ["bundle"] = StateValue.Text(bundle), ["parent"] = StateValue.Reference(parent),
            ["blocksDecision"] = StateValue.Boolean(blocksDecision),
            ["wakeDomain"] = StateValue.Symbol(domain.ToString()),
            ["phase"] = StateValue.Symbol("running"), ["frames"] = StateValue.References(Array.Empty<long>()), ["awaiter"] = StateValue.Reference(0) });
        NativeTaskCompletion.Initialize(state, id, defaultResult);
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        state.Entities[battle.Id] = battle.WithField(Registry, StateValue.References(Registered(state).Concat(new[] { id })));
        return id;
    }
    internal static StateEntity Read(SnapshotBuilder state, long task)
    {
        if (!state.Entities.TryGetValue(task, out var row) || row.Definition != Definition) throw new NotSupportedException("Unknown saved rule coroutine.");
        if (row.Fields["run"].AsText() != state.Execution.RunId || row.Fields["battle"].AsText() != state.Execution.BattleId || row.Fields["control"].AsText() != state.Execution.ControlSessionId ||
            row.Fields["universe"].AsText() != state.Rules.UniverseHash || row.Fields["encoding"].AsText() != state.Rules.EncodingHash || row.Fields["scenario"].AsText() != state.Rules.ScenarioHash)
            throw new InvalidOperationException("Coroutine belongs to another execution session or rule set.");
        return row;
    }
    public static IReadOnlyList<long> Registered(SnapshotBuilder state)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        return battle.Fields.TryGetValue(Registry, out var tasks) ? tasks.AsReferences() : Array.Empty<long>();
    }
    public static bool HasPending(SnapshotBuilder state) => Registered(state).Any(id => IsPending(state, id));
    public static bool HasBlockingWork(SnapshotBuilder state) => Registered(state).Any(id => IsPending(state, id) &&
        (Read(state, id).Fields["blocksDecision"].AsBoolean() || Read(state, id).Fields["phase"].AsText() == "selection"));
    internal static void RequireIdleActivation(SnapshotBuilder state)
    {
        if (Registered(state).Any(id => Read(state, id).Fields["phase"].AsText() == "running"))
            throw new InvalidOperationException("A running coroutine must resume its owning event-machine operation.");
    }
    public static bool IsPending(SnapshotBuilder state, long task)
    {
        var phase = Read(state, task).Fields["phase"].AsText();
        return phase == "running" || phase == "waiting" || phase == "selection";
    }
    public static IReadOnlyList<NativeCoroutineChoice> Choices(SnapshotBuilder state) => Registered(state)
        .Where(id => Read(state, id).Fields["phase"].AsText() == "selection")
        .Select(id => new NativeCoroutineChoice(id, ReadFrames(state, id).Last().Prompt ?? throw new InvalidOperationException("Saved choice is absent."))).ToArray();

    /// <summary>Snapshot admission for prompts stored in owned coroutine frames rather than the foreground stack.</summary>
    internal static bool HasOwnedSelection(IReadOnlyDictionary<long, StateEntity> entities, RuleIdentity rules, ExecutionStamp execution)
    {
        var battle = entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (!battle.Fields.TryGetValue(Registry, out var registered)) return false;
        var found = false; var prompts = new HashSet<long>();
        foreach (var id in registered.AsReferences())
        {
            var task = entities[id];
            if (task.Definition != Definition) throw new ArgumentException("Unknown registered coroutine owner.");
            if (task.Fields["phase"].AsText() != "selection") continue;
            if (task.Fields["run"].AsText() != execution.RunId || task.Fields["battle"].AsText() != execution.BattleId || task.Fields["control"].AsText() != execution.ControlSessionId ||
                task.Fields["universe"].AsText() != rules.UniverseHash || task.Fields["encoding"].AsText() != rules.EncodingHash || task.Fields["scenario"].AsText() != rules.ScenarioHash ||
                task.Fields[NativeTaskCompletion.Prefix + "status"].AsText() != nameof(NativeTaskStatus.Pending))
                throw new ArgumentException("Selection coroutine identity or completion state differs.");
            var frames = task.Fields["frames"].AsReferences();
            if (frames.Count == 0 || frames.Distinct().Count() != frames.Count) throw new ArgumentException("Selection coroutine lacks an owned frame stack.");
            foreach (var frame in frames)
                if (entities[frame].Definition != FrameDefinition || entities[frame].OwnerId != id) throw new ArgumentException("Selection frame belongs to another coroutine.");
            var fields = entities[frames.Last()].Fields;
            if (!fields.ContainsKey("prompt/id")) throw new ArgumentException("Selection coroutine has no pending prompt.");
            var prompt = new SelectionPrompt(fields["prompt/id"].AsInt64(), fields["prompt/candidates"].AsReferences(), fields["prompt/minimum"].AsInt32(), fields["prompt/maximum"].AsInt32(),
                fields["prompt/ordered"].AsBoolean(), fields["prompt/cancel"].AsBoolean(), fields["prompt/selected"].AsReferences());
            if (!prompts.Add(prompt.Id)) throw new ArgumentException("Duplicate owned selection identity.");
            found = true;
        }
        return found;
    }

    internal static long MinimumFrameIdentity(SnapshotBuilder state)
    {
        var control = state.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
        return control.Fields.TryGetValue(NextFrame, out var next) ? Math.Max(2, next.AsInt64()) : 2;
    }
    internal static void ReserveFrames(SnapshotBuilder state, long next)
    {
        if (next < 2 || next == long.MaxValue) throw new InvalidOperationException("Invalid coroutine frame identity.");
        var control = state.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
        state.Entities[control.Id] = control.WithField(NextFrame, StateValue.Int64(Math.Max(next, MinimumFrameIdentity(state))));
    }
    internal static long CreateAwaiter(SnapshotBuilder state, long task, long source, short token)
    {
        Read(state, task);
        var id = CilHeap.Next(state);
        state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, AwaiterDefinition, task, StateLifetime.Continuation, new Dictionary<string, StateValue> {
            ["source"] = StateValue.Reference(source), ["token"] = StateValue.Int32(token),
            ["taskVersion"] = StateValue.Int32(NativeTaskCompletion.Version(state, task)), ["consumed"] = StateValue.Boolean(false) });
        state.Entities[task] = state.Entities[task].WithField("awaiter", StateValue.Reference(id)); return id;
    }
    internal static void Suspend(SnapshotBuilder state, long task, IReadOnlyList<ContinuationFrame> frames, bool selection, long nextFrame)
    {
        var row = Read(state, task);
        if (row.Fields["phase"].AsText() != "running" || frames.Count == 0) throw new InvalidOperationException("Only a running coroutine may suspend.");
        if (selection != (frames.Last().Prompt != null)) throw new InvalidOperationException("Coroutine suspension boundary differs from its saved stack.");
        var ids = new List<long>();
        foreach (var frame in frames)
        {
            var fields = new Dictionary<string, StateValue> {
                ["frameId"] = StateValue.Int64(frame.Id), ["program"] = StateValue.Symbol(frame.Program), ["instruction"] = StateValue.Int32(frame.Instruction),
                ["owner"] = StateValue.Reference(frame.OwnerId), ["action"] = StateValue.Text(frame.ParentActionId) };
            foreach (var pair in frame.Locals) fields.Add("local/" + pair.Key, pair.Value);
            foreach (var pair in frame.CommittedEffects) fields.Add("committed/" + pair.Key, pair.Value);
            if (frame.Prompt != null)
            {
                var prompt = frame.Prompt;
                fields["prompt/id"] = StateValue.Int64(prompt.Id); fields["prompt/candidates"] = StateValue.References(prompt.Candidates);
                fields["prompt/minimum"] = StateValue.Int32(prompt.Minimum); fields["prompt/maximum"] = StateValue.Int32(prompt.Maximum);
                fields["prompt/ordered"] = StateValue.Boolean(prompt.Ordered); fields["prompt/cancel"] = StateValue.Boolean(prompt.CanCancel);
                fields["prompt/selected"] = StateValue.References(prompt.Selected);
            }
            var id = CilHeap.Next(state); ids.Add(id);
            state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, FrameDefinition, task, StateLifetime.Continuation, fields);
        }
        state.Entities[task] = state.Entities[task].WithField("frames", StateValue.References(ids)).WithField("phase", StateValue.Symbol(selection ? "selection" : "waiting"));
        ReserveFrames(state, nextFrame);
    }
    internal static IReadOnlyList<ContinuationFrame> ReadFrames(SnapshotBuilder state, long task)
    {
        var ids = Read(state, task).Fields["frames"].AsReferences();
        if (ids.Count == 0 || ids.Count > 64 || ids.Distinct().Count() != ids.Count) throw new InvalidOperationException("Invalid saved coroutine frame inventory.");
        return ids.Select(id => {
            var row = state.Entities[id]; var fields = row.Fields;
            if (row.Definition != FrameDefinition || row.OwnerId != task) throw new InvalidOperationException("Coroutine does not own its frame.");
            SelectionPrompt? prompt = null;
            if (fields.TryGetValue("prompt/id", out var promptId)) prompt = new SelectionPrompt(promptId.AsInt64(), fields["prompt/candidates"].AsReferences(),
                fields["prompt/minimum"].AsInt32(), fields["prompt/maximum"].AsInt32(), fields["prompt/ordered"].AsBoolean(), fields["prompt/cancel"].AsBoolean(), fields["prompt/selected"].AsReferences());
            return new ContinuationFrame(fields["frameId"].AsInt64(), fields["program"].AsText(), fields["instruction"].AsInt32(), fields["owner"].AsReference(), fields["action"].AsText(),
                fields.Where(p => p.Key.StartsWith("local/", StringComparison.Ordinal)).Select(p => new KeyValuePair<string, StateValue>(p.Key.Substring(6), p.Value)),
                fields.Where(p => p.Key.StartsWith("committed/", StringComparison.Ordinal)).Select(p => new KeyValuePair<string, StateValue>(p.Key.Substring(10), p.Value)), prompt);
        }).ToArray();
    }
    internal static void Activate(SnapshotBuilder state, long task, string bundle, bool selection)
    {
        var row = Read(state, task);
        if (row.Fields["bundle"].AsText() != bundle || row.Fields["phase"].AsText() != (selection ? "selection" : "waiting"))
            throw new InvalidOperationException("Coroutine program bundle or wake-up owner changed.");
        state.Entities[task] = row.WithField("phase", StateValue.Symbol("running")).WithField("frames", StateValue.References(Array.Empty<long>())).WithField("awaiter", StateValue.Reference(0));
    }
    internal static void UpdateChoice(SnapshotBuilder state, long task, long expectedPrompt, SelectionPrompt prompt)
    {
        var row = Read(state, task); if (row.Fields["phase"].AsText() != "selection") throw new InvalidOperationException("Only a suspended selection can receive a view prefix.");
        var frame = state.Entities[row.Fields["frames"].AsReferences().Last()];
        if (frame.Fields["prompt/id"].AsInt64() != expectedPrompt || !frame.Fields["prompt/candidates"].AsReferences().SequenceEqual(prompt.Candidates)) throw new InvalidOperationException("Selection identity or candidates changed.");
        var next = checked(prompt.Id + 1);
        state.Entities[frame.Id] = frame.WithField("prompt/id", StateValue.Int64(prompt.Id))
            .WithField("prompt/selected", StateValue.References(prompt.Selected))
            .WithField("local/@vmNextId", StateValue.Int64(Math.Max(next, frame.Fields["local/@vmNextId"].AsInt64())));
        ReserveFrames(state, next);
    }
    internal static long Complete(SnapshotBuilder state, long task, NativeTaskStatus status, StateValue? value, string error = "", string message = "", long cancellation = 0)
    {
        var row = Read(state, task);
        if (row.Fields["phase"].AsText() != "running") throw new InvalidOperationException("Coroutine completion has no active owner.");
        state.Entities[task] = row.WithField("phase", StateValue.Symbol(status.ToString())).WithField("frames", StateValue.References(Array.Empty<long>())).WithField("awaiter", StateValue.Reference(0));
        var completion = NativeTaskCompletion.TrySet(state, task, status, value ?? row.Fields[NativeTaskCompletion.Prefix + "default"], error, message, cancellation);
        if (!completion.Accepted) throw new InvalidOperationException("Coroutine completion was already delivered.");
        return completion.Invocation;
    }
    public static void ReleaseCompleted(SnapshotBuilder state, long task)
    {
        if (IsPending(state, task)) throw new InvalidOperationException("A suspended coroutine cannot be discarded.");
        var row = Read(state, task);
        if (row.Fields[NativeTaskCompletion.Prefix + "unhandled"].AsBoolean()) throw new InvalidOperationException("Observe the coroutine fault before releasing its owner.");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        state.Entities[battle.Id] = battle.WithField(Registry, StateValue.References(Registered(state).Where(id => id != task)));
    }
}

public sealed class NativeCoroutineChoice
{
    internal NativeCoroutineChoice(long task, SelectionPrompt prompt) { Task = task; Prompt = prompt; }
    public long Task { get; }
    public SelectionPrompt Prompt { get; }
}
