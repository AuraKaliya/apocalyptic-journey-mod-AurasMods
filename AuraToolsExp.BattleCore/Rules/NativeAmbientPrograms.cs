using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeAmbientPrograms
{
    public const string Prefix = "native:framework/ambient/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = new NativeFlowBuilder("native.ambient.");
        b.I("consume", "success", "context"); b.Branch("success", "route"); b.Return();
        b.Label("route"); b.I("entry", "entry", "context"); b.DynamicCall("entry", "context"); b.Return(); result.Add(b.Build(Prefix + "complete", "context"));
        foreach (var mode in new[] { "creation", "bored", "chat", "round", "waiting-ui", "config", "resurrection", "restore-time", "when-any-loser", "topbar" })
        {
            b = new NativeFlowBuilder("native.ambient.");
            if (mode == "creation" || mode == "bored" || mode == "chat")
            {
                b.I("owner-" + mode, "owner", "context"); b.C("entry", StateValue.Symbol(mode == "creation" ? NativeTurnCardPrograms.Prefix + "creation-loop" : Prefix + mode + "-loop"));
                b.C("nil", StateValue.Reference(0)); b.C("blocking", StateValue.Boolean(false)); b.Event("task-spawn-inline", "task", "entry", "owner", "nil", "blocking", mode == "creation" ? "owner" : "context");
            }
            else if (mode == "resurrection" || mode == "restore-time")
            { b.I("actor", "actor", "context"); b.Call(mode == "resurrection" ? NativeLifecyclePrograms.Prefix + "resurrect-finish" : NativeEnemyDeathPrograms.Prefix + "restore-time", "", "actor"); }
            else if (mode == "topbar") { b.Read("view", "context", "actor"); b.Call(NativeRoleWatchers.TopBarFlush, "", "view"); }
            else if (mode != "when-any-loser") b.I("dispatch-" + mode, "", "context");
            b.Return(); result.Add(b.Build(Prefix + mode, "context"));
        }
        b = new NativeFlowBuilder("native.ambient."); b.C("entry", StateValue.Symbol(NativeTurnPrograms.Prefix + "round")); b.C("nil", StateValue.Reference(0)); b.C("blocking", StateValue.Boolean(false));
        b.Event("task-spawn-unity", "task", "entry", "owner", "nil", "blocking", "owner"); b.Return(); result.Add(b.Build(Prefix + "start-round", "owner"));
        b = new NativeFlowBuilder("native.ambient."); b.I("old-bored-token", "old"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "old", "nil"); b.Branch("none", "start"); b.C("no", StateValue.Boolean(false)); b.Call(NativeCancellationPrograms.Prefix + "cancel", "", "old", "no");
        b.Label("start"); b.I("new-bored", "context", "owner"); b.C("entry", StateValue.Symbol(Prefix + "bored-loop")); b.C("blocking", StateValue.Boolean(false)); b.Event("task-spawn-inline", "task", "entry", "context", "nil", "blocking", "context"); b.Return(); result.Add(b.Build(Prefix + "ensure-bored", "owner"));
        b = new NativeFlowBuilder("native.ambient."); b.I("chat-message", "start"); b.Branch("start", "start"); b.Return();
        b.Label("start"); b.I("new-chat", "context"); b.C("entry", StateValue.Symbol(Prefix + "chat-loop")); b.C("nil", StateValue.Reference(0)); b.C("blocking", StateValue.Boolean(false)); b.Event("task-spawn-inline", "task", "entry", "context", "nil", "blocking", "context"); b.Return(); result.Add(b.Build(Prefix + "ensure-chat", "owner"));
        b = new NativeFlowBuilder("native.ambient."); b.C("no", StateValue.Boolean(false)); b.Call(NativeCancellationPrograms.Prefix + "cancel", "", "owner", "no"); b.Return(); result.Add(b.Build(Prefix + "cancel-source", "owner"));
        foreach (var mode in new[] { "player-ended", "config-cancelled" })
        { b = new NativeFlowBuilder("native.ambient."); b.I(mode, "ready", "context"); b.Return("ready"); result.Add(b.Build(Prefix + mode, "context")); }
        // These wrappers are called through the standard task-spawn event, so their waits own saved stacks.
        b = new NativeFlowBuilder("native.ambient."); b.Label("loop"); b.I("bored-alive", "alive", "context"); b.Branch("alive", "tick"); b.Return();
        b.Label("tick"); b.I("bored-tick", "", "context"); b.Wait("context", 1); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "bored-loop", "context"));
        b = new NativeFlowBuilder("native.ambient."); b.Label("loop"); b.I("chat-tick", "again", "context"); b.Branch("again", "wait"); b.Return();
        b.Label("wait"); b.Wait("context", .05f); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "chat-loop", "context"));
        return result.ToArray();
    }
}
