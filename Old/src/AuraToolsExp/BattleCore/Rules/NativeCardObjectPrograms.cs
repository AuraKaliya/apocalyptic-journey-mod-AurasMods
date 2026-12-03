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
        foreach(var force in new[]{false,true})
        {
        b=B();b.I("burn-config","card","view");b.C("nil",StateValue.Reference(0));b.Equal("none","card","nil");b.Branch("none","done");b.I("epoch","epoch");b.C("force",StateValue.Boolean(force));b.Call(NativeTurnCardPrograms.Prefix+"burn","","card","force");b.I("burn-delay","","card","delay","epoch");b.Label("done");b.Return();result.Add(b.Build(Prefix+(force?"internal-burn":"burn"),"view","delay"));
        }
        b=B();b.I("config","card","view");b.I("refresh-tags","","card");b.Call(Prefix+"data-update","","view");b.Return();result.Add(b.Build(Prefix+"refresh","view"));
        b=B();b.C("nil",StateValue.Reference(0));b.Equal("none","next","nil");b.Branch("none","unchanged");b.I("transform-self","","next");b.C("phase",StateValue.Text("InitScript"));b.Primitive("native.action.script","program","next","phase");b.DynamicCall("program","next");b.I("transform-begin","context","view","next");b.Primitive("native.turn-card.view-initialize","","next");
        b.C("phase",StateValue.Text("DrawScript"));b.Call(NativeCardScriptPrograms.Prefix+"run","","next","phase");b.Primitive("native.turn-card.draw-context","draw","next");b.Primitive("native.turn-card.draw-delay","delay","next");b.C("callback",StateValue.Symbol(NativeTurnCardPrograms.Prefix+"draw-after-wait"));b.C("no",StateValue.Boolean(false));b.Call(NativeBattleFlowPrograms.Prefix+"schedule","","draw","callback","delay","no","no");
        b.C("phase",StateValue.Text("InitScript"));b.Call(NativeCardScriptPrograms.Prefix+"run","","next","phase");b.I("transform-finish","result","context");b.Return("result");b.Label("unchanged");b.Return("view");result.Add(b.Build(Prefix+"transform","view","next"));
        b=B();b.I("destroy-native-owner","owner","view");b.Event("clear-native-owner","","owner");b.I("destroy-view","","view");b.Return();result.Add(b.Build(Prefix+"destroy-view","view"));
        // ICard.SetCardMsg runs only the base InitScript, not the hand enchantment callback.
        b=B();b.I("data-config","card","view");b.C("nil",StateValue.Reference(0));b.Equal("none","card","nil");b.Branch("none","done");
        b.C("phase",StateValue.Text("InitScript"));b.Primitive("native.action.script","program","card","phase");b.DynamicCall("program","card");b.Label("done");b.Return();result.Add(b.Build(Prefix+"data-update","view"));
        b=B();b.C("nil",StateValue.Reference(0));b.C("phase",StateValue.Text("InitScript"));
        foreach(var zone in new[]{CardZoneKind.Draw,CardZoneKind.Discard})
        {
            var tag=zone.ToString();b.C("zone",StateValue.Int32((int)zone));b.I("burn-pile","items","zone");b.C("index",StateValue.Int32(0));b.Label(tag+"-loop");b.Primitive("native.flow.more","more","items","index");b.Branch("more",tag+"-item");b.Jump(tag+"-done");
            b.Label(tag+"-item");b.Primitive("native.flow.at","card","items","index");b.I("instance-equal","same","card","source");b.Branch("same",tag+"-remove");b.Jump(tag+"-next");
            b.Label(tag+"-remove");b.Primitive("native.skill.conversion-remove-pile","","card","zone");b.Primitive("native.extension.ui-present","present");b.Branch("present",tag+"-present");b.Jump(tag+"-next");
            b.Label(tag+"-present");b.I("detached-burn-begin","view","card");b.Primitive("native.action.script","program","card","phase");b.DynamicCall("program","card");b.I("detached-burn-finish","","view");
            b.Label(tag+"-next");b.Increment("index");b.Jump(tag+"-loop");b.Label(tag+"-done");
        }
        foreach(var zone in new[]{CardZoneKind.Hand,CardZoneKind.InPlay})
        {
            var tag=zone.ToString();b.C("zone",StateValue.Int32((int)zone));b.I("matching-view","view","zone","source");b.Equal("none","view","nil");b.Branch("none",tag+"-done");b.C("delay",StateValue.Float32(0));b.Call(Prefix+"burn","","view","delay");b.Label(tag+"-done");
        }
        b.Return();result.Add(b.Build(Prefix+"burn-by-data","executor","source"));
        return result.ToArray();
    }
}
