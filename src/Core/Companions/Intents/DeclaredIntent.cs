using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class DeclaredIntent
    {
        internal CompanionIntentRegistration Origin=null!;
        internal string Id="",Card="",Adapter="",Pool="",Type="",Bonus="",Eligibility="",DisplayName="",Description="";
        internal int Cost,Cooldown,Priority,PreviewThreat,UseThreat,Decay;
        internal bool Wait,Reserved;
        internal IntentInstruction[] Effects=Array.Empty<IntentInstruction>();
    }
    private sealed class IntentInstruction
    {
        internal string Kind="",Policy="",Buff="";
        internal int Hits,Layers,Display;
        internal double Flat,Attack,Armor,Magic,Speed;
    }
    private static readonly HashSet<string> Handlers=new(StringComparer.Ordinal)
    {"damage.single","damage.multi","block.single","block.all","heal.single","heal.all","buff.apply","magic.recover","numeric.prepare","heal.delayed"};
    private static readonly Dictionary<string,(string Scope,string Mode)> IntentTargets=new(StringComparer.Ordinal)
    {
        ["enemy.lowest_hp"]=("Enemy","Single"),["enemy.lowest_buff_then_lowest_hp"]=("Enemy","Single"),["enemy.all"]=("Enemy","All"),
        ["friendly.owner_or_self_defense"]=("Friendly","Single"),["friendly.most_wounded"]=("Friendly","Single"),
        ["friendly.lowest_block_then_hp"]=("Friendly","Single"),["friendly.all"]=("Friendly","All"),["self"]=("Self","Single"),
        ["pvp.opponent"]=("OpponentPlayer","Single")
    };
    private static DeclaredIntent ReadAction(CompanionIntentRegistration source,JToken row)
    {
        var action=new DeclaredIntent{Origin=source,Id=IntentKey(row,"id"),Card=NativeIntentKey(row,"enemyCardId"),
            DisplayName=(string?)row["displayName"]??"",Description=(string?)row["description"]??"",
            Type=(string?)row["type"]??"",Pool=(string?)row["pool"]??"Fallback",Cost=IntentNumber(row,"cost",0,0,100000),
            Cooldown=IntentNumber(row,"cooldown",0,0,10000),Priority=IntentNumber(row,"basePriority",1,0,10000),
            Eligibility=(string?)row["eligibilityPolicy"]??"",Bonus=(string?)row["priorityBonus"]??""};
        var threat=row["threat"]??new JObject();
        action.Adapter=row["adapterCardId"]==null?action.Card:NativeIntentKey(row,"adapterCardId");
        action.PreviewThreat=IntentNumber(threat,"preview",0,0,10000);action.UseThreat=IntentNumber(threat,"onUse",0,0,10000);
        action.Decay=IntentNumber(threat,"decay",4,0,10000);
        action.Wait=action.Id=="system.wait";
        action.Reserved=action.Pool=="PvpReserved";
        if(action.Wait)
        {
            if(action.Cost!=0||row["effects"] is JArray effects&&effects.Count!=0)throw new InvalidDataException("等待意图必须免费且没有自定义效果。");
            return action;
        }
        if(action.Reserved)
        {
            if((string?)row["handlerId"]!="pvp.reserved")throw new InvalidDataException("预留 PvP 意图的处理类型有误。");
            return action;
        }
        if(action.Type!="Attack"&&action.Type!="Defense"&&action.Type!="Support"&&action.Type!="Recovery"&&action.Type!="Interference")
            throw new InvalidDataException("未知的意图类型 "+action.Type);
        if(action.Eligibility!=""&&action.Eligibility!="missing-magic-at-least-2"&&action.Eligibility!="no-pending-numeric-bonus"&&
            action.Eligibility!="full-magic-and-no-overflow"&&action.Eligibility!="life-echo-needed")throw new InvalidDataException("未知的意图资格 "+action.Eligibility);
        if(action.Bonus!=""&&action.Bonus!="execute_low_hp"&&action.Bonus!="low_hp_or_no_block")throw new InvalidDataException("未知意图优先条件 "+action.Bonus);
        var program=row["effects"]==null?new JArray(row.DeepClone()):IntentArray(row,"effects",32);
        if(program.Count==0)throw new InvalidDataException("意图缺少实际步骤 "+action.Id);
        action.Effects=program.Select((e,index)=>ReadInstruction(e,index+1)).ToArray();
        return action;
    }
    private static IntentInstruction ReadInstruction(JToken row,int position)
    {
        var kind=IntentKey(row,"handlerId");if(!Handlers.Contains(kind))throw new InvalidDataException("未知意图步骤 "+kind);
        var target=row["target"]??throw new InvalidDataException("意图未声明原目标。");
        var policy=IntentKey(target,"policy");
        if(!IntentTargets.TryGetValue(policy,out var context)||context.Scope!=(string?)target["scope"]||context.Mode!=(string?)target["mode"])
            throw new InvalidDataException("意图目标与原范围不一致 "+policy);
        if((kind=="heal.all"||kind=="block.all")&&context.Mode!="All"||
            (kind=="magic.recover"||kind=="numeric.prepare")&&policy!="self"||policy=="pvp.opponent")
            throw new InvalidDataException("该意图步骤不能作用到声明的范围 "+kind+"/"+policy);
        int hits=IntentNumber(row,"hitCount",1,1,32),layers=IntentNumber(row,"buffStacks",0,0,100000);
        var buff=(string?)row["buffId"]??"";
        if(kind=="buff.apply"&&(!Named(buff,220)||buff!=buff.Trim()||layers<=0))throw new InvalidDataException("状态步骤缺少原状态或层数。");
        if(kind=="numeric.prepare"&&layers<=0)throw new InvalidDataException("预备数值步骤缺少有效次数。");
        double Coefficient(string key)
        {
            var val=row[key];if(val==null)return 0;
            if(val.Type!=JTokenType.Integer&&val.Type!=JTokenType.Float)throw new InvalidDataException("意图数值格式错误 "+key);
            double result=(double)val;if(double.IsNaN(result)||double.IsInfinity(result)||result<0||result>100000)throw new InvalidDataException("意图数值越界 "+key);
            return result;
        }
        return new IntentInstruction{Kind=kind,Policy=policy,Buff=buff,Layers=layers,Hits=hits,Display=IntentNumber(row,"displayIndex",position,1,32),
            Flat=Coefficient("flatValue"),Attack=Coefficient("attackScale"),Armor=Coefficient("armorScale"),Magic=Coefficient("magicScale"),Speed=Coefficient("speedScale")};
    }
    private static string NativeIntentKey(JToken row,string field)
    {
        var key=row[field];string? id=key?.Type==JTokenType.String?(string?)key:null;
        if(!Named(id,220)||id!=id!.Trim())throw new InvalidDataException("缺少完整的原生表行身份 "+field);
        return id;
    }
    private DeclaredIntent? FindDeclaredAction(CompanionIntentProfile profile,string id)
    {
        if(!actionTables.TryGetValue(profile.Catalog,out var table))return null;
        if(table.Registration.Definition.Source.ToString()!=profile.Source.ToString()&&!knownIntentTables.TryGetValue((profile.Catalog,profile.Source.ToString()),out table))return null;
        if(table.Actions.TryGetValue(id,out var own))return own;
        var matches=actionTables.Values.Where(s=>s.Registration.Definition.Collection==table.Registration.Definition.Collection&&
            s.Registration.Definition.Source.Id.Provider.Equals(table.Registration.Definition.Source.Id.Provider)&&s.Actions.ContainsKey(id)).Take(2).ToArray();
        return matches.Length==1?matches[0].Actions[id]:null;
    }
}
