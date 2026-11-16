using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeCardObjectPrograms
{
    public const string Prefix="native:framework/card-object/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static NativeFlowBuilder B()=>new("native.card-object.");
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();var b=B();b.Read("config","executor","config");b.Primitive("native.action.script","program","config","phase");b.DynamicCall("program","config");b.Return();result.Add(b.Build(Prefix+"run-script","executor","phase"));
        b=B();b.I("burn-config","card","view");b.C("nil",StateValue.Reference(0));b.Equal("none","card","nil");b.Branch("none","done");b.I("epoch","epoch");b.C("force",StateValue.Boolean(false));b.Call(NativeTurnCardPrograms.Prefix+"burn","","card","force");b.I("burn-delay","","card","delay","epoch");b.Label("done");b.Return();result.Add(b.Build(Prefix+"burn","view","delay"));
        b=B();b.I("config","card","view");b.I("refresh-tags","","card");b.C("phase",StateValue.Text("InitScript"));b.Call(NativeCardScriptPrograms.Prefix+"run","","card","phase");b.Return();result.Add(b.Build(Prefix+"refresh","view"));
        b=B();b.C("nil",StateValue.Reference(0));b.Equal("none","next","nil");b.Branch("none","unchanged");b.I("transform-self","","next");b.C("phase",StateValue.Text("InitScript"));b.Primitive("native.action.script","program","next","phase");b.DynamicCall("program","next");b.I("transform-begin","context","view","next");b.Primitive("native.turn-card.view-initialize","","next");
        b.C("phase",StateValue.Text("DrawScript"));b.Call(NativeCardScriptPrograms.Prefix+"run","","next","phase");b.Primitive("native.turn-card.draw-context","draw","next");b.Primitive("native.turn-card.draw-delay","delay","next");b.C("callback",StateValue.Symbol(NativeTurnCardPrograms.Prefix+"draw-after-wait"));b.C("no",StateValue.Boolean(false));b.Call(NativeBattleFlowPrograms.Prefix+"schedule","","draw","callback","delay","no","no");
        b.C("phase",StateValue.Text("InitScript"));b.Call(NativeCardScriptPrograms.Prefix+"run","","next","phase");b.I("transform-finish","result","context");b.Return("result");b.Label("unchanged");b.Return("view");result.Add(b.Build(Prefix+"transform","view","next"));
        b=B();b.I("destroy-native-owner","owner","view");b.Event("clear-native-owner","","owner");b.I("destroy-view","","view");b.Return();result.Add(b.Build(Prefix+"destroy-view","view"));
        return result.ToArray();
    }
}
