using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Separates UniTask inline completion from the subsequent Unity coroutine continuation phase.</summary>
public static class NativeUnityCoroutineQueue
{
    public const string Root = "flow/unity-ready";
    public const string Choice="aura:unity-choice-ready/v1";
    public static RuleProgram Program { get; } = Build();
    private static RuleProgram Build()
    {
        var b = new NativeFlowBuilder("native.unity-coroutine."); b.I("snapshot", "ready"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "ready", "index"); b.Branch("more", "resume"); b.Return();
        b.Label("resume"); b.Primitive("native.flow.at", "awaiter", "ready", "index"); b.I("available", "available", "awaiter"); b.Branch("available", "dispatch"); b.Jump("next");
        b.Label("dispatch");b.I("choice","choice","awaiter");b.Branch("choice","choice"); b.I("invocation", "invocation", "awaiter"); b.Branch("invocation", "invoke"); b.Event("task-dispatch-unity", "", "awaiter"); b.Jump("next");
        b.Label("choice");b.I("take-invocation","","awaiter");b.Read("task","awaiter","task");b.Event("task-dispatch-unity-choice","","task");b.Jump("next");
        b.Label("invoke"); b.I("take-invocation", "", "awaiter"); b.Call(NativeAsyncPrograms.Prefix + "completion", "", "awaiter");
        b.Label("next"); b.Increment("index"); b.Jump("loop"); b.Return();
        return b.Build("native:framework/unity-coroutine/tick");
    }
    private static IReadOnlyList<long> Ready(SnapshotBuilder state)
    { var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); return battle.Fields.TryGetValue(Root, out var ready) ? ready.AsReferences() : Array.Empty<long>(); }
    public static void Enqueue(SnapshotBuilder state, long awaiter, NativeTaskResult result)
    {
        var row = state.Entities[awaiter];
        if (row.Fields.ContainsKey("unity/result")) throw new InvalidOperationException("Unity awaiter completion was already queued.");
        state.Entities[awaiter] = row.WithField("unity/result", result.Value).WithField("unity/status", StateValue.Symbol(result.Status.ToString()))
            .WithField("unity/error", StateValue.Text(result.ErrorType)).WithField("unity/message", StateValue.Text(result.ErrorMessage)).WithField("unity/cancellation", StateValue.Reference(result.Cancellation));
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        state.Entities[battle.Id] = battle.WithField(Root, StateValue.References(Ready(state).Concat(new[] { awaiter })));
    }
    public static void EnqueueInvocation(SnapshotBuilder state, long invocation)
    {
        if (state.Entities[invocation].Definition != NativeTaskCompletion.InvocationDefinition || Ready(state).Contains(invocation)) throw new InvalidOperationException("Invalid or duplicate Unity completion.");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); state.Entities[battle.Id] = battle.WithField(Root, StateValue.References(Ready(state).Concat(new[] { invocation })));
    }
    internal static void EnqueueChoice(SnapshotBuilder state,long task)
    {
        var id=CilHeap.Next(state);state.Entities[id]=new StateEntity(id,EntityKind.PendingEffect,Choice,task,StateLifetime.Continuation,new Dictionary<string,StateValue>{["task"]=StateValue.Reference(task),["consumed"]=StateValue.Boolean(false)});
        var battle=state.Entities.Values.Single(e=>e.Kind==EntityKind.Battle);state.Entities[battle.Id]=battle.WithField(Root,StateValue.References(Ready(state).Concat(new[]{id})));
    }
    public static NativeTaskResult Take(SnapshotBuilder state, long awaiter)
    {
        if (!Ready(state).Contains(awaiter)) throw new InvalidOperationException("Unity awaiter has no queued completion.");
        var row = state.Entities[awaiter]; var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        state.Entities[battle.Id] = battle.WithField(Root, StateValue.References(Ready(state).Where(id => id != awaiter)));
        return new NativeTaskResult((NativeTaskStatus)Enum.Parse(typeof(NativeTaskStatus), row.Fields["unity/status"].AsText()), row.Fields["unity/result"], row.Fields["unity/error"].AsText(), row.Fields["unity/message"].AsText(), row.Fields["unity/cancellation"].AsReference());
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] {
        new KeyValuePair<string,RulePrimitive>("native.unity-coroutine.choice",(s,a)=>StateValue.Boolean(s.Entities[a[0].AsReference()].Definition==Choice)),
        new KeyValuePair<string, RulePrimitive>("native.unity-coroutine.snapshot", (s,a) => StateValue.References(Ready(s))),
        new KeyValuePair<string, RulePrimitive>("native.unity-coroutine.available", (s,a) => StateValue.Boolean(Ready(s).Contains(a[0].AsReference()) && (s.Entities[a[0].AsReference()].Definition == NativeTaskCompletion.InvocationDefinition || !s.Entities[a[0].AsReference()].Fields["consumed"].AsBoolean()))),
        new KeyValuePair<string, RulePrimitive>("native.unity-coroutine.invocation", (s,a) => StateValue.Boolean(s.Entities[a[0].AsReference()].Definition == NativeTaskCompletion.InvocationDefinition)),
        new KeyValuePair<string, RulePrimitive>("native.unity-coroutine.take-invocation", (s,a) => { var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle); s.Entities[battle.Id] = battle.WithField(Root, StateValue.References(Ready(s).Where(id => id != a[0].AsReference()))); return null; }) };
}
