using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Effects;
using Newtonsoft.Json;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class HitLevel {public int Level;public string Source="";}
    private sealed class HitOpportunity
    {
        internal FamiliarFight Fight=null!;
        internal OriginalFamiliar Owner=null!;
        internal StatusManager Source=null!,Enemy=null!;
        internal CombatSettlement Fact=null!;
        internal Selection Selected=null!;
        internal string Nonce="",Plan="",Rules="",TargetStamp="";
        internal long Round;
        internal HitRule[] Bindings=Array.Empty<HitRule>();
        internal Dictionary<string,HitLevel> Levels=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,string> StatusSources=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<CombatSettlement,List<HitOpportunity>> hitsBefore=new();
    private readonly List<HitOpportunity> awaitingHitLoadouts=new();
    private readonly HashSet<(ScopeRef Battle,string Identity)> firstRoundHits=new();
    private int generatedEchoDepth;
    private IDisposable? echoProjection;
    private FamiliarHitNative? hitNative;
    private void AttachFamiliarHits()
    {
        controllers.FamiliarHitTargets=()=>hitRules.Count!=0||programRules.Count!=0||attackRules.Count!=0;
        battleEffects.RecordInput+=ObserveFamiliarHit;battleEffects.RecordOutcome+=CompleteFamiliarHit;
        scopes.Released+=ClearHitScope;network.Ticked+=TickFamiliarHits;
        echoProjection=network.RegisterMemberProjection("Companions.FamiliarHit.v1",ProjectEcho,ReceiveEcho);
        hitNative=new FamiliarHitNative(this);
    }
    private void DetachFamiliarHits()
    {
        battleEffects.RecordInput-=ObserveFamiliarHit;battleEffects.RecordOutcome-=CompleteFamiliarHit;
        scopes.Released-=ClearHitScope;network.Ticked-=TickFamiliarHits;controllers.FamiliarHitTargets=null;
        hitNative?.Dispose();echoProjection?.Dispose();hitsBefore.Clear();awaitingHitLoadouts.Clear();firstRoundHits.Clear();
        hitRules.Clear();sentPrimary.Clear();routedHits.Clear();remoteEchoes.Clear();receivedEchoes.Clear();
    }
    private void ClearHitScope(ScopeRef scope)
    {
        foreach(var f in hitsBefore.Keys.Where(f=>f.Target.Battle.Equals(scope)).ToArray())hitsBefore.Remove(f);
        awaitingHitLoadouts.RemoveAll(o=>o.Fight.Scope.Equals(scope));firstRoundHits.RemoveWhere(k=>k.Battle.Equals(scope));
        ClearHitDeliveries(scope);
    }
    private void ObserveFamiliarHit(CombatSettlement original,CombatTeam team,CombatHostUnit target)
    {
        try
        {
            var source=original.Source.Executor;var scope=original.Target.Battle;
            if(FamiliarHitNative.Active is RemoteHit remote&&remote.Order.Length!=0)
            {
                if(remote.OriginalFact==null&&original.Kind==CombatEffectKind.Damage&&source?.InstanceId==remote.Source.InstanceId&&
                    ReferenceEquals(remote.Enemy,target.Identity)&&original.Source.DefinitionId==remote.Definition)remote.OriginalFact=original;
                return;
            }
            if(hitRules.Count==0||generatedEchoDepth>0||Witch.UI.Window.FightUI.IsReset||original.Kind!=CombatEffectKind.Damage||
                !scopes.IsAuthority||team!=CombatTeam.Players||source==null||target.Dead||target.Identity is not StatusManager enemy||
                enemy.fatherObject is not Enemy||!familiarFights.TryGetValue(scope,out var battle)||!CurrentBattle(battle)||
                !battle.Original.statuses.TryGetValue(source.InstanceId,out var attacker)||attacker.fatherObject is not (FightPlayer or OtherPlayer)||
                controllers.RecordTargetSide(original.Target,CombatTeam.Enemies)!=CombatTeam.Enemies)return;
            var owner=battle.Party.SingleOrDefault(o=>o.Member==source.InstanceId);
            if(owner==null||owner.Body!=null&&!ReferenceEquals(owner.Body,attacker))return;
            owner.Body??=attacker;
            var choice=Stored(battle.Save,owner.Member);
            if(choice==null&&battle.Save.roleTable.TryGetValue(owner.Member,out var role)&&role!=null)choice=OpeningCandidate(battle.Save,role,battle.Original);
            if(choice?.Training==null||choice.Operation!=owner.Choice||choice.Partner!=owner.Partner)return;
            var transfer=FamiliarHitNative.Active;
            bool local=attacker.fatherObject is FightPlayer&&attacker.InstanceId==host.LocalPlayer.Id;
            if(!local&&(transfer==null||!ReferenceEquals(transfer.Source,attacker)||!ReferenceEquals(transfer.Enemy,enemy)||
                transfer.Definition!=original.Source.DefinitionId||!transfer.Scope.Equals(scope)||transfer.OriginalUsed))return;
            if(!local)transfer!.OriginalUsed=true;
            var levels=local?ReadHitLevels(attacker):transfer!.Levels;
            var offers=new List<HitOpportunity>();
            foreach(var group in hitRules.Values.GroupBy(r=>r.Spec.Plan))
            {
                if(!choice.Training.TryGetValue(group.Key,out var digest)||!sourceHistory.TryGetValue(digest,out var catalog))continue;
                var offer=new HitOpportunity{Fight=battle,Owner=owner,Source=attacker,Enemy=enemy,Fact=original,Selected=choice,
                    Nonce=local?"":transfer!.Id,Plan=group.Key,Rules=digest,Bindings=group.ToArray(),Levels=levels,
                    Round=local?benefits.ObservedPlayerRound(scope,owner.Member):transfer!.Round,
                    TargetStamp=local?"":transfer!.TargetProven?transfer.Target:""};
                foreach(var rule in offer.Bindings.Where(r=>r.Spec.Benefit==FamiliarHitBenefit.FirstHitAddsStatus))
                    foreach(string id in catalog.Traits.Values.SelectMany(t=>t.Effects).Where(e=>(string?)e["kind"]==rule.Spec.EffectKind)
                        .Select(e=>(string?)e["value"]??"").Where(Key).Distinct(StringComparer.Ordinal))
                        try{offer.StatusSources[id]=benefits.OpeningBuffVersion(id);}catch(Exception e){Report(owner.Member,"hit-status "+id+" "+e.GetBaseException().Message);}
                offers.Add(offer);
            }
            if(offers.Count!=0)hitsBefore[original]=offers;
        }
        catch(Exception ex){Diag.For(log, "familiar.hit-observation-unavailable")?.Write(("step", original.Step.Value), ("reason", ex.GetBaseException()));}
    }
    private void CompleteFamiliarHit(CombatSettlement fact,CombatHostUnit target)
    {
        try
        {
            if(FamiliarHitNative.Active is RemoteHit echo&&echo.Order.Length!=0&&!echo.OriginalUsed&&ReferenceEquals(echo.OriginalFact,fact))
            {
                echo.OriginalUsed=true;FinishRemoteEcho(echo.Order,fact);
            }
            if(!hitsBefore.TryGetValue(fact,out var initial))return;
            hitsBefore.Remove(fact);
            if(fact.Outcome!=CombatOutcome.Applied||!fact.HitConfirmed||fact.HealthLost==0&&fact.ShieldAbsorbed==0)return;
            awaitingHitLoadouts.AddRange(initial);ApplyAvailableHitOrders();
        }
        catch(Exception e){Diag.For(log, "familiar.hit-result-unavailable")?.Write(("step", fact.Step.Value), ("reason", e.GetBaseException()));}
    }
    private bool InOriginalHit(HitOpportunity o)=>!Witch.UI.Window.FightUI.IsReset&&CurrentBattle(o.Fight)&&o.Fight.Original.statuses.TryGetValue(o.Owner.Member,out var who)&&
        ReferenceEquals(who,o.Source)&&o.Fight.Original.statuses.TryGetValue(o.Fact.Target.InstanceId,out var target)&&ReferenceEquals(target,o.Enemy)&&
        target.CurHp>0&&target.state!=IStatusManager.State.Dead&&controllers.RecordTargetSide(o.Fact.Target,CombatTeam.Enemies)==CombatTeam.Enemies&&
        (o.Nonce.Length==0||o.TargetStamp.Length!=0&&o.TargetStamp==controllers.FamiliarHitTarget(o.Fight.Scope,target));
    private bool resolvingHits;
    private void ApplyAvailableHitOrders()
    {
        if(resolvingHits)return;
        resolvingHits=true;
        try
        {
            var waiting=new HashSet<(ScopeRef Battle,string Player,string Plan,long Round)>();
            foreach(var o in awaitingHitLoadouts.ToArray())
            {
                if(!CurrentBattle(o.Fight)){awaitingHitLoadouts.Remove(o);Report(o.Owner.Member,"hit original battle left "+o.Fact.Step.Value);continue;}
                var queue=(o.Fight.Scope,o.Owner.Member,o.Plan,o.Round);
                if(!waiting.Add(queue))continue;
                try
                {
                    if(o.Nonce.Length!=0&&benefits.ObservedPlayerRound(o.Fight.Scope,o.Owner.Member)<o.Round)continue;
                    var confirmed=Stored(o.Fight.Save,o.Owner.Member);
                    if(confirmed==null||confirmed.Operation!=o.Selected.Operation||confirmed.Training==null||
                        !confirmed.Training.TryGetValue(o.Plan,out string version)||version!=o.Rules)continue;
                    var original=OriginalTrainingLoadout(o.Fight,o.Owner,confirmed,o.Plan,o.Rules);
                    if(original==null)continue;
                    awaitingHitLoadouts.Remove(o);
                    waiting.Remove(queue);
                    var catalog=sourceHistory[o.Rules];
                    foreach(var id in original.Growth.Concat(new[]{original.Final}).Where(catalog.Traits.ContainsKey))
                    {
                        var effects=catalog.Traits[id].Effects;
                        for(int i=0;i<effects.Count;i++)
                        {
                            var e=effects[i];var rule=o.Bindings.FirstOrDefault(r=>r.Spec.EffectKind==(string?)e["kind"]);
                            if(rule==null)continue;
                            try{ApplyHitRule(o,original,rule,id,i,(string?)e["value"]??"",(int?)e["amount"]??0);}
                            catch(Exception failure){Report(o.Owner.Member,"hit "+o.Fact.Step.Value+" "+id+" "+failure.GetBaseException().Message);}
                        }
                    }
                }
                catch(Exception e){Report(o.Owner.Member,"hit "+o.Fact.Step.Value+" "+o.Plan+" "+e.GetBaseException().Message);}
            }
        }
        finally{resolvingHits=false;}
    }
    private void ApplyHitRule(HitOpportunity o,TrainingLoadout load,HitRule rule,string trait,int index,string status,int amount)
    {
        if(amount<=0)return;
        var spec=rule.Spec;string order=FamiliarTrainingStore.Key("familiar-hit",o.Owner.Choice,load.Identity(),rule.Signature,trait,index,o.Fact.Operation.Value,o.Fact.Step.Value);
        if(spec.Benefit!=FamiliarHitBenefit.EchoByAttackerStatus)
        {
            string claim=FamiliarTrainingStore.Key(load.Choice,o.Plan,spec.EffectKind,status,o.Round);
            if(!firstRoundHits.Add((o.Fight.Scope,claim)))return;
        }
        if(!InOriginalHit(o))
        {
            Diag.For(log, "familiar.hit-unavailable")?.Write(
                ("order", order), ("member", o.Owner.Member), ("originalRound", o.Round),
                ("parent", o.Fact.Operation.Value), ("step", o.Fact.Step.Value), ("target", o.Fact.Target.InstanceId),
                ("reason", "OriginalTargetOrProofUnavailable"));return;
        }
        if(spec.Benefit==FamiliarHitBenefit.FirstHitAddsStatus)
        {
            if(!o.StatusSources.TryGetValue(status,out var source)||!benefits.OpeningBuffMatches(o.Enemy,status,source))
            {Report(o.Owner.Member,"hit status source unavailable "+status+" "+order);return;}
            ApplyLocalHit(o,rule,trait,order,CombatEffectKind.AddBuff,status,amount);return;
        }
        int damage;
        if(spec.Benefit==FamiliarHitBenefit.FirstHitEchoPercent)
            damage=(int)Math.Min(int.MaxValue,Math.Max(1L,(long)o.Fact.HitInput.GetValueOrDefault()*amount/100L));
        else
        {
            if(!o.Levels.TryGetValue(status,out var held)||held.Source!=benefits.OpeningBuffVersion(status))
            {Report(o.Owner.Member,"hit original caster status unavailable "+status+" "+order);return;}
            damage=(int)Math.Min(int.MaxValue,(long)amount*held.Level);
        }
        if(damage==0)return;
        if(o.Nonce.Length!=0){OfferRemoteEcho(o,rule,trait,order,damage);return;}
        generatedEchoDepth++;
        try{ApplyLocalHit(o,rule,trait,order,CombatEffectKind.Damage,spec.DamageType,damage);}
        finally{generatedEchoDepth--;}
    }
    private void ApplyLocalHit(HitOpportunity o,HitRule rule,string trait,string order,CombatEffectKind kind,string type,int amount)
    {
        var result=battleEffects.RunConfirmedFollowup(o.Fact,"familiar/"+order,kind,rule.Spec.Plan+"/"+trait,type,amount);
        Diag.For(log, "familiar.hit-settled")?.Write(
            ("parent", o.Fact.Operation.Value), ("step", o.Fact.Step.Value), ("order", order),
            ("member", o.Owner.Member), ("target", o.Enemy.InstanceId), ("trait", trait),
            ("requested", amount), ("result", (result.IsSuccess?result.Value.Outcome.ToString():result.Error.Message)));
    }
    private void TickFamiliarHits(){ApplyAvailableHitOrders();TickHitDeliveries();}
}
