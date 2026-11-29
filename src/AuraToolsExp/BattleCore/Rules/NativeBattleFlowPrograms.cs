using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeBattleFlowPrograms
{
    public const string Prefix = "native:framework/battle-flow/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = new NativeFlowBuilder("native.flow.");
        b.I("delay", "waiter", "owner", "seconds"); b.Primitive("native.coroutine.version", "token", "waiter");
        b.Event("task-await", "", "waiter", "token"); b.Return(); result.Add(b.Build(Prefix + "wait", "owner", "seconds"));
        b = new NativeFlowBuilder("native.flow."); b.I("yield", "waiter", "owner"); b.Primitive("native.coroutine.version", "token", "waiter");
        b.Event("task-await", "", "waiter", "token"); b.Return(); result.Add(b.Build(Prefix + "yield", "owner"));
        b = new NativeFlowBuilder("native.flow."); b.I("initialize-queues"); b.C("nil", StateValue.Reference(0));
        b.Call(NativeActionPrograms.Prefix + "frame", "", "nil"); b.Return(); result.Add(b.Build(Prefix + "drain"));
        b = new NativeFlowBuilder("native.flow."); b.Label("wait"); b.I("ui-idle", "idle"); b.Branch("idle", "done"); b.Yield("owner"); b.Jump("wait"); b.Label("done"); b.Return();
        result.Add(b.Build(Prefix + "ui-idle", "owner"));
        b = new NativeFlowBuilder("native.flow."); b.I("deferred-parameters", "context", "owner", "program", "seconds", "unscaled");
        b.C("entry", StateValue.Symbol(Prefix + "deferred")); b.C("nil", StateValue.Reference(0));
        b.Event("task-spawn-inline", "task", "entry", "owner", "nil", "blocking", "context"); b.Return("task");
        result.Add(b.Build(Prefix + "schedule", "owner", "program", "seconds", "unscaled", "blocking"));
        b = new NativeFlowBuilder("native.flow."); b.Read("owner", "context", "owner"); b.Read("seconds", "context", "seconds"); b.Read("unscaled", "context", "unscaled");
        b.I("delay-mode", "waiter", "owner", "seconds", "unscaled"); b.Primitive("native.coroutine.version", "token", "waiter"); b.Event("task-await", "", "waiter", "token");
        b.Read("program", "context", "program"); b.DynamicCall("program", "owner"); b.Return(); result.Add(b.Build(Prefix + "deferred", "context"));
        b = new NativeFlowBuilder("native.flow."); b.I("clock", "", "frame", "scaledTime", "unscaledTime"); b.I("is-update", "update", "phase"); b.Branch("update", "receive"); b.Jump("phase");
        b.Label("receive"); b.Call(NativeTerminalPrograms.Prefix + "deliver"); b.Label("phase");
        b.Call(NativeFrameSchedule.Program.Id, "", "schedule", "phase", "tick", "frame", "delta", "unscaled"); b.I("is-update", "update", "phase"); b.Branch("update", "presentation"); b.Return();
        b.Label("presentation"); b.Call(NativePresentationTimeline.Prefix + "tick", "", "delta", "unscaled"); b.Call(NativeUnityCoroutineQueue.Program.Id); b.Call(NativeSkillPrograms.Prefix + "poll-cancellation"); b.Call(Prefix + "drain"); b.Return();
        result.Add(b.Build(Prefix + "phase", "schedule", "phase", "tick", "frame", "delta", "unscaled", "scaledTime", "unscaledTime"));
        return result.ToArray();
    }
}
