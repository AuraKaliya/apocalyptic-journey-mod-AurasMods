using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventurePrograms
{
    public const string Prefix="native:framework/adventure/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static NativeFlowBuilder B()=>new("native.adventure.");
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();var b=B();b.I("claim-input","option","receipt");b.Read("operation","option","operation");b.I("entry","entry","operation");b.DynamicCall("entry","option");b.I("input-complete","","receipt");b.I("offer");b.Return();result.Add(b.Build(Prefix+"choose","receipt"));
        b=B();b.I("progress-entry","entry");b.DynamicCall("entry","role");b.I("offer");b.Return();result.Add(b.Build(Prefix+"progress","role"));
        b=B();b.I("settlement","won","battle");b.Branch("won","won");b.Return();b.Label("won");b.Primitive("native.extension.ui-present","close");b.Branch("close","close");b.Jump("rewards");b.Label("close");b.Call(NativeTerminalPrograms.Prefix+"close-ui","","battle");b.Label("rewards");b.Call(Prefix+"rewards-open","","battle");b.I("offer");b.Return();result.Add(b.Build(Prefix+"battle-settlement","battle"));
        foreach(var operation in new[]{"map-prepare","map-place","map-remove","map-next","reward-card","reward-bless","reward-skip-card","equip-card","unequip-card","event-end","event-lock","event-announced","event-map","event-subtip","map-exit","close-panel"})
        {b=B();b.I(operation,"","input");b.Return();result.Add(b.Build(Prefix+operation,"input"));}
        foreach(var operation in new[]{"reward-money","sell-card","reward-close","shop-refresh","destiny-buy"})
        {b=B();b.I(operation+"-prepare","context","input");b.Call(Prefix+"money-list","","context");b.I(operation+"-finish","","context");if(operation=="shop-refresh"){b.Call(Prefix+"shop-populate");b.I("shop-refresh-count");}b.Return();result.Add(b.Build(Prefix+operation,"input"));}
        foreach(var panel in new[]{"shop","destiny","enchant"}){b=B();b.C("kind",StateValue.Text(panel));b.I("shop-setup","","kind");b.Call(Prefix+"shop-populate");b.Return();result.Add(b.Build(Prefix+panel+"-open","input"));}
        b=B();b.I("shop-select","entries");b.C("index",StateValue.Int32(0));b.Label("loop");b.Primitive("native.flow.more","more","entries","index");b.Branch("more","item");b.Return();b.Label("item");b.Primitive("native.flow.at","entry","entries","index");b.I("shop-item-create","item","entry");b.Read("config","item","config");b.C("phase",StateValue.Text("InitScript"));b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.I("shop-item-price","","item");b.Increment("index");b.Jump("loop");b.Return();result.Add(b.Build(Prefix+"shop-populate"));
        b=B();b.I("enchant-attach","config","input");b.C("phase",StateValue.Text("LoadScript"));b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.I("enchant-price","context","input");b.Call(Prefix+"money-list","","context");b.I("enchant-finish","","input");b.Return();result.Add(b.Build(Prefix+"enchant-apply","input"));
        foreach(var equipped in new[]{false,true}){b=B();b.C("equipped",StateValue.Boolean(equipped));b.I("relic-move-remove","config","input","equipped");b.C("property",StateValue.Text(equipped?"WithoutArmedRelicList":"relicList"));b.Call(NativeRoleWatchers.NotifyProgram,"","property");b.Call(Prefix+(equipped?"relic-equipped":"relic-unarmed"),"","config");b.Return();result.Add(b.Build(Prefix+(equipped?"equip-relic":"unequip-relic"),"input"));}
        b=B();b.I("rest-open","","input");b.C("event",StateValue.Text("BreaksUIOpen"));b.C("nil",StateValue.Reference(0));b.Emit("event","nil","nil");b.I("food-request");b.Return();result.Add(b.Build(Prefix+"rest-open","input"));
        b=B();b.I("food-generate");b.Return();result.Add(b.Build(Prefix+"food-generate","input"));
        b=B();b.I("food-revive","revive");b.Branch("revive","revive");b.Jump("heal");b.Label("revive");b.C("one",StateValue.Int32(1));b.Call(NativeVitalPrograms.Prefix+"role-san","","one");b.Label("heal");b.I("food-san","hp","input");b.Call(NativeVitalPrograms.Prefix+"role-san","","hp");b.I("food-max","hp","input");b.Call(NativeVitalPrograms.Prefix+"role-max","","hp");b.I("food-consume","","input");b.Return();result.Add(b.Build(Prefix+"eat-food","input"));
        b=B();b.I("money-items","items","context");b.C("index",StateValue.Int32(0));b.Label("loop");b.Primitive("native.flow.more","more","items","index");b.Branch("more","money");b.Return();b.Label("money");b.Primitive("native.flow.at","item","items","index");b.Read("delta","item","delta");b.Primitive("native.skill-effect.get-Money","old");b.Primitive("native.skill-effect.add-int","value","old","delta");b.Call(NativeSkillEffectsPrograms.Prefix+"money","","value");b.Increment("index");b.Jump("loop");b.Return();result.Add(b.Build(Prefix+"money-list","context"));
        foreach(var operation in new[]{"reward-take-card","reward-take-relic","reward-take-bless","shop-buy"})
        {
            b=B();b.I(operation+"-prepare","context","input");b.C("nil",StateValue.Reference(0));b.Equal("none","context","nil");b.Branch("none","done");b.I("acquire-items","items","context");b.C("index",StateValue.Int32(0));
            b.Label("loop");b.Primitive("native.flow.more","more","items","index");b.Branch("more","item");b.Jump("finish");b.Label("item");b.Primitive("native.flow.at","config","items","index");b.I("acquire-program","entry","context","config");b.DynamicCall("entry","config");b.Increment("index");b.Jump("loop");
            b.Label("finish");b.Call(Prefix+"money-list","","context");b.I("acquire-finish","","context");b.Label("done");b.Return();result.Add(b.Build(Prefix+operation,"input"));
        }
        b=B();b.I("card-reserve","","config");b.Return();result.Add(b.Build(Prefix+"card-reserve","config"));
        b=B();b.I("blessing-add","","config");b.C("phase",StateValue.Text("OwnScript"));b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.Return();result.Add(b.Build(Prefix+"blessing-add","config"));
        foreach(var equipped in new[]{false,true})
        {
            b=B();b.C("equipped",StateValue.Boolean(equipped));b.I("relic-add","own","config","equipped");if(equipped){b.C("event",StateValue.Text("RelicAdd"));b.C("nil",StateValue.Reference(0));b.Emit("event","nil","nil");}b.Branch("own","own");b.Jump("finish");b.Label("own");b.C("phase",StateValue.Text("OwnScript"));b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.Primitive("native.extension.relic-own-finish","","config");b.Label("finish");b.I("relic-followup","context","config","equipped");b.C("nil",StateValue.Reference(0));b.Equal("none","context","nil");b.Branch("none","notify");b.Read("entry","context","entry");b.C("no",StateValue.Boolean(false));b.Event("task-spawn-inline","","entry","context","nil","no","context");b.Label("notify");b.C("property",StateValue.Text(equipped?"relicList":"WithoutArmedRelicList"));b.Call(NativeRoleWatchers.NotifyProgram,"","property");b.Return();result.Add(b.Build(Prefix+(equipped?"relic-equipped":"relic-unarmed"),"config"));
        }
        b=B();b.I("rewards-create","configs","input");b.Call(Prefix+"init-items","","configs");b.Return();result.Add(b.Build(Prefix+"rewards-open","input"));
        b=B();b.C("index",StateValue.Int32(0));b.C("phase",StateValue.Text("InitScript"));b.Label("loop");b.Primitive("native.flow.more","more","configs","index");b.Branch("more","item");b.Return();b.Label("item");b.Primitive("native.flow.at","config","configs","index");b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.Increment("index");b.Jump("loop");b.Return();result.Add(b.Build(Prefix+"init-items","configs"));
        b=B();b.I("event-create","config","definition");b.C("phase",StateValue.Text("InitScript"));b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.I("event-choices","empty","config");b.Branch("empty","exit");b.Return();b.Label("exit");b.Call(Prefix+"event-exit","","config");b.Return();result.Add(b.Build(Prefix+"event-open","definition"));
        b=B();b.I("event-request","definition");b.Call(Prefix+"event-open","","definition");b.Return();result.Add(b.Build(Prefix+"event-dispatch","input"));
        b=B();b.I("bless-generate","configs");b.Call(Prefix+"init-items","","configs");b.I("bless-payment","context");b.Call(Prefix+"money-list","","context");b.Return();result.Add(b.Build(Prefix+"bless-generate","input"));
        b=B();b.C("type",StateValue.Text("fight"));b.Call(Prefix+"start-level","","type","definition");b.Return();result.Add(b.Build(Prefix+"map-start-battle","definition"));
        b=B();b.I("building-open","entry","definition");b.DynamicCall("entry","definition");b.Return();result.Add(b.Build(Prefix+"building-open","definition"));
        b=B();b.I("event-option","config","input");b.Read("phase","input","phase");b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.Return();result.Add(b.Build(Prefix+"event-choose","input"));
        b=B();b.I("event-entry","config");b.C("phase",StateValue.Text("EntryScript"));b.Primitive("native.action.script","script","config","phase");b.DynamicCall("script","config");b.I("event-entry-finish","","config");b.Return();result.Add(b.Build(Prefix+"event-exit","input"));
        b=B();b.I("event-continue-id","definition","suffix");b.Call(Prefix+"event-open","","definition");b.Return();result.Add(b.Build(Prefix+"event-continue","suffix"));
        b=B();b.I("map-load","entry","input");b.I("map-load-argument","argument");b.DynamicCall("entry","argument");b.I("map-next-finish");b.Return();result.Add(b.Build(Prefix+"map-load","input"));
        b=B();b.I("load-context","context","type","definition");b.Read("entry","context","entry");b.Read("argument","context","argument");b.DynamicCall("entry","argument");b.Return();result.Add(b.Build(Prefix+"start-level","type","definition"));
        b=B();b.C("type",StateValue.Text("fight"));b.I("start-battle","","type","definition");b.Return();result.Add(b.Build(Prefix+"request-fight","definition"));
        b=B();b.C("type",StateValue.Text("fakefight"));b.I("start-battle","","type","definition");b.Return();result.Add(b.Build(Prefix+"request-fakefight","definition"));
        b=B();b.Return();result.Add(b.Build(Prefix+"empty","input"));return result.ToArray();
    }
}
