using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>SkillItem.TrueUse and the reviewed native complex-skill entry bodies share the battle VM.</summary>
public static class NativeSkillPrograms
{
    public const string Prefix = "native:framework/skill/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    public static IEnumerable<RuleProgram> Content => All.Where(p => !p.Id.StartsWith(Prefix, System.StringComparison.Ordinal));
    public static IEnumerable<RuleProgram> Framework => All.Where(p => p.Id.StartsWith(Prefix, System.StringComparison.Ordinal));
    private static NativeFlowBuilder B() => new("native.skill.");
    private static void Script(NativeFlowBuilder b, string phase, string config = "config")
    { b.C("$phase", StateValue.Text(phase)); b.Primitive("native.action.script", "$script", config, "$phase"); b.DynamicCall("$script", config); }
    private static void Cleanup(NativeFlowBuilder b)
    { b.I("event-owner", "$eventOwner", "context"); b.Event("clear-native-owner", "", "$eventOwner"); b.I("selection-cleanup", "", "context"); }
    private static void ChoiceBody(NativeFlowBuilder b)
    {
        b.Read("slots", "context", "slots"); b.Read("maximum", "context", "maximum"); b.Choice("slots", "maximum", true); b.Selected("selected"); b.I("selection-commit", "", "context", "selected");
        b.C("event", StateValue.Text("SelectCardEnd")); b.C("nil", StateValue.Reference(0)); b.Emit("event", "nil", "nil"); b.Return();
    }
    private static void Select(NativeFlowBuilder b, string mode, float delay)
    {
        b.C("mode", StateValue.Text(mode)); b.C("delay", StateValue.Float32(delay)); b.I("selection-context", "context", "config", "mode", "candidates", "delay");
        b.C("entry", StateValue.Symbol(Prefix + "select")); b.C("nil", StateValue.Reference(0)); b.C("blocking", StateValue.Boolean(true)); b.Equal("none", "context", "nil"); b.Branch("none", "selection-not-started");
        b.Event("task-spawn-inline", "task", "entry", "context", "nil", "blocking", "context"); b.Label("selection-not-started");
    }
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = B();
        b.I("prepare", "config", "skill", "target"); Script(b, "UseScript"); b.I("vocal", "", "config"); Script(b, "InitScript"); Script(b, "InitScript");
        b.I("refresh", "", "config"); b.I("buff-views"); b.I("presentation", "", "config"); b.Call(NativeBattleFlowPrograms.Prefix + "drain"); b.Return(); result.Add(b.Build(Prefix + "use", "skill", "target"));
        foreach (var mode in new[] { "retrieve", "convert" })
        {
            b = B(); b.I("begin-" + mode, "ready", "config"); b.Branch("ready", "select"); b.Return();
            b.Label("select"); b.I("deck", "candidates"); Select(b, mode, mode == "convert" ? 1.33f : 0); b.Return();
            result.Add(b.Build("native:" + (mode == "retrieve" ? "careercard_1" : "careercard_9") + "/UseScript", "config"));
        }
        b = B(); b.I("self", "executor", "config"); b.C("buff", StateValue.Text("SpecialBuff_CalamityIncarnates")); b.C("one", StateValue.Text("1"));
        b.Call(NativeBuffPrograms.Prefix + "script-add", "", "executor", "buff", "one"); b.I("pay-calamity"); b.C("career", StateValue.Text("career_4"));
        b.Call(NativeSkillEffectsPrograms.Prefix + "change-career", "", "executor", "career"); b.Return(); result.Add(b.Build("native:careercard_3/UseScript", "config"));
        b = B(); b.I("spend-popularity", "paid", "config"); b.Branch("paid", "buff"); b.Return();
        b.Label("buff"); b.I("popularity-buff", "buff"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "buff", "nil"); b.Branch("none", "generate"); b.I("popularity", "amount");
        b.Call(NativeBuffPrograms.Prefix + "set-level", "", "buff", "amount"); b.Label("generate"); b.I("refresh", "", "config"); b.I("generate", "candidates", "config"); Select(b, "generate", 0); b.Return(); result.Add(b.Build("native:careercard_23/UseScript", "config"));

        foreach (var imported in new[] { false, true })
        {
            b = B(); b.TryCall(Prefix + (imported ? "import-choice" : "select-body"), "error", "message", "failed", "context"); Cleanup(b); b.Return();
            b.Label("failed"); Cleanup(b); b.I("rethrow", "", "error", "message", "@caughtCancellation"); b.Return(); result.Add(b.Build(Prefix + (imported ? "import-select" : "select"), "context"));
        }
        b = B(); b.Yield("context"); b.Label("wait"); b.I("selection-available", "available", "context"); b.Branch("available", "acquire"); b.Yield("context"); b.Jump("wait");
        b.Label("acquire"); b.I("selection-acquire", "", "context"); b.I("has-delay", "delayed", "context"); b.Branch("delayed", "delay"); b.Jump("can-open");
        b.Label("delay"); b.Read("delay", "context", "delay"); b.Call(NativeBattleFlowPrograms.Prefix + "wait", "", "context", "delay"); b.Label("can-open");
        b.I("selection-open", "open", "context"); b.Branch("open", "open"); b.Return();
        b.Label("open"); b.I("selection-delegate", "callback", "context"); b.C("event", StateValue.Text("SelectCardEnd")); b.C("disposal", StateValue.Int32(0)); b.Event("add", "", "event", "context", "callback", "disposal");
        ChoiceBody(b); result.Add(b.Build(Prefix + "select-body", "context"));
        b = B(); ChoiceBody(b); result.Add(b.Build(Prefix + "import-choice", "context"));
        b = B(); b.TryCall(Prefix + "dispatch-callback", "error", "message", "failed", "context"); Cleanup(b); b.Return(); b.Label("failed"); Cleanup(b); b.I("rethrow", "", "error", "message", "@caughtCancellation"); b.Return(); result.Add(b.Build(Prefix + "select-callback", "context"));
        b = B(); b.I("selection-completion", "program", "context"); b.DynamicCall("program", "context"); b.Return(); result.Add(b.Build(Prefix + "dispatch-callback", "context"));
        b = B(); b.I("retrieve-complete", "", "context"); b.Return(); result.Add(b.Build(Prefix + "retrieve-complete", "context"));
        b = B(); b.I("generate-complete", "", "context"); b.Return(); result.Add(b.Build(Prefix + "generate-complete", "context"));
        b = B(); b.I("conversion-begin", "card", "context"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "card", "nil"); b.Branch("none", "done");
        b.I("remove-permanent", "", "card");
        foreach (var zone in new[] { CardZoneKind.Draw, CardZoneKind.Discard })
        {
            var label = zone.ToString(); b.C("zone", StateValue.Int32((int)zone)); b.I("conversion-pile", "cards", "card", "zone"); b.C("index", StateValue.Int32(0));
            b.Label(label + "-loop"); b.Primitive("native.flow.more", "more", "cards", "index"); b.Branch("more", label + "-item"); b.Jump(label + "-done");
            b.Label(label + "-item"); b.Primitive("native.flow.at", "removed", "cards", "index"); b.I("conversion-remove-pile", "", "removed", "zone"); Script(b, "InitScript", "removed"); b.I("conversion-pile-visual", "", "removed"); b.Increment("index"); b.Jump(label + "-loop"); b.Label(label + "-done");
        }
        b.C("force", StateValue.Boolean(false));
        foreach (var zone in new[] { CardZoneKind.Hand, CardZoneKind.InPlay })
        {
            var label = zone.ToString(); b.C("zone", StateValue.Int32((int)zone)); b.I("conversion-view", "removed", "card", "zone"); b.Equal("none", "removed", "nil"); b.Branch("none", label + "-done");
            b.Call(NativeTurnCardPrograms.Prefix + "burn", "", "removed", "force"); b.Label(label + "-done");
        }
        b.Read("blessing", "context", "blessing"); b.Call(NativeSkillEffectsPrograms.Prefix + "add-blessing", "", "blessing");
        b.I("conversion-fight-config", "config", "context"); Script(b, "FightScript"); b.Label("done"); b.Return(); result.Add(b.Build(Prefix + "convert-complete", "context"));
        b = B(); b.I("cancelled-choices", "tasks"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "tasks", "index"); b.Branch("more", "cancel"); b.Return();
        b.Label("cancel"); b.Primitive("native.flow.at", "task", "tasks", "index"); b.I("choice-token", "token", "task"); b.Event("task-cancel-choice", "", "task", "token"); b.Increment("index"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "poll-cancellation"));
        b = B(); b.Call(Prefix + "poll-cancellation"); b.I("closing-choice", "task"); b.C("nil", StateValue.Reference(0)); b.Equal("none", "task", "nil"); b.Branch("none", "done");
        b.I("closing-prompt", "prompt", "task"); b.Event("task-close-choice", "", "task", "prompt"); b.Label("done"); b.Return(); result.Add(b.Build(Prefix + "close-deck"));
        b = B(); b.I("toggle-view", "close", "task", "prompt", "view"); b.Branch("close", "close"); b.Return(); b.Label("close"); b.I("choice-views", "selected", "task"); b.C("confirmed", StateValue.Int32((int)SelectionEndReason.Confirmed)); b.Event("task-select", "", "task", "prompt", "confirmed", "selected"); b.Return(); result.Add(b.Build(Prefix + "toggle-view", "task", "prompt", "view"));
        b = B(); b.Event("task-close-choice", "", "task", "prompt"); b.Return(); result.Add(b.Build(Prefix + "close-choice", "task", "prompt"));
        b = B(); b.I("imported-task", "task", "context"); b.I("context-token", "token", "context"); b.Event("task-cancel-choice", "", "task", "token"); b.Return(); result.Add(b.Build(Prefix + "import-cancel", "context"));
        return result.ToArray();
    }
}
