using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public static class NativeP3OperationPrograms
{
    public const string Prefix="native:framework/p3-operation/";
    public static readonly IReadOnlyDictionary<string,string[]> ForEach=new Dictionary<string,string[]>{
        ["AddCardById"]=new[]{"definition"},["AddCard"]=new[]{"definition"},["AddCardByData"]=new[]{"definition","tags"},["SetPower"]=new[]{"value"},["ShuffleDeck"]=System.Array.Empty<string>(),["ShuffleHand"]=System.Array.Empty<string>(),
        ["ChangeMoney"]=new[]{"value","changeMax"},["RunImmediately"]=new[]{"buff","eventName"},["ChangeRound"]=System.Array.Empty<string>(),["ThrowCard"]=new[]{"count","type"},["BurnCard"]=new[]{"count","type"}};
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static NativeFlowBuilder B()=>new("native.p3.");
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();
        foreach(var pair in ForEach)
        {
            var name=pair.Key;var b=B();b.I("arguments","arguments",pair.Value);b.Read("target","executor","status");b.C("nil",StateValue.Reference(0));b.Equal("none","target","nil");b.Branch("none","targets");b.Call(Prefix+name+"-one","","executor","arguments");b.Return();
            b.Label("targets");b.Primitive("native.buff.script-targets","targets","executor");b.Read("self","executor","Self");b.Primitive("native.buff.script-valid-target","valid","self");b.Branch("valid","source");b.Return();
            b.Label("source");b.Defer("clear-status","executor");b.C("method",StateValue.Text(name));b.Primitive("native.extension.payload","payload","executor","arguments","method");b.Primitive("native.buff.script-event","event","self");b.Emit("event","nil","payload");b.C("index",StateValue.Int32(0));
            b.Label("loop");b.Primitive("native.flow.more","more","targets","index");b.Branch("more","target");b.Return();b.Label("target");b.Primitive("native.flow.at","target","targets","index");b.Primitive("native.buff.script-valid-target","valid","target");b.Branch("valid","execute");b.Jump("next");
            b.Label("execute");b.Write("executor","status","target");b.Primitive("native.extension.payload","payload","executor","arguments","method");b.Primitive("native.buff.script-event","event","target");b.Emit("event","nil","payload");b.I("route","sent","executor","method","arguments");b.Branch("sent","next");b.Call(Prefix+name+"-one","","executor","arguments");b.Label("next");b.Increment("index");b.Jump("loop");b.Return();result.Add(b.Build(Prefix+name,new[]{"executor"}.Concat(pair.Value).ToArray()));
            b=B();b.Read("target","executor","status");foreach(var argument in pair.Value.Select((value,index)=>(value,index)))b.Read(argument.value,"arguments",argument.index.ToString());
            if(name=="RunImmediately")
            {b.I("immediate-owner","owner","target","buff");b.C("nil",StateValue.Reference(0));b.Equal("none","owner","nil");b.Branch("none","done");b.Primitive("native.flow.event","event","target","eventName");b.Emit("event","owner","nil");}
            else if(name=="ChangeRound")
            {b.Primitive("native.extension.is-player","local","target");b.Branch("local","end");b.Jump("state");b.Label("end");b.C("entry",StateValue.Symbol(NativeTurnPrograms.Prefix+"end-player"));b.C("nil",StateValue.Reference(0));b.C("no",StateValue.Boolean(false));b.Event("task-spawn-inline","","entry","target","nil","no","target");b.Label("state");b.C("state",StateValue.Int64(1));b.Call(NativeLifecyclePrograms.Prefix+"set-state","","target","state");}
            else
            {
                b.Primitive("native.extension.is-player","local","target");b.Branch("local","local");b.Return();b.Label("local");
                if(name=="AddCard"||name=="AddCardByData"){if(name=="AddCard")b.C("tags",StateValue.Text(""));b.C("withTags",StateValue.Boolean(name=="AddCardByData"));b.Primitive("native.adventure-script.combat-add-card","","definition","tags","withTags");}
                if(name=="AddCardById"){b.I("add-card-id","created","definition");b.Branch("created","draw");b.Return();b.Label("draw");b.I("require-ui");b.C("one",StateValue.Int32(1));b.Call(NativeTurnCardPrograms.Prefix+"draw","","target","one");}
                if(name=="BurnCard"){b.I("require-ui");b.Call(NativeHandSelectionPrograms.Prefix+"burn","","executor","count","type");}
                if(name=="SetPower")b.I("set-power","","value");
                if(name=="ShuffleHand"||name=="ShuffleDeck")
                {if(name=="ShuffleHand")b.I("shuffle-hand");b.Primitive("native.turn-card.has-discard","has");b.Branch("has","event");b.Jump("shuffle");b.Label("event");b.C("name",StateValue.Text("Shuffle"));b.Primitive("native.flow.event","event","target","name");b.C("nil",StateValue.Reference(0));b.Emit("event","nil","nil");b.Label("shuffle");if(name=="ShuffleDeck")b.Primitive("native.turn-card.shuffle");else b.I("shuffle-without-used");}
                if(name=="ChangeMoney")
                {b.I("money-total","total","value");b.I("money-value","money","total");b.Call(NativeSkillEffectsPrograms.Prefix+"money","","money");b.I("money-debt","debt","total","changeMax");b.C("nil",StateValue.Reference(0));b.Equal("none","debt","nil");b.Branch("none","done");b.Call(NativeCombatExtensionPrograms.Prefix+"ChangeMaxHp","","executor","debt");}
                if(name=="ThrowCard")b.Call(NativeHandSelectionPrograms.Prefix+"throw","","executor","count","type");
            }
            b.Label("done");b.Return();result.Add(b.Build(Prefix+name+"-one","executor","arguments"));
        }
        var a=B();a.Primitive("native.dice.get-check","dice","executor");a.C("nil",StateValue.Reference(0));a.Call(NativeDicePrograms.Prefix+"roll","roll","dice","nil");a.Primitive("native.dice.value","value","roll");a.I("at-least","passed","value","percent");a.Call(NativeEnumerablePrograms.Prefix+"invoke-action","","callback","passed");a.Return();result.Add(a.Build(Prefix+"dice-check","executor","percent","callback"));
        a=B();a.C("nil",StateValue.Reference(0));a.Equal("none","config","nil");a.Branch("none","done");a.I("save-card-context","context","executor","config");a.Defer("restore-card-context","context");a.C("phase",StateValue.Text("UseScript"));a.Primitive("native.action.script","program","config","phase");a.DynamicCall("program","config");a.Primitive("native.extension.ui-present","show");a.Branch("show","present");a.Return();a.Label("present");a.I("save-animation-context","inner","config");a.Defer("restore-card-context","inner");a.I("use-animation-init","","config");a.C("phase",StateValue.Text("InitScript"));a.Primitive("native.action.script","program","config","phase");a.DynamicCall("program","config");a.I("restore-card-context","","inner");a.I("use-animation","","config");a.Label("done");a.Return();result.Add(a.Build(Prefix+"use-card","executor","config"));
        return result.ToArray();
    }
}
