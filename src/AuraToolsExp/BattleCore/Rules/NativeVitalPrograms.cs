using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Property setters and role notifications retain their native ordering across callbacks.</summary>
public static class NativeVitalPrograms
{
    public const string Prefix = "native:framework/vital/";
    private sealed class Builder
    {
        private readonly List<RuleInstruction> code = new(); private readonly Dictionary<string, int> labels = new(); private readonly Dictionary<int, string> jumps = new();
        internal void C(string name, StateValue value) => code.Add(new RuleInstruction(RuleCode.Constant, name, value: value));
        internal void R(string name, string owner, string key) => code.Add(new RuleInstruction(RuleCode.ReadField, name, owner, key: key));
        internal void W(string owner, string key, string value) => code.Add(new RuleInstruction(RuleCode.WriteField, input: owner, other: value, key: key));
        internal void I(string key, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.vital." + key, arguments: args));
        internal void Hit(string key, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.hit." + key, arguments: args));
        internal void Script(string key, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.script-damage." + key, arguments: args));
        internal void Defence(string key, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.script-defence." + key, arguments: args));
        internal void ClearStatusOnExit() { C("nil", StateValue.Reference(0)); code.Add(new RuleInstruction(RuleCode.DeferFieldWrite, input: "executor", other: "nil", key: "status")); }
        internal void Copy(string output, string input) => code.Add(new RuleInstruction(RuleCode.Copy, output, input));
        internal void Add(string output, string a, string b) => code.Add(new RuleInstruction(RuleCode.AddInt32, output, a, b));
        internal void Sub(string output, string a, string b) => code.Add(new RuleInstruction(RuleCode.SubtractInt32, output, a, b));
        internal void Eq(string output, string a, string b) => code.Add(new RuleInstruction(RuleCode.Equal, output, a, b));
        internal void Label(string name) => labels.Add(name, code.Count);
        internal void Branch(string condition, string target) { jumps.Add(code.Count, target); code.Add(new RuleInstruction(RuleCode.Branch, input: condition)); }
        internal void Jump(string target) { jumps.Add(code.Count, target); code.Add(new RuleInstruction(RuleCode.Jump)); }
        internal void Call(string operation, params string[] args) => code.Add(new RuleInstruction(RuleCode.Call, key: Prefix + operation, arguments: args));
        internal void ForeignCall(string program, params string[] args) => code.Add(new RuleInstruction(RuleCode.Call, key: program, arguments: args));
        internal void Return(string input = "") => code.Add(new RuleInstruction(RuleCode.Return, input: input));
        internal void Event(string name, string payload = "nil")
        {
            C("eventKind", StateValue.Text(name)); I("event", "event", "owner", "eventKind"); C("nil", StateValue.Reference(0));
            code.Add(new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "event", "nil", payload }));
        }
        internal void Notify(string name)
        { C("property", StateValue.Text(name)); code.Add(new RuleInstruction(RuleCode.Call, key: NativeRoleWatchers.NotifyProgram, arguments: new[] { "property" })); }
        internal void Command(string name, string amount)
        { C("command", StateValue.Text(name)); I("command", "", "owner", "command", amount); }
        internal RuleProgram Build(string name, params string[] parameters) => new(Prefix + name, parameters, code.Select((op, i) => jumps.TryGetValue(i, out var label) ? new RuleInstruction(op.Code, input: op.Input, target: labels[label]) : op));
    }
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var programs = new List<RuleProgram>(); var b = new Builder();
        b.I("defend", "", "owner", "value"); b.Return(); programs.Add(b.Build("defend", "owner", "value"));

        b = new Builder(); b.R("old", "owner", "status/curHp"); b.Eq("same", "old", "value"); b.Branch("same", "end");
        b.R("max", "owner", "status/maxHp"); b.I("greater", "overflow", "value", "max"); b.Branch("overflow", "overflow"); b.Jump("write");
        b.Label("overflow"); b.I("overflow-defence", "", "owner", "value"); b.I("overflow-payload", "payload", "owner", "value"); b.Event("HealOut", "payload"); b.R("value", "owner", "status/maxHp");
        b.Label("write"); b.R("old", "owner", "status/curHp"); b.Sub("delta", "value", "old"); b.W("owner", "status/curHp", "value");
        b.I("positive-local-hp", "local", "owner"); b.Branch("local", "role"); b.Jump("event"); b.Label("role"); b.Call("role-san", "value");
        b.Label("event"); b.Event("HpChange"); b.I("clamp-hp-command", "amount", "owner", "delta"); b.Command("CurHp", "amount"); b.Label("end"); b.Return(); programs.Add(b.Build("hp", "owner", "value"));

        b = new Builder(); b.R("old", "owner", "status/maxHp"); b.Eq("same", "old", "value"); b.Branch("same", "end"); b.R("hp", "owner", "status/curHp");
        b.I("greater", "clamp", "hp", "value"); b.Branch("clamp", "clamp"); b.Jump("write"); b.Label("clamp"); b.Call("hp", "owner", "value");
        b.Label("write"); b.R("old", "owner", "status/maxHp"); b.Sub("delta", "value", "old"); b.W("owner", "status/maxHp", "value"); b.C("zero", StateValue.Int32(0)); b.I("greater", "gained", "delta", "zero");
        b.Branch("gained", "gain-event"); b.Jump("command"); b.Label("gain-event"); b.Event("MaxHpAdd");
        b.Label("command"); b.Command("MaxHp", "delta"); b.Branch("gained", "heal"); b.Jump("role"); b.Label("heal"); b.R("hp", "owner", "status/curHp"); b.Add("next", "hp", "delta"); b.Call("hp", "owner", "next");
        b.Label("role"); b.I("local", "local", "owner"); b.Branch("local", "sync-role"); b.Jump("end"); b.Label("sync-role"); b.Call("role-max", "value"); b.Label("end"); b.Return(); programs.Add(b.Build("max-hp", "owner", "value"));

        b = new Builder(); b.I("role", "role"); b.R("dead", "role", "role/isDead"); b.Branch("dead", "end"); b.R("old", "role", "role/san"); b.Eq("same", "old", "value"); b.Branch("same", "end");
        b.W("role", "role/san", "value"); b.Notify("San"); b.R("san", "role", "role/san"); b.R("max", "role", "role/maxSan"); b.I("greater", "clamp", "san", "max"); b.Branch("clamp", "clamp"); b.Jump("sync");
        b.Label("clamp"); b.W("role", "role/san", "max"); b.Notify("San"); b.Label("sync"); b.I("player", "owner");b.C("nil",StateValue.Reference(0));b.Eq("missing","owner","nil");b.Branch("missing","end"); b.R("hp", "owner", "status/curHp"); b.R("san", "role", "role/san"); b.Eq("same", "hp", "san"); b.Branch("same", "end");
        b.Call("hp", "owner", "san"); b.I("update-status", "", "owner"); b.Label("end"); b.Return(); programs.Add(b.Build("role-san", "value"));

        b = new Builder(); b.I("role", "role"); b.R("old", "role", "role/maxSan"); b.Eq("same", "old", "value"); b.Branch("same", "end");
        b.W("role", "role/maxSan", "value"); b.Notify("MaxSan"); b.Sub("delta", "value", "old"); b.I("positive", "gain", "delta"); b.R("san", "role", "role/san"); b.Add("next", "san", "gain"); b.Call("role-san", "next");
        b.R("san", "role", "role/san"); b.R("max", "role", "role/maxSan"); b.I("greater", "clamp", "san", "max"); b.Branch("clamp", "clamp"); b.Jump("sync"); b.Label("clamp"); b.Call("role-san", "max");
        b.Label("sync"); b.I("player", "owner");b.C("nil",StateValue.Reference(0));b.Eq("missing","owner","nil");b.Branch("missing","end"); b.R("hp", "owner", "status/maxHp"); b.R("max", "role", "role/maxSan"); b.Eq("same", "hp", "max"); b.Branch("same", "end"); b.Call("max-hp", "owner", "max"); b.I("update-status", "", "owner");
        b.Label("end"); b.Return(); programs.Add(b.Build("role-max", "value"));
        b = new Builder(); b.I("heal-valid", "valid", "owner"); b.Branch("valid", "start"); b.Return();
        b.Label("start"); b.I("heal-amount", "amount", "owner", "value", "type"); b.I("heal-payload", "payload", "owner", "amount"); b.Event("Heal", "payload");
        b.I("heal-adjust", "amount", "owner", "amount"); b.I("heal-effect", "", "owner"); b.I("heal-wire", "", "owner", "amount", "type");
        b.R("old", "owner", "status/curHp"); b.Add("next", "old", "amount"); b.Call("hp", "owner", "next"); b.I("heal-ui", "show", "owner"); b.Branch("show", "show"); b.Return();
        b.Label("show"); b.Event("Heal"); b.I("heal-popup", "", "owner", "amount", "type"); b.Return(); programs.Add(b.Build("heal", "owner", "value", "type"));
        b = new Builder(); b.C("zero", StateValue.Int32(0)); b.C("nil", StateValue.Reference(0)); b.Hit("plan", "plan", "owner", "value", "type", "fromDataId", "fromId");
        b.Eq("ignored", "plan", "nil"); b.Branch("ignored", "ignored"); b.R("amount", "plan", "amount"); b.R("revive", "plan", "reviveHeal"); b.Branch("revive", "revive"); b.R("ignore", "plan", "ignoreDefend"); b.Branch("ignore", "ignore");
        b.R("shield", "owner", "status/defend"); b.I("greater", "penetrates", "amount", "shield"); b.Branch("penetrates", "partial");
        b.Sub("next", "shield", "amount"); b.Call("defend", "owner", "next"); b.Copy("result", "amount"); b.Jump("popup");
        b.Label("partial"); b.Sub("amount", "amount", "shield"); b.Hit("cap", "amount", "plan", "amount"); b.R("result", "owner", "status/defend"); b.Call("defend", "owner", "zero"); b.Jump("hp");
        b.Label("ignore"); b.Hit("cap", "amount", "plan", "amount"); b.Copy("result", "zero");
        b.Label("hp"); b.R("hp", "owner", "status/curHp"); b.Sub("next", "hp", "amount"); b.Call("hp", "owner", "next"); b.Hit("post-hp", "", "plan", "amount");
        b.Add("result", "result", "amount"); b.Hit("hurt-payload", "payload", "plan", "amount"); b.Event("Hurt", "payload");
        b.Label("popup"); b.Hit("popup", "", "plan", "result"); b.Hit("finish", "", "plan", "result"); b.Return("result");
        b.Label("revive"); b.Eq("empty", "amount", "zero"); b.Branch("empty", "revive-empty"); b.R("hp", "owner", "status/curHp"); b.Add("next", "hp", "amount"); b.Call("hp", "owner", "next"); b.Copy("result", "amount"); b.Hit("revive-ready", "ready", "plan"); b.Branch("ready", "revive-now"); b.Jump("popup");
        b.Label("revive-now"); b.Hit("consume-revive", "", "plan"); b.C("percent", StateValue.Int32(100)); b.ForeignCall(NativeLifecyclePrograms.Prefix + "resurrect", "owner", "percent"); b.Jump("popup");
        b.Label("revive-empty"); b.Hit("finish", "", "plan", "zero"); b.Return("zero");
        b.Label("ignored"); b.Return("zero"); programs.Add(b.Build("hit", "owner", "value", "type", "fromDataId", "fromId"));
        b = new Builder(); b.Script("objects", "targets", "executor"); b.Script("damage-type", "type", "executor", "type"); b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1)); b.C("trueType", StateValue.Text("True"));
        b.Label("next"); b.Script("more", "more", "targets", "index"); b.Branch("more", "target"); b.Jump("after");
        b.Label("target"); b.Script("at", "target", "targets", "index"); b.Script("target", "", "target"); b.Script("self", "owner", "executor"); b.Event("Attack"); b.W("executor", "status", "target");
        b.Script("amount", "amount", "executor", "value", "type"); b.Script("data-id", "data", "executor"); b.Script("self", "self", "executor"); b.Script("unit-id", "fromId", "self");
        b.Script("route", "sent", "executor", "amount", "data", "fromId", "type"); b.Branch("sent", "advance"); b.Script("number", "number", "amount"); b.Call("hit", "target", "number", "type", "data", "fromId");
        b.Eq("isTrue", "type", "trueType"); b.Branch("isTrue", "true-event"); b.Jump("advance");
        b.Label("true-event"); b.Script("true-payload", "payload", "executor", "target", "amount"); b.Script("self", "owner", "executor"); b.Event("TrueDamage", "payload");
        b.Label("advance"); b.Add("index", "index", "one"); b.Jump("next");
        b.Label("after"); b.Script("attack-done", "doneEvent", "type"); b.Branch("doneEvent", "done-event"); b.Jump("end");
        b.Label("done-event"); b.Script("self", "owner", "executor"); b.Event("AttackDone"); b.Label("end"); b.C("nil", StateValue.Reference(0)); b.W("executor", "status", "nil"); b.Return(); programs.Add(b.Build("script-damage", "executor", "value", "type"));
        b = new Builder(); b.R("owner", "executor", "status"); b.Defence("nonnull", "direct", "owner"); b.Branch("direct", "direct"); b.ClearStatusOnExit();
        b.R("owner", "executor", "Self"); b.Defence("valid", "valid", "owner"); b.Branch("valid", "start"); b.Return();
        b.Label("start"); b.Defence("targets", "targets", "executor"); b.Defence("arguments", "arguments", "value"); b.Defence("payload", "payload", "executor", "arguments"); b.Event("ScriptExecute", "payload");
        b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1)); b.Label("next"); b.Script("more", "more", "targets", "index"); b.Branch("more", "target"); b.Return();
        b.Label("target"); b.Script("at", "owner", "targets", "index"); b.Defence("valid", "valid", "owner"); b.Branch("valid", "execute"); b.Jump("advance");
        b.Label("execute"); b.W("executor", "status", "owner"); b.Defence("payload", "payload", "executor", "arguments"); b.Event("ScriptExecute", "payload"); b.R("value", "arguments", "0");
        b.Defence("route", "sent", "executor", "value"); b.Branch("sent", "advance"); b.Call("defence-one", "executor", "value");
        b.Label("advance"); b.Add("index", "index", "one"); b.Jump("next"); b.Label("direct"); b.Call("defence-one", "executor", "value"); b.Return(); programs.Add(b.Build("script-defence", "executor", "value"));
        b = new Builder(); b.R("owner", "executor", "status"); b.Defence("nonnull", "valid", "owner"); b.Branch("valid", "start"); b.Return();
        b.Label("start"); b.Defence("eclipsed", "eclipsed", "executor"); b.Branch("eclipsed", "heal"); b.Defence("applicable", "apply", "executor"); b.Branch("apply", "defence"); b.Return();
        b.Label("defence"); b.Defence("amount", "amount", "executor", "value"); b.Call("defend", "owner", "amount"); b.Return();
        b.Label("heal"); b.Defence("heal-amount", "amount", "executor", "value"); b.C("zero", StateValue.Int32(0)); b.I("greater", "positive", "amount", "zero"); b.Branch("positive", "do-heal"); b.Return();
        b.Label("do-heal"); b.C("type", StateValue.Text("Heal")); b.Call("heal", "owner", "amount", "type"); b.Return(); programs.Add(b.Build("defence-one", "executor", "value"));
        return programs.ToArray();
    }
}
