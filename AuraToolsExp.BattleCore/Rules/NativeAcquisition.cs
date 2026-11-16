using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Channel predicates remain separate from direct script generation; rejected rows are never silently removed from a required pool.</summary>
public static class NativeAcquisition
{
    public const string Contract="aura:ordinary-acquisition/v1";
    public static bool PackEnabled(JObject row,ISet<string> packs,int connections)
    {
        var pack=(string?)row["fields"]!["PackBelong"];if(string.IsNullOrWhiteSpace(pack))pack="cardpack_1";pack=pack!.Trim();
        return !(connections<2&&string.Equals(pack,"cardpack_13",StringComparison.OrdinalIgnoreCase))&&packs.Contains(pack);
    }
    public static bool Unlocked(JObject row,ISet<string> unlocks)=>!(bool)row["locked"]!||unlocks.Contains((string)row["id"]!);
    public static IEnumerable<JObject> Pool(IEnumerable<JObject> definitions,string type,ISet<string> packs,ISet<string> unlocks,int connections,bool packFiltered=true,bool randomFiltered=true)
        =>definitions.Where(d=>(string?)d["type"]==type).OrderBy(d=>(int)d["ordinal"]!).Where(d=>(!packFiltered||PackEnabled(d,packs,connections))&&(!randomFiltered||Unlocked(d,unlocks)&&(string?)d["fields"]!["Rarity"]!="7"));
    public static IReadOnlyList<JObject> Draw(SnapshotBuilder state,IEnumerable<JObject> source,string alias,int count,string weighting="uniform",IReadOnlyDictionary<string,float>? groups=null,string property="Note",bool replacement=false)
    {
        var rows=source.ToArray();var result=new List<JObject>();if(count<=0||rows.Length==0)return result;
        if(replacement){for(var i=0;i<count;i++)result.Add(rows[NativeDiceState.Roll(state,alias,0,rows.Length-1)]);return result;}
        var battle=state.Entities.Values.Single(e=>e.Kind==EntityKind.Battle);
        if(battle.Fields["runtime/zlinqHash"].AsText()!="d82d892059e9b2b15ebb26dd095cca25be30b6106221f66d59bec044230b9649")throw new NotSupportedException("Weighted sum requires the pinned native ZLinq implementation.");
        var counts=rows.GroupBy(d=>(string?)d["fields"]![property]??"").ToDictionary(g=>g.Key,g=>g.Count());
        var weights=rows.Select(d=>weighting switch{
            "rarity"=>(string)d["fields"]!["Rarity"]! switch{"1"=>8f,"2"=>5f,"3"=>2f,"4"=>1f,_=>throw new KeyNotFoundException("Native rarity weight is absent.")},
            "uniform"=>(float)(10000d/rows.Length),
            "property"=>groups==null?1f:(float)(1000d*(groups.TryGetValue((string)d["fields"]![property]!,out var weight)?weight:1f)/Math.Max(1,counts[(string)d["fields"]![property]!])),
            _=>throw new NotSupportedException("Unknown acquisition weighting: "+weighting)}).ToArray();
        double accumulated=0;foreach(var weight in weights)accumulated+=weight;var total=(float)accumulated;if(total<=0)return result;var remaining=Enumerable.Range(0,rows.Length).ToList();var repeat=count>rows.Length;
        for(var i=0;i<count;i++)
        {
            var boundary=(float)((double)(float)NativeDiceState.Roll(state,alias,0,999999)/1000000f*total);var cumulative=0f;
            foreach(var index in remaining.ToArray()){cumulative=(float)((double)cumulative+weights[index]);if(!(boundary<cumulative))continue;result.Add(rows[index]);if(!repeat){remaining.Remove(index);total=(float)((double)total-weights[index]);}break;}
        }
        return result;
    }
    public static JObject Manifest()=>new(){["schema"]=Contract,["profile"]="ordinary-native",["qualified"]=false,["channels"]=new JArray("card-reward","relic-reward","blessing-choice","shop-card","shop-relic","shop-bless","enchantment","event","script-direct","clone","transform"),["directGenerationUsesVisibilityFilter"]=false,["dictionaryOrder"]="captured-definition-ordinal",["randomPoolExclusions"]=new JArray("locked-without-unlock","Rarity=7"),["externalChoiceAuthority"]="player-or-offline-input-only"};
}
