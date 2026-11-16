using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventureScriptPrograms
{
    public const string Prefix="native:framework/adventure-script/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static NativeFlowBuilder B()=>new("native.adventure-script.");
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();var b=B();b.I("out-deck-context","context","executor","count","source","callback");b.C("entry",StateValue.Symbol(NativeSkillPrograms.Prefix+"select"));b.C("nil",StateValue.Reference(0));b.C("blocking",StateValue.Boolean(true));b.Event("task-spawn-inline","","entry","context","nil","blocking","context");b.Return();result.Add(b.Build(Prefix+"out-deck","executor","count","source","callback"));
        b=B();b.Read("callback","context","externalCallback");b.I("out-deck-result","selected","context");b.Call(NativeEnumerablePrograms.Prefix+"invoke-action","","callback","selected");b.Return();result.Add(b.Build(NativeSkillPrograms.Prefix+"external-complete","context"));
        b=B();foreach(var name in new[]{"Strength","Lucky","Wisdom","Perceive"}){b.C("key",StateValue.Text(name));b.Primitive("native.skill-effect.attribute-value","old","key");b.Primitive("native.scalar.text-to-int","delta","text");b.Primitive("native.skill-effect.add-int","value","old","delta");b.Call(NativeSkillEffectsPrograms.Prefix+"set-"+name,"","value");}b.Return();result.Add(b.Build(Prefix+"all-vars","text"));
        b=B();b.I("permanent-add","","config");b.Return();result.Add(b.Build(Prefix+"add-card-data","config"));
        foreach(var operation in new[]{"RandomAddCard","RandomAddCardByDeck","RandomcardByRarity","RandomrelicByRarity","Goodbless"})
        {
            b=B();b.C("operation",StateValue.Text(operation));b.I("random-definitions","choices","operation","value");b.C("index",StateValue.Int32(0));b.Label("loop");b.Primitive("native.flow.more","more","choices","index");b.Branch("more","item");b.Return();b.Label("item");b.Primitive("native.flow.at","item","choices","index");b.Read("definition","item","definition");b.Read("entry","item","entry");b.DynamicCall("entry","definition");b.Increment("index");b.Jump("loop");b.Return();result.Add(b.Build(Prefix+operation,"value"));
        }
        b=B();b.I("copy-card","config","instance");b.C("nil",StateValue.Reference(0));b.Equal("missing","config","nil");b.Branch("missing","done");b.I("permanent-add","","config");b.Label("done");b.Return();result.Add(b.Build(Prefix+"copy-card","instance"));
        b=B();b.C("self",StateValue.Text("Self"));b.Call(NativeTargetPrograms.Prefix+"select","","executor","self");b.I("moon-context","context","executor","isNew");b.Read("previous","context","previous");b.Read("next","context","next");b.Read("amount","context","amount");b.Read("power","context","power");b.Branch("power","power");b.Jump("apply");b.Label("power");b.C("one",StateValue.Text("1"));b.Call(NativeCombatExtensionPrograms.Prefix+"ChangePower","","executor","one");b.Label("apply");b.I("is-new","new","isNew");b.Branch("new","new");b.Call(NativeBuffPrograms.Prefix+"script-add","","executor","next","amount");b.Call(NativeCombatExtensionPrograms.Prefix+"RemoveBuff","","executor","previous");b.Return();b.Label("new");b.Call(NativeCombatExtensionPrograms.Prefix+"RemoveBuff","","executor","previous");b.Call(NativeBuffPrograms.Prefix+"script-add","","executor","next","amount");b.Return();result.Add(b.Build(Prefix+"moon","executor","isNew"));
        b=B();b.I("resentment-targets","targets","executor");b.Primitive("native.scalar.text-to-int","count","text");b.C("targetIndex",StateValue.Int32(0));b.C("nil",StateValue.Reference(0));
        b.Label("targets");b.Primitive("native.flow.more","more","targets","targetIndex");b.Branch("more","target");b.Return();b.Label("target");b.Primitive("native.flow.at","target","targets","targetIndex");b.Equal("none","target","nil");b.Branch("none","done");b.I("resentment-pool","pool","target");b.Primitive("native.skill-effect.unit-id","identity","target");b.Primitive("native.skill-effect.set-status-id","","executor","identity");b.C("index",StateValue.Int32(0));
        b.Label("draw-loop");b.Primitive("native.flow.less","more","index","count");b.Branch("more","draw");b.Increment("targetIndex");b.Jump("targets");b.Label("draw");b.Count("remaining","pool");b.C("zero",StateValue.Int32(0));b.Equal("empty","remaining","zero");b.Branch("empty","fallback");b.I("resentment-choice","picked","pool");b.Read("definition","picked","definition");b.C("amount",StateValue.Text("1"));b.Call(NativeBuffPrograms.Prefix+"script-add","","executor","definition","amount");b.Primitive("native.adventure-script.without-reference","pool","pool","picked");b.Increment("index");b.Jump("draw-loop");
        b.Label("fallback");b.C("definition",StateValue.Text("buff_resentment"));b.Primitive("native.adventure-script.remaining-text","amount","count","index");b.Call(NativeBuffPrograms.Prefix+"script-add","","executor","definition","amount");b.Increment("targetIndex");b.Jump("targets");b.Label("done");b.Return();result.Add(b.Build(Prefix+"resentment","executor","text"));
        foreach(var mode in new[]{"RandomAddCard","RandomAddCardByDeck","RandomcardByRarity"}){b=B();b.C("mode",StateValue.Text(mode));b.I("random-card-delivery","","definition","mode");b.Return();result.Add(b.Build(Prefix+"deliver-"+mode,"definition"));}
        return result.ToArray();
    }
}
