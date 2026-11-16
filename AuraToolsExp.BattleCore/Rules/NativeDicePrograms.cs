using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeDicePrograms
{
    public const string Prefix = "native:framework/dice/";
    public static IReadOnlyList<RuleProgram> All { get; } = Build();
    private static RuleProgram[] Build()
    {
        var result = new List<RuleProgram>(); var b = new NativeFlowBuilder("native.dice.");
        b.I("check-event", "event", "wrapper"); b.I("has-event", "emit", "event"); b.Branch("emit", "emit"); b.Jump("capture");
        b.Label("emit"); b.C("nil", StateValue.Reference(0)); b.Emit("event", "nil", "nil");
        b.Label("capture"); b.I("callbacks", "callbacks", "wrapper"); b.I("sample", "result", "wrapper");b.I("is-check","icon","wrapper");b.Branch("icon","icon");b.Jump("store");b.Label("icon");b.I("icon","","wrapper","result","target");b.Label("store"); b.I("store-result", "", "wrapper", "result"); b.C("index", StateValue.Int32(0));
        b.Label("loop"); b.Primitive("native.flow.more", "more", "callbacks", "index"); b.Branch("more", "callback"); b.Jump("finish");
        b.Label("callback"); b.Primitive("native.flow.at", "callback", "callbacks", "index"); b.I("no-op", "skip", "callback"); b.Branch("skip", "next");
        b.Call(Prefix + "invoke", "", "callback", "result"); b.Label("next"); b.Increment("index"); b.Jump("loop");
        b.Label("finish"); b.I("reset-callbacks", "", "wrapper"); b.Read("result", "wrapper", "result"); b.Return("result"); result.Add(b.Build(Prefix + "roll", "wrapper", "target"));
        result.Add(new RuleProgram(Prefix + "invoke", new[] { "callback", "result" }, new[] { new RuleInstruction(RuleCode.CallDelegate, arguments: new[] { "callback", "result" }), new RuleInstruction(RuleCode.Return) }));
        b = new NativeFlowBuilder("native.dice."); b.I("sample", "result", "wrapper");b.I("icon","","wrapper","result","target"); b.Return("result"); result.Add(b.Build(Prefix + "internal", "wrapper", "target"));
        result.Add(new RuleProgram(Prefix+"empty",new[]{"result"},new[]{new RuleInstruction(RuleCode.Return)}));
        return result.ToArray();
    }
}
