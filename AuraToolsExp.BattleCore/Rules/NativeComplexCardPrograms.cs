using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeComplexCardPrograms
{
    public const string Prefix="native:framework/complex-card/";
    public static IReadOnlyList<RuleProgram> All {get;}=Build();
    private static NativeFlowBuilder B()=>new("native.complex-card.");
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();var b=B();b.I("flag-burn","burn");b.C("force",StateValue.Boolean(true));b.Branch("burn","burn");b.Jump("remove");b.Label("burn");b.Call(NativeTurnCardPrograms.Prefix+"burn","","card","force");
        b.Label("remove");b.I("flag-remove","remove");b.Branch("remove","remove-card");b.Jump("third");b.Label("remove-card");b.Call(NativeTurnCardPrograms.Prefix+"burn","","card","force");b.Primitive("native.action.callback-remove-card","","card");
        b.Label("third");b.I("flag-instant","instant");b.Branch("instant","instant");b.I("flag-combo","combo");b.Branch("combo","combo");b.Jump("return");
        b.Label("instant");b.Call(Prefix+"instant","","card");b.Jump("return");b.Label("combo");b.Primitive("native.action.executor","executor","card");b.Call(Prefix+"combo","","executor");
        b.Label("return");b.I("flag-return","return");b.Branch("return","return-card");b.Jump("throw");b.Label("return-card");b.I("return-card","","card");b.C("phase",StateValue.Text("InitScript"));b.Call(NativeCardScriptPrograms.Prefix+"run","","card","phase");b.I("return-visual","","card");
        b.Label("throw");b.I("flag-throw","throw");b.Branch("throw","throw-card");b.Return();b.Label("throw-card");b.Call(NativeActionPrograms.Prefix+"throw","","card");b.Return();result.Add(b.Build(Prefix+"callbacks","card"));
        b=B();b.I("instant-count","count","card");b.I("player","owner");b.C("index",StateValue.Int32(0));b.C("buffId",StateValue.Text("buff_timelock"));b.C("one",StateValue.Int32(1));
        b.Label("loop");b.Primitive("native.flow.less","more","index","count");b.Branch("more","add");b.Jump("after");b.Label("add");b.Call(NativeBuffPrograms.Prefix+"status-add","","owner","buffId","one");b.I("instant-append","","card");b.Increment("index");b.Jump("loop");
        b.Label("after");b.C("name",StateValue.Text("ActionAfter"));b.Primitive("native.action.event-name","event","name");b.Primitive("native.action.event-payload","payload","name","card");b.C("nil",StateValue.Reference(0));b.Emit("event","nil","payload");b.Return();result.Add(b.Build(Prefix+"instant","card"));
        b=B();b.Read("view","context","view");b.Read("card","view","config");b.C("phase",StateValue.Text("UseScript"));b.Primitive("native.action.script","program","card","phase");b.DynamicCall("program","card");b.Read("enchantment","view","enchantment");b.C("nil",StateValue.Reference(0));b.Equal("none","enchantment","nil");b.Branch("none","done");b.Read("config","enchantment","config");b.Primitive("native.action.script","program","config","phase");b.DynamicCall("program","config");b.Label("done");b.Return();result.Add(b.Build(Prefix+"instant-execute","context"));
        b=B();b.Read("owner","executor","Self");b.C("buff",StateValue.Text("buff_revelation"));b.C("one",StateValue.Int32(1));b.Call(NativeBuffPrograms.Prefix+"status-add","","owner","buff","one");b.I("combo-swap","draw","executor");b.Branch("draw","draw");b.Return();b.Label("draw");b.Call(NativeTurnCardPrograms.Prefix+"draw","","owner","one");b.Return();result.Add(b.Build(Prefix+"combo","executor"));
        b=B();b.I("combo-needs-buff","needs","executor");b.Branch("needs","add");b.Jump("check");b.Label("add");b.Call(Prefix+"combo","","executor");b.Label("check");b.I("combo-check","allowed","executor");b.Return("allowed");result.Add(b.Build(Prefix+"combo-check","executor"));
        return result.ToArray();
    }
}
