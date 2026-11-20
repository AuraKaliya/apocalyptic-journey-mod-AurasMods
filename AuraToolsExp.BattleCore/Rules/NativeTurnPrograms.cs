using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Player end-turn and frozen native actor rounds. Selection runs in a child task while parent cleanup continues.</summary>
public static class NativeTurnPrograms
{
    public const string Prefix = "native:framework/turn/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static NativeFlowBuilder Builder() => new("native.turn.");
    private static void Emit(NativeFlowBuilder b, string name, string owner = "owner")
    { b.C("$name", StateValue.Text(name)); b.Primitive("native.flow.event", "$event", owner, "$name"); b.C("$nil", StateValue.Reference(0)); b.Emit("$event", "$nil", "$nil"); }
    private static void Buffs(NativeFlowBuilder b, string way)
    { b.C("$way", StateValue.Text(way)); b.Call(NativeBuffPrograms.Prefix + "check-all", "", "owner", "$way"); }
    private static void Drain(NativeFlowBuilder b) => b.Call(NativeBattleFlowPrograms.Prefix + "drain");
    private static RuleProgram[] Build()
    {
        var all = new List<RuleProgram>(); var b = Builder();
        b.I("end-prepare", "cards", "owner"); b.C("index", StateValue.Int32(0)); b.C("force", StateValue.Boolean(true));
        b.Label("nihility"); b.Primitive("native.flow.more", "more", "cards", "index"); b.Branch("more", "burn"); b.Jump("disable");
        b.Label("burn"); b.Primitive("native.flow.at", "card", "cards", "index"); b.Call(NativeTurnCardPrograms.Prefix + "burn", "", "card", "force"); b.Increment("index"); b.Jump("nihility");
        b.Label("disable"); b.I("end-disable", "allowed", "owner"); b.Branch("allowed", "delay"); b.Return();
        b.Label("delay"); b.Wait("owner", .5f); b.Call(NativeBattleFlowPrograms.Prefix + "ui-idle", "", "owner"); b.I("alive", "alive", "owner"); b.Branch("alive", "event"); b.I("announce", "", "owner"); b.Return();
        b.Label("event"); Emit(b, "EndRound"); b.I("burn-count", "count", "owner");
        b.C("entry", StateValue.Symbol(Prefix + "discard")); b.C("nil", StateValue.Reference(0)); b.C("blocking", StateValue.Boolean(true));
        b.Event("task-spawn", "discardTask", "entry", "owner", "nil", "blocking", "owner", "count");
        b.C("state", StateValue.Int64(0)); b.Call(NativeLifecyclePrograms.Prefix + "set-state", "", "owner", "state"); b.I("reset-once-cost"); Buffs(b, "ReducePerTurn"); Drain(b); b.Return();
        all.Add(b.Build(Prefix + "end-player", "owner"));

        b = Builder(); b.Primitive("native.flow.positive", "burn", "count"); b.Branch("burn", "burn"); b.Jump("retain");
        b.Label("burn"); b.Call(NativeTurnCardPrograms.Prefix + "burn-selection", "", "owner", "count");
        b.Label("retain"); b.I("retain-count", "count", "owner"); b.Primitive("native.flow.nonzero", "retain", "count"); b.Branch("retain", "choice");
        b.I("discard-candidates", "cards"); b.C("index", StateValue.Int32(0));
        b.Label("drop-loop"); b.Primitive("native.flow.more", "more", "cards", "index"); b.Branch("more", "drop"); b.Jump("announce");
        b.Label("drop"); b.Primitive("native.flow.at", "card", "cards", "index"); b.Call(NativeTurnCardPrograms.Prefix + "discard", "", "card"); b.Increment("index"); b.Jump("drop-loop");
        b.Label("choice"); b.Call(NativeTurnCardPrograms.Prefix + "retain-selection", "", "owner", "count");
        b.Label("announce"); b.I("announce", "", "owner"); Drain(b); b.Return(); all.Add(b.Build(Prefix + "discard", "owner", "count"));

        b = Builder(); b.I("player-begin", "reset", "owner"); b.Branch("reset", "done"); b.I("player-tip", "", "owner");
        b.I("player-can-act", "ready", "owner"); b.Branch("ready", "start");
        b.I("player-skip", "", "owner"); b.I("player-init-return"); b.Call(Prefix + "end-player", "", "owner"); b.Return();
        b.Label("start"); b.I("player-reset", "", "owner"); Emit(b, "StartRound"); b.I("dying-vocal", "", "owner"); b.I("draw-count", "count", "owner"); b.I("role-alive", "alive"); b.Branch("alive", "draw"); b.Jump("done");
        b.Label("draw"); b.I("start-idle-vocal", "", "owner"); b.Call(NativeAmbientPrograms.Prefix + "ensure-bored", "", "owner"); b.Call(NativeTurnCardPrograms.Prefix + "draw", "", "owner", "count"); Emit(b, "StartRoundEnd");
        b.Label("done"); b.I("player-init-return"); Drain(b); b.Return(); all.Add(b.Build(Prefix + "begin-player", "owner"));

        b = Builder(); b.I("other-alive", "alive", "owner"); b.Branch("alive", "start"); b.Return();
        b.Label("start"); Emit(b, "StartRound"); Emit(b, "StartRoundEnd"); b.Wait("owner", .5f); b.I("other-alive", "alive", "owner"); b.Branch("alive", "state"); b.Return();
        b.Label("state"); b.I("other-skip", "skip", "owner"); b.Branch("skip", "done"); b.I("set-action-object", "", "owner"); b.C("index", StateValue.Int32(0));
        b.Label("intent-loop"); b.I("can-intent", "more", "owner", "index"); b.Branch("more", "intent"); b.Jump("cooldown");
        b.Label("intent"); b.Call(NativeIntentPrograms.Prefix + "execute", "", "owner"); b.I("other-continue", "more", "owner"); b.Branch("more", "between"); b.Return();
        b.Label("between"); b.Wait("owner", 1f); b.Increment("index"); b.Jump("intent-loop");
        b.Label("cooldown"); b.I("other-update", "update", "owner"); b.Branch("update", "update"); b.Jump("done");
        b.Label("update"); b.Call(NativeIntentPrograms.Prefix + "update-cooldowns", "", "owner");
        b.Label("done"); b.Return(); all.Add(b.Build(Prefix + "other-action", "owner"));

        b = Builder(); b.I("resume-round", "resume"); b.Branch("resume", "resume"); b.Jump("round");
        b.Label("resume"); b.I("resume-order", "order"); b.I("resume-index", "index"); b.I("resume-actor", "actor"); b.Jump("animations");
        b.Label("round"); b.I("round-available", "available"); b.Branch("available", "freeze"); b.Return();
        b.Label("freeze"); b.I("freeze-order", "order"); b.C("index", StateValue.Int32(0));
        b.Label("plan-loop"); b.Primitive("native.flow.more", "more", "order", "index"); b.Branch("more", "plan"); b.I("publish-intents"); b.C("index", StateValue.Int32(0)); b.Jump("actor-loop");
        b.Label("plan"); b.Primitive("native.flow.at", "actor", "order", "index"); b.I("plan-actor", "plan", "actor"); b.Branch("plan", "planned"); b.Jump("plan-next");
        b.Label("planned"); b.Call(NativeIntentPrograms.Prefix + "plan", "", "actor"); b.I("assign-intents", "", "actor");
        b.Label("plan-next"); b.Increment("index"); b.Jump("plan-loop");
        b.Label("actor-loop"); b.Primitive("native.flow.more", "more", "order", "index"); b.Branch("more", "actor"); b.I("next-round", "continue"); b.Branch("continue", "round"); b.Return();
        b.Label("actor"); b.Primitive("native.flow.at", "actor", "order", "index"); b.I("actor-available", "available", "actor"); b.Branch("available", "selected"); b.Jump("actor-next");
        b.Label("selected"); b.I("select-actor", "", "actor"); b.Call(NativeAmbientPrograms.Prefix + "ensure-chat", "", "actor"); b.I("boxed-unit-wait", "", "actor"); b.Yield("actor"); b.I("actor-this-hp", "", "actor"); b.I("is-player", "isPlayer", "actor"); b.Branch("isPlayer", "player");
        b.Call(Prefix + "other-action", "", "actor"); b.Call(NativeIntentPrograms.Prefix + "end-round", "", "actor"); b.Jump("animations");
        b.Label("player"); b.Call(Prefix + "begin-player", "", "actor");
        b.Label("player-wait"); b.I("player-ended", "ended", "actor"); b.Branch("ended", "animations"); b.Yield("actor"); b.Jump("player-wait");
        b.Label("animations"); b.I("animation-idle", "idle"); b.Branch("idle", "after-animation"); b.Yield("actor"); b.Jump("animations");
        b.Label("after-animation"); b.Wait("actor", .5f); b.I("unselect-actor", "", "actor", "index", "order");
        b.Label("actor-next"); b.Increment("index"); b.Jump("actor-loop"); b.Return(); all.Add(b.Build(Prefix + "round", "owner"));
        return all.ToArray();
    }
}
