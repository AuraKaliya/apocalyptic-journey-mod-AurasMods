using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeTargetPrograms
{
    public const string Prefix="native:framework/targets/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static RuleProgram[] Build()
    {
        var b=new NativeFlowBuilder("native.target-flow.");b.I("prepare","context","executor","filter");b.Read("random","context","random");b.Branch("random","random");b.Read("list","context","list");b.Return("list");
        b.Label("random");b.Read("candidates","context","candidates");b.C("index",StateValue.Int32(0));b.Primitive("native.dice.get-default","wrapper");b.C("nil",StateValue.Reference(0));
        b.Label("loop");b.Primitive("native.flow.more","more","candidates","index");b.Branch("more","roll");b.Jump("finish");b.Label("roll");b.Call(NativeDicePrograms.Prefix+"roll","result","wrapper","nil");b.Primitive("native.dice.value","value","result");b.I("key","","context","index","value");b.Increment("index");b.Jump("loop");
        b.Label("finish");b.I("finish","list","context");b.Return("list");return new[]{b.Build(Prefix+"select","executor","filter")};
    }
}
