using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventureUiPrograms
{
    public const string Prefix="native:framework/adventure-ui/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();var b=new NativeFlowBuilder("native.adventure-ui.");b.I("schedule-view","view","handler");b.C("nil",StateValue.Reference(0));b.Equal("none","view","nil");b.Branch("none","done");b.C("entry",StateValue.Symbol(Prefix+"delayed"));b.C("no",StateValue.Boolean(false));b.Event("task-spawn-inline","","entry","view","nil","no","view");b.Label("done");b.Return();result.Add(b.Build(Prefix+"schedule","handler"));
        b=new NativeFlowBuilder("native.adventure-ui.");b.Primitive("native.flow.next-frame","waiter","view");b.Primitive("native.coroutine.version","token","waiter");b.Event("task-await","","waiter","token");b.Call(Prefix+"flush","","view");b.Return();result.Add(b.Build(Prefix+"delayed","view"));
        b=new NativeFlowBuilder("native.adventure-ui.");b.I("flush-start","alive","view");b.Branch("alive","cards");b.Return();b.Label("cards");b.I("card-diff","cards","view");b.Call(NativeAdventurePrograms.Prefix+"init-items","","cards");b.I("cards-finished","","view");b.Primitive("native.extension.relic-configs","relics");b.Primitive("native.collection.enumerator","iterator","relics");b.C("phase",StateValue.Text("InitScript"));b.Label("loop");b.Primitive("native.collection.move-next","more","iterator");b.Branch("more","relic");b.Return();b.Label("relic");b.Primitive("native.collection.current","config","iterator");b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.Jump("loop");b.Return();result.Add(b.Build(Prefix+"flush","view"));
        b=new NativeFlowBuilder("native.adventure-ui.");b.Read("view","context","actor");b.Call(Prefix+"flush","","view");b.Return();result.Add(b.Build(NativeAmbientPrograms.Prefix+"shop-backpack","context"));
        return result.ToArray();
    }
}
