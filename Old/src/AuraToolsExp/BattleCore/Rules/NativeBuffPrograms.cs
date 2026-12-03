using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>One saved control-flow definition for BUFF creation, merge and lifecycle effects.</summary>
public static class NativeBuffPrograms
{
    public const string Prefix = "native:framework/buff/";
    private sealed class Builder
    {
        internal readonly List<RuleInstruction> Code = new();
        private readonly Dictionary<string, int> labels = new();
        private readonly Dictionary<int, string> jumps = new();
        internal void Label(string name) => labels.Add(name, Code.Count);
        internal void I(string key, string output = "", params string[] arguments) => Code.Add(new RuleInstruction(RuleCode.Invoke, output, key: "native.buff." + key, arguments: arguments));
        internal void C(string name, StateValue value) => Code.Add(new RuleInstruction(RuleCode.Constant, name, value: value));
        internal void Read(string output, string input, string key) => Code.Add(new RuleInstruction(RuleCode.ReadField, output, input, key: key));
        internal void Call(string name, params string[] args) => Code.Add(new RuleInstruction(RuleCode.Call, key: Prefix + name, arguments: args));
        internal void E(string key, params string[] args) => Code.Add(new RuleInstruction(RuleCode.Event, key: key, arguments: args));
        internal void Branch(string input, string label) { jumps.Add(Code.Count, label); Code.Add(new RuleInstruction(RuleCode.Branch, input: input)); }
        internal void Jump(string label) { jumps.Add(Code.Count, label); Code.Add(new RuleInstruction(RuleCode.Jump)); }
        internal void Return(string input = "") => Code.Add(new RuleInstruction(RuleCode.Return, input: input));
        internal void Emit(string eventLocal) { C("noTarget", StateValue.Reference(0)); E("emit", eventLocal, "noTarget", "noTarget"); }
        internal void Script(string phase)
        {
            C("phase", StateValue.Text(phase)); I("script", "script", "buff", "phase");
            I("config", "config", "buff"); E("call", "script", "config");
        }
        internal RuleProgram Build(string name, params string[] parameters) => new(Prefix + name, parameters, Code.Select((op, i) => jumps.TryGetValue(i, out var label)
            ? new RuleInstruction(op.Code, input: op.Input, target: labels[label]) : op));
    }
    public static IReadOnlyList<RuleProgram> All { get; } = Array.AsReadOnly(Build());
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = new Builder();
        b.Read("callback", "closure", "script"); b.Code.Add(new RuleInstruction(RuleCode.CallDelegate, arguments: new[] { "callback" })); b.Return(); result.Add(b.Build("forward-event", "closure"));
        b = new Builder();
        b.I("level-begin", "changed", "buff", "level"); b.Branch("changed", "changed"); b.Return(); b.Label("changed");
        b.I("zero-clear", "clear", "buff"); b.Branch("clear", "clear"); b.I("level-event", "event", "buff"); b.Emit("event"); b.I("level-finish", "", "buff"); b.Return();
        b.Label("clear"); b.Call("clear", "buff"); b.Return(); result.Add(b.Build("set-level", "buff", "level"));

        b = new Builder(); b.Read("display", "buff", "isDisplay"); b.Branch("display", "end"); b.I("reduced-level", "level", "buff", "way"); b.Call("set-level", "buff", "level");
        b.Label("end"); b.C("false", StateValue.Boolean(false)); b.Return("false"); result.Add(b.Build("reduce", "buff", "way"));

        b = new Builder(); b.Read("clear", "buff", "HasClear"); b.Branch("clear", "end"); b.Call("reduce", "buff", "way"); b.Label("end"); b.Return(); result.Add(b.Build("duration", "buff", "way"));
        b = new Builder(); b.I("check-content", "content", "owner"); b.Branch("content", "start"); b.Return(); b.Label("start"); b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1));
        b.Label("next"); b.I("check-more", "more", "owner", "index"); b.Branch("more", "item"); b.Jump("done");
        b.Label("item"); b.I("check-next", "buff", "owner", "index"); b.I("nonnull", "exists", "buff"); b.Branch("exists", "check"); b.Jump("advance");
        b.Label("check"); b.Call("duration", "buff", "way"); b.I("update-msg", "", "buff"); b.Label("advance"); b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("next");
        b.Label("done"); b.I("check-finish"); b.Return(); result.Add(b.Build("check-all", "owner", "way"));

        b = new Builder(); b.Read("display", "buff", "isDisplay"); b.Branch("display", "end"); b.Branch("active", "activate");
        b.I("executor", "executor", "buff"); b.E("clear-owner", "executor"); b.I("watchers-clear", "", "executor"); b.Return();
        b.Label("activate"); b.I("executor", "executor", "buff"); b.I("cleanup-delegate", "callback", "buff"); b.I("level-event", "event", "buff"); b.C("dispose", StateValue.Int32(2));
        b.E("add", "event", "executor", "callback", "dispose"); b.Script("ApplyScript");
        b.I("animation-delegate", "callback", "buff"); b.I("effect-event", "event", "buff"); b.C("dispose", StateValue.Int32(0)); b.E("add", "event", "executor", "callback", "dispose");
        b.Label("end"); b.Return(); result.Add(b.Build("active", "buff", "active"));

        b = new Builder(); b.Read("cleared", "buff", "HasClear"); b.Branch("cleared", "end"); b.I("clear-presentation", "", "buff");
        b.Read("display", "buff", "isDisplay"); b.Branch("display", "display");
        b.I("clear-begin", "", "buff"); b.C("inactive", StateValue.Boolean(false)); b.Call("active", "buff", "inactive");
        b.I("has-clear-script", "run", "buff"); b.Branch("run", "script"); b.Jump("after-script"); b.Label("script"); b.Script("ClearScript");
        b.Label("after-script"); b.I("clear-membership", "", "buff"); b.Call("cleanup", "buff"); b.I("clear-effects", "", "buff"); b.Return();
        b.Label("display"); b.I("clear-display", "", "buff"); b.Label("end"); b.Return(); result.Add(b.Build("clear", "buff"));

        b = new Builder(); b.I("cleanup", "", "buff"); b.Return(); result.Add(b.Build("cleanup", "buff"));
        b = new Builder(); b.I("animation", "", "buff"); b.Return(); result.Add(b.Build("animation", "buff"));
        b = new Builder(); b.I("executor", "executor", "buff"); b.E("clear-owner", "executor"); b.I("watchers-clear", "", "executor"); b.I("destroy-finish", "", "buff"); b.Return(); result.Add(b.Build("destroy", "buff"));

        // The config overload deliberately does not emit GetBuff.
        foreach (var configured in new[] { false, true })
        {
        b = new Builder(); if (!configured) { b.I("get-event", "event", "owner"); b.Emit("event"); } b.I("find", "buff", "owner", "definition"); b.I("nonnull", "exists", "buff"); b.Branch("exists", "merge");
        b.I("can-create", "create", "definition", "level"); b.Branch("create", "create"); b.Return("buff");
        b.Label("merge"); b.I("merge-level", "next", "buff", "level"); b.Call("set-level", "buff", "next"); b.Return("buff");
        b.Label("create"); b.I("construct", "buff", "owner", "definition", "level"); b.I("init", "", "buff"); b.I("gain-presentation", "", "buff");
        b.C("active", StateValue.Boolean(true)); b.Call("active", "buff", "active"); b.I("init-finish", "", "buff");
        b.I("level-event", "event", "buff"); b.Emit("event"); b.I("create-finish", "", "buff"); b.Return("buff"); result.Add(b.Build(configured ? "add-config" : "add", "owner", "definition", "level"));
        b = new Builder();
        if (configured) b.I("config-status-valid", "", "owner");
        else
        {
            b.I("status-valid", "valid", "owner"); b.Branch("valid", "valid"); b.C("none", StateValue.Reference(0)); b.Return("none"); b.Label("valid");
            b.I("is-zero", "zero", "level"); b.Branch("zero", "end");
        }
        b.Call(configured ? "add-config" : "add", "owner", "definition", "level"); b.I("narration", "", "owner");
        b.Label("end"); b.Return("owner"); result.Add(b.Build(configured ? "status-add-config" : "status-add", "owner", "definition", "level"));
        }
        result.Add(ForEach("script-add", "script-add-one", "script-payload", "script-send"));
        result.Add(ForEach("dynamic-percent", "dynamic-percent-one", "dynamic-payload", "dynamic-send"));
        b = new Builder(); b.I("dynamic-one", "", "executor", "key", "value"); b.Return(); result.Add(b.Build("dynamic-percent-one", "executor", "key", "value"));
        result.Add(ForEach("dynamic-flat", "dynamic-flat-one", "dynamic-flat-payload", "dynamic-send"));
        b = new Builder(); b.I("dynamic-flat-one", "", "executor", "key", "value"); b.Return(); result.Add(b.Build("dynamic-flat-one", "executor", "key", "value"));

        b = new Builder(); b.Read("target", "executor", "status"); b.I("script-has-id", "valid", "target"); b.Branch("valid", "body"); b.Return();
        b.Label("body"); b.I("source-payload", "payload", "executor", "definition"); b.Read("self", "executor", "Self"); b.I("source-event", "event", "self");
        b.C("null", StateValue.Reference(0)); b.E("emit", "event", "null", "payload");
        // A source callback may replace executor.status. Native code rereads it after dispatch.
        b.Read("target", "executor", "status"); b.Code.Add(new RuleInstruction(RuleCode.Invoke, "level", key: "native.scalar.text-to-int", arguments: new[] { "levelText" }));
        b.Call("status-add", "target", "definition", "level"); b.Return(); result.Add(b.Build("script-add-one", "executor", "definition", "levelText"));

        b = new Builder(); b.I("transport-begin", "battle"); b.C("empty", StateValue.References(Array.Empty<long>())); b.C("zero", StateValue.Int32(0));
        b.Code.Add(new RuleInstruction(RuleCode.DeferFieldWrite, input: "battle", other: "empty", key: "pending/processingTargetList/records"));
        b.Code.Add(new RuleInstruction(RuleCode.DeferFieldWrite, input: "battle", other: "zero", key: "pending/processingTargetList/count"));
        b.Label("next"); b.I("transport-next", "command"); b.I("nonnull", "more", "command"); b.Branch("more", "run"); b.Return();
        b.Label("run"); b.Call("transport-one", "command"); b.Jump("next"); b.Return(); result.Add(b.Build("transport-drain"));

        b = new Builder(); b.I("transport-prepare", "executor", "command"); b.I("nonnull", "valid", "executor"); b.Branch("valid", "run"); b.Return();
        b.Label("run"); b.Read("previous", "executor", "status"); b.Read("list", "executor", "ObjectList"); b.Read("targets", "list", "items");
        b.Code.Add(new RuleInstruction(RuleCode.DeferInvoke, key: "native.buff.transport-restore", arguments: new[] { "executor", "previous", "targets" }));
        b.I("transport-bind", "", "executor", "command"); b.Read("definition", "command", NativeBuffTransport.CommandPrefix + "ThisVars/0"); b.Read("level", "command", NativeBuffTransport.CommandPrefix + "ThisVars/1");
        b.Call("script-add", "executor", "definition", "level"); b.Return(); result.Add(b.Build("transport-one", "command"));
        return result.ToArray();
    }
    private static RuleProgram ForEach(string name, string body, string payload, string send)
    {
        // ForEachObject snapshots targets before the source ScriptExecute callback. An existing
        // status bypasses the wrapper, including its transport and finally scope.
        var b = new Builder(); b.Read("target", "executor", "status"); b.I("nonnull", "direct", "target"); b.Branch("direct", "direct");
        b.C("null", StateValue.Reference(0));
        b.Code.Add(new RuleInstruction(RuleCode.DeferFieldWrite, input: "executor", other: "null", key: "status"));
        b.Read("self", "executor", "Self"); b.I("script-valid-target", "valid", "self"); b.Branch("valid", "start"); b.Return();
        b.Label("start"); b.I("script-targets", "targets", "executor"); b.C("index", StateValue.Int32(0)); b.C("one", StateValue.Int32(1));
        b.I("script-arguments", "arguments", "definition", "levelText"); b.I(payload, "payload", "executor", "arguments"); b.I("script-event", "event", "self"); b.E("emit", "event", "null", "payload");
        b.Label("loop"); b.I("script-has-target", "more", "targets", "index"); b.Branch("more", "target"); b.Return();
        b.Label("target"); b.I("script-target-at", "target", "targets", "index"); b.I("script-valid-target", "valid", "target"); b.Branch("valid", "execute"); b.Jump("next");
        b.Label("execute"); b.Code.Add(new RuleInstruction(RuleCode.WriteField, input: "executor", other: "target", key: "status"));
        // The host creates a new ScriptExecuteData for each target, with the same argument array.
        b.I(payload, "payload", "executor", "arguments"); b.I("script-event", "event", "target"); b.E("emit", "event", "null", "payload");
        b.Read("definition", "arguments", "0"); b.Read("levelText", "arguments", "1");
        b.I(send, "sent", "executor", "definition", "levelText"); b.Branch("sent", "next"); b.Call(body, "executor", "definition", "levelText");
        b.Label("next"); b.Code.Add(new RuleInstruction(RuleCode.AddInt32, "index", "index", "one")); b.Jump("loop");
        b.Label("direct"); b.Call(body, "executor", "definition", "levelText"); b.Return(); return b.Build(name, "executor", "definition", "levelText");
    }
}
