using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>The complete outer card-action continuation. Content, events and choices share this stack.</summary>
public static class NativeActionPrograms
{
    public const string Prefix = "native:framework/action/";
    private sealed class Builder
    {
        internal readonly List<RuleInstruction> Code = new();
        private readonly Dictionary<string, int> labels = new(); private readonly Dictionary<int, string> jumps = new();
        internal void Label(string name) => labels.Add(name, Code.Count);
        internal void I(string key, string output = "", params string[] args) => Code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.action." + key, arguments: args));
        internal void C(string name, StateValue value) => Code.Add(new RuleInstruction(RuleCode.Constant, name, value: value));
        internal void Branch(string value, string target) { jumps.Add(Code.Count, target); Code.Add(new RuleInstruction(RuleCode.Branch, input: value)); }
        internal void Jump(string target) { jumps.Add(Code.Count, target); Code.Add(new RuleInstruction(RuleCode.Jump)); }
        internal void Call(string name, params string[] args) => Code.Add(new RuleInstruction(RuleCode.Call, key: Prefix + name, arguments: args));
        internal void Return(string input = "") => Code.Add(new RuleInstruction(RuleCode.Return, input: input));
        internal void Event(string name)
        {
            C("eventKind", StateValue.Text(name)); I("event-name", "eventName", "eventKind"); I("event-payload", "payload", "eventKind", "card"); C("broadcast", StateValue.Reference(0));
            Code.Add(new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { "eventName", "broadcast", "payload" }));
        }
        internal void Script(string phase)
        {
            C("phase", StateValue.Text(phase)); Code.Add(new RuleInstruction(RuleCode.Call, key: NativeCardScriptPrograms.Prefix + "run", arguments: new[] { "card", "phase" }));
        }
        internal RuleProgram Build(string name, params string[] args) => new(Prefix + name, args, Code.Select((op, i) => jumps.TryGetValue(i, out var label) ? new RuleInstruction(op.Code, input: op.Input, target: labels[label]) : op));
    }
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = new Builder();
        b.I("prepare", "needsInit", "card", "target"); b.Branch("needsInit", "init"); b.Jump("commit"); b.Label("init"); b.Script("InitScript");
        b.Label("commit"); b.I("commit", "", "card"); b.Event("Action"); b.I("pay", "positive"); b.Branch("positive", "cost"); b.Jump("power");
        b.Label("cost"); b.Event("CostPower"); b.Label("power"); b.I("no-power", "empty"); b.Branch("empty", "no-power"); b.Jump("buffs"); b.Label("no-power"); b.Event("NoPower");
        b.Label("buffs"); b.I("player", "owner"); b.C("way", StateValue.Text("ReducePerUse")); b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeBuffPrograms.Prefix + "check-all", arguments: new[] { "owner", "way" }));
        b.I("callback-plan", "", "card"); b.I("late", "late"); b.Branch("late", "repeats"); b.Call("callbacks", "card");
        b.Label("repeats");b.I("normal-use","normal");b.Branch("normal","pre-use");b.I("blocked-use","","card");b.Jump("post-use");b.Label("pre-use"); b.I("pre-use", "", "card"); b.Script("PreUseScript"); b.I("repeats", "count", "card"); b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1));
        b.Label("loop"); b.I("repeat-more", "more", "index", "count"); b.Branch("more", "use"); b.Jump("after");
        b.Label("use"); b.Script("UseScript"); b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("loop");
        b.Label("after"); b.Event("ActionAfter"); b.I("presentation", "", "card");b.Label("post-use");b.I("post-use","","card"); b.I("late", "late"); b.Branch("late", "late-throw"); b.Jump("finish");
        b.Label("late-throw"); b.Call("callbacks", "card"); b.Label("finish"); b.I("commit-finish", "", "card"); b.Call("frame", "card");
        b.I("view-owner", "view", "card"); b.Code.Add(new RuleInstruction(RuleCode.Event, key: "clear-native-owner", arguments: new[] { "view" })); b.I("finish", "trace", "card"); b.Return("trace"); result.Add(b.Build("play", "card", "target"));

        b = new Builder(); b.I("throw-begin", "noCards", "card"); b.Branch("noCards", "no-card"); b.Jump("zone"); b.Label("no-card"); b.Event("NoCard");
        b.Label("zone"); b.I("throw-zone", "", "card"); b.Call("drop", "card"); b.Script("InitScript"); b.I("throw-finish"); b.Return(); result.Add(b.Build("throw", "card"));
        b = new Builder(); b.Script("DropScript"); b.Return(); result.Add(b.Build("drop", "card"));
        b=new Builder();b.Code.Add(new RuleInstruction(RuleCode.Call,key:NativeComplexCardPrograms.Prefix+"callbacks",arguments:new[]{"card"}));b.Return();result.Add(b.Build("callbacks","card"));
        b = new Builder(); b.Return(); result.Add(b.Build("empty", "config"));
        b = new Builder(); b.Return(); result.Add(b.Build("passive-router"));
        b = new Builder(); b.C("null", StateValue.Reference(0));
        b.Label("commands"); b.I("command-next", "command"); b.Code.Add(new RuleInstruction(RuleCode.Equal, "empty", "command", "null")); b.Branch("empty", "transport"); b.I("command-apply", "", "command"); b.Jump("commands");
        b.Label("transport"); b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeBuffPrograms.Prefix + "transport-drain"));
        b.Label("resolve"); b.I("resolve-next", "owner"); b.Code.Add(new RuleInstruction(RuleCode.Equal, "empty", "owner", "null")); b.Branch("empty", "hit"); b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeLifecyclePrograms.Prefix + "resolve", arguments: new[] { "owner" })); b.Jump("resolve");
        b.Label("hit"); b.I("afterhit-next", "owner"); b.Code.Add(new RuleInstruction(RuleCode.Equal, "empty", "owner", "null")); b.Branch("empty", "destroy"); b.I("alive", "alive", "owner"); b.Branch("alive", "afterhit"); b.Jump("hit");
        b.Label("afterhit"); b.C("way", StateValue.Text("ReducePerAttacked")); b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeBuffPrograms.Prefix + "check-all", arguments: new[] { "owner", "way" })); b.Jump("commands");
        b.Label("destroy"); b.I("destroy-next", "buff"); b.Code.Add(new RuleInstruction(RuleCode.Equal, "empty", "buff", "null")); b.Branch("empty", "refresh"); b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeBuffPrograms.Prefix + "destroy", arguments: new[] { "buff" })); b.Jump("destroy");
        b.Label("refresh"); b.I("refresh-needed", "needed"); b.Branch("needed", "refresh-start"); b.Jump("done");
        b.Label("refresh-start"); b.I("refresh-start", "configs"); b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1));
        b.Label("refresh-loop"); b.Code.Add(new RuleInstruction(RuleCode.CountReferences, "count", "configs")); b.Code.Add(new RuleInstruction(RuleCode.Equal, "empty", "index", "count")); b.Branch("empty", "commands");
        b.I("refresh-at", "config", "configs", "index"); b.C("phase", StateValue.Text("InitScript"));
        b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeCardScriptPrograms.Prefix + "run", arguments: new[] { "config", "phase" })); b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("refresh-loop");
        b.Label("done"); b.I("pending-work", "pending"); b.Branch("pending", "commands"); b.I("frame-finish"); b.Return(); result.Add(b.Build("frame", "card"));
        b = new Builder(); b.I("frame-begin"); b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeVitalPrograms.Prefix + "hit", arguments: new[] { "owner", "amount", "damageType", "sourceDefinition", "sourceUnit" }));
        b.C("card", StateValue.Reference(0)); b.Call("frame", "card"); b.I("frame-trace-finish", "trace"); b.Return("trace"); result.Add(b.Build("hit-and-drain", "owner", "amount", "damageType", "sourceDefinition", "sourceUnit"));
        b = new Builder(); b.I("frame-begin"); b.Code.Add(new RuleInstruction(RuleCode.Call, key: NativeLifecyclePrograms.Prefix + "set-state", arguments: new[] { "owner", "state" }));
        b.C("card", StateValue.Reference(0)); b.Call("frame", "card"); b.I("frame-trace-finish", "trace"); b.Return("trace"); result.Add(b.Build("state-and-drain", "owner", "state"));
        return result.ToArray();
    }
}
