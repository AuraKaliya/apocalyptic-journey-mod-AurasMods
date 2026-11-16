using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;
public sealed partial class NativeBattleEnvironment
{
    private JObject[] BlessingPool(string kind)=>AcquisitionPool("Bless").Where(d=>int.Parse((string)d["fields"]!["Weight"]!,culture)<6&&int.Parse((string)d["fields"]!["Rarity"]!,culture)<3&&(string?)d["fields"]!["Source"]==kind).ToArray();
    private void RequestBlessingEntropy()
    {
        var skills=BlessingPool("技能");var variables=BlessingPool("物资");var entropy=NativeAdventureEntropy.Request(state,"BlessingChoiceGenerator.SelectBlessings",checked((skills.Length+variables.Length)*3));
        Write(entropy,"skillPool",StateValue.Text(string.Join("|",skills.Select(d=>(string)d["hash"]!))));Write(entropy,"varPool",StateValue.Text(string.Join("|",variables.Select(d=>(string)d["hash"]!))));AdventureStageSet("generate-bless");
    }
    private IReadOnlyList<long> GenerateBlessings()
    {
        var entropy=Ref(adventure,"adventure/entropyReady");var request=state.Entities[entropy];if(request.Fields["purpose"].AsText()!="BlessingChoiceGenerator.SelectBlessings")throw new NotSupportedException("Wrong native entropy consumer.");
        JObject[] ReadPool(string name)=>request.Fields[name].AsText().Length==0?Array.Empty<JObject>():request.Fields[name].AsText().Split('|').Select(hash=>definitions[hash]).ToArray();
        var skills=ReadPool("skillPool");var vars=ReadPool("varPool");var advanced=Bool(adventure,"role/InHighTide")?NativeAcquisition.Draw(state,AcquisitionPool("Bless").Where(d=>(string?)d["fields"]!["Rarity"]=="4"&&int.Parse((string)d["fields"]!["Weight"]!,culture)>=6),"map",3):Array.Empty<JObject>();var options=new List<long>();var init=new List<long>();
        List<long> Pick(JObject[] pool,int quota)
        {
            var result=new List<long>();var ordered=pool.Select((row,index)=>(row,index,key:NativeAdventureEntropy.Next(state,entropy))).OrderBy(x=>x.key).ThenBy(x=>x.index).ToArray();
            foreach(var candidate in ordered){var weight=int.Parse((string)candidate.row["fields"]!["Weight"]!,culture);if(weight>quota)continue;var id=(string)candidate.row["id"]!;var cache="reward/blessingCache/"+id;if(!state.Entities[adventure].Fields.TryGetValue(cache,out var known)){known=StateValue.Reference(NewConfig(id,"Bless",PersistentCardOwner,false));Write(adventure,cache,known);}result.Add(known.AsReference());quota-=weight;if(quota<=0||result.Count>2)break;}return result;
        }
        for(var i=0;i<3;i++)
        {
            var picked=Pick(skills,5);var variable=Pick(vars,5+GameInt("ExBless"));if(Bool(adventure,"role/InHighTide"))picked.Add(NewConfig((string)advanced[i]["id"]!,"Bless",PersistentCardOwner,false));picked.AddRange(variable);init.AddRange(picked);
            options.Add(AdventureObject("bless-choice",new Dictionary<string,StateValue>{["configs"]=StateValue.References(picked)}));
        }
        if(Int(entropy,"consumed")!=Int(entropy,"count"))throw new InvalidOperationException("The blessing entropy tape did not drain.");Write(adventure,"reward/blessingOptions",StateValue.References(options));Write(adventure,"adventure/entropyReady",StateValue.Reference(0));AdventureStageSet("bless-choice");return init;
    }
}
