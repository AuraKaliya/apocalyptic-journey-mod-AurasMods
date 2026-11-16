using System.Collections.Generic;

namespace AuraToolsExp.BattleCore.Rules;
public static class NativeAdventureStoragePrograms
{
    public const string Prefix="native:framework/adventure-storage/";
    public static IReadOnlyList<RuleProgram> All{get;}=Build();
    private static RuleProgram[] Build()
    {
        var result=new List<RuleProgram>();foreach(var deposit in new[]{false,true})
        {
            var b=new NativeFlowBuilder("native.adventure-storage.");b.C("deposit",StateValue.Boolean(deposit));b.I("money-prepare","context","deposit");b.Call(NativeAdventurePrograms.Prefix+"money-list","","context");b.I("money-finish","","context");b.Return();result.Add(b.Build(NativeAdventurePrograms.Prefix+(deposit?"bank-deposit-money":"bank-withdraw-money"),"input"));
        }
        foreach(var operation in new[]{"deposit-card","withdraw-card","deposit-relic","withdraw-relic"})
        {
            var b=new NativeFlowBuilder("native.adventure-storage.");b.C("operation",StateValue.Text(operation));b.I("move-prepare","context","input","operation");b.C("nil",StateValue.Reference(0));b.Equal("none","context","nil");b.Branch("none","done");b.Read("config","context","config");b.Read("entry","context","entry");b.DynamicCall("entry","config");b.I("move-finish","","context");b.Label("done");b.Return();result.Add(b.Build(NativeAdventurePrograms.Prefix+"bank-"+operation,"input"));
        }
        var remove=new NativeFlowBuilder("native.adventure-storage.");foreach(var key in new[]{"relics","unarmedRelics"}){remove.C("list",StateValue.Text(key));remove.I("remove-relic","removed","config","list");remove.Branch("removed","notify-"+key);remove.Jump("next-"+key);remove.Label("notify-"+key);remove.C("property",StateValue.Text(key=="relics"?"relicList":"WithoutArmedRelicList"));remove.Call(NativeRoleWatchers.NotifyProgram,"","property");remove.Label("next-"+key);}remove.Return();result.Add(remove.Build(NativeAdventurePrograms.Prefix+"storage-relic-removed","config"));return result.ToArray();
    }
}
