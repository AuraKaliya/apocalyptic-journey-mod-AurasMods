using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeTurnCardPrograms
{
    public const string Prefix = "native:framework/turn-card/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static NativeFlowBuilder B() => new("native.turn-card.");
    private static void Emit(NativeFlowBuilder b, string name, string card = "card")
    {
        b.C("$name", StateValue.Text(name)); b.I("event", "$event", "$name"); b.I("payload", "$payload", "$name", card); b.C("$nil", StateValue.Reference(0)); b.Emit("$event", "$nil", "$payload");
    }
    private static void Script(NativeFlowBuilder b, string phase, bool view = true)
    { b.C("$phase", StateValue.Text(phase)); if (view) b.Call(NativeCardScriptPrograms.Prefix + "run", "", "card", "$phase"); else { b.Primitive("native.action.script", "$script", "card", "$phase"); b.DynamicCall("$script", "card"); } }
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = B();
        b.I("burn-allowed", "allowed", "card", "force"); b.Branch("allowed", "burn"); b.Return();
        b.Label("burn"); Emit(b, "BurnCard"); b.I("burn-remove", "empty", "card"); b.Branch("empty", "empty"); b.Jump("view");
        b.Label("empty"); Emit(b, "NoCard"); b.Label("view"); Script(b, "InitScript", false); b.I("burn-visual", "", "card"); b.Return(); result.Add(b.Build(Prefix + "burn", "card", "force"));
        b = B(); b.I("discard-remove", "empty", "card"); b.Branch("empty", "empty"); b.Jump("discard"); b.Label("empty"); Emit(b, "NoCard");
        b.Label("discard"); b.I("discard-zone", "dropped", "card"); b.Branch("dropped", "script"); b.Return();
        b.Label("script"); b.I("fight-active", "active"); b.Branch("active", "drop"); b.Jump("view");
        b.Label("drop"); b.Call(NativeActionPrograms.Prefix + "drop", "", "card"); b.Label("view"); Script(b, "InitScript", false); b.I("discard-visual", "", "card"); b.Return(); result.Add(b.Build(Prefix + "discard", "card"));

        foreach (var retain in new[] { false, true })
        {
            b = B(); b.Call(NativeBattleFlowPrograms.Prefix + "ui-idle", "", "owner"); b.I("selection-open", "open", "owner"); b.Branch("open", "configure"); b.Return();
            b.Label("configure"); b.C("retain", StateValue.Boolean(retain)); b.I("selection-prepare", "candidates", "retain", "count"); b.I("selection-count", "maximum");
            b.I("selection-all", "all", "retain", "count"); b.Branch("all", "all"); b.Choice("candidates", "maximum"); b.Selected("selected"); b.I("selection-commit", "", "selected", "maximum"); b.Jump("apply");
            b.Label("all"); b.Copy("selected", "candidates");
            b.Label("apply"); b.I("selection-removals", "cards", "retain", "selected"); b.C("index", StateValue.Int32(0)); b.C("force", StateValue.Boolean(true));
            b.Label("loop"); b.Primitive("native.flow.more", "more", "cards", "index"); b.Branch("more", "item"); b.Jump("finish");
            b.Label("item"); b.Primitive("native.flow.at", "card", "cards", "index");
            if (retain) b.Call(Prefix + "discard", "", "card"); else b.Call(Prefix + "burn", "", "card", "force");
            b.Increment("index"); b.Jump("loop"); b.Label("finish"); b.I("selection-finish"); b.Return();
            result.Add(b.Build(Prefix + (retain ? "retain-selection" : "burn-selection"), "owner", "count"));
        }

        b = B(); b.C("index", StateValue.Int32(0)); b.C("nil", StateValue.Reference(0));
        b.Label("before-loop"); b.Primitive("native.flow.less", "more", "index", "count"); b.Branch("more", "before"); b.Jump("create-event");
        b.Label("before"); b.C("$name", StateValue.Text("ICreateCardItem")); b.Primitive("native.flow.event", "$event", "owner", "$name"); b.Emit("$event", "nil", "nil"); b.Increment("index"); b.Jump("before-loop");
        b.Label("create-event"); b.C("$name", StateValue.Text("CreateCardItem")); b.Primitive("native.flow.event", "$event", "owner", "$name"); b.Emit("$event", "nil", "nil"); b.C("index", StateValue.Int32(0));
        b.Label("draw-loop"); b.Primitive("native.flow.less", "more", "index", "count"); b.Branch("more", "capacity"); b.Jump("finish");
        b.Label("capacity"); b.I("capacity", "space"); b.Branch("space", "refill"); b.I("full-hand"); b.Jump("next");
        b.Label("refill"); b.I("needs-refill", "needed"); b.Branch("needed", "shuffle"); b.Jump("draw");
        b.Label("shuffle"); b.I("has-discard", "discard"); b.Branch("discard", "shuffle-event"); b.Jump("shuffle-state");
        b.Label("shuffle-event"); b.C("$name", StateValue.Text("Shuffle")); b.Primitive("native.flow.event", "$event", "owner", "$name"); b.Emit("$event", "nil", "nil");
        b.Label("shuffle-state"); b.I("shuffle");
        b.Label("draw"); b.I("has-draw", "cards"); b.Branch("cards", "draw-one"); b.Jump("finish");
        b.Label("draw-one"); b.I("draw-one", "card"); b.I("enqueue", "", "card");
        b.Label("next"); b.Increment("index"); b.Jump("draw-loop");
        b.Label("finish"); b.C("$name", StateValue.Text("EndCreateCardItem")); b.Primitive("native.flow.event", "$event", "owner", "$name"); b.Emit("$event", "nil", "nil"); b.Return(); result.Add(b.Build(Prefix + "draw", "owner", "count"));

        b = B(); b.Label("start"); b.I("ui-started", "started"); b.Branch("started", "loop"); b.Yield("owner"); b.Jump("start");
        b.Label("loop"); b.I("creator-alive", "alive"); b.Branch("alive", "next"); b.Return();
        b.Label("next"); b.I("dequeue", "card"); b.C("nil", StateValue.Reference(0)); b.Equal("empty", "card", "nil"); b.Branch("empty", "wait");
        b.I("create-bind", "", "card"); Script(b, "InitScript", false); Emit(b, "CreateInt"); b.I("create-view", "created", "card"); b.Branch("created", "initialize"); b.Jump("wait");
        b.Label("initialize"); b.I("view-initialize", "", "card"); Script(b, "DrawScript"); b.I("draw-context", "context", "card"); b.I("draw-delay", "delay", "card");
        b.C("callback", StateValue.Symbol(Prefix + "draw-after-wait")); b.C("unscaled", StateValue.Boolean(false)); b.C("blocking", StateValue.Boolean(false));
        b.Call(NativeBattleFlowPrograms.Prefix + "schedule", "", "context", "callback", "delay", "unscaled", "blocking");
        Script(b, "InitScript"); b.I("create-finish", "", "card"); Emit(b, "EndCreateCardItem");
        b.Label("wait"); b.I("creation-delay", "seconds"); b.Call(NativeBattleFlowPrograms.Prefix + "wait", "", "owner", "seconds"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "creation-loop", "owner"));
        return result.ToArray();
    }
}
