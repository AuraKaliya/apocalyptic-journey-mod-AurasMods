using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Companions.Collection;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal ICompanionAscensionApi BindAscension(SessionAccess access)=>new DevelopmentApi(this,access);
    private sealed class AscensionData
    {
        internal int Value;
        internal CompanionOrigins Allocation=new(0,0,0,0);
    }
    private static bool ValidAscension(CompanionAscensionPolicy p)=>p.Thresholds.Count is >0 and <=20&&p.PointBudgets.Count==p.Thresholds.Count&&
        p.PerOriginLimit is >=0 and <=1000&&p.StatPercentPerRank is >=0 and <=100&&p.Thresholds.All(v=>v is >=1 and <=10000)&&
        p.PointBudgets.All(v=>v>=0&&v<=4*p.PerOriginLimit)&&p.Thresholds.Skip(1).Select((v,i)=>v>p.Thresholds[i]).All(v=>v)&&
        p.PointBudgets.Skip(1).Select((v,i)=>v>=p.PointBudgets[i]).All(v=>v);
    private static int RankOf(CompanionAscensionPolicy p,int value)=>p.Thresholds.Count(threshold=>threshold<=value);
    private static int Budget(CompanionAscensionPolicy p,int value){int rank=RankOf(p,value);return rank==0?0:p.PointBudgets[rank-1];}
    private static CompanionOrigins AddOrigins(CompanionOrigins? a,CompanionOrigins b)=>new(checked((a?.Magic??0)+b.Magic),checked((a?.Spirit??0)+b.Spirit),
        checked((a?.Luck??0)+b.Luck),checked((a?.Perception??0)+b.Perception));
    private static bool ValidAllocation(CompanionAscensionPolicy p,int value,CompanionOrigins? o)
    {
        if(value<0||value>p.Thresholds.Last())return false;if(o==null)return true;
        int[] v={o.Magic,o.Spirit,o.Luck,o.Perception};return v.All(a=>a>=0&&a<=p.PerOriginLimit)&&v.Sum()<=Budget(p,value);
    }
    private static string RankPolicyTerm(CompanionAscensionPolicy rule)=>Hash(string.Join("/",rule.Thresholds),string.Join("/",rule.PointBudgets),
        Invariant(rule.PerOriginLimit),Invariant(rule.StatPercentPerRank));
    private static bool OriginalLocked(JObject row)=>(bool?)row["locked"]??(bool?)row["legacyInstance"]?["Metadata"]?["Locked"]??false;
    private static AscensionData OriginalAscension(JObject row,CompanionAscensionPolicy rule)
    {
        var active=row["ascension"];var old=row["legacyInstance"]?["Ascension"];
        var data=active??old;if(data==null)return new AscensionData();
        if(data is not JObject stored)throw new InvalidDataException("个体原归元记录结构损坏。");
        if(active!=null&&((int?)stored["schema"]!=1||(string?)stored["policy"]!=RankPolicyTerm(rule)))throw new InvalidDataException("原归元规则版本与当前声明不一致。");
        int value=(int?)stored[active==null?"GuiyuanValue":"value"]??0;
        if(active==null)value=Math.Max(0,Math.Min(rule.Thresholds.Last(),value));
        var o=stored[active==null?"Allocations":"origins"];
        if(o!=null&&o is not JObject)throw new InvalidDataException("原本源分配必须是对象。");
        int Number(string name)=>(int?)o?[name]??0;
        var vals=new[]{Number("Magic"),Number("Spirit"),Number("Luck"),Number("Perception")};
        if(active==null)
        {
            for(int i=0;i<4;i++)vals[i]=Math.Max(0,Math.Min(rule.PerOriginLimit,vals[i]));
            int over=Math.Max(0,vals.Sum()-Budget(rule,value));
            foreach(int index in new[]{2,1,3,0}){int decrease=Math.Min(over,vals[index]);vals[index]-=decrease;over-=decrease;}
        }
        var allocation=new CompanionOrigins(vals[0],vals[1],vals[2],vals[3]);
        if(!ValidAllocation(rule,value,allocation))throw new InvalidDataException("原归元值或分配超出已登记的界限。");
        return new AscensionData{Value=value,Allocation=allocation};
    }
    private static JObject AscensionRow(CompanionAscensionPolicy policy,int value,CompanionOrigins allocation)=>new(){["schema"]=1,["policy"]=RankPolicyTerm(policy),
        ["value"]=value,["origins"]=new JObject{["Magic"]=allocation.Magic,["Spirit"]=allocation.Spirit,["Luck"]=allocation.Luck,["Perception"]=allocation.Perception}};

    private sealed partial class DevelopmentApi:ICompanionAscensionApi
    {
        public Result<IReadOnlyList<string>> ListAscensionRules(string collection)
        {
            var read=actor.CheckRead(actor.Runtime);if(!read.IsSuccess)return Result<IReadOnlyList<string>>.Failure(read.Error);
            return Result<IReadOnlyList<string>>.Success(world.developmentRules.Values.Select(e=>e.Registration).Where(e=>e.Rule.Collection==collection&&e.Rule.Growth?.Ascension!=null)
                .Select(e=>e.Id).OrderBy(id=>id,StringComparer.Ordinal).ToArray());
        }
        private Result<string?> AscensionSave()
        {
            var active=world.scopes.OfKind(ScopeKind.Adventure);
            if(active.Count>1)return Fail<string?>(CoreErrorCode.Conflict,"当前本人的原冒险身份不唯一。");
            return active.Count==0?Result<string?>.Success(null):RosterKey(active[0]);
        }
        private Result<string> OriginalRankSpecies(string collection,string id,JObject row,JObject attempts,CompanionRuleRegistration rule)
        {
            string enemy=(string)row["species"]!,capture=(string)row["capture"]!;
            if(attempts[capture] is not JObject receipt||(string?)receipt["id"]!=id||(string?)receipt["species"]!=enemy||
                (string?)receipt["state"]!=nameof(CaptureFileState.Owned))
                return Fail<string>(CoreErrorCode.NeedsReconciliation,"个体与原捕获或导入回执不一致。");
            var form=row["originalForm"] as JObject;
            string variant=(string?)form?["variant"]??enemy;
            if(row["legacyInstance"]!=null)
            {
                var identity=row["legacyInstance"]?["Identity"];
                var source=row["legacyInstance"]?["Source"]?["Capture"];
                string? uid=(string?)identity?["SpiritUid"],species=(string?)identity?["SpeciesId"];
                string? sourceProvider=(string?)source?["SourceModId"];
                if(string.IsNullOrWhiteSpace(sourceProvider))sourceProvider=enemy.StartsWith("enemy_",StringComparison.Ordinal)?"BaseGame":enemy.Split('_')[0];
                if(string.Equals(sourceProvider,"base-game",StringComparison.OrdinalIgnoreCase))sourceProvider="BaseGame";
                var originalVariant=(string?)source?["VariantId"];
                if(!Named(uid)||!Named(species)||capture!="import/"+Hash(uid!)||(string?)row["legacyUid"]!=uid||form==null||
                    (string?)source?["EnemyId"]!=enemy||(string.IsNullOrWhiteSpace(originalVariant)?enemy:originalVariant)!=variant||
                    (string?)form["source"]!=sourceProvider)
                    return Fail<string>(CoreErrorCode.NeedsReconciliation,"旧个体的原 UID、种族、原敌形态与已接收的原档不一致。");
                return Result<string>.Success(species!);
            }
            if(row["birth"]!=null)
            {
                if(row["birth"] is not JObject birth||(string?)birth["definition"]!=enemy||!Named((string?)birth["species"])||
                    !Named((string?)birth["variant"])||form!=null&&(string?)birth["variant"]!=variant||
                    new[]{"intentSource","trainingSource","elementSource"}.Any(key=>!Named((string?)birth[key],500)))
                    return Fail<string>(CoreErrorCode.NeedsReconciliation,"原出生单缺少对应个体的种族、变体或发布身份。");
                var original=world.ResolveSchoolSources(collection,enemy,(string)birth["variant"]!,(string)birth["intentSource"]!,
                    (string)birth["trainingSource"]!,(string)birth["elementSource"]!);
                return original.Item2.Species==(string)birth["species"]!?Result<string>.Success(original.Item2.Species):
                    Fail<string>(CoreErrorCode.NeedsReconciliation,"该个体的原出生种族与其历史发布表不一致。");
            }
            if(world.HasBirthDeclaration(collection,enemy,variant))
            {
                var active=world.FindTraining(collection,enemy,variant);
                return active.IsSuccess?Result<string>.Success(active.Value.Item2.Species):Result<string>.Failure(active.Error);
            }
            var growth=ReadGrowth(row,id,rule);
            return growth.IsSuccess?Result<string>.Success(growth.Value.Profile):Result<string>.Failure(growth.Error);
        }
        private Result<CompanionAscensionState> RankState(string collection,string ruleId,string id,CaptureCollectionFile.Development doc,string? save)
        {
            var declaration=world.Rule(collection,ruleId,CompanionRuleKind.Deployment);
            if(!declaration.IsSuccess)return Result<CompanionAscensionState>.Failure(declaration.Error);
            if(declaration.Value.Rule.Growth?.Ascension is not CompanionAscensionPolicy rules)return Fail<CompanionAscensionState>(CoreErrorCode.SourceUnavailable,"原出战规则未声明归元。");
            var read=doc.Settled(id);if(!read.IsSuccess)return Result<CompanionAscensionState>.Failure(read.Error);
            var row=read.Value;var st=OriginalAscension(row,rules);
            var species=OriginalRankSpecies(collection,id,row,(JObject)doc.Body["attempts"]!,declaration.Value);
            if(!species.IsSuccess)return Result<CompanionAscensionState>.Failure(species.Error);
            int cap=world.collections?.CarryCapacity(collection)??0;
            bool party=save!=null&&doc.Party[save]?.Value<string>()==id;
            if(cap>0)party|=CaptureCollectionFile.Roster(doc.Body,cap,null).Values<string>().Contains(id,StringComparer.Ordinal)||
                save!=null&&CaptureCollectionFile.Roster(doc.Body,cap,save).Values<string>().Contains(id,StringComparer.Ordinal);
            party|=world.actors.Values.Any(a=>!a.Data.Retired&&a.Data.Owner==actor.LocalPlayer.Id&&a.Data.Collection==collection&&a.Data.Individual==id);
            return Result<CompanionAscensionState>.Success(new CompanionAscensionState(id,species.Value,ruleId,(long)row["revision"]!,doc.Revision,
                st.Value,RankOf(rules,st.Value),Budget(rules,st.Value),rules.PerOriginLimit,OriginalLocked(row),party,st.Allocation));
        }
        public Result<CompanionAscensionState> GetAscension(string collection,string rule,string individual)
        {
            var save=AscensionSave();return save.IsSuccess?Read(collection,d=>RankState(collection,rule,individual,d,save.Value)):Result<CompanionAscensionState>.Failure(save.Error);
        }
        public Result<IReadOnlyList<CompanionAscensionState>> ListAscensionMaterials(string collection,string rule,string target)
        {
            var save=AscensionSave();if(!save.IsSuccess)return Result<IReadOnlyList<CompanionAscensionState>>.Failure(save.Error);
            return Read(collection,d=>
            {
                var goal=RankState(collection,rule,target,d,save.Value);
                if(!goal.IsSuccess)return Result<IReadOnlyList<CompanionAscensionState>>.Failure(goal.Error);
                var donors=new List<CompanionAscensionState>();
                foreach(var entry in d.Individuals.Properties().Where(e=>e.Name!=target&&((bool?)e.Value["settled"]??true)).OrderBy(e=>e.Name,StringComparer.Ordinal))
                {
                    var available=RankState(collection,rule,entry.Name,d,save.Value);
                    if(available.IsSuccess&&available.Value.Species==goal.Value.Species)donors.Add(available.Value);
                }
                return Result<IReadOnlyList<CompanionAscensionState>>.Success(donors.AsReadOnly());
            });
        }
        private Result<CompanionAscensionQuote> RankQuote(string collection,string rule,string target,IReadOnlyList<string> donorIds,CaptureCollectionFile.Development d)
        {
            if(donorIds==null||donorIds.Count is <1 or >128||donorIds.Any(i=>!Digest(i))||donorIds.Contains(target,StringComparer.Ordinal))
                return Fail<CompanionAscensionQuote>(CoreErrorCode.InvalidInput,"请选择独立于目标的有效材料个体。");
            var run=AscensionSave();if(!run.IsSuccess)return Result<CompanionAscensionQuote>.Failure(run.Error);
            var goal=RankState(collection,rule,target,d,run.Value);if(!goal.IsSuccess)return Result<CompanionAscensionQuote>.Failure(goal.Error);
            var holder=world.developmentRules[rule];var policy=holder.Registration.Rule.Growth!.Ascension!;
            var donors=new List<CompanionAscensionState>();
            foreach(string id in donorIds.Distinct(StringComparer.Ordinal).OrderBy(i=>i,StringComparer.Ordinal))
            {
                var donor=RankState(collection,rule,id,d,run.Value);if(!donor.IsSuccess)return Result<CompanionAscensionQuote>.Failure(donor.Error);
                if(donor.Value.Species!=goal.Value.Species)return Fail<CompanionAscensionQuote>(CoreErrorCode.InvalidInput,"归元材料与目标的原种族不同。");
                if(donor.Value.Locked||donor.Value.InParty)return Fail<CompanionAscensionQuote>(CoreErrorCode.Conflict,"材料已锁定、在默认/当局编队或仍然出战。");
                donors.Add(donor.Value);
            }
            int offered=donors.Sum(v=>1+v.Value);int used=Math.Min(policy.Thresholds.Last()-goal.Value.Value,offered);
            if(used<=0)return Fail<CompanionAscensionQuote>(CoreErrorCode.Conflict,"原个体已达到最高星级。");
            var after=goal.Value.Value+used;string signature=Hash(actor.LocalPlayer.Id,collection,rule,holder.Signature,run.Value??"",target,Invariant(d.Revision),
                goal.Value.Species,Invariant(goal.Value.IndividualRevision.Value),string.Join("/",donors.Select(v=>v.Individual)),Invariant(offered),Invariant(after));
            return Result<CompanionAscensionQuote>.Success(new CompanionAscensionQuote(collection,goal.Value,donors,offered,used,after,RankOf(policy,after),signature){NewPointBudget=Budget(policy,after)});
        }
        public Result<CompanionAscensionQuote> PreviewAscension(string collection,string rule,string target,IReadOnlyList<string> donorIndividuals)=>
            Read(collection,d=>RankQuote(collection,rule,target,donorIndividuals,d));
        public Result<CompanionDevelopmentReceipt> SetIndividualLocked(string collection,string individual,Revision expected,bool locked,string intent)=>
            Edit(collection,intent,"ascension-lock",new JArray(individual,expected.Value,locked),d=>
            {
                var row=d.Settled(individual,expected);if(!row.IsSuccess)return Result<(string,long,long)>.Failure(row.Error);
                if(OriginalLocked(row.Value)==locked)return Change(individual,expected.Value,expected.Value);
                row.Value["locked"]=locked;row.Value["revision"]=checked(expected.Value+1);return Change(individual,expected.Value,expected.Value+1);
            });
        public Result<CompanionDevelopmentReceipt> AllocateRankOrigins(string collection,string rule,string individual,Revision expected,CompanionOrigins allocation,string intent)
        {
            if(allocation==null)return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.InvalidInput,"缺少本源分配。");
            return Edit(collection,intent,"ascension-allocate",new JArray(rule,individual,expected.Value,allocation.Magic,allocation.Spirit,allocation.Luck,allocation.Perception),doc=>
            {
                var def=world.Rule(collection,rule,CompanionRuleKind.Deployment);
                if(!def.IsSuccess)return Result<(string,long,long)>.Failure(def.Error);
                var policy=def.Value.Rule.Growth?.Ascension;if(policy==null)return Fail<(string,long,long)>(CoreErrorCode.SourceUnavailable,"缺少该出战规则的归元声明。");
                var row=doc.Settled(individual,expected);if(!row.IsSuccess)return Result<(string,long,long)>.Failure(row.Error);
                var original=OriginalAscension(row.Value,policy);
                if(!ValidAllocation(policy,original.Value,allocation))return Fail<(string,long,long)>(CoreErrorCode.InvalidInput,"本源分配超过点数或单项上限。");
                row.Value["ascension"]=AscensionRow(policy,original.Value,allocation);row.Value["revision"]=checked(expected.Value+1);
                return Change(individual,expected.Value,expected.Value+1);
            });
        }
        public Result<CompanionDevelopmentReceipt> AcceptAscension(CompanionAscensionQuote quote,string intent)
        {
            if(quote==null)return Fail<CompanionDevelopmentReceipt>(CoreErrorCode.InvalidInput,"缺少归元预览。");
            string[] ids=quote.Donors.Select(v=>v.Individual).ToArray();string target=quote.Target.Individual;
            return Edit(quote.Collection,intent,"ascension-consume",new JArray(quote.Signature,target,new JArray(ids)),doc=>
            {
                var next=RankQuote(quote.Collection,quote.Target.Rule,target,ids,doc);
                if(!next.IsSuccess)return Result<(string,long,long)>.Failure(next.Error);
                var order=next.Value;if(order.Signature!=quote.Signature)return Fail<(string,long,long)>(CoreErrorCode.StaleRevision,"当局、目标、材料、锁定或装备已经变化，请重新预览。");
                string operation=Hash(actor.Provider.Value,actor.Module.Value,intent);var returned=new List<string>();
                foreach(var material in order.Donors)
                {
                    var old=(JObject)doc.Individuals[material.Individual]!;
                    foreach(var entry in ((JObject)old["equipment"]!).Properties())
                    {
                        var id=(string)entry.Value!;var item=(JObject)doc.Items[id]!;
                        if((string?)item["wearer"]!=material.Individual)return Fail<(string,long,long)>(CoreErrorCode.NeedsReconciliation,"材料的实物装备与仓库归属不符。");
                        item.Remove("wearer");item["revision"]=checked((long)item["revision"]!+1);returned.Add(id);
                    }
                    var original=(JObject)doc.Body["attempts"]![(string)old["capture"]!]!;
                    original["state"]=nameof(CaptureFileState.Consumed);
                    original["consumption"]=new JObject{["operation"]=operation,["target"]=target,["originalRevision"]=material.IndividualRevision.Value,
                        ["value"]=material.Value,["equipment"]=((JObject)old["equipment"]!).DeepClone()};
                    if(doc.Body["carry"]?["adventures"] is JObject saves)foreach(var roster in saves.Properties().Select(v=>v.Value).OfType<JArray>())
                        for(int i=0;i<roster.Count;i++)if(roster[i]?.Value<string>()==material.Individual)roster[i]=JValue.CreateNull();
                    foreach(var selected in doc.Party.Properties().Where(pair=>(string?)pair.Value==material.Individual).ToArray())selected.Remove();
                    doc.Individuals.Remove(material.Individual);
                }
                var targetRow=(JObject)doc.Individuals[target]!;var originalRule=world.developmentRules[quote.Target.Rule].Registration.Rule.Growth!.Ascension!;
                targetRow["ascension"]=AscensionRow(originalRule,order.After,order.Target.Allocation);
                long before=order.Target.IndividualRevision.Value;targetRow["revision"]=checked(before+1);
                var section=(JObject)doc.Body["development"]!;
                if(section["ascensions"]==null)section.Add("ascensions",new JObject());
                ((JObject)section["ascensions"]!).Add(operation,new JObject{["target"]=target,["original"]=quote.Signature,["materials"]=new JArray(ids),["equipment"]=new JArray(returned),
                    ["before"]=order.Target.Value,["after"]=order.After,["offered"]=order.Offered});
                return Change(target,before,before+1);
            });
        }
        public Result<CompanionAscensionResult> GetAscensionResult(string collection,string intent)=>Read(collection,d=>
        {
            string key=Hash(actor.Provider.Value,actor.Module.Value,intent);
            if(d.Body["development"]?["ascensions"]?[key] is not JObject row)return Fail<CompanionAscensionResult>(CoreErrorCode.SourceUnavailable,"没有该本人、提供者与意图的归元实付记录。");
            return Result<CompanionAscensionResult>.Success(new CompanionAscensionResult((string)row["target"]!,((JArray)row["materials"]!).Values<string>().Select(x=>x!),
                ((JArray)row["equipment"]!).Values<string>().Select(x=>x!),(int)row["before"]!,(int)row["after"]!,(int)row["offered"]!));
        });
    }
}
