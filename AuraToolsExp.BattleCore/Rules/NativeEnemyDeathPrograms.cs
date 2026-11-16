using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeEnemyDeathPrograms
{
    public const string Prefix = "native:framework/enemy-death/";
    private sealed class Builder
    {
        internal readonly List<RuleInstruction> Code = new(); private readonly Dictionary<string, int> labels = new(); private readonly Dictionary<int, string> jumps = new();
        internal void I(string key, string output = "", params string[] args) => Code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.enemy-death." + key, arguments: args));
        internal void C(string name, StateValue value) => Code.Add(new RuleInstruction(RuleCode.Constant, name, value: value));
        internal void Label(string name) => labels.Add(name, Code.Count);
        internal void Branch(string condition, string target) { jumps.Add(Code.Count, target); Code.Add(new RuleInstruction(RuleCode.Branch, input: condition)); }
        internal void Jump(string target) { jumps.Add(Code.Count, target); Code.Add(new RuleInstruction(RuleCode.Jump)); }
        internal void Clear(string owner) => Code.Add(new RuleInstruction(RuleCode.Event, key: "clear-owner", arguments: new[] { owner }));
        internal void ClearNative(string owner) => Code.Add(new RuleInstruction(RuleCode.Event, key: "clear-native-owner", arguments: new[] { owner }));
        internal void Return() => Code.Add(new RuleInstruction(RuleCode.Return));
        internal RuleProgram Build(string name) => new(Prefix + name, new[] { "owner" }, Code.Select((op, i) => jumps.TryGetValue(i, out var label) ? new RuleInstruction(op.Code, input: op.Input, target: labels[label]) : op));
    }
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var b = new Builder(); b.I("begin", "run", "owner"); b.Branch("run", "event"); b.Return();
        b.Label("event"); b.I("player-present", "present"); b.Branch("present", "notify"); b.Jump("cleanup");
        b.Label("notify"); b.I("player-event", "event"); b.C("nil", StateValue.Reference(0)); b.Code.Add(new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "event", "nil", "nil" }));
        b.Label("cleanup"); b.I("status-owner", "status", "owner"); b.ClearNative("status"); b.I("kill-vocal", "", "owner");
        b.I("executor", "executor", "owner"); b.Clear("executor"); b.I("watchers", "", "executor"); b.I("visual", "", "owner");
        b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeTerminalPrograms.Prefix + "check-victory", arguments: new[] { "owner" })); b.Return(); var finalize = b.Build("finalize");
        b = new Builder(); b.I("destroy-begin", "allowed", "owner"); b.Branch("allowed", "begin"); b.Return(); b.Label("begin"); b.Clear("owner"); b.I("status-owner", "status", "owner"); b.ClearNative("status"); b.I("buffs", "buffs", "owner");
        b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1));
        b.Label("buff"); b.I("more", "more", "buffs", "index"); b.Branch("more", "cleanup"); b.Jump("end");
        b.Label("cleanup"); b.I("at", "buff", "buffs", "index"); b.I("contribution", "", "buff");
        b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeBuffPrograms.Prefix + "destroy", arguments: new[] { "buff" })); b.I("buff-destroyed", "", "buff");
        b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("buff");
        b.Label("end"); b.I("destroy-finish", "", "owner"); b.Return(); var destroy = b.Build("destroy");
        b = new Builder(); b.I("restore-time"); b.Return(); return new[] { finalize, destroy, b.Build("restore-time") };
    }
}
