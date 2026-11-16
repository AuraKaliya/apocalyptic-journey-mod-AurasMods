using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeTerminalPrograms
{
    public const string Prefix = "native:framework/terminal/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static NativeFlowBuilder B() => new("native.terminal.");
    private static void Emit(NativeFlowBuilder b, string eventName)
    { b.C("event", StateValue.Text(eventName)); b.C("nil", StateValue.Reference(0)); b.Emit("event", "nil", "nil"); }
    private static void ClearFight(NativeFlowBuilder b)
    { b.I("fight-disposal", "disposal"); b.Event("clear-disposal", "", "disposal"); b.I("trigger-disposal", "disposal"); b.Event("clear-disposal", "", "disposal"); }
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = B();
        b.I("victory-check", "ready"); b.Branch("ready", "wheel"); b.Return();
        b.Label("wheel"); b.I("wheel-available", "wheel"); b.Branch("wheel", "spawn"); b.Jump("win");
        b.Label("spawn"); b.I("wheel-pop", "definition"); b.Call(NativeEnemySpawnPrograms.Prefix + "spawn", "", "definition"); b.Return();
        b.Label("win"); b.Call(NativeSkillPrograms.Prefix + "close-deck"); b.I("can-win", "start"); b.Branch("start", "begin"); b.Return();
        b.Label("begin"); b.I("request-win"); b.Return(); result.Add(b.Build(Prefix + "check-victory", "owner"));
        b = B(); b.C("nil", StateValue.Reference(0)); b.C("entry", StateValue.Symbol(Prefix + "win")); b.C("blocking", StateValue.Boolean(true));
        b.Label("next"); b.I("receive-win", "owner"); b.Equal("none", "owner", "nil"); b.Branch("none", "done");
        b.Event("task-spawn-inline", "task", "entry", "owner", "nil", "blocking", "owner"); b.I("store-win", "", "task"); b.Jump("next"); b.Label("done"); b.Return(); result.Add(b.Build(Prefix + "deliver"));

        b = B(); b.I("mark-player-dead", "endTurn", "owner"); b.Branch("endTurn", "end-turn"); b.Jump("schedule");
        b.Label("end-turn"); b.C("entry", StateValue.Symbol(NativeTurnPrograms.Prefix + "end-player")); b.C("nil", StateValue.Reference(0)); b.C("blocking", StateValue.Boolean(false)); b.Event("task-spawn", "end", "entry", "owner", "nil", "blocking", "owner");
        b.Label("schedule"); b.C("program", StateValue.Symbol(Prefix + "check-loss")); b.C("seconds", StateValue.Float32(1)); b.C("unscaled", StateValue.Boolean(false)); b.C("blocking", StateValue.Boolean(true));
        b.Call(NativeBattleFlowPrograms.Prefix + "schedule", "", "owner", "program", "seconds", "unscaled", "blocking"); b.Return(); result.Add(b.Build(Prefix + "player-death", "owner"));
        b = B(); b.I("loss-check", "lost"); b.Branch("lost", "loss"); b.Return(); b.Label("loss"); b.Call(Prefix + "loss", "", "owner"); b.Return(); result.Add(b.Build(Prefix + "check-loss", "owner"));

        b = B(); b.I("win-begin", "allowed"); b.Branch("allowed", "per-win"); b.Return();
        b.Label("per-win"); Emit(b, "PerWin"); b.I("win-none");
        b.Label("wait"); b.I("animations-finished", "ready"); b.Branch("ready", "logic"); b.Yield("owner"); b.Jump("wait");
        b.Label("logic"); b.I("clear-cooldowns"); b.I("remaining-enemies", "enemies"); b.C("index", StateValue.Int32(0));
        b.Label("enemy-loop"); b.Primitive("native.flow.more", "more", "enemies", "index"); b.Branch("more", "destroy"); b.Jump("events");
        b.Label("destroy"); b.Primitive("native.flow.at", "enemy", "enemies", "index"); b.Call(NativeEnemyDeathPrograms.Prefix + "destroy", "", "enemy"); b.Increment("index"); b.Jump("enemy-loop");
        b.Label("events"); b.I("level-event", "event"); b.C("nil", StateValue.Reference(0)); b.Emit("event", "nil", "nil"); b.I("player-event", "event"); b.Emit("event", "nil", "nil");
        b.C("clear", StateValue.Boolean(false)); b.Call(Prefix + "reset-cards", "", "clear"); b.I("reward-multiplier"); b.I("win-narration"); Emit(b, "Win"); b.I("score"); ClearFight(b);
        b.C("clear", StateValue.Boolean(true)); b.Call(Prefix + "reset-cards", "", "clear"); b.Call(Prefix + "clear-blessings"); b.I("win-ui", "close"); b.Branch("close", "close"); b.Jump("finish");
        b.Label("close"); b.Call(Prefix + "close-ui", "", "owner"); b.Label("finish"); b.I("win-finish"); b.Return(); result.Add(b.Build(Prefix + "win", "owner"));

        b = B();b.I("is-fake","fake");b.Branch("fake","fake"); b.I("loss-begin", "allowed"); b.Branch("allowed", "reset"); b.Return();
        b.Label("reset"); b.C("clear", StateValue.Boolean(true)); b.Call(Prefix + "reset-cards", "", "clear"); b.Call(Prefix + "close-ui", "", "owner"); ClearFight(b);
        b.I("loss-finish"); b.Call(Prefix + "clear-blessings"); b.Return();b.Label("fake");b.Call(NativeAdventureRecoveryPrograms.Prefix+"fake-loss","","owner");b.Return(); result.Add(b.Build(Prefix + "loss", "owner"));

        b = B(); b.I("role-cards", "cards"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "cards", "index"); b.Branch("more", "card"); b.Return();
        b.Label("card"); b.Primitive("native.flow.at", "card", "cards", "index"); b.I("reset-card", "executor", "card"); b.Branch("clear", "clear"); b.Jump("next");
        b.Label("clear"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "executor", "nil"); b.Branch("none", "next"); b.Event("clear-owner", "", "executor"); b.I("clear-executor", "", "executor");
        b.Label("next"); b.Increment("index"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "reset-cards", "clear"));
        b = B(); b.I("blessings", "cards"); b.C("index", StateValue.Int32(0)); b.C("nil", StateValue.Reference(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "cards", "index"); b.Branch("more", "card"); b.Return();
        b.Label("card"); b.Primitive("native.flow.at", "card", "cards", "index"); b.Primitive("native.action.executor", "executor", "card"); b.Equal("none", "executor", "nil"); b.Branch("none", "next"); b.Event("clear-owner", "", "executor"); b.I("clear-executor", "", "executor");
        b.Label("next"); b.Increment("index"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "clear-blessings"));
        b = B(); b.I("close-ui", "token"); b.I("ui-owner", "ui"); b.Event("clear-native-owner", "", "ui"); b.C("no", StateValue.Boolean(false)); b.Call(NativeCancellationPrograms.Prefix + "cancel", "", "token", "no");
        b.I("cancel-selections", "invocations"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "invocations", "index"); b.Branch("more", "invoke"); b.Jump("cards");
        b.Label("invoke"); b.Primitive("native.flow.at", "invocation", "invocations", "index"); b.Event("task-cancel-choice", "", "invocation", "token"); b.Increment("index"); b.Jump("loop");
        b.Label("cards"); b.I("ui-cards", "cards"); b.C("index", StateValue.Int32(0));
        b.Label("card-loop"); b.Primitive("native.flow.more", "more", "cards", "index"); b.Branch("more", "card"); b.Jump("statuses");
        b.Label("card"); b.Primitive("native.flow.at", "card", "cards", "index"); b.Call(NativeTurnCardPrograms.Prefix + "card-destroy", "", "card"); b.Increment("index"); b.Jump("card-loop");
        b.Label("statuses"); b.I("ui-statuses", "statuses"); b.C("index", StateValue.Int32(0));
        b.Label("status-loop"); b.Primitive("native.flow.more", "more", "statuses", "index"); b.Branch("more", "status"); b.Jump("finish");
        b.Label("status"); b.Primitive("native.flow.at", "status", "statuses", "index"); b.Call(NativeEnemyDeathPrograms.Prefix + "destroy", "", "status"); b.Increment("index"); b.Jump("status-loop");
        b.Label("finish"); b.I("ui-cleared"); b.Call(NativeSkillPrograms.Prefix + "close-deck"); b.Call(NativeBattleFlowPrograms.Prefix + "drain"); b.Return(); result.Add(b.Build(Prefix + "close-ui", "owner"));
        return result.ToArray();
    }
}
