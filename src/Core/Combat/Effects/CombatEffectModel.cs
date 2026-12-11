using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Registration;

namespace Aura.Core.Combat.Effects
{
    internal sealed class CombatHostUnit
    {
        internal readonly object Identity;
        internal readonly string Id,Name;
        internal readonly OwnerRef? Owner;
        internal readonly CombatTeam Team;
        internal readonly int Hp,Max,Shield;
        internal readonly bool Dead;
        internal readonly Dictionary<string,int> Buffs;
        internal CombatHostUnit(object identity,string id,string name,OwnerRef? owner,CombatTeam team,int hp,int max,int shield,bool dead,Dictionary<string,int> buffs)
        {Identity=identity;Id=id;Name=name;Owner=owner;Team=team;Hp=hp;Max=max;Shield=shield;Dead=dead;Buffs=buffs;}
        internal int Level(string id)=>Buffs.TryGetValue(id,out int count)?count:0;
    }
    internal interface ICombatEffectHost
    {
        IReadOnlyList<CombatHostUnit> Units();
        CombatDamageType? DamageType(string id);
        bool HasBuff(string id);
        void Execute(CombatEffectRequest request,CombatCapture capture);
    }
    internal sealed class BuffAttribution
    {
        private readonly List<BuffShare> parts=new List<BuffShare>();
        internal IReadOnlyList<BuffShare> Read()=>parts.ToArray();
        internal void Reconcile(int total,CombatSource? source=null,OperationId? operation=null)
        {
            total=Math.Max(0,total);int before=parts.Sum(s=>s.Stacks);
            if(total==before)return;
            if(total>before){parts.Add(new BuffShare(source,operation,total-before));return;}
            if(total==0){parts.Clear();return;}
            int removed=before-total;
            // Most native buffs expose a single aggregate. Keep only shares that must still
            // exist under every possible distribution of an unattributed reduction.
            if(parts.Count==1){var single=parts[0];parts[0]=new BuffShare(single.Source,single.Operation,total);return;}
            var known=parts.Where(p=>p.Source!=null&&p.Stacks>removed).Select(p=>new BuffShare(p.Source,p.Operation,p.Stacks-removed)).ToArray();
            parts.Clear();parts.AddRange(known);
            int unassigned=total-known.Sum(p=>p.Stacks);
            if(unassigned!=0)parts.Add(new BuffShare(null,null,unassigned));
        }
    }
    internal sealed class CombatCapture
    {
        internal readonly CombatSettlement Result;
        internal readonly CombatHostUnit Before;
        internal CombatHostUnit? NativeAfter;
        internal readonly RegistrationFrame Frame;
        internal readonly string[] Rules;
        internal bool Applying,Converted,Failed;
        internal bool IsProjection;
        internal bool DirectWrites;
        internal int LastBuffLevel;
        internal Func<OwnerStackReceipt?>? OwnerStack;
        internal OwnerStackReceipt? StackReceipt;
        private readonly ICombatEffectHost host;
        private readonly Action<string> log;
        internal CombatCapture(CombatSettlement result,CombatHostUnit before,RegistrationFrame frame,string[] rules,ICombatEffectHost host,Action<string> log)
        {Result=result;Before=before;Frame=frame;Rules=rules;this.host=host;this.log=log;LastBuffLevel=result.BuffBefore;}
        internal void Input(ref int amount,ref string type)
        {
            Result.ReceivedInput=amount;Result.Confirmed|=CombatEvidence.ReceivedInput;var window=new DamageWindow(Result.Source,Result.Target,amount,type);
            var changes=Frame.Transform(CombatEffectPoints.DamageInput,()=>window,(p,e)=>Diag.For(log, "combat.input-rejected")?.Write(("provider", p), ("reason", e.Message)));
            if(changes.IsSuccess)foreach(var edit in changes.Value)
            {
                if(edit==null||edit.Amount<0||(edit.Type!=null&&(edit.Type=="Heal"||host.DamageType(edit.Type)==null)))continue;
                amount=edit.Amount??amount;type=edit.Type??type;
            }
            Result.HitInput=amount;Result.ActualType=type;
        }
        internal void Application(ref int amount,int filtered,bool converts)
        {
            Result.Filtered=filtered;var window=new DamageWindow(Result.Source,Result.Target,amount,Result.ActualType);
            var changes=Frame.Transform(CombatEffectPoints.DamageApplication,()=>window,(p,e)=>Diag.For(log, "combat.application-rejected")?.Write(("provider", p), ("reason", e.Message)));
            if(changes.IsSuccess)foreach(var edit in changes.Value)
            {if(edit!=null&&edit.Amount>=0&&edit.Type==null)amount=edit.Amount.Value;}
            Applying=true;Converted=converts;Result.Applied=amount;Result.HitConfirmed=true;Result.Confirmed|=CombatEvidence.Filtered|CombatEvidence.Application;
        }
        internal void HealAmount(int amount){Applying=true;Result.Applied=amount;Result.Confirmed|=CombatEvidence.Application;}
        internal void Direct(CombatField field,int before,int after,int intended)
        {
            DirectWrites=true;
            if(field==CombatField.Shield)Result.Confirmed|=CombatEvidence.ShieldWrite;
            if(field==CombatField.Health)Result.Confirmed|=CombatEvidence.HealthWrite;
            if(field==CombatField.Shield)
            {
                if(Applying&&Result.Kind==CombatEffectKind.Damage&&!Converted&&after<before)Result.ShieldAbsorbed+=before-after;
                else if(after>before)Result.ShieldGained+=after-before;
            }
            else if(field==CombatField.Health)
            {
                if(Applying&&Result.Kind==CombatEffectKind.Damage&&!Converted&&after<before)
                {
                    Result.HealthLost+=Math.Max(0,Math.Max(0,before)-Math.Max(0,after));
                    Result.Overkill+=Math.Max(0,-after)-Math.Max(0,-before);
                }
                if((Converted||Result.Kind==CombatEffectKind.Heal||Result.Kind==CombatEffectKind.Resurrected)&&after>before)Result.EffectiveHeal+=after-before;
                if((Converted||Result.Kind==CombatEffectKind.Heal)&&intended>after)Result.Overheal+=intended-after;
            }
        }
        internal void End(CombatHostUnit after)
        {
            Result.HealthAfter=after.Hp;Result.MaxHealthAfter=after.Max;Result.ShieldAfter=after.Shield;
            if(Result.Kind==CombatEffectKind.AddBuff||Result.Kind==CombatEffectKind.RemoveBuff)Result.BuffAfter=after.Level(Result.ActualType);
            if(Failed){Result.Outcome=CombatOutcome.Uncertain;return;}
            if(Result.Kind==CombatEffectKind.Damage)
            {
                if(Applying&&!Converted&&Result.Applied.HasValue)
                    Result.Limited=Math.Max(0,Result.Applied.Value-Result.ShieldAbsorbed-Result.HealthLost-Result.Overkill);
                Result.Outcome=Converted?CombatOutcome.ReviveHeal:Applying?CombatOutcome.Applied:
                    Result.Filtered<=0?CombatOutcome.Immune:Result.Evidence=="resisted"?CombatOutcome.Resisted:CombatOutcome.Unapplied;
            }
            else if(Result.Kind==CombatEffectKind.Resurrected)
            {Result.Outcome=Before.Dead&&!after.Dead?CombatOutcome.Applied:CombatOutcome.Unapplied;if(Result.Outcome==CombatOutcome.Applied)Result.FinalDefeat=false;}
            else Result.Outcome=Result.Kind==CombatEffectKind.Heal&&!Applying?CombatOutcome.Unapplied:CombatOutcome.Applied;
            if(Result.Evidence.Length==0)Result.Evidence=Applying?"native application and direct target setters":
                Result.Kind==CombatEffectKind.AddBuff||Result.Kind==CombatEffectKind.RemoveBuff?"native aggregate levels before and after":
                "native entry and observed target state";
        }
    }
}
