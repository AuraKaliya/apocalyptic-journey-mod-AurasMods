using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class SetIntentContext
    {
        internal string Type="";
        internal int Cost,Energy,Cooldown,EquippedTypes,Health,MaximumHealth,Shield;
        internal bool Damage,Heal,Block,DebuffedTarget,HolderConfirmed;
    }
    private sealed class SetIntentModifiers
    {
        public int Cost,Damage,Heal,Block,NegativeLayers,FirstLayers;
        public HashSet<string> Consume=new(StringComparer.Ordinal);
        internal void Numeric(SetIntentContext x,int value)
        {if(x.Damage)Damage=checked(Damage+value);if(x.Heal)Heal=checked(Heal+value);if(x.Block)Block=checked(Block+value);}
        internal int EffectValue(string kind,int value,bool negative,bool firstStatus)
        {
            int percent=kind.StartsWith("damage.",StringComparison.Ordinal)?Math.Min(50,Damage):
                kind.StartsWith("heal.",StringComparison.Ordinal)?Heal:kind.StartsWith("block.",StringComparison.Ordinal)?Block:0;
            if(kind=="buff.apply")return checked(value+(negative?NegativeLayers:0)+(firstStatus?FirstLayers:0));
            return percent==0?value:checked((int)Math.Round(Math.Max(0,value)*(100L+percent)/100d,MidpointRounding.AwayFromZero));
        }
    }

    // A candidate can be probed repeatedly during planning. Only the receipt for an executed original consumes the counters.
    private static SetIntentModifiers PlanSetEffects(WireUnit unit,SetIntentContext x)
    {
        var result=new SetIntentModifiers{Cost=x.Cost};
        bool attack=x.Type=="Attack",attackOrInterference=attack||x.Type=="Interference",support=x.Type=="Support"||x.Type=="Interference";
        foreach(var rule in unit.SetActions)
        {
            int count=Counter(unit,rule,"stacks"),armed=Counter(unit,rule,"armed");
            switch(rule.Trigger)
            {
                case SetTrigger.AttackPower when attack&&x.Damage:result.Damage+=rule.Amount;break;
                case SetTrigger.ConsecutiveAttacks when attack&&x.Damage:result.Damage+=count*rule.Amount;break;
                case SetTrigger.SpendExtraEnergy when attack&&x.Damage:
                    int extra=Math.Max(1,rule.Secondary);
                    if(x.Energy-result.Cost>=extra){result.Cost+=extra;result.Damage+=rule.Amount;}break;
                case SetTrigger.LongCooldown when x.Cooldown>=Math.Max(1,rule.Secondary):result.Numeric(x,rule.Amount);break;
                case SetTrigger.LowHealth when attackOrInterference&&x.Damage&&x.MaximumHealth>0&&
                    (long)x.Health*100/x.MaximumHealth<=Math.Max(1,rule.Secondary):result.Damage+=rule.Amount;break;
                case SetTrigger.HitPower when x.HolderConfirmed&&attackOrInterference&&x.Damage&&count>0:
                    result.Damage+=count*rule.Amount;result.Consume.Add(rule.Key+"/stacks");break;
                case SetTrigger.SpentEnergy:result.Numeric(x,(int)Math.Min(rule.Maximum,(long)result.Cost*rule.Amount));break;
                case SetTrigger.EquippedTypes:result.Numeric(x,(int)Math.Min(rule.Maximum,(long)x.EquippedTypes*rule.Amount));break;
                case SetTrigger.Recovery when x.Type=="Recovery"&&x.Heal:result.Heal+=rule.Amount;break;
                case SetTrigger.AfterRecovery when armed>0&&attackOrInterference&&x.Damage:
                    result.Damage+=rule.Amount;result.Consume.Add(rule.Key+"/armed");break;
                case SetTrigger.AfterWait when armed>0&&(x.Damage||x.Heal||x.Block):
                    result.Numeric(x,rule.Amount);result.Consume.Add(rule.Key+"/armed");break;
                case SetTrigger.ProtectOwner when x.HolderConfirmed&&count>0&&(x.Type=="Defense"||x.Type=="Recovery"):
                    if(x.Block)result.Block+=count*rule.Amount;if(x.Heal)result.Heal+=count*rule.Amount;
                    result.Consume.Add(rule.Key+"/stacks");break;
                case SetTrigger.WhenUnshielded when x.Shield>0&&x.Type=="Defense"&&x.Block:result.Block+=rule.Maximum;break;
                case SetTrigger.Interfere when x.Type=="Interference":result.NegativeLayers+=rule.Amount;break;
                case SetTrigger.DebuffedTarget when x.Damage&&x.DebuffedTarget:result.Damage+=rule.Amount;break;
                case SetTrigger.AlternateAttackAndSupport:
                    if(attack&&x.Damage&&Counter(unit,rule,"nextAttack")>0){result.Damage+=rule.Amount;result.Consume.Add(rule.Key+"/nextAttack");}
                    if(support&&Counter(unit,rule,"nextBuff")>0){result.FirstLayers+=Math.Max(1,rule.Secondary);result.Consume.Add(rule.Key+"/nextBuff");}
                    break;
            }
        }
        return result;
    }

    private static int Counter(WireUnit unit,SetIntentRule rule,string name)=>unit.SetCounters.TryGetValue(rule.Key+"/"+name,out var v)?v:0;
    private static void Count(WireUnit unit,SetIntentRule rule,string name,int value)
    {
        string id=rule.Key+"/"+name;if(value>0)unit.SetCounters[id]=value;else unit.SetCounters.Remove(id);
    }
    private static Aura.Core.Api.Companions.EquipmentSetStatus[] ReadSetStatuses(WireUnit u)
    {
        var result=new List<Aura.Core.Api.Companions.EquipmentSetStatus>();
        foreach(var rule in u.SetActions)
        {
            int value=0,maximum=0;
            switch(rule.Trigger)
            {
                case SetTrigger.ConsecutiveAttacks:case SetTrigger.HitPower:case SetTrigger.ProtectOwner:
                    value=Counter(u,rule,"stacks");maximum=Math.Max(1,rule.Maximum);break;
                case SetTrigger.AlternateTypes:value=Counter(u,rule,"progress");maximum=Math.Max(2,rule.Maximum);break;
                case SetTrigger.AfterRecovery:case SetTrigger.AfterWait:value=Counter(u,rule,"armed");maximum=1;break;
                case SetTrigger.WhenUnshielded:value=Math.Max(0,Counter(u,rule,"readyTurn")-u.SetTurn);maximum=Math.Max(1,rule.Secondary);break;
                case SetTrigger.AlternateAttackAndSupport:value=Counter(u,rule,"nextAttack")+2*Counter(u,rule,"nextBuff");maximum=3;break;
            }
            if(maximum!=0)result.Add(new Aura.Core.Api.Companions.EquipmentSetStatus(rule.Key,value,maximum));
        }
        return result.ToArray();
    }
    private static int SetWait(WireUnit unit)
    {
        int energy=0;
        foreach(var rule in unit.SetActions)
            if(rule.Trigger==SetTrigger.WaitRecovery)energy=checked(energy+rule.Amount);
            else if(rule.Trigger==SetTrigger.AfterWait)Count(unit,rule,"armed",1);
        return energy;
    }
    private static int SetExecuted(WireUnit unit,string type,IEnumerable<string> spend)
    {
        int energy=0;
        foreach(string key in spend)unit.SetCounters.Remove(key);
        int kind=Array.IndexOf(IntentTypeNames,type)+1;
        foreach(var rule in unit.SetActions)
        {
            switch(rule.Trigger)
            {
                case SetTrigger.ConsecutiveAttacks:
                    Count(unit,rule,"stacks",type=="Attack"?Math.Min(Math.Max(1,rule.Maximum),Counter(unit,rule,"stacks")+1):0);break;
                case SetTrigger.AlternateTypes:
                    int previous=Counter(unit,rule,"previous");Count(unit,rule,"previous",kind);
                    if(previous<=0||previous==kind)break;
                    int next=Counter(unit,rule,"progress")+1;
                    if(next>=Math.Max(2,rule.Maximum)){next=0;energy=checked(energy+Math.Max(1,rule.Amount));}
                    Count(unit,rule,"progress",next);break;
                case SetTrigger.AfterRecovery when type=="Recovery":Count(unit,rule,"armed",1);break;
                case SetTrigger.AlternateAttackAndSupport when type=="Attack":Count(unit,rule,"nextBuff",1);break;
                case SetTrigger.AlternateAttackAndSupport when type=="Support"||type=="Interference":Count(unit,rule,"nextAttack",1);break;
            }
        }
        return energy;
    }
    private static readonly string[] IntentTypeNames={"Attack","Defense","Support","Recovery","Interference"};
    private static bool SetHit(WireUnit unit,bool self,bool owner)
    {
        bool changed=false;
        foreach(var rule in unit.SetActions)
            if(rule.Trigger==SetTrigger.HitPower&&self||rule.Trigger==SetTrigger.ProtectOwner&&(self||owner))
            {
                int before=Counter(unit,rule,"stacks"),next=Math.Min(Math.Max(1,rule.Maximum),before+1);
                if(next!=before){Count(unit,rule,"stacks",next);changed=true;}
            }
        return changed;
    }
}
