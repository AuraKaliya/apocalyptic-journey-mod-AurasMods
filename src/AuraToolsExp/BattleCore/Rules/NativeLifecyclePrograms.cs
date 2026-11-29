using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>State resolution, death callbacks and resurrection all retain their native outer stack.</summary>
public static class NativeLifecyclePrograms
{
    public const string Prefix = "native:framework/lifecycle/";
    private sealed class Builder
    {
        internal readonly List<RuleInstruction> Code = new(); private readonly Dictionary<string, int> labels = new(); private readonly Dictionary<int, string> jumps = new();
        internal void I(string key, string output = "", params string[] args) => Code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.lifecycle." + key, arguments: args));
        internal void C(string name, StateValue value) => Code.Add(new RuleInstruction(RuleCode.Constant, name, value: value));
        internal void R(string name, string owner, string key) => Code.Add(new RuleInstruction(RuleCode.ReadField, name, owner, key: key));
        internal void W(string owner, string key, string value) => Code.Add(new RuleInstruction(RuleCode.WriteField, input: owner, other: value, key: key));
        internal void Label(string label) => labels.Add(label, Code.Count);
        internal void Branch(string value, string label) { jumps.Add(Code.Count, label); Code.Add(new RuleInstruction(RuleCode.Branch, input: value)); }
        internal void Jump(string label) { jumps.Add(Code.Count, label); Code.Add(new RuleInstruction(RuleCode.Jump)); }
        internal void Call(string key, params string[] args) => Code.Add(new RuleInstruction(RuleCode.Call, key: Prefix + key, arguments: args));
        internal void Defer(string key, string value) => Code.Add(new RuleInstruction(RuleCode.DeferFieldWrite, input: "owner", other: value, key: key));
        internal void Event(string name)
        {
            C("name", StateValue.Text(name)); I("event", "event", "owner", "name"); C("nil", StateValue.Reference(0));
            Code.Add(new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "event", "nil", "nil" }));
        }
        internal void Return(string value = "") => Code.Add(new RuleInstruction(RuleCode.Return, input: value));
        internal RuleProgram Build(string name, params string[] args) => new(Prefix + name, args, Code.Select((op, i) => jumps.TryGetValue(i, out var label) ? new RuleInstruction(op.Code, input: op.Input, target: labels[label]) : op));
    }
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = new Builder();
        b.I("state-i8", "wide", "value"); b.Call("set-state", "owner", "wide"); b.Return(); result.Add(b.Build("set-state-i4", "owner", "value"));
        b = new Builder();
        b.I("record", "record", "owner"); b.Call("resolve-inner", "owner", "record"); b.I("publish", "", "owner", "record"); b.Return(); result.Add(b.Build("resolve", "owner"));
        b = new Builder(); b.R("authority", "owner", "status/IsApplyingAuthoritativeStatus"); b.R("network", "owner", "status/_NetEnqueue");
        b.Defer("status/IsApplyingAuthoritativeStatus", "authority"); b.Defer("status/_NetEnqueue", "network"); b.C("yes", StateValue.Boolean(true));
        b.W("owner", "status/IsApplyingAuthoritativeStatus", "yes"); b.W("owner", "status/_NetEnqueue", "yes"); b.I("copy-record", "transition", "owner", "record");
        b.I("needs-transition", "needed", "transition"); b.Branch("needed", "state"); b.Jump("check"); b.Label("state"); b.Call("set-state", "owner", "transition");
        b.Label("check"); b.Call("check-dead", "owner", "yes"); b.Return(); result.Add(b.Build("resolve-inner", "owner", "record"));

        b = new Builder(); b.I("state-allowed", "allowed", "owner", "value"); b.Branch("allowed", "write"); b.Return();
        b.Label("write"); b.W("owner", "status/_state", "value"); b.I("dead", "dead", "owner"); b.Branch("dead", "dead"); b.I("exit-grave", "", "owner"); b.Jump("finish");
        b.Label("dead"); b.I("death-vocal", "", "owner"); b.Event("BeforeDead"); b.I("revival-available", "revival", "owner"); b.Event("Dead");
        b.Branch("revival", "check"); b.I("enter-grave", "", "owner"); b.Label("check"); b.I("authority", "allowed"); b.Call("check-dead", "owner", "allowed");
        b.Label("finish"); b.I("state-finish", "", "owner"); b.Return(); result.Add(b.Build("set-state", "owner", "value"));

        b = new Builder(); b.I("check-allowed", "allowed", "owner"); b.Branch("allowed", "check"); b.Return();
        b.Label("check"); b.I("needs-death", "needed", "owner"); b.Branch("needed", "die"); b.I("dead", "dead", "owner"); b.Branch("dead", "resolve"); b.Return();
        b.Label("die"); b.C("deadState", StateValue.Int64(2)); b.Call("set-state", "owner", "deadState"); b.Return();
        b.Label("resolve"); b.I("enter-grave", "", "owner"); b.I("can-resolve", "allowed", "owner", "allowAuthority"); b.Branch("allowed", "life"); b.Return();
        b.Label("life"); b.I("consume-life", "life", "owner"); b.Branch("life", "resurrect-life"); b.I("rebirth", "percent", "owner"); b.I("rebirth-available", "rebirth", "owner", "percent"); b.Branch("rebirth", "resurrect-rebirth");
        b.I("final-program", "finalProgram", "owner"); b.Code.Add(new RuleInstruction(RuleCode.Event, key: "call", arguments: new[] { "finalProgram", "owner" })); b.Return();
        b.Label("resurrect-life"); b.C("percent", StateValue.Int32(100)); b.Call("resurrect", "owner", "percent"); b.Return();
        b.Label("resurrect-rebirth"); b.I("mark-rebirth", "", "owner"); b.Call("resurrect", "owner", "percent"); b.Return(); result.Add(b.Build("check-dead", "owner", "allowAuthority"));

        b = new Builder(); b.I("resurrect-allowed", "allowed", "owner"); b.Branch("allowed", "begin"); b.Return();
        b.Label("begin"); b.C("yes", StateValue.Boolean(true)); b.W("owner", "status/isResurrecting", "yes"); b.I("resurrect-hp", "hp", "owner", "percent"); b.Call("commit-state", "owner");
        b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeVitalPrograms.Prefix + "hp", arguments: new[] { "owner", "hp" }));
        b.W("owner", "status/curHp", "hp"); b.I("commit-player", "", "owner", "hp"); b.I("update-status", "", "owner"); b.I("revive-grave", "", "owner");
        b.C("program", StateValue.Symbol(Prefix + "resurrect-finish")); b.C("seconds", StateValue.Float32(.2f)); b.C("unscaled", StateValue.Boolean(false)); b.C("blocking", StateValue.Boolean(true));
        b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeBattleFlowPrograms.Prefix + "schedule", arguments: new[] { "owner", "program", "seconds", "unscaled", "blocking" }));
        b.Return(); result.Add(b.Build("resurrect", "owner", "percent"));
        b = new Builder(); b.C("yes", StateValue.Boolean(true)); b.C("no", StateValue.Boolean(false)); b.C("default", StateValue.Int64(0));
        b.W("owner", "status/isCommittingResurrection", "yes"); b.Defer("status/isCommittingResurrection", "no"); b.Call("set-state", "owner", "default"); b.Return(); result.Add(b.Build("commit-state", "owner"));
        b = new Builder(); b.C("no", StateValue.Boolean(false)); b.W("owner", "status/isResurrecting", "no"); b.I("resurrect-achievement", "", "owner");
        b.Event("Resurrection"); b.Event("ResurrectionEnd"); b.C("zero", StateValue.Float32(0)); b.W("owner", "status/dynamic/ResurrectionSource", "zero"); b.Return(); result.Add(b.Build("resurrect-finish", "owner"));

        return result.ToArray();
    }
}
