using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class AttackBatch
    {
        internal FamiliarFight Fight=null!;
        internal AttackFact Fact=null!;
        internal OriginalFamiliar Owner=null!;
        internal StatusManager Source=null!;
        internal object Father=null!,Epoch=null!;
        internal LocalAttack? Local;
        internal AttackRule[] Rules=Array.Empty<AttackRule>();
        internal readonly Dictionary<string,StatusManager> Targets=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Settled=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,AttackDelivery> Delivery=new(StringComparer.Ordinal);
        internal bool Done=>Rules.All(r=>Settled.Contains(r.Spec.Plan));
    }
    private sealed class SettlementCounter { internal long Last,Count; }
    private sealed class AttackDelivery
    {
        internal IEnumerator<(AttackTarget? Target,AttackRule Rule,string Trait,string Order,int Amount)> Next=null!;
        internal string Waiting="",Reading="";
        internal int Health=-1;
    }
    private readonly Dictionary<(ScopeRef Scope,string Member,long Sequence),AttackBatch> attackBatches=new();
    private readonly Dictionary<(ScopeRef Scope,string Member,string Plan),SettlementCounter> attackProgress=new();
    private bool resolvingAttack;

    private void RecordAttack(ScopeRef scope,AttackFact fact,LocalAttack? local)
    {
        var key=(scope,fact.Player,fact.Seq);
        if(attackBatches.ContainsKey(key)||!attackSources.TryGetValue(scope,out var rules)||!familiarFights.TryGetValue(scope,out var fight)||
            !CurrentBattle(fight)||!fight.Original.statuses.TryGetValue(fact.Player,out var source)||AttackActor(scope,source)!=fact.Source)return;
        var owner=fight.Party.SingleOrDefault(o=>o.Member==fact.Player);
        if(owner==null)return;
        var batch=new AttackBatch{Fact=fact,Fight=fight,Owner=owner,Source=source,Father=source.fatherObject,Epoch=fight.Original.TempVarsMap,Local=local,Rules=rules};
        foreach(var t in fact.Targets)
        {
            if(fight.Original.statuses.TryGetValue(t.Instance,out var enemy)&&NativeCompanions.IsRoleWriter(enemy)&&
                controllers.FamiliarHitTarget(scope,enemy)==t.Birth&&enemy.fatherObject is Enemy)
                batch.Targets.Add(t.Primary,enemy);
        }
        attackBatches.Add(key,batch);
    }
    private bool OriginalAttacker(AttackBatch b)
    {
        var room=network.CurrentMembership;var f=b.Fight;
        return CurrentBattle(f)&&!FightUI.IsReset&&ReferenceEquals(b.Epoch,f.Original.TempVarsMap)&&room.RoomId==b.Fact.Room&&room.Generation==b.Fact.Members&&
            f.Original.statuses.TryGetValue(b.Fact.Player,out var currentBody)&&ReferenceEquals(currentBody,b.Source)&&ReferenceEquals(b.Father,b.Source.fatherObject)&&
            AttackActor(f.Scope,b.Source)==b.Fact.Source&&(b.Local==null||CurrentAttack(b.Local));
    }
    private void PumpAttacks()
    {
        if(resolvingAttack)return;resolvingAttack=true;
        try
        {
            SendAttacks();SubmitAttackHealth();
            foreach(var batch in attackBatches.Values.Where(b=>!b.Done).OrderBy(b=>b.Fact.Seq).ToArray())
                foreach(var group in batch.Rules.GroupBy(r=>r.Spec.Plan))
                {
                    if(batch.Settled.Contains(group.Key))continue;
                    try{CountOriginalAttack(batch,group.Key,group.ToArray());}
                    catch(Exception error){Report(batch.Fact.Player,"original attack "+batch.Fact.Id+" "+group.Key+" "+error.GetBaseException().Message);}
                }
        }
        finally{resolvingAttack=false;}
    }
    private void CountOriginalAttack(AttackBatch batch,string plan,AttackRule[] rules)
    {
        var f=batch.Fight;var fact=batch.Fact;
        var key=(f.Scope,fact.Player,plan);
        if(!attackProgress.TryGetValue(key,out var counter))attackProgress.Add(key,counter=new SettlementCounter());
        if(fact.Seq!=counter.Last+1)return;
        if(batch.Delivery.TryGetValue(plan,out var pending))
        {
            AdvanceDelivery(batch,plan,pending,counter);
            return;
        }
        if(!OriginalAttacker(batch))
        {
            counter.Last=fact.Seq;batch.Settled.Add(plan);
            Diag.For(log, "familiar.attack-unavailable")?.Write(
                ("original", fact.Id), ("member", fact.Player), ("sequence", fact.Seq),
                ("result", "OriginalBodyEnded"));return;
        }
        var choice=StatusChoice(f,batch.Owner);if(choice?.Training==null)return;
        if(!choice.Training.TryGetValue(plan,out var digest))
        {counter.Last=fact.Seq;batch.Settled.Add(plan);return;}
        var load=OriginalTrainingLoadout(f,batch.Owner,choice,plan,digest);
        if(load==null||!sourceHistory.TryGetValue(digest,out var table))return;
        var effects=new List<(AttackRule Rule,string Trait,int Index,JToken Row)>();
        foreach(string trait in load.Growth.Concat(new[]{load.Final}).Where(id=>!string.IsNullOrEmpty(id)).Distinct(StringComparer.Ordinal))
        {
            if(!table.Traits.TryGetValue(trait,out var declaration))continue;
            for(int index=0;index<declaration.Effects.Count;index++)
            {
                var row=declaration.Effects[index];
                var rule=rules.FirstOrDefault(r=>r.Spec.EffectKind==(string?)row["kind"]);
                if(rule!=null)effects.Add((rule,trait,index,row));
            }
        }
        long before=counter.Count,extra=effects.Where(e=>e.Rule.Spec.Program==FamiliarAttackProgram.AdditionalSettlements)
            .Sum(e=>(long)Math.Max(0,(int?)e.Row["amount"]??0));
        long after=checked(before+1+extra);
        var delivery=new AttackDelivery();
        delivery.Next=AttackSteps(batch,choice,load,effects,before,after,delivery).GetEnumerator();
        counter.Count=after;batch.Delivery.Add(plan,delivery);
        Diag.For(log, "familiar.attack-settlements")?.Write(
            ("original", fact.Id), ("player", fact.Player), ("plan", plan),
            ("sequence", fact.Seq), ("before", before), ("after", after),
            ("health", fact.Health));
        AdvanceDelivery(batch,plan,delivery,counter);
    }
    private static IEnumerable<(AttackTarget? Target,AttackRule Rule,string Trait,string Order,int Amount)> AttackSteps(AttackBatch batch,
        Selection choice,TrainingLoadout load,List<(AttackRule Rule,string Trait,int Index,JToken Row)> effects,long before,long after,AttackDelivery job)
    {
        var fact=batch.Fact;
        foreach(var e in effects.OrderBy(e=>e.Rule.Spec.Program))
        {
            long times;int amount;
            if(e.Rule.Spec.Program==FamiliarAttackProgram.AdditionalSettlements)
            {
                times=Math.Max(0,(int?)e.Row["amount"]??0);amount=e.Rule.Spec.PerSettlement;
            }
            else
            {
                int threshold=(int?)e.Row["parameters"]?["threshold"]??5;if(threshold<=0)continue;
                times=after/threshold-before/threshold;
                if(times==0)continue;
                job.Health=-1;
                yield return (null,e.Rule,e.Trait,FamiliarTrainingStore.Key("attack-owner-health",choice.Operation,load.Identity(),fact.Id,e.Rule.Signature,e.Trait,e.Index),0);
                if(job.Health<0)continue;
                int minimum=Math.Max(0,(int?)e.Row["parameters"]?["minimum"]??1),percent=Math.Max(1,(int?)e.Row["amount"]??1);
                amount=(int)Math.Min(int.MaxValue,Math.Max(minimum,(long)job.Health*percent/100));
            }
            for(long i=0;i<times;i++)
                foreach(var target in fact.Targets)
                {
                    string order=FamiliarTrainingStore.Key("original-attack-result",choice.Operation,load.Identity(),fact.Id,e.Rule.Signature,e.Trait,e.Index,i,target.Primary);
                    yield return (target,e.Rule,e.Trait,order,amount);
                }
        }
    }
    private void AdvanceDelivery(AttackBatch batch,string plan,AttackDelivery job,SettlementCounter counter)
    {
        if(job.Waiting!=""&&remoteEchoes.TryGetValue(job.Waiting,out var prior)&&!prior.Terminal)return;
        job.Waiting="";
        if(job.Reading!="")
        {
            if(!attackHealthRequests.TryGetValue((batch.Fight.Scope,job.Reading),out var query))return;
            if(!query.Settled&&OriginalAttacker(batch)&&RuntimeClock.Elapsed<query.Until)return;
            job.Health=query.Settled?query.Health:-1;
            Diag.For(log, "familiar.original-attack-health")?.Write(("original", batch.Fact.Id), ("order", job.Reading), ("value", job.Health));
            attackHealthRequests.Remove((batch.Fight.Scope,job.Reading));job.Reading="";network.ProjectionsChanged();
        }
        int quota=0;
        for(;quota<32&&OriginalAttacker(batch);quota++)
        {
            if(!job.Next.MoveNext())break;
            var step=job.Next.Current;
            if(step.Target==null)
            {
                if(batch.Local!=null){job.Health=CurrentAttack(batch.Local)?Math.Max(0,batch.Local.Caster.CurHp):-1;continue;}
                job.Reading=step.Order;PrepareAttackRead(batch,step.Order);return;
            }
            try{DealAttackStep(batch,step.Target,step.Rule,step.Trait,step.Order,step.Amount);}
            catch(Exception e){Report(batch.Fact.Player,"original attack step "+step.Order+" "+e.GetBaseException().Message);}
            if(remoteEchoes.ContainsKey(step.Order)){job.Waiting=step.Order;return;}
        }
        if(quota==32)return;
        job.Next.Dispose();batch.Delivery.Remove(plan);batch.Settled.Add(plan);counter.Last=batch.Fact.Seq;
    }
    private bool AttackTargetOpen(AttackBatch b,AttackTarget t,StatusManager target)=>
        OriginalAttacker(b)&&b.Source.CurHp>0&&target.CurHp>0&&NativeCompanions.IsRoleWriter(target)&&
        b.Fight.Original.statuses.TryGetValue(t.Instance,out var original)&&ReferenceEquals(original,target)&&
        controllers.FamiliarHitTarget(b.Fight.Scope,target)==t.Birth&&OpposingAttackTarget(b.Fight.Scope,target);
    private bool OpposingAttackTarget(ScopeRef scope,StatusManager body)
    {
        var state=battleEffects.Bind(host).GetCombatSnapshot(scope);
        return state.IsSuccess&&state.Value.Units.Any(u=>u.InstanceId==body.InstanceId&&!u.Dead&&
            controllers.RecordTargetSide(u.Unit,u.Team)==Api.Combat.Effects.CombatTeam.Enemies);
    }
    private void DealAttackStep(AttackBatch b,AttackTarget t,AttackRule rule,string trait,string order,int amount)
    {
        if(amount<=0)return;
        if(!b.Targets.TryGetValue(t.Primary,out var enemy)||!AttackTargetOpen(b,t,enemy))
        {Diag.For(log, "familiar.attack-unavailable")?.Write(
            ("order", order), ("original", b.Fact.Id), ("target", t.Instance),
            ("reason", "OriginalTargetEnded"));return;}
        if(b.Local==null)
        {
            var e=b.Fact;var permit=new EchoPermit{Id=order,Primary=t.Primary,Member=e.Player,Enemy=t.Instance,Birth=t.Birth,Room=e.Room,Members=e.Members,
                Type=rule.Spec.DamageType,Trait=trait,Requested=amount};
            remoteEchoes.Add(order,new EchoOrder{Permit=permit,Scope=b.Fight.Scope,Source=b.Source,Enemy=enemy,Valid=()=>AttackTargetOpen(b,t,enemy),
                Parent=e.Id,Step=rule.Spec.EffectKind});
            network.ProjectionsChanged();return;
        }
        var script=b.Local.Mirror;var targets=script.Object;var status=script.status;var previous=script.Target;
        int life=enemy.CurHp,shield=enemy.Defend;
        generatedEchoDepth++;
        try
        {
            script.Object=new List<IStatusManager>{enemy};script.Target=enemy;script.status=null;
            script.Damage(amount.ToString(CultureInfo.InvariantCulture),rule.Spec.DamageType);
        }
        finally
        {
            generatedEchoDepth--;script.Object=targets;script.status=status;script.Target=previous;
            Diag.For(log, "familiar.attack-step")?.Write(
                ("order", order), ("original", b.Fact.Id), ("target", t.Instance),
                ("amount", amount), ("healthBefore", life), ("healthAfter", enemy.CurHp),
                ("shieldBefore", shield), ("shieldAfter", enemy.Defend));
        }
    }
}
