using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>ObjectAction.ActionExecute and OtherObj.EndRound share the battle continuation stack.</summary>
public static class NativeIntentPrograms
{
    public const string Prefix = "native:framework/intent/";
    private sealed class Builder
    {
        internal readonly List<RuleInstruction> Code = new();
        private readonly Dictionary<string, int> labels = new(); private readonly Dictionary<int, string> jumps = new();
        internal void Label(string name) => labels.Add(name, Code.Count);
        internal void I(string key, string output = "", params string[] args) => Code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.intent." + key, arguments: args));
        internal void C(string name, StateValue value) => Code.Add(new RuleInstruction(RuleCode.Constant, name, value: value));
        internal void Branch(string value, string target) { jumps.Add(Code.Count, target); Code.Add(new RuleInstruction(RuleCode.Branch, input: value)); }
        internal void Jump(string target) { jumps.Add(Code.Count, target); Code.Add(new RuleInstruction(RuleCode.Jump)); }
        internal void Script(string phase)
        {
            C("phase", StateValue.Text(phase)); Code.Add(new RuleInstruction(RuleCode.Invoke, "script", key: "native.action.script", arguments: new[] { "card", "phase" }));
            Code.Add(new RuleInstruction(RuleCode.Event, key: "call", arguments: new[] { "script", "card" }));
        }
        internal void Event(string name, bool typed = false)
        {
            C("name", StateValue.Text(name));
            if (typed) I("event", "event", "owner", "name", "card"); else I("event", "event", "owner", "name");
            C("nil", StateValue.Reference(0));
            if (typed) I("payload", "payload", "owner", "card");
            Code.Add(new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "event", "nil", typed ? "payload" : "nil" }));
        }
        internal void Buffs(string reduction)
        { C("way", StateValue.Text(reduction)); Code.Add(new RuleInstruction(RuleCode.Call, key: NativeBuffPrograms.Prefix + "check-all", arguments: new[] { "owner", "way" })); }
        internal void Frame()
        { C("nil", StateValue.Reference(0)); Code.Add(new RuleInstruction(RuleCode.Call, key: NativeActionPrograms.Prefix + "frame", arguments: new[] { "nil" })); }
        internal void Return(string value = "") => Code.Add(new RuleInstruction(RuleCode.Return, input: value));
        internal RuleProgram Build(string name) => new(Prefix + name, new[] { "owner" }, Code.Select((op, i) => jumps.TryGetValue(i, out var label) ? new RuleInstruction(op.Code, input: op.Input, target: labels[label]) : op));
    }
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var b = new Builder(); b.I("prepare", "", "owner"); b.I("available", "ready", "owner"); b.Branch("ready", "use");
        b.I("finish", "trace"); b.Return("trace");
        b.Label("use"); b.I("head", "card", "owner"); b.I("owned", "owned", "owner"); b.Branch("owned", "execute");
        b.I("consume", "", "owner"); b.Frame(); b.I("finish", "trace"); b.Return("trace");
        b.Label("execute"); b.I("self", "", "owner", "card"); b.Script("TargetScript"); b.I("target", "", "owner", "card");
        b.Event("Action", true); b.Script("UseScript"); b.Event("ActionAfter", true); b.Buffs("ReducePerUse"); b.Script("InitScript");
        b.I("presentation", "", "card"); b.I("consume", "", "owner"); b.Frame(); b.I("finish", "trace"); b.Return("trace");
        var action = b.Build("execute");
        b = new Builder(); b.I("prepare", "", "owner"); b.I("end-allowed", "allowed", "owner"); b.Branch("allowed", "event"); b.I("finish", "trace"); b.Return("trace");
        b.Label("event"); b.Event("EndRound"); b.I("positive-hp", "alive", "owner"); b.Branch("alive", "buffs"); b.Frame(); b.I("finish", "trace"); b.Return("trace");
        b.Label("buffs"); b.Buffs("ReducePerTurn"); b.Frame(); b.I("finish", "trace"); b.Return("trace");
        var end = b.Build("end-round");
        b = new Builder(); b.I("prepare", "", "owner");
        b.I("plan-begin", "", "owner"); b.C("selected", StateValue.References(System.Array.Empty<long>())); b.C("unavailable", StateValue.References(System.Array.Empty<long>()));
        b.Label("choose"); b.I("plan-more", "more", "owner"); b.Branch("more", "pop"); b.Jump("reinsert");
        b.Label("pop"); b.I("heap-any", "any", "owner"); b.Branch("any", "popped"); b.I("repeat-last", "repeated", "owner"); b.Branch("repeated", "choose"); b.Jump("reinsert");
        b.Label("popped"); b.I("heap-pop", "intent", "owner"); b.I("off-cooldown", "ready", "intent"); b.Branch("ready", "select"); b.I("append", "unavailable", "unavailable", "intent"); b.Jump("pop");
        b.Label("select"); b.I("select", "", "owner", "intent"); b.I("append", "selected", "selected", "intent"); b.Jump("choose");
        b.Label("reinsert"); b.I("concat", "reinsert", "unavailable", "selected"); b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1));
        b.Label("push-loop"); b.I("more", "more", "reinsert", "index"); b.Branch("more", "push"); b.C("index", StateValue.Int32(0)); b.Jump("target-loop");
        b.Label("push"); b.I("at", "intent", "reinsert", "index"); b.I("heap-push", "", "owner", "intent"); b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("push-loop");
        b.Label("target-loop"); b.I("selected-more", "more", "owner", "index"); b.Branch("more", "target"); b.Frame(); b.I("finish", "trace"); b.Return("trace");
        b.Label("target"); b.I("selected-config", "card", "owner", "index"); b.Script("TargetScript"); b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("target-loop");
        b.Return();
        var plan = b.Build("plan");
        b = new Builder(); b.I("prepare", "", "owner"); b.C("popped", StateValue.References(System.Array.Empty<long>()));
        b.Label("loop"); b.I("heap-any", "any", "owner"); b.Branch("any", "pop"); b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1)); b.Jump("push-loop");
        b.Label("pop"); b.I("heap-pop", "intent", "owner"); b.I("cooldown", "card", "intent"); b.Script("InitScript"); b.I("append", "popped", "popped", "intent"); b.Jump("loop");
        b.Label("push-loop"); b.I("more", "more", "popped", "index"); b.Branch("more", "push"); b.Frame(); b.I("finish", "trace"); b.Return("trace");
        b.Label("push"); b.I("at", "intent", "popped", "index"); b.I("heap-push", "", "owner", "intent"); b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("push-loop");
        b.Return();
        return new[] { action, end, plan, b.Build("update-cooldowns") };
    }
}
