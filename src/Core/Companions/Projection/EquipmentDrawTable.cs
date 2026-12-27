using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    internal Func<SessionAccess,IResourceApi>? EquipmentResources;
    private readonly Dictionary<string,DrawCatalog> draws=new(StringComparer.Ordinal);
    internal ICompanionEquipmentDrawApi BindDraws(SessionAccess session)=>new DevelopmentApi(this,session);
    private sealed class StatRange {internal int Min,Max;}
    private sealed class DrawCatalog
    {
        internal EquipmentDrawRegistration Registration=null!;
        internal readonly HashSet<SessionAccess> Owners=new();
        internal readonly List<SetIntentRule> SetActions=new();
        internal readonly Dictionary<(string Stat,int Grade,bool Main),StatRange> Ranges=new();
        internal readonly Dictionary<string,int> SubWeights=new(StringComparer.Ordinal);
        internal readonly Dictionary<int,int> Grades=new();
        internal readonly Dictionary<string,string[]> MainBySlot=new(StringComparer.Ordinal);
        internal int Capacity,Count,Cost,MinTwo,HardPity,TargetPercent;
        internal bool Guarantee;
    }
    private static string DrawName(JToken row)
    {
        var n=row["name"];
        return n?.Type==JTokenType.String?(string)n!:(string?)n?["zh-Hans"]??(string?)n?["en"]??(string)row["id"]!;
    }
    private static int Number(JToken? value,int lo,int hi)
    {
        if(value?.Type!=JTokenType.Integer||(long)value<lo||(long)value>hi)throw new InvalidDataException("装备表整数超出约定范围。");
        return (int)value;
    }
    private static string DrawKey(JToken? key)
    {
        string? id=key?.Type==JTokenType.String?(string?)key:null;
        if(id==null||!Named(id,100)||id.Any(c=>!(char.IsLetterOrDigit(c)||c=='.'||c=='_'||c=='-')))
            throw new InvalidDataException("装备表缺少稳定的本地身份。");
        return id;
    }
    private static JArray List(JToken? token,int min,int max)
    {
        if(token is not JArray list||list.Count<min||list.Count>max)throw new InvalidDataException("装备表列表结构损坏。");
        return list;
    }
    private DrawCatalog ReadDraw(SessionAccess actor,EquipmentDrawDefinition spec,string id)
    {
        if(EquipmentResources==null)throw new InvalidDataException("已发布的装备资源管理器不可用。");
        var api=EquipmentResources(actor);var src=api.ResolveResource(spec.Table,actor.Runtime);
        if(!src.IsSuccess||src.Value.Descriptor.Kind!=ResourceKind.Text)throw new InvalidDataException(src.IsSuccess?"装备表须发布为文本。":src.Error.Message);
        var bytes=Require(api.ReadPublished(spec.Table,actor.Runtime));
        var doc=JObject.Parse(AtomicFileStore.ReadUtf8(bytes));
        Number(doc["schemaVersion"],1,1);
        if((string?)doc["ownerModId"]!=actor.Provider.Value)throw new InvalidDataException("装备表与来源提供者不同。");
        var c=new DrawCatalog();var draw=doc["draw"]!;var up=doc["enhancement"]!;
        c.Capacity=Number(doc["inventoryCapacity"],1,10000);c.Count=Number(draw["count"],1,100);c.Cost=Number(draw["truthCost"],0,int.MaxValue);
        c.MinTwo=Number(draw["minimumTwoStarPerBatch"],0,c.Count);c.HardPity=Number(draw["threeStarHardPity"],1,100000);
        c.TargetPercent=Number(draw["targetSetWeightPercent"],0,100);
        if(draw["guaranteeTargetAfterOffTargetThreeStar"]?.Type!=JTokenType.Boolean)throw new InvalidDataException("缺定轨设置。");
        c.Guarantee=(bool)draw["guaranteeTargetAfterOffTargetThreeStar"]!;
        var yields=new Dictionary<int,int>();
        for(int grade=1;grade<=3;grade++){c.Grades.Add(grade,Number(draw["rarityWeights"]?[grade.ToString()],0,1000000));
            yields.Add(grade,Number(up["dismantleBaseEssence"]?[grade.ToString()],0,1000000));}
        if(c.Grades.Values.Sum()==0||c.Count>c.Capacity)throw new InvalidDataException("祈愿概率或容量无效。");
        int maxLevel=Number(up["maximumLevel"],1,100);var costs=List(up["upgradeCosts"],maxLevel-1,maxLevel-1).Select(n=>Number(n,0,10000000)).ToArray();
        int refund=Number(up["investedEssenceRefundPercent"],0,100);
        foreach(var sub in List(doc["subStatWeights"],1,64))c.SubWeights.Add(DrawKey(sub["statId"]),Number(sub["weight"],1,1000000));
        foreach(var stat in List(doc["statRanges"],1,64))
        {
            string key=DrawKey(stat["statId"]);
            foreach(bool main in new[]{true,false})for(int g=1;g<=3;g++)
            {
                var values=stat[main?"main":"sub"]?[g.ToString()];if(values==null)continue;
                int min=Number(values["minimum"],1,100000);int max=Number(values["maximum"],min,100000);
                c.Ranges.Add((key,g,main),new StatRange{Min=min,Max=max});
            }
        }
        foreach(var slot in (JObject)(doc["mainStatsBySlot"]??throw new InvalidDataException("装备表需要按部位声明可抽主词条。")))
        {
            string key=DrawKey(new JValue(slot.Key));var options=List(slot.Value,1,64).Select(DrawKey).ToArray();
            if(options.Distinct(StringComparer.Ordinal).Count()!=options.Length)throw new InvalidDataException("主词条候选重复。");
            c.MainBySlot.Add(key,options);
        }
        for(int grade=1;grade<=3;grade++)
            if(c.SubWeights.Keys.Any(s=>!c.Ranges.ContainsKey((s,grade,false)))||c.MainBySlot.Values.SelectMany(s=>s).Any(s=>!c.Ranges.ContainsKey((s,grade,true))))
                throw new InvalidDataException("部位候选或副词条缺少该品级的数值范围。");
        var pieces=new List<EquipmentDrawPiece>();var setNames=new Dictionary<string,string>(StringComparer.Ordinal);
        foreach(var set in List(doc["sets"],1,128))
        {
            string setId=DrawKey(set["id"]);setNames.Add(setId,DrawName(set));var slots=new HashSet<string>();
            foreach(var piece in List(set["pieces"],1,32))
            {
                string slot=DrawKey(piece["slotId"]);
                if(!c.MainBySlot.ContainsKey(slot)||!slots.Add(slot))throw new InvalidDataException("重复或未定义的装备部位。");
                pieces.Add(new EquipmentDrawPiece(DrawKey(piece["id"]),setId,slot,DrawName(piece),(string?)piece["iconPath"]??""));
            }
            if(slots.Count!=c.MainBySlot.Count)throw new InvalidDataException("套装未提供每一个抽取部位。");
        }
        if(pieces.Select(p=>p.LocalId).Distinct(StringComparer.Ordinal).Count()!=pieces.Count)throw new InvalidDataException("装备原件身份重复。");
        if(spec.Battle?.ReadIntentEffects==true)ReadSetIntentRules(c,doc,id,spec.Battle);
        var pools=new List<EquipmentDrawPool>();
        foreach(var pool in List(doc["pools"],1,128))
        {
            string pi=DrawKey(pool["id"]);var sets=List(pool["setIds"],1,128).Select(DrawKey).ToDictionary(x=>x,x=>setNames[x],StringComparer.Ordinal);
            if(pools.Any(p=>p.Id==pi))throw new InvalidDataException("祈愿池身份重复。");
            pools.Add(new EquipmentDrawPool(pi,DrawName(pool),sets));
        }
        c.Registration=new EquipmentDrawRegistration(id,++ruleRevision,spec,pieces,pools,costs,yields,refund);
        var descriptions=new List<EquipmentThreshold>();
        foreach(var set in List(doc["sets"],1,128))
            foreach(var bonus in (set["bonuses"] as JArray??new JArray()).OfType<JObject>())
                if(int.TryParse(bonus["requiredPieces"]?.ToString(),out int count)&&count>0)
                {
                    var labels=bonus["description"] as JObject;
                    descriptions.Add(new EquipmentThreshold(DrawKey(set["id"]),count,labels?["zh-Hans"]?.ToString()??labels?["en"]?.ToString()??""));
                }
        c.Registration.Thresholds=descriptions.AsReadOnly();
        return c;
    }
    private Result<EquipmentDrawRegistration> SaveDraw(SessionAccess actor,EquipmentDrawDefinition spec,EquipmentDrawRegistration? prior)
    {
        var ok=actor.CheckContentControl();if(!ok.IsSuccess)return Result<EquipmentDrawRegistration>.Failure(ok.Error);
        if(spec==null||!Named(spec.LocalId,80)||spec.LocalId.Contains("/")||!Named(spec.Collection)||!Named(spec.Material)||
            !spec.Material.StartsWith(actor.Provider.Value+"/",StringComparison.Ordinal)||!spec.Table.Id.Provider.Equals(actor.Provider)||!Digest(spec.Table.Sha256))
            return Fail<EquipmentDrawRegistration>(CoreErrorCode.InvalidInput,"祈愿池、材料和发布身份必须可核对。");
        string id=actor.Provider.Value+"/"+spec.LocalId;
        draws.TryGetValue(id,out var existing);
        if(prior!=null&&(existing==null||!ReferenceEquals(prior,existing.Registration)||!existing.Owners.Contains(actor)))
            return Fail<EquipmentDrawRegistration>(CoreErrorCode.StaleRevision,"原装备表修订已经变更。");
        if(existing!=null)
        {
            var v=existing.Registration.Definition;
            if(v.Collection==spec.Collection&&v.Material==spec.Material&&v.Table.Equals(spec.Table)&&BattleTerms(v.Battle)==BattleTerms(spec.Battle)){HoldDraw(actor,id,existing);return Result<EquipmentDrawRegistration>.Success(existing.Registration);}
            if(prior==null||v.Collection!=spec.Collection||v.Material!=spec.Material)return Fail<EquipmentDrawRegistration>(CoreErrorCode.Conflict,"装备表已经登记，请用显式更新或独立身份。");
        }
        try
        {
            var next=ReadDraw(actor,spec,id);ValidateGearPlan(next);draws[id]=next;
            if(existing!=null)next.Owners.UnionWith(existing.Owners);
            HoldDraw(actor,id,next);return Result<EquipmentDrawRegistration>.Success(next.Registration);
        }catch(Exception e){return Fail<EquipmentDrawRegistration>(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
    }
    private void HoldDraw(SessionAccess actor,string id,DrawCatalog c)
    {
        if(c.Owners.Add(actor))actor.OnClose(()=>{if(draws.TryGetValue(id,out var row))DropDraw(actor,id,row);});
    }
    private void DropDraw(SessionAccess actor,string id,DrawCatalog c){c.Owners.Remove(actor);if(c.Owners.Count==0)draws.Remove(id);}
}
