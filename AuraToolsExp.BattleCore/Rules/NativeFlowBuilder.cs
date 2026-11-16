using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Builds frozen resumable native programs; labels are resolved once, never interpreted as an alternate execution path.</summary>
internal sealed class NativeFlowBuilder
{
    private readonly List<RuleInstruction> code = new();
    private readonly Dictionary<string, int> labels = new(StringComparer.Ordinal);
    private readonly Dictionary<int, string> jumps = new();
    private readonly string prefix;
    internal NativeFlowBuilder(string prefix) { this.prefix = prefix; }
    internal void Label(string name) => labels.Add(name, code.Count);
    internal void C(string name, StateValue value) => code.Add(new RuleInstruction(RuleCode.Constant, name, value: value));
    internal void I(string key, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: prefix + key, arguments: args));
    internal void Primitive(string key, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Invoke, output, key: key, arguments: args));
    internal void Read(string result, string owner, string field) => code.Add(new RuleInstruction(RuleCode.ReadField, result, owner, key: field));
    internal void Write(string owner, string field, string value) => code.Add(new RuleInstruction(RuleCode.WriteField, input: owner, other: value, key: field));
    internal void Copy(string output, string input) => code.Add(new RuleInstruction(RuleCode.Copy, output, input));
    internal void Equal(string output, string left, string right) => code.Add(new RuleInstruction(RuleCode.Equal, output, left, right));
    internal void Count(string output, string list) => code.Add(new RuleInstruction(RuleCode.CountReferences, output, list));
    internal void Increment(string value) { C("$one", StateValue.Int32(1)); code.Add(new RuleInstruction(RuleCode.AddInt32, value, value, "$one")); }
    internal void Jump(string label) { jumps.Add(code.Count, label); code.Add(new RuleInstruction(RuleCode.Jump)); }
    internal void Branch(string input, string label) { jumps.Add(code.Count, label); code.Add(new RuleInstruction(RuleCode.Branch, input: input)); }
    internal void Call(string program, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Call, output, key: program, arguments: args));
    internal void Delegate(string output,params string[] args)=>code.Add(new RuleInstruction(RuleCode.CallDelegate,output,arguments:args));
    internal void TryCall(string program, string error, string message, string handler, params string[] args)
    { jumps.Add(code.Count, handler); code.Add(new RuleInstruction(RuleCode.TryCall, other: error, key: program, value: StateValue.Text(message), arguments: args)); }
    internal void DynamicCall(string program, params string[] args) => code.Add(new RuleInstruction(RuleCode.Event, key: "call", arguments: new[] { program }.Concat(args)));
    internal void Emit(string name, string owner, string payload) => code.Add(new RuleInstruction(RuleCode.Event, key: "emit", arguments: new[] { name, owner, payload }));
    internal void Event(string operation, string output = "", params string[] args) => code.Add(new RuleInstruction(RuleCode.Event, output, key: operation, arguments: args));
    internal void Choice(string candidates, string maximum, bool cancel = false) => code.Add(new RuleInstruction(RuleCode.Choice, input: candidates, other: maximum, key: maximum, minimum: 0, maximum: 0, ordered: true, canCancel: cancel));
    internal void ChoiceRange(string candidates,string minimum,string maximum)=>code.Add(new RuleInstruction(RuleCode.Choice,input:candidates,other:maximum,key:minimum,ordered:true));
    internal void Selected(string output) => code.Add(new RuleInstruction(RuleCode.SelectionValues, output));
    internal void Defer(string key, params string[] args) => code.Add(new RuleInstruction(RuleCode.DeferInvoke, key: prefix + key, arguments: args));
    internal void Return(string input = "") => code.Add(new RuleInstruction(RuleCode.Return, input: input));
    internal void Wait(string owner, float seconds)
    { C("$seconds", StateValue.Float32(seconds)); Call(NativeBattleFlowPrograms.Prefix + "wait", "", owner, "$seconds"); }
    internal void Yield(string owner) => Call(NativeBattleFlowPrograms.Prefix + "yield", "", owner);
    internal RuleProgram Build(string name, params string[] args)
    {
        if (code.Count == 0 || code.Last().Code != RuleCode.Return) Return();
        return new RuleProgram(name, args, code.Select((op, i) => jumps.TryGetValue(i, out var label)
            ? new RuleInstruction(op.Code, op.Output, op.Input, op.Other, op.Key, labels[label], op.Value, op.Zone, op.Minimum, op.Maximum, op.Ordered, op.CanCancel, op.Arguments) : op));
    }
}
