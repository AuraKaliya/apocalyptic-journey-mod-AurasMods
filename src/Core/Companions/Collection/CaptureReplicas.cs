using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private sealed class SeenOffer
        {
            internal readonly ScopeRef Scope;internal readonly OfferRow Offer;internal CombatUnitRef? Unit;
            internal bool Superseded;
            internal readonly int NextNativeIndex;
            internal SeenOffer(ScopeRef scope,OfferRow offer){Scope=scope;Offer=offer;NextNativeIndex=EnemyManager.Instance?.IndexCount??-1;}
        }
        private sealed class ReplicaJob
        {
            internal readonly ReplicaRetirement Fact;internal readonly string Player;
            internal ScopeRef? Scope;internal string State="",Reason="";internal long Generation;
            internal bool Checked;
            internal ReplicaJob(ReplicaRetirement fact,string player,ScopeRef? scope){Fact=fact;Player=player;Scope=scope;}
        }
        private readonly Dictionary<string,SeenOffer> observedOffers=new Dictionary<string,SeenOffer>(StringComparer.Ordinal);
        private readonly Dictionary<string,ReplicaJob> replicaJobs=new Dictionary<string,ReplicaJob>(StringComparer.Ordinal);
        private void RememberOffer(ScopeRef scope,OfferRow row)
        {
            if(!scopes.IsLive(scope))return;
            if(observedOffers.TryGetValue(row.Target,out var previous)&&!previous.Scope.Equals(scope))
            {
                var original=previous.Offer;
                if(previous.Superseded||scopes.IsLive(previous.Scope)||original.Battle!=row.Battle||
                   original.Save!=row.Save||original.Instance!=row.Instance||original.Species!=row.Species||original.Variant!=row.Variant)return;
                observedOffers.Remove(row.Target);
                native.Remove(row.Target);nativeScopes.Remove(row.Target);
            }
            if(!observedOffers.TryGetValue(row.Target,out var seen))
            {
                foreach(var prior in observedOffers.Values.Where(x=>!x.Superseded&&x.Scope.Equals(scope)&&x.Offer.Save==row.Save&&x.Offer.Battle==row.Battle&&x.Offer.Instance==row.Instance))
                {prior.Superseded=true;if(native.TryGetValue(prior.Offer.Target,out var old))old.Supersede();}
                observedOffers[row.Target]=seen=new SeenOffer(scope,row);
            }
            if(seen.Superseded)return;
            if(!seen.Scope.Equals(scope)||seen.Offer.Battle!=row.Battle||seen.Offer.Instance!=row.Instance||seen.Offer.Species!=row.Species||seen.Offer.Variant!=row.Variant)return;
            if(replicaJobs.TryGetValue(row.Target,out var pending)&&!scope.Equals(pending.Scope)&&Matches(row,pending.Fact))
                RememberRetirement(scope,pending.Fact);
            if(seen.Unit!=null)return;
            var snap=effects.GetCombatSnapshot(scope);var unit=snap.IsSuccess?snap.Value.Units.FirstOrDefault(u=>u.Team==CombatTeam.Enemies&&u.InstanceId==row.Instance&&!u.Dead):null;
            if(unit!=null&&NativeCaptureTarget.Bind(effects,unit.Unit) is {IsSuccess:true} bound&&bound.Value.Definition==row.Species&&bound.Value.Variant==row.Variant)
            {
                seen.Unit=unit.Unit;native[row.Target]=bound.Value;nativeScopes[row.Target]=scope;
            }
        }
        private static bool Matches(OfferRow offer,ReplicaRetirement fact)=>offer.Target==fact.Target&&offer.Battle==fact.Battle&&
            offer.Save==fact.Save&&offer.Variant==fact.Variant&&offer.Instance==fact.Instance&&offer.Species==fact.Species;
        private void RememberRetirement(ScopeRef source,ReplicaRetirement fact)
        {
            ScopeRef? scope=source.Kind==ScopeKind.Battle?source:null;
            if(!scope.HasValue&&observedOffers.TryGetValue(fact.Target,out var old)&&scopes.IsLive(old.Scope)&&Matches(old.Offer,fact))scope=old.Scope;
            if(replicaJobs.TryGetValue(fact.Target,out var existing))
            {
                if(CaptureLedger.Json(existing.Fact)!=CaptureLedger.Json(fact))
                {Diag.For(log, "capture.replica-conflict")?.Write(("target", fact.Target));return;}
                if(!scope.HasValue||scope.Equals(existing.Scope)||existing.Scope is ScopeRef prior&&scopes.IsLive(prior))return;
            }
            replicaJobs[fact.Target]=new ReplicaJob(fact,network.CurrentMembership.LocalMember,scope);
        }
        private bool NeedsReplicaWork(ReplicaJob job)
        {
            if(job.State is "Applied" or "OriginalGone" or "ScopeClosed" or "Historical")return false;
            if(job.Checked)return job.Scope.HasValue;
            try
            {
                var prior=ledger.ReadReplica(job.Fact,job.Player,job.Scope?.InstanceId??"");
                job.Checked=true;
                if(prior==null||prior.State is not ("Applied" or "OriginalGone"))return job.Scope.HasValue;
                // Runtime publishes recent retirements even on the map after a restart.
                // An actual later battle projection creates a new, independently checked job.
                job.State="Historical";
                Diag.For(log, "capture.replica-history")?.Write(
                    ("receipt", job.Fact.Receipt), ("battle", prior.LocalBattle), ("generation", prior.Generation),
                    ("state", prior.State));
                return false;
            }
            catch(Exception ex)
            {
                string why=ex.GetBaseException().Message;
                if(job.Reason!=why)Diag.For(log, "capture.replica-evidence-deferred")?.Write(("target", job.Fact.Target), ("reason", why));
                job.Reason=why;return false;
            }
        }
        private void Record(ReplicaJob job,string state,string why,long generation=0)
        {
            if(job.State==state&&job.Reason==why&&job.Generation==generation)return;
            var entry=new ReplicaEvidence{Original=job.Fact,Player=job.Player,LocalBattle=job.Scope?.InstanceId??"",Generation=generation,State=state,Reason=why};
            ledger.RecordReplica(entry);job.State=state;job.Reason=why;job.Generation=generation;
            Diag.For(log, "capture.replica-retirement")?.Write(
                ("receipt", job.Fact.Receipt), ("target", job.Fact.Target), ("battle", entry.LocalBattle),
                ("generation", generation), ("state", state), ("reason", why));
        }
        private void ProcessReplicaRetirements(ScopeRef? battle)
        {
            foreach(var job in replicaJobs.Values.ToArray())
            {
                var fact=job.Fact;
                if(job.Player!=owner.LocalPlayer.Id||save!=fact.Save||!NeedsReplicaWork(job))continue;
                if(job.Scope.HasValue&&!scopes.IsLive(job.Scope.Value)){CloseReplica(job);continue;}
                if(!battle.HasValue||!battle.Equals(job.Scope)){Record(job,"AwaitingIdentity","The original host battle has no correlated live local battle.");continue;}
                var snapshot=effects.GetCombatSnapshot(battle.Value);
                if(!snapshot.IsSuccess){Record(job,"AwaitingIdentity",snapshot.Error.Message);continue;}
                var current=snapshot.Value.Units.FirstOrDefault(u=>u.Team==CombatTeam.Enemies&&u.InstanceId==fact.Instance);
                if(observedOffers.TryGetValue(fact.Target,out var retired)&&retired.Superseded){Record(job,"OriginalGone","原房主已为该位置发布了新的敌人或形态代次。",retired.Unit?.Generation??0);continue;}
                if(!native.TryGetValue(fact.Target,out var held)&&observedOffers.TryGetValue(fact.Target,out var seen)&&seen.Scope.Equals(battle.Value)&&
                    seen.Offer.Species==fact.Species&&seen.Offer.Variant==fact.Variant&&seen.Offer.Instance==fact.Instance&&seen.Offer.Battle==fact.Battle&&current!=null)
                {
                    // 25641160 assigns eN from EnemyManager.IndexCount and increments it for each spawn. A not-yet-allocated index can be correlated once;
                    // an already reused slot requires the original local unit generation recorded while the host offer was live.
                    bool newlySpawned=seen.Unit==null&&seen.NextNativeIndex>=0&&fact.Instance.StartsWith("e",StringComparison.Ordinal)&&int.TryParse(fact.Instance.Substring(1),out int index)&&
                        index>=seen.NextNativeIndex&&EnemyManager.Instance!=null&&EnemyManager.Instance.IndexCount>index&&!native.Any(p=>p.Value.Matches(current.Unit));
                    if(newlySpawned||seen.Unit?.Generation==current.Unit.Generation)
                    {
                        var found=NativeCaptureTarget.Bind(effects,current.Unit);
                        if(found.IsSuccess&&found.Value.Definition==fact.Species&&found.Value.Variant==fact.Variant){held=found.Value;native[fact.Target]=held;nativeScopes[fact.Target]=battle.Value;seen.Unit=current.Unit;}
                    }
                }
                if(held==null){Record(job,"AwaitingIdentity","No original local unit has proved this host target token.");continue;}
                if(held.Partial){Record(job,"NeedsReconciliation","The original native cleanup returned after partial mutation.",held.Unit.Generation);continue;}
                if(!held.CompletedFor(fact.Receipt)&&(current==null||!held.Matches(current.Unit)||!(fact.Captured?held.SameBody:held.SameForm)))
                {Record(job,"OriginalGone","The correlated original unit or form is no longer present on this peer.",held.Unit.Generation);continue;}
                var removed=held.RemoveForCapture(false,fact.Receipt,fact.Captured?CaptureRetirementMode.Captured:
                    CaptureRetirementMode.RemoveOriginal,Array.Empty<string>());
                if(removed.IsSuccess)Record(job,"Applied","",held.Unit.Generation);
                else Record(job,removed.Error.Code==CoreErrorCode.NeedsReconciliation?"NeedsReconciliation":"AwaitingCleanup",removed.Error.Message,held.Unit.Generation);
            }
        }
        private void CloseReplica(ReplicaJob job)
        {
            if(!job.Scope.HasValue||job.State is "Applied" or "OriginalGone" or "ScopeClosed" or "Historical")return;
            if(!scopes.ProfileReady||scopes.LocalPlayer.Id!=job.Player){Diag.For(log, "capture.replica-scope-closed")?.Write(("receipt", job.Fact.Receipt), ("reason", "OriginalOwnerUnavailable"));return;}
            if(!NeedsReplicaWork(job))return;
            try{Record(job,"ScopeClosed","The original local battle ended before complete replica cleanup could be verified.",job.Generation);}
            catch(Exception ex){Diag.For(log, "capture.replica-evidence-deferred")?.Write(("target", job.Fact.Target), ("reason", ex.GetBaseException()));}
        }
    }
}
