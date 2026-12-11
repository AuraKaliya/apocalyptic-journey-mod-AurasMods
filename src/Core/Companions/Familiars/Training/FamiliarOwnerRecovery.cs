using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.State.Transactions;
using Witch.UI.Window;
using HandDisposition=Aura.Core.Api.Combat.Cards.HandOutcome;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private readonly OperationCoordinator recoveryOperations;
    private sealed class OriginalHarm
    {
        internal string Id="",Version="";internal int Level;
        internal IBuffItem Item=null!;
    }
    private sealed class RecoveryWork
    {
        internal string Id="",Source="";
        internal readonly List<OriginalHarm> Harm=new();
        internal RecoveryRule Rule=null!;
        internal RecoveryWitness Original=null!;
        internal bool Opening,Started,Partial;
        internal int MissingPower,Draw,Attempt;
        internal OperationId? DrawOperation;
    }
    private sealed class RecoveryOpening
    {internal FightManager Fight=null!;internal object Epoch=null!;internal RecoveryRule[] Rules=Array.Empty<RecoveryRule>();}
    private readonly Dictionary<ScopeRef,RecoveryOpening> recoveryOpenings=new();
    private readonly List<RecoveryWork> recoveryWork=new();
    private bool settlingRecovery;
    private void BeginRecoveryOpening(ScopeChange change)
    {
        if(change.Kind!=ScopeChangeKind.Opened||change.Scope.Kind!=ScopeKind.Battle||change.Source!="Fight_Start.Init"||
            FightManager.Instance is not FightManager fight||fight.IsFake)return;
        recoveryOpenings[change.Scope]=new RecoveryOpening{Fight=fight,Epoch=fight.TempVarsMap,Rules=recoveryRules.Values.Where(r=>r.Spec.Kind==FamiliarRecoveryKind.UnusedAtOpening).ToArray()};
    }
    private void EndRecoveryScope(ScopeRef scope)
    {
        recoveryOpenings.Remove(scope);
        if(scope.Kind==ScopeKind.Battle)openingBasis.Clear();
        foreach(var pair in scheduledRevivals.Where(p=>p.Value.Scope.Equals(scope)).ToArray())scheduledRevivals.Remove(pair.Key);
        foreach(var w in recoveryWork.Where(w=>w.Original.Scope.Equals(scope)).ToArray())FinishRecovery(w,"OriginalScopeClosed");
    }
    private static bool OriginalNegative(IBuffItemConfig buff)
    {
        var raw=GameConfigManager.Instance.GetTable(DataType.Buff)?.GetOneById(buff.BuffId);
        if(raw==null||!raw.TryGetValue("Type",out var tag))return false;
        return tag.IndexOf("负面",StringComparison.Ordinal)>=0||tag.IndexOf("璐熼潰",StringComparison.Ordinal)>=0||tag.Equals("Negative",StringComparison.OrdinalIgnoreCase);
    }
    private void AcceptRecovery(RecoveryWitness original,bool opening)
    {
        if(!StillRecovering(original))return;
        foreach(var rule in original.Rules)
        {
            var w=new RecoveryWork{Original=original,Rule=rule,Opening=opening,
                Id=FamiliarTrainingStore.Key(original.Scope.InstanceId,original.Room,original.Player,original.Key,rule.Signature),
                MissingPower=Math.Max(0,original.Actor.MaxPowerCount-original.Actor.CurPowerCount)};
            if(opening)w.Source=benefits.OpeningBuffVersion(rule.Spec.SourceStatus);
            else foreach(var item in original.Body.GetBuffs().ToArray())
            {
                var b=item?.buffConfig;if(item==null||b==null||!ReferenceEquals(b.status,original.Body)||b.Level<=0||!OriginalNegative(b)||
                    rule.Spec.ProtectedStatuses.Contains(b.BuffId)||benefits.ContainsBattleField(b.BuffId))continue;
                try
                {
                    string v=benefits.OpeningBuffVersion(b.BuffId);
                    if(benefits.OpeningBuffMatches(original.Body,b.BuffId,v))w.Harm.Add(new OriginalHarm{Id=b.BuffId,Version=v,Item=item,Level=b.Level});
                }
                catch(Exception e){w.Partial=true;Diag.For(log, "familiar.revival-original-buff-unavailable")?.Write(("status", b.BuffId), ("reason", e.GetBaseException()));}
            }
            recoveryWork.Add(w);
        }
        PumpRecoveries();
    }
    private void PumpRecoveries()
    {
        if(settlingRecovery)return;settlingRecovery=true;
        try
        {
            foreach(var p in recoveryOpenings.ToArray())
            {
                var entry=p.Value;
                if(!ReferenceEquals(FightManager.Instance,entry.Fight)||!ReferenceEquals(entry.Epoch,entry.Fight.TempVarsMap)||FightUI.IsReset)
                {recoveryOpenings.Remove(p.Key);continue;}
                if(FightPlayer.Instance?.Status is not StatusManager body)continue;
                bool? open=benefits.IsOriginalPersonalOpening(p.Key,body);
                if(open==false){recoveryOpenings.Remove(p.Key);continue;}
                if(open!=true)continue;
                var original=OriginalRecovery(p.Key,body,entry.Rules);
                if(original==null)continue;recoveryOpenings.Remove(p.Key);
                try{AcceptRecovery(original,true);}catch(Exception e){Diag.For(log, "familiar.opening-recovery-unavailable")?.Write(("reason", e.GetBaseException()));}
            }
            foreach(var w in recoveryWork.ToArray())try{SettleRecovery(w);}catch(Exception e)
            {FinishRecovery(w,"NeedsReconciliation "+e.GetBaseException().Message);}
        }
        finally{settlingRecovery=false;}
    }
    private void SettleRecovery(RecoveryWork w)
    {
        var original=w.Original;var body=original.Body;var spec=w.Rule.Spec;
        if(!StillRecovering(original)||(!w.Opening&&!w.Started&&benefits.ObservedPlayerRound(original.Scope,original.Player,false)!=original.Round))
        {FinishRecovery(w,"OriginalWindowClosed");return;}
        if(w.Started){if(FinishRecoveryDraw(w))FinishRecovery(w,w.Partial?"NeedsReconciliation":"Applied");return;}
        if(w.Opening)
        {
            if(benefits.IsOriginalPersonalOpening(original.Scope,body)!=true){FinishRecovery(w,"OpeningClosed");return;}
            if(original.Role.SpecialVarMap.TryGetValue(spec.ConsumedField,out string used)&&used==spec.ConsumedValue){FinishRecovery(w,"OriginalAlreadyConsumed");return;}
        }
        var proof=BindTraining(host).GetRunEffects(original.Scope,spec.Plan);if(!proof.IsSuccess)return;
        var effects=proof.Value.Where(x=>x.Kind==spec.EffectKind&&x.Amount>0).ToArray();
        if(effects.Length==0){FinishRecovery(w,"NotEquipped");return;}
        if(w.Opening)
        {
            var basis=openingBasis.FirstOrDefault(b=>b.Rule.Signature==w.Rule.Signature&&ReferenceEquals(b.Fight,original.Fight)&&
                ReferenceEquals(b.Epoch,original.Epoch)&&ReferenceEquals(b.Body,body)&&ReferenceEquals(b.Role,original.Role)&&
                b.Room==original.Room&&b.Generation==original.Members);
            if(basis==null)return;
            if(!ReferenceEquals(body.GetBuff(spec.SourceStatus),basis.Marker?.Result)||!ReferenceEquals(body.GetBuff(spec.OriginalGrant),basis.Basis?.Result)||
                !benefits.OpeningBuffMatches(body,spec.SourceStatus,w.Source)||!BlessingVersionMatches(basis))
            {FinishRecovery(w,"OriginalSourceChanged");return;}
            w.Started=true;
            foreach(var effect in effects)
            {
                if(effect.Value!=spec.OriginalGrant||!StillRecovering(original)){w.Partial=true;break;}
                string version=benefits.OpeningBuffVersion(effect.Value);
                if(!benefits.OpeningBuffMatches(body,effect.Value,version)){w.Partial=true;continue;}
                var grant=new OriginalEffect{Body=body,Id=effect.Value,Amount=effect.Amount};
                WatchOriginalWrite(grant);
                if(!grant.Written||grant.Primary-grant.Before!=effect.Amount)w.Partial=true;
                int after=body.GetBuff(effect.Value)?.buffConfig?.Level??0;
                Diag.For(log, "familiar.opening-recovery")?.Write(
                    ("order", w.Id), ("from", basis.Original), ("status", effect.Value),
                    ("approved", effect.Amount), ("before", grant.Before), ("primary", grant.Primary),
                    ("after", after));
            }
            FinishRecovery(w,w.Partial?"NeedsReconciliation":"Applied");return;
        }
        w.Started=true;
        foreach(var negative in w.Harm)
        {
            if(!StillRecovering(original)){w.Partial=true;break;}
            try
            {
                var present=body.GetBuff(negative.Id);
                if(!ReferenceEquals(present,negative.Item))continue;
                if(!benefits.OpeningBuffMatches(body,negative.Id,negative.Version)){w.Partial=true;continue;}
                int available=present!.buffConfig.Level;
                if(available<=negative.Level)body.RemoveBuff(negative.Id);
                else body.AddBuff(negative.Id,-negative.Level);
            }
            catch(Exception error){w.Partial=true;Diag.For(log, "familiar.revival-cleanse-unverified")?.Write(("original", w.Id), ("status", negative.Id), ("reason", error.GetBaseException()));}
        }
        if(!StillRecovering(original)){FinishRecovery(w,"OriginalBodyChanged");return;}
        int beforePower=original.Actor.CurPowerCount;
        try{original.Actor.CurPowerCount=(int)Math.Min(Math.Max(0,original.Actor.MaxPowerCount),(long)beforePower+w.MissingPower);}
        catch(Exception error){w.Partial=true;Diag.For(log, "familiar.revival-power-unverified")?.Write(("order", w.Id), ("reason", error.GetBaseException()));}
        w.Draw=Math.Max(1,checked(effects.Sum(e=>e.Amount)));
        Diag.For(log, "familiar.revival-power")?.Write(
            ("order", w.Id), ("before", beforePower), ("after", original.Actor.CurPowerCount),
            ("draw", w.Draw));
        if(FinishRecoveryDraw(w))FinishRecovery(w,w.Partial?"NeedsReconciliation":"Applied");
    }
    private void FinishRecovery(RecoveryWork w,string outcome)
    {recoveryWork.Remove(w);Diag.For(log, "familiar.recovery")?.Write(
        ("owner", w.Original.Player), ("order", w.Id), ("effect", w.Rule.Spec.EffectKind),
        ("result", outcome));}
    private bool FinishRecoveryDraw(RecoveryWork w)
    {
        if(w.Draw==0)return true;
        var owner=host.LocalPlayer;var scope=w.Original.Scope;var api=battleCards.Bind(host);var ops=recoveryOperations.Bind(host);
        if(!w.DrawOperation.HasValue)
        {
            var request=new HandEntryRequest(HandEntryKind.Draw,count:w.Draw);var policy=new OverflowPolicy();
            var preview=api.PreviewHandEntry(scope,owner,request,policy);if(!preview.IsSuccess)return false;
            var begin=ops.BeginOperation(new OperationRequest(scope,"familiar-revival/"+w.Id+"/"+w.Attempt,owner,"familiar.revival.draw"));
            if(!begin.IsSuccess)return false;
            w.DrawOperation=begin.Value.Operation;
            if(begin.Value.Transaction is IWriteTransaction tx)
            {
                var staged=api.RequestHandEntry(tx,owner,preview.Value.Zones.Revision,request,policy);
                if(!staged.IsSuccess)
                {
                    ops.Cancel(tx,CancelReason.PrerequisiteLost);
                    if((staged.Error.Code is CoreErrorCode.StaleRevision or CoreErrorCode.Conflict or CoreErrorCode.SourceUnavailable)&&++w.Attempt<3){w.DrawOperation=null;return false;}
                    w.Partial=true;return true;
                }
                ops.Commit(tx);
            }
        }
        var op=w.DrawOperation!.Value;var state=ops.GetOperationResult(op);if(!state.IsSuccess){w.Partial=true;return true;}
        if(state.Value.Status==OperationStatus.Accepted)return false;
        if(state.Value.Status!=OperationStatus.Committed){w.Partial=true;return true;}
        var actual=api.GetHandEntry(scope,owner,op);
        if(!actual.IsSuccess||actual.Value.Lines.Count!=w.Draw){w.Partial=true;return true;}
        if(actual.Value.Lines.Any(l=>l.Outcome is HandDisposition.Queued or HandDisposition.Waiting))return false;
        if(actual.Value.Lines.Any(l=>l.Outcome==HandDisposition.NeedsReconciliation))w.Partial=true;
        Diag.For(log, "familiar.revival-draw")?.Write(
            ("order", w.Id), ("operation", op.Value), ("entries", string.Join(",",actual.Value.Lines.Select(l=>l.InstanceId+"/"+l.Outcome))));
        return true;
    }
}
