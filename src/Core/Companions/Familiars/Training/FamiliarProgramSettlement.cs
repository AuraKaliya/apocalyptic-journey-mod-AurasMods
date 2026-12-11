using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Newtonsoft.Json.Linq;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class ProgramEffect
    {
        internal ProgramRule Rule=null!;
        internal string Trait="",Id="";
        internal int Amount;
        internal string[] Statuses=Array.Empty<string>(),Versions=Array.Empty<string>();
    }
    private sealed class ProgramOpportunity
    {
        internal FamiliarFight Fight=null!;
        internal OriginalFamiliar Owner=null!;
        internal StatusManager Body=null!;
        internal object Father=null!,Epoch=null!;
        internal Selection Choice=null!;
        internal string Id="",Room="",TargetStamp="";
        internal long Members,Round;
        internal StatusManager? Target;
        internal readonly List<ProgramEffect> Effects=new();
        internal readonly HashSet<string> Terminals=new(StringComparer.Ordinal);
    }
    private readonly List<ProgramOpportunity> programWork=new();
    private bool runningPrograms;
    private void CaptureProgramRound(ScopeRef scope,StatusManager body,long round,string turn)
    {
        if(!familiarFights.TryGetValue(scope,out var fight)||!frozenPrograms.TryGetValue(scope,out var rules)||!CurrentBattle(fight))return;
        var selected=rules.Where(r=>r.Spec.Program==FamiliarStatusProgram.OwnerRoundCountsEnemyDebuffs).ToArray();
        if(selected.Length==0)return;
        var enemies=OpposingBodies(scope,fight.Original);
        string original=FamiliarTrainingStore.Key("original-player-round",turn,body.InstanceId,round);
        var snapshot=new List<string[]>();
        foreach(var enemy in enemies)
        {
            var statuses=enemy.Body.GetBuffs();
            if(!NativeCompanions.IsRoleWriter(enemy.Body)||statuses==null||statuses.Any(b=>b?.buffConfig==null||!ReferenceEquals(b.buffConfig.status,enemy.Body)))
            {
                Diag.For(log, "familiar.status-program")?.Write(
                    ("original", original), ("owner", body.InstanceId), ("round", round),
                    ("enemy", enemy.Body.InstanceId), ("result", "OriginalEnemyStatusesUnavailable"));
                return;
            }
            snapshot.Add(statuses.Where(b=>b.buffConfig.Level>0&&OriginalNegative(b.buffConfig)&&!benefits.ContainsBattleField(b.buffConfig.BuffId))
                .Select(b=>b.buffConfig.BuffId).Distinct(StringComparer.Ordinal).ToArray());
        }
        foreach(var rule in selected)
        {
            var ignore=new HashSet<string>(rule.Spec.ExcludedStatuses,StringComparer.Ordinal);
            var counts=new Dictionary<string,int>{{rule.Release,snapshot.Sum(row=>row.Count(id=>!ignore.Contains(id)))}};
            QueueProgram(fight,body,original,round,new[]{rule},null,"",counts);
        }
    }
    private void AdmitProc(ScopeRef scope,ProcEvent message)
    {
        if(acceptedProcs.ContainsKey((scope,message.Id)))return;
        if(!familiarFights.TryGetValue(scope,out var fight)||!CurrentBattle(fight)||!frozenPrograms.TryGetValue(scope,out var rules)||
            !fight.Original.statuses.TryGetValue(message.Member,out var body)||OriginalProcCaster(scope,body)!=message.Caster)return;
        StatusManager? target=null;
        if(message.Target.Length!=0&&fight.Original.statuses.TryGetValue(message.Target,out var enemy)&&controllers.FamiliarHitTarget(scope,enemy)==message.TargetStamp&&
            NativeCompanions.IsRoleWriter(enemy)&&OpposingBodies(scope,fight.Original).Any(u=>ReferenceEquals(u.Body,enemy)))target=enemy;
        var applicable=rules.Where(r=>r.Release==message.Release&&r.Spec.Program!=FamiliarStatusProgram.OwnerRoundCountsEnemyDebuffs&&r.Spec.OriginalBlessing==message.Blessing).ToArray();
        QueueProgram(fight,body,message.Id,0,applicable,target,message.TargetStamp,null,message.Trait,message.Entry);
        usedNativeProc[(scope,ProcBranchSeries(message),message.Sequence)]=message.Id;
        acceptedProcs[(scope,message.Id)]=FamiliarTrainingStore.Key(message);
    }
    private void QueueProgram(FamiliarFight fight,StatusManager body,string original,long round,ProgramRule[] applicable,StatusManager? target,
        string targetStamp,IReadOnlyDictionary<string,int>? counts,string? originalTrait=null,int originalIndex=-1)
    {
        var owner=fight.Party.SingleOrDefault(o=>o.Member==body.InstanceId);
        var choice=owner==null?null:StatusChoice(fight,owner);
        if(owner==null||choice?.Training==null||owner.Body!=null&&!ReferenceEquals(owner.Body,body)||body.fatherObject==null)return;
        owner.Body??=body;
        var m=network.CurrentMembership;
        var work=new ProgramOpportunity{Fight=fight,Owner=owner,Body=body,Father=body.fatherObject,Choice=choice,Id=original,Epoch=fight.Original.TempVarsMap,
            Room=m.RoomId,Members=m.Generation,Round=round,Target=target,TargetStamp=targetStamp};
        foreach(var rule in applicable)
        {
            if(!choice.Training.TryGetValue(rule.Spec.Plan,out var signed)||!sourceHistory.TryGetValue(signed,out var table))continue;
            foreach(var trait in table.Traits.Values)
            for(int i=0;i<trait.Effects.Count;i++)
            {
                var effect=trait.Effects[i];
                if((string?)effect["kind"]!=rule.Spec.EffectKind||originalTrait!=null&&(trait.Id!=originalTrait||i!=originalIndex))continue;
                int amount=Math.Max(1,(int?)effect["amount"]??1);
                if(counts!=null)amount=(int)Math.Min(int.MaxValue,(long)amount*counts[rule.Release]);
                var statuses=rule.Spec.Program==FamiliarStatusProgram.OriginalBlessingAddsEnemyBundle?
                    ((string?)effect["parameters"]?["buffs"]??"").Split(',').Select(k=>k.Trim()).Where(Key).Distinct(StringComparer.Ordinal).ToArray():
                    new[]{(string?)effect["value"]??""};
                if(statuses.Length is <1 or >64||statuses.Any(id=>!Key(id)))continue;
                var version=statuses.Select(id=>{try{return benefits.OpeningBuffVersion(id);}catch{return "";}}).ToArray();
                work.Effects.Add(new ProgramEffect{Rule=rule,Trait=trait.Id,Id=FamiliarTrainingStore.Key("original-familiar-effect",fight.Scope.InstanceId,
                    choice.Operation,original,rule.Release,trait.Id,i),Amount=amount,Statuses=statuses,Versions=version});
            }
        }
        if(work.Effects.Count>0)programWork.Add(work);
    }
    private void EndProgram(ProgramOpportunity w,string outcome)
    {
        programWork.Remove(w);Diag.For(log, "familiar.status-program")?.Write(
            ("original", w.Id), ("owner", w.Owner.Member), ("round", w.Round),
            ("result", outcome));
    }
    private void PumpPrograms()
    {
        if(runningPrograms)return;runningPrograms=true;
        try
        {
            SendProcs();
            foreach(var w in programWork.ToArray())
                try{SettleProgram(w);}catch(Exception e){Report(w.Owner.Member,"status program "+w.Id+" "+e.GetBaseException().Message);}
        }
        finally{runningPrograms=false;}
    }
    private void SettleProgram(ProgramOpportunity w)
    {
        var m=network.CurrentMembership;var f=w.Fight;var scope=f.Scope;
        if(!CurrentBattle(f)||FightUI.IsReset||!ReferenceEquals(w.Epoch,f.Original.TempVarsMap)||w.Room!=m.RoomId||w.Members!=m.Generation||
            !f.Original.statuses.TryGetValue(w.Owner.Member,out var currentBody)||!ReferenceEquals(w.Body,currentBody)||!ReferenceEquals(w.Father,currentBody.fatherObject)||
            w.Body.CurHp<=0||w.Round>0&&benefits.ObservedPlayerRound(scope,w.Owner.Member)!=w.Round)
        {EndProgram(w,"OriginalWindowEnded");return;}
        foreach(var run in w.Effects)
        {
            if(w.Terminals.Contains(run.Id))continue;
            var spec=run.Rule.Spec;
            var evidence=OriginalTrainingLoadout(f,w.Owner,w.Choice,spec.Plan,w.Choice.Training![spec.Plan]);if(evidence==null)continue;
            if(evidence.Final!=run.Trait&&!evidence.Growth.Contains(run.Trait,StringComparer.Ordinal)||run.Amount==0)
            {w.Terminals.Add(run.Id);continue;}
            if(spec.Program!=FamiliarStatusProgram.OriginalBlessingAddsEnemyBundle)
            {
                string id=run.Statuses[0],v=run.Versions[0];
                if(v==""||benefits.OpeningBuffVersion(id)!=v){w.Terminals.Add(run.Id);Report(w.Owner.Member,"original buff source unavailable "+id);continue;}
                var receiver=benefits.CaptureBenefitBody(scope,w.Owner.Member,spec.Plan);
                if(receiver==null||!ReferenceEquals(receiver.Body,w.Body)||!benefits.DeliverStatus(receiver,id,run.Amount,run.Id,v))continue;
                w.Terminals.Add(run.Id);
                Diag.For(log, "familiar.owner-status-authorized")?.Write(
                    ("original", w.Id), ("item", run.Id), ("owner", w.Owner.Member),
                    ("status", id), ("amount", run.Amount));
                continue;
            }
            w.Terminals.Add(run.Id);
            for(int i=0;i<run.Statuses.Length;i++)
            {
                string id=run.Statuses[i],version=run.Versions[i];var target=w.Target;
                if(target==null||target.CurHp<=0||!f.Original.statuses.TryGetValue(target.InstanceId,out var now)||!ReferenceEquals(now,target)||
                    controllers.FamiliarHitTarget(scope,target)!=w.TargetStamp||!NativeCompanions.IsRoleWriter(target)||
                    !OpposingBodies(scope,f.Original).Any(item=>ReferenceEquals(item.Body,target))||version==""||!benefits.OpeningBuffMatches(target,id,version))
                {Report(w.Owner.Member,"original enemy or status unavailable "+run.Id+" "+id);continue;}
                int before=target.GetBuff(id)?.buffConfig.Level??0;string outcome="NeedsReconciliation";
                try{if(target.AddBuff(id,run.Amount)!=null)outcome="Applied";}
                catch(Exception error){Report(w.Owner.Member,"original enemy status "+run.Id+" "+error.GetBaseException().Message);}
                finally{Diag.For(log, "familiar.original-enemy-status")?.Write(
                    ("original", w.Id), ("item", run.Id), ("part", i),
                    ("target", target.InstanceId), ("birth", w.TargetStamp), ("status", id),
                    ("before", before), ("actual", (target.GetBuff(id)?.buffConfig.Level??0)), ("result", outcome));}
            }
        }
        if(w.Terminals.Count==w.Effects.Count)EndProgram(w,"Settled");
    }
}
