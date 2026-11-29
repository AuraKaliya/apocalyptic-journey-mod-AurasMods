using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeHandSelectionPrograms
{
    public const string Prefix="native:framework/hand-selection/",Definition="aura:hand-selection/v1";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static NativeFlowBuilder B()=>new("native.hand-selection.");
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();
        foreach(var mode in new[]{"choose","throw","burn"})
        {
            var throwing = mode != "choose";
            var b=B();b.Primitive("native.extension.ui-present","present");b.Branch("present","present");b.Return();b.Label("present");
            if(!throwing){b.C("self",StateValue.Text("Self"));b.Call(NativeTargetPrograms.Prefix+"select","","executor","self");}else b.C("callback",StateValue.Reference(0));
            b.C("throwing",StateValue.Boolean(throwing));b.I(mode=="burn"?"burn-request":"request","context","executor","count","callback","type","throwing");b.C("nil",StateValue.Reference(0));b.Equal("none","context","nil");b.Branch("none","done");b.C("entry",StateValue.Symbol(Prefix+"run"));b.C("blocking",StateValue.Boolean(true));b.Event("task-spawn-unity","","entry","context","nil","blocking","context");b.Label("done");b.Return();result.Add(throwing?b.Build(Prefix+mode,"executor","count","type"):b.Build(Prefix+"choose","executor","count","callback","type"));
        }
        var a=B();a.Label("wait");a.I("alive","alive");a.Branch("alive","idle");a.Return();a.Label("idle");a.I("busy","busy");a.Branch("busy","yield");a.Jump("open");a.Label("yield");a.Yield("context");a.Jump("wait");
        a.Label("open");a.I("open","automatic","context");a.Branch("automatic","apply");a.Call(Prefix+"select","","context");a.Label("apply");a.Call(Prefix+"apply","","context");a.Return();result.Add(a.Build(Prefix+"run","context"));
        a=B();a.I("candidates","candidates","context");a.Read("maximum","context","maximum");a.Read("minimum","context","minimum");a.ChoiceRange("candidates","minimum","maximum");a.Selected("selected");a.I("commit","","context","selected");a.Return();result.Add(a.Build(Prefix+"select","context"));
        a=B();a.Read("throwing","context","throwing");a.Branch("throwing","throw");a.Read("callback","context","callback");a.I("selected-list","selected","context");a.Call(NativeEnumerablePrograms.Prefix+"invoke-action","","callback","selected");a.Jump("finish");
        a.Label("throw");a.I("discard-order","cards","context");a.C("index",StateValue.Int32(0));a.Label("loop");a.Primitive("native.flow.more","more","cards","index");a.Branch("more","card");a.Jump("finish");a.Label("card");a.Primitive("native.flow.at","card","cards","index");a.I("burning","burning","context");a.Branch("burning","burn");a.Call(NativeTurnCardPrograms.Prefix+"discard","","card");a.Jump("next");a.Label("burn");a.C("force",StateValue.Boolean(false));a.Call(NativeTurnCardPrograms.Prefix+"burn","","card","force");a.Label("next");a.Increment("index");a.Jump("loop");a.Label("finish");a.I("finish","","context");a.Return();result.Add(a.Build(Prefix+"apply","context"));
        a=B();a.Call(Prefix+"select","","context");a.Call(Prefix+"apply","","context");a.Return();result.Add(a.Build(Prefix+"import","context"));
        return result.ToArray();
    }
}
