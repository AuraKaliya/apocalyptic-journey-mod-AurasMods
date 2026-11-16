using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeEnumerablePrograms
{
    public const string Prefix="native:framework/enumerable/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();var b=new NativeFlowBuilder("native.collection.");b.I("sequence-kind","kind","iterator");
        foreach(var kind in new[]{"where","select","distinct","reverse"}){b.C("kind-"+kind,StateValue.Text(kind));b.Equal("is-"+kind,"kind","kind-"+kind);b.Branch("is-"+kind,kind);}
        b.I("move-next","more","iterator");b.Return("more");
        b.Label("where");b.Read("inner","iterator","inner");b.Read("predicate","iterator","predicate");b.Label("loop");b.Call(Prefix+"move","more","inner");b.Branch("more","item");b.C("nil",StateValue.Reference(0));b.I("set-current","","iterator","nil");b.Return("more");
        b.Label("item");b.I("current","item","inner");b.Call(NativeCombatExtensionPrograms.Prefix+"predicate","match","predicate","item");b.Branch("match","match");b.Jump("loop");b.Label("match");b.I("set-current","","iterator","item");b.Return("match");
        b.Label("select");b.Read("inner","iterator","inner");b.Call(Prefix+"move","more","inner");b.Branch("more","select-item");b.Return("more");b.Label("select-item");b.I("current","item","inner");b.Read("predicate","iterator","predicate");b.Call(Prefix+"project","item","predicate","item");b.I("set-current","","iterator","item");b.Return("more");
        b.Label("distinct");b.Read("inner","iterator","inner");b.Label("distinct-loop");b.Call(Prefix+"move","more","inner");b.Branch("more","distinct-item");b.Return("more");b.Label("distinct-item");b.I("current","item","inner");b.I("distinct-accept","accepted","iterator","item");b.Branch("accepted","distinct-current");b.Jump("distinct-loop");b.Label("distinct-current");b.I("set-current","","iterator","item");b.Return("more");
        b.Label("reverse");b.Read("ready","iterator","ready");b.Branch("ready","reverse-next");b.Read("inner","iterator","inner");b.Read("buffer","iterator","seen");b.Label("reverse-fill");b.Call(Prefix+"move","more","inner");b.Branch("more","reverse-item");b.I("reverse-ready","","iterator");b.Jump("reverse-next");b.Label("reverse-item");b.I("current","item","inner");b.I("add","","buffer","item");b.Jump("reverse-fill");b.Label("reverse-next");b.Read("inner","iterator","inner");b.Call(Prefix+"move","more","inner");b.I("current","item","inner");b.I("set-current","","iterator","item");b.Return("more");result.Add(b.Build(Prefix+"move","iterator"));
        result.Add(new RuleProgram(Prefix+"project",new[]{"callback","item"},new[]{new RuleInstruction(RuleCode.CallDelegate,"value",arguments:new[]{"callback","item"}),new RuleInstruction(RuleCode.Return,input:"value")}));
        foreach(var operation in new[]{"to-list","to-status","count","first","any"})
        {
            b=new NativeFlowBuilder("native.collection.");b.I("enumerator","iterator","source");b.I(operation=="to-status"?"new-status":"new-reference","output");b.C("count",StateValue.Int32(0));b.C("nil",StateValue.Reference(0));b.C("no",StateValue.Boolean(false));
            b.Label("loop");b.Call(Prefix+"move","more","iterator");b.Branch("more","item");b.Return(operation=="count"?"count":operation=="first"?"nil":operation=="any"?"no":"output");
            b.Label("item");b.I("current","item","iterator");if(operation=="first")b.Return("item");else if(operation=="any")b.Return("more");else{if(operation!="count")b.I("add","","output","item");b.Increment("count");b.Jump("loop");b.Return();}result.Add(b.Build(Prefix+operation,"source"));
        }
        foreach(var operation in new[]{"count","first","any"}){b=new NativeFlowBuilder("native.collection.");b.I("where","filtered","source","predicate");b.Call(Prefix+operation,"value","filtered");b.Return("value");result.Add(b.Build(Prefix+operation+"-if","source","predicate"));}
        result.Add(new RuleProgram(Prefix+"invoke-action",new[]{"callback","item"},new[]{new RuleInstruction(RuleCode.CallDelegate,arguments:new[]{"callback","item"}),new RuleInstruction(RuleCode.Return)}));
        b = new NativeFlowBuilder("native.collection."); b.Call(Prefix + "to-list", "list", "source"); b.I("to-array", "array", "list"); b.Return("array"); result.Add(b.Build(Prefix + "to-array", "source"));
        return result.ToArray();
    }
}
