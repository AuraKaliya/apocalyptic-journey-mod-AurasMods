using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeSkillEffectsPrograms
{
    public const string Prefix = "native:framework/skill-effects/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    public static IEnumerable<RuleProgram> Framework => All.Where(p => p.Id.StartsWith(Prefix, System.StringComparison.Ordinal));
    public static IEnumerable<RuleProgram> Content => All.Where(p => !p.Id.StartsWith(Prefix, System.StringComparison.Ordinal));
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = new NativeFlowBuilder("native.skill-effect.");
        b.I("get-Money", "money"); b.C("five", StateValue.Int32(5)); b.Primitive("native.skill-effect.add-int", "money", "money", "five"); b.Call(Prefix + "money", "", "money"); b.Return(); result.Add(b.Build(Prefix + "blessing-win-money"));
        b = new NativeFlowBuilder("native.skill-effect."); b.Read("executor", "config", "executor"); b.I("money-callback", "callback"); b.C("event", StateValue.Text("Win")); b.Event("native-add", "", "executor", "event", "callback"); b.Return(); result.Add(b.Build("native:blessing_43/FightScript", "config"));
        b = new NativeFlowBuilder("native.skill-effect.");
        b.I("destroy-detached-view", "", "view"); b.Return(); result.Add(b.Build(Prefix + "destroy-detached-view", "view"));
        b = new NativeFlowBuilder("native.skill-effect.");
        b.I("create-blessing", "config", "definition"); b.C("phase", StateValue.Text("OwnScript")); b.Primitive("native.action.script", "script", "config", "phase"); b.DynamicCall("script", "config"); b.Return(); result.Add(b.Build(Prefix + "add-blessing", "definition"));
        b = new NativeFlowBuilder("native.skill-effect."); b.Yield("context"); b.Read("definition", "context", "definition"); b.Call(Prefix + "add-blessing", "", "definition"); b.Return(); result.Add(b.Build(Prefix + "delayed-blessing", "context"));
        b = new NativeFlowBuilder("native.skill-effect."); b.I("money", "changed", "value"); b.Branch("changed", "notify"); b.Jump("achievement");
        b.Label("notify"); b.C("property", StateValue.Text("Money")); b.Call(NativeRoleWatchers.NotifyProgram, "", "property"); b.I("money-audio");
        b.Label("achievement"); b.I("money-achievement"); b.Return(); result.Add(b.Build(Prefix + "money", "value"));
        foreach (var property in new[] { "Strength", "Perceive", "Lucky", "Wisdom" })
        {
            b = new NativeFlowBuilder("native.skill-effect."); b.C("key", StateValue.Text(property)); b.I("attribute-write", "", "key", "value");if(property=="Wisdom")b.Call(Prefix+"wisdom-cards");b.I("attribute-special","","key"); b.C("property", StateValue.Text("VarsMap")); b.Call(NativeRoleWatchers.NotifyProgram, "", "property");
            b.I("attribute-blessings", "contexts", "key"); b.C("index", StateValue.Int32(0)); b.C("entry", StateValue.Symbol(Prefix + "delayed-blessing")); b.C("nil", StateValue.Reference(0)); b.C("blocking", StateValue.Boolean(false));
            b.Label("loop"); b.Primitive("native.flow.more", "more", "contexts", "index"); b.Branch("more", "spawn"); b.Return();
            b.Label("spawn"); b.Primitive("native.flow.at", "context", "contexts", "index"); b.Event("task-spawn-inline", "task", "entry", "context", "nil", "blocking", "context"); b.Increment("index"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "set-" + property, "value"));
        }
        b=new NativeFlowBuilder("native.skill-effect.");b.I("wisdom-present","present");b.Branch("present","bottom");b.Return();b.Label("bottom");b.I("wisdom-bottom","changed");b.Branch("changed","notify-bottom");b.Jump("top");b.Label("notify-bottom");b.C("property",StateValue.Text("CardBottomCount"));b.Call(NativeRoleWatchers.NotifyProgram,"","property");b.Label("top");b.I("wisdom-top","changed");b.Branch("changed","notify-top");b.Jump("reserve");b.Label("notify-top");b.C("property",StateValue.Text("CardTopCount"));b.Call(NativeRoleWatchers.NotifyProgram,"","property");b.Label("reserve");b.I("wisdom-reserve");b.Return();result.Add(b.Build(Prefix+"wisdom-cards"));
        foreach(var property in new[]{"MainVarUpperBound","SecondaryVarUpperBound","OtherVarUpperBound"}){b=new NativeFlowBuilder("native.skill-effect.");b.C("property",StateValue.Text(property));b.I("role-property","changed","property","value");b.Branch("changed","notify");b.Return();b.Label("notify");b.Call(NativeRoleWatchers.NotifyProgram,"","property");b.Return();result.Add(b.Build(Prefix+"set-"+property,"value"));}
        b=new NativeFlowBuilder("native.skill-effect.");b.I("selected-attributes","items");b.C("index",StateValue.Int32(0));b.Primitive("native.scalar.text-to-int","delta","value");b.Label("loop");b.Primitive("native.flow.more","more","items","index");b.Branch("more","item");b.Return();b.Label("item");b.Primitive("native.flow.at","item","items","index");b.Read("key","item","key");b.I("attribute-value","current","key");b.I("add-int","next","current","delta");b.I("attribute-program","entry","key");b.DynamicCall("entry","next");b.Increment("index");b.Jump("loop");b.Return();result.Add(b.Build(Prefix+"change-selected","value"));
        // ForEachObject: capture targets, emit source and per-target ScriptExecute, preserve direct-status bypass.
        b = new NativeFlowBuilder("native.skill-effect."); b.Read("target", "executor", "status"); b.C("nil", StateValue.Reference(0)); b.Equal("indirect", "target", "nil"); b.Branch("indirect", "targets"); b.I("career-one", "", "executor", "career"); b.Return();
        b.Label("targets"); b.Defer("clear-status", "executor"); b.Read("self", "executor", "Self"); b.Primitive("native.buff.script-valid-target", "valid", "self"); b.Branch("valid", "start"); b.Return();
        b.Label("start"); b.Primitive("native.buff.script-targets", "targets", "executor"); b.I("career-arguments", "arguments", "career"); b.I("career-payload", "payload", "executor", "arguments"); b.Primitive("native.buff.script-event", "event", "self"); b.Emit("event", "nil", "payload"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "targets", "index"); b.Branch("more", "target"); b.Return();
        b.Label("target"); b.Primitive("native.flow.at", "target", "targets", "index"); b.Primitive("native.buff.script-valid-target", "valid", "target"); b.Branch("valid", "change"); b.Jump("next");
        b.Label("change"); b.Write("executor", "status", "target"); b.I("career-payload", "payload", "executor", "arguments"); b.Primitive("native.buff.script-event", "event", "target"); b.Emit("event", "nil", "payload"); b.Read("career", "arguments", "0"); b.I("career-one", "", "executor", "career");
        b.Label("next"); b.Increment("index"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "change-career", "executor", "career"));
        b = new NativeFlowBuilder("native.skill-effect."); b.Read("target", "executor", "status"); b.C("nil", StateValue.Reference(0)); b.Equal("indirect", "target", "nil"); b.Branch("indirect", "targets"); b.Call(Prefix + "hp-one", "", "executor", "value"); b.Return();
        b.Label("targets"); b.Defer("clear-status", "executor"); b.Read("self", "executor", "Self"); b.Primitive("native.buff.script-valid-target", "valid", "self"); b.Branch("valid", "start"); b.Return();
        b.Label("start"); b.Primitive("native.buff.script-targets", "targets", "executor"); b.I("career-arguments", "arguments", "value"); b.I("hp-payload", "payload", "executor", "arguments"); b.Primitive("native.buff.script-event", "event", "self"); b.Emit("event", "nil", "payload"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "targets", "index"); b.Branch("more", "target"); b.Return();
        b.Label("target"); b.Primitive("native.flow.at", "target", "targets", "index"); b.Primitive("native.buff.script-valid-target", "valid", "target"); b.Branch("valid", "execute"); b.Jump("next");
        b.Label("execute"); b.Write("executor", "status", "target"); b.I("hp-payload", "payload", "executor", "arguments"); b.Primitive("native.buff.script-event", "event", "target"); b.Emit("event", "nil", "payload"); b.Read("value", "arguments", "0"); b.I("hp-route", "sent", "executor", "value"); b.Branch("sent", "next"); b.Call(Prefix + "hp-one", "", "executor", "value");
        b.Label("next"); b.Increment("index"); b.Jump("loop"); b.Return(); result.Add(b.Build(Prefix + "change-hp", "executor", "value"));
        b = new NativeFlowBuilder("native.skill-effect."); b.Read("owner", "executor", "status"); b.Primitive("native.scalar.text-to-int", "amount", "value"); b.I("negative", "damage", "amount"); b.Branch("damage", "damage");
        b.C("type", StateValue.Text("Heal")); b.Call(NativeVitalPrograms.Prefix + "heal", "", "owner", "amount", "type"); b.Return();
        b.Label("damage"); b.I("negate", "amount", "amount"); b.Read("config", "executor", "config"); b.Read("definition", "config", "definitionId"); b.Read("self", "executor", "Self"); b.I("unit-id", "source", "self"); b.C("type", StateValue.Text("Dot")); b.Call(NativeVitalPrograms.Prefix + "hit", "", "owner", "amount", "type", "definition", "source"); b.Return(); result.Add(b.Build(Prefix + "hp-one", "executor", "value"));
        return result.ToArray();
    }
}
