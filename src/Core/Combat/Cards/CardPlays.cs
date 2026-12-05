#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Registration;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class CombatCardService
    {
        internal sealed class PlayAttempt
        {
            internal Battle Battle=null!;
            internal CardCostQuote Cost=null!;
            internal OperationId Operation;
            internal RegistrationFrame Frame=null!;
            internal OperationStart Fact=null!;
            internal string Definition="",Play="",Reason="",VisualAction="";
            internal string VisualBirth="";
            internal StatusManager? VisualBody;
            internal string? Target;
            internal string? TargetGeneration;
            internal string? FormTarget;
            internal bool Delayed,Paid,NativeAdventure;
            internal bool Finished;
            internal int Before,After,Debit;
            internal string[] Tags=Array.Empty<string>();
            internal bool CareerResolved;
            internal readonly List<string> Steps=new List<string>();
            internal readonly SortedSet<int> Successful=new SortedSet<int>();
            internal string[] WalletSources=Array.Empty<string>(),ProgressionSources=Array.Empty<string>();
            internal string? CompanionSource;
            internal string[] CaptureSources=Array.Empty<string>();
            internal int CaptureStep;
            internal int CompanionStep;
            internal readonly SortedSet<string> CheckedOutcomes=new(StringComparer.Ordinal);
            internal bool PrizeDeclared;
            internal int PrizeStep;
            internal CardPlayReceipt Snapshot()=>new CardPlayReceipt(Operation,Play,Cost.InstanceId,Paid?
                (Delayed?CardPlayStatus.Delayed:CardPlayStatus.Accepted):CardPlayStatus.Rejected,Before,After,Debit,Steps,Reason);
        }
        private (OperationId operation,CardPlayRequest request)? command;
        [ThreadStatic] private static string? executingPlay;
        [ThreadStatic] private static string? executingStep;
        internal static string? CurrentPlayId=>executingPlay;
        internal static string? CurrentEffectStep=>executingStep;
        internal Func<PlayAttempt,string[]>? PrizeAtPayment;
        internal Func<PlayAttempt,int,string[]>? PrizeAtSuccess;
        internal event Action<ScopeRef,OwnerRef,string,string,string?>? TargetedEffectResolved;
        internal event Action<ScopeRef,OwnerRef,string,string,string,int,IReadOnlyCollection<string>>? NativeActionBegan;
        internal event Action<ScopeRef,OwnerRef,string,string,string,int,IReadOnlyCollection<string>>? NativeActionPaid;
        internal event Action<ScopeRef,OwnerRef,string,string,string,int,IReadOnlyCollection<string>>? NativeActionCommitted;
        internal Func<ScopeRef,StatusManager,string>? VisualBodyStamp;
        internal event Action<ScopeRef,OwnerRef,string,string,StatusManager?,string>? OriginalVisualCommitted;
        internal event Action<PlayAttempt,CommonCardItem>? OriginalVisualStarted;
        internal event Action<ScopeRef,string>? OriginalVisualEnded;
        internal void EndVisual(PlayAttempt play)
        {
            if(OriginalVisualEnded==null)return;
            foreach(Action<ScopeRef,string> listener in OriginalVisualEnded.GetInvocationList())
                try{listener(play.Battle.Scope,play.Play);}catch(Exception e){Log("event=combat.visual-end-failed reason="+e.GetBaseException().Message);}
        }
        internal void RecordVisualStart(PlayAttempt attempt,CommonCardItem item)
        {
            if(OriginalVisualStarted==null)return;
            foreach(Action<PlayAttempt,CommonCardItem> listener in OriginalVisualStarted.GetInvocationList())
                try{listener(attempt,item);}catch(Exception error){Log("event=card.visual-start-unavailable play="+attempt.Play+" reason="+error.GetBaseException().Message);}
        }
        internal event Action<ScopeRef,OwnerRef,string,string,string,int,IReadOnlyCollection<string>>? NativeActionResolved;
        internal event Action<ScopeRef,OwnerRef,string,string,IReadOnlyCollection<string>>? CommittedPhysicalTags;
        internal Func<string,IEnumerable<string>,IEnumerable<string>>? ProjectModeTags;
        internal Func<ScopeRef,string,string,string?>? IdentifyTargetGeneration;
        internal PlayAttempt? BeginPlay(string instance,string? nativeTarget)
        {
            var scope=Current;if(!scope.HasValue)return null;
            var found=Context(host,scope.Value,Player);if(!found.IsSuccess)return null;
            var b=found.Value;var board=Read(b);var card=board.Find(instance);
            if(card==null || card.Zone!=CardZone.Hand)return null;
            var requested=command.HasValue && command.Value.request.Quote.InstanceId==instance?command:null;
            var quote=requested?.request.Quote??Quote(b,board,instance,null).Value;
            string play=Guid.NewGuid().ToString("N");
            var fact=commands.BeginOperation(new OperationRequest(b.Scope,"card/play/"+play,b.Owner,CombatCardPoints.Played.Id));
            if(!fact.IsSuccess)return null;
            var frame=registrations.Capture(b.Scope,fact.Value.Operation,new Revision(b.Revision),"Card.Play");
            var result=new PlayAttempt{Battle=b,Cost=quote,Operation=requested?.operation??fact.Value.Operation,Fact=fact.Value,Frame=frame,
                NativeAdventure=Source is NativeCombatCards&&FightManager.Instance!=null&&!FightManager.Instance.IsFake&&FightPlayer.Instance?.Status!=null&&RoleTable.Instance?.Id==b.Owner.Id,
                Definition=card.Definition,Play=play,Before=board.Energy,After=board.Energy,Delayed=card.Tags.Contains("Instant")};
            if(result.NativeAdventure&&Source is NativeCombatCards native&&native.OriginalPhysicalCard(instance) is DataConfig original&&
                original.data.TryGetValue("Id",out var definition)&&definition==card.Definition&&original.data.TryGetValue("Action",out var action))
                result.VisualAction=action.Equals("Attack",StringComparison.OrdinalIgnoreCase)?"Attack":action.Equals("Skill",StringComparison.OrdinalIgnoreCase)?"Skill":"Other";
            if(result.VisualAction.Length>0&&FightPlayer.Instance?.Status is StatusManager originalBody&&originalBody.InstanceId==b.Owner.Id)
            {
                result.VisualBody=originalBody;
                try{result.VisualBirth=VisualBodyStamp?.Invoke(b.Scope,originalBody)??"";}catch(Exception error){Log("event=card.visual-body-unavailable reason="+error.GetBaseException().Message);}
            }
            result.Tags=card.Tags.ToArray();
            string? initialTarget=requested?.request.TargetInstance??nativeTarget;
            var input=new CardPlayRequest(quote,initialTarget);result.Target=initialTarget;
            if(!PriceReady(b.Scope)){result.Reason=PendingNativeCost;return result;}
            var changes=new List<CardCostContribution>();var redirects=new HashSet<string>(StringComparer.Ordinal);
            var edits=frame.Transform(CombatCardPoints.PlayInput,()=>input,(provider,error)=>Log("event=combat.play-input-rejected provider="+provider+" reason="+error.Message),(provider,change)=>
            {
                if(change==null || !ReferenceEquals(change.Quote,quote)){Log("event=combat.play-input-rejected provider="+provider+" reason=invalid-quote");return;}
                if(change.TargetInstance!=initialTarget && (change.TargetInstance==null || !card.Targets.Contains(change.TargetInstance,StringComparer.Ordinal)))
                {Log("event=combat.play-input-rejected provider="+provider+" reason=illegal-target");return;}
                if(change.CostChange!=null)
                {
                    var s=change.CostChange;
                    if(s.Lifetime!=CostLifetime.Play || !CostLedger.Valid(s).IsSuccess || s.PlayIntentId!=null && s.PlayIntentId!=quote.IntentId ||
                        changes.Any(c=>c.Provider==provider.Value && c.Spec.LocalId==s.LocalId) || quote.Contributions.Any(c=>c.Provider==provider.Value && c.Spec.LocalId==s.LocalId))
                    {Log("event=combat.play-input-rejected provider="+provider+" reason=invalid-play-cost");return;}
                    changes.Add(new CardCostContribution(provider.Value,s,0));
                }
                if(change.TargetInstance!=initialTarget && change.TargetInstance!=null)redirects.Add(change.TargetInstance);
            });
            if(!edits.IsSuccess)result.Reason=edits.Error.Message;
            if(redirects.Count==1)result.Target=redirects.Single();
            else if(redirects.Count>1)Log("event=combat.target-conflict play="+result.Play+" kept="+initialTarget);
            if(changes.Count>0)result.Cost=b.Costs.Quote(b.Scope,b.Owner,board,card,quote.IntentId,quote.Revision,changes);
            if(result.Target!=null&&IdentifyTargetGeneration!=null)
                try{result.TargetGeneration=IdentifyTargetGeneration(b.Scope,result.Definition,result.Target);}
                catch(Exception ex){Log("event=combat.target-identification-deferred play="+play+" reason="+ex.GetBaseException().Message);}
            return result;
        }
        internal void Paid(PlayAttempt attempt,int before,int after)
        {
            if(attempt.Paid)return;
            attempt.Paid=true;attempt.Before=before;attempt.After=after;attempt.Debit=before-after;
            try{NativeActionPaid?.Invoke(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.Cost.InstanceId,attempt.Definition,attempt.Debit,Array.AsReadOnly(attempt.Tags));}
            catch(Exception error){Log("event=combat.card-payment-observer-failed play="+attempt.Play+" reason="+error.GetBaseException().Message);}
            if(attempt.NativeAdventure)
            {
                attempt.CompanionSource=CaptureCompanionSource?.Invoke(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.Definition,attempt.Cost.InstanceId);
                attempt.CaptureSources=CaptureTargetPolicies?.Invoke(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.Definition,attempt.TargetGeneration)??Array.Empty<string>();
                attempt.WalletSources=(CaptureWalletSources?.Invoke(attempt.Definition)??Array.Empty<string>())
                    .Concat(PrizeAtPayment?.Invoke(attempt)??Array.Empty<string>())
                    .Concat(CaptureAttributeSources?.Invoke(attempt.Definition)??Array.Empty<string>())
                    .Concat(CaptureTradeSources?.Invoke(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.Definition)??Array.Empty<string>())
                    .Distinct(StringComparer.Ordinal).OrderBy(s=>s,StringComparer.Ordinal).ToArray();
                attempt.ProgressionSources=CaptureProgressionSources?.Invoke(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.Definition)??Array.Empty<string>();
                attempt.FormTarget=CapturePhysicalForm?.Invoke(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Cost.InstanceId,attempt.Definition);
            }
            attempt.Battle.Costs.Accepted(attempt.Cost,attempt.Play);
            Log($"event=combat.card-paid scope={attempt.Battle.Scope.InstanceId} play={attempt.Play} instance={attempt.Cost.InstanceId} threshold={attempt.Cost.Threshold} debit={attempt.Debit} before={before} after={after}");
        }
        internal (string? play,string? step) StartEffect(PlayAttempt p)
        {
            var previous=(executingPlay,executingStep);
            executingPlay=p.Play;executingStep=p.Play+"/"+(p.Steps.Count+1);p.Steps.Add(executingStep);
            p.Battle.Plays[p.Operation]=p.Snapshot();
            if(p.Paid&&p.Steps.Count==1)
                NotifyCareer(p,NativeActionBegan);
            Append(p.Battle.Scope,"card/effect/"+executingStep,CombatCardPoints.EffectStarted,
                new CombatCardFact(p.Battle.Scope,p.Battle.Owner,p.Cost.InstanceId,p.Definition,executingStep,CardZone.Resolving));
            Log("event=combat.card-effect play="+p.Play+" step="+executingStep+" instance="+p.Cost.InstanceId);
            return previous;
        }
        internal void EndEffect((string? play,string? step) previous){executingPlay=previous.play;executingStep=previous.step;}
        internal void Resolved(PlayAttempt attempt)
        {
            if(executingStep==null || executingPlay!=attempt.Play)return;
            int position=attempt.Steps.IndexOf(executingStep)+1;
            if(position>0&&attempt.Successful.Add(position)&&attempt.PrizeDeclared&&attempt.PrizeStep==0&&PrizeAtSuccess!=null)
            {
                attempt.PrizeStep=position;
                try{foreach(var outcome in PrizeAtSuccess(attempt,position))attempt.CheckedOutcomes.Add(outcome);}
                catch(Exception e){Log("event=card.check-reward-deferred play="+attempt.Play+" reason="+e.GetBaseException().Message);}
            }
            if(attempt.CompanionSource!=null&&attempt.CompanionStep==0&&position>0)attempt.CompanionStep=position;
            if(attempt.CaptureSources.Length>0&&attempt.CaptureStep==0&&position>0)attempt.CaptureStep=position;
            if(attempt.Finished)NotifyActionResolved(attempt);
            Append(attempt.Battle.Scope,"card/resolved/"+executingStep,CombatCardPoints.EffectResolved,
                new CombatCardFact(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Cost.InstanceId,attempt.Definition,executingStep,CardZone.Resolving));
            if(TargetedEffectResolved!=null)foreach(Action<ScopeRef,OwnerRef,string,string,string?> listener in TargetedEffectResolved.GetInvocationList())
                try{listener(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Definition,attempt.Play,attempt.Target);}
                catch(Exception ex){Log("event=combat.play-observer-failed play="+attempt.Play+" reason="+ex.GetBaseException().Message);}
            if(attempt.Finished)Publish(attempt);
        }
        internal void Finish(PlayAttempt attempt)
        {
            if(!attempt.Paid && attempt.Reason=="")attempt.Reason="Native TryUse did not accept or debit this card.";
            var receipt=attempt.Snapshot();attempt.Battle.Plays[attempt.Operation]=receipt;
            var tx=attempt.Fact.Transaction;if(tx==null)return;
            if(!attempt.Paid)
            {
                attempt.Battle.Costs.Denied(attempt.Cost,attempt.Play);commands.Cancel(tx,CancelReason.PrerequisiteLost);
                RecordDenial?.Invoke(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.Definition,attempt.Reason);return;
            }
            var done=commands.Commit(tx);
            if(done.IsSuccess && done.Value.Status==OperationStatus.Committed)
            {
                bool firstCommit=!attempt.Finished;
                attempt.Finished=true;
                if(firstCommit)NotifyCareer(attempt,NativeActionCommitted);
                if(firstCommit&&attempt.NativeAdventure&&OriginalVisualCommitted!=null)
                    foreach(Action<ScopeRef,OwnerRef,string,string,StatusManager?,string> observer in OriginalVisualCommitted.GetInvocationList())
                        try
                        {
                            if(attempt.VisualBirth.Length==0&&attempt.VisualBody!=null&&ReferenceEquals(attempt.VisualBody,FightPlayer.Instance?.Status))
                                attempt.VisualBirth=VisualBodyStamp?.Invoke(attempt.Battle.Scope,attempt.VisualBody)??"";
                            observer(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.VisualAction,attempt.VisualBody,attempt.VisualBirth);
                        }
                        catch(Exception error){Log("event=combat.visual-action-unavailable play="+attempt.Play+" reason="+error.GetBaseException().Message);}
                if(firstCommit&&attempt.NativeAdventure&&CommittedPhysicalTags!=null)
                    foreach(Action<ScopeRef,OwnerRef,string,string,IReadOnlyCollection<string>> observe in CommittedPhysicalTags.GetInvocationList())
                        try{observe(attempt.Battle.Scope,attempt.Battle.Owner,attempt.Play,attempt.Cost.InstanceId,Array.AsReadOnly(attempt.Tags));}
                        catch(Exception e){Log("event=combat.physical-tags-observer-failed play="+attempt.Play+" reason="+e.GetBaseException().Message);}
                Publish(attempt);
                if(attempt.Steps.Count>0)NotifyActionResolved(attempt);
                var sent=attempt.Frame.Append(CombatCardPoints.Played,()=>receipt,done.Value,operations.RunChild);
                if(!sent.IsSuccess)Log("event=combat.card-hook-rejected play="+attempt.Play+" reason="+sent.Error.Message);
            }
            Log($"event=combat.card-played scope={attempt.Battle.Scope.InstanceId} play={attempt.Play} operation={attempt.Operation} instance={attempt.Cost.InstanceId} debit={attempt.Debit} delayed={attempt.Delayed} effects={attempt.Steps.Count}");
        }
        private void NotifyActionResolved(PlayAttempt attempt)
        {
            if(!attempt.Paid||attempt.CareerResolved)return;
            attempt.CareerResolved=true;
            NotifyCareer(attempt,NativeActionResolved);
        }
        private void NotifyCareer(PlayAttempt p,Action<ScopeRef,OwnerRef,string,string,string,int,IReadOnlyCollection<string>>? handler)
        {
            var priorQuote=DispatchQuote;var priorId=DispatchPlay;DispatchQuote=p.Cost;DispatchPlay=p.Play;
            try{handler?.Invoke(p.Battle.Scope,p.Battle.Owner,p.Play,p.Cost.InstanceId,p.Definition,p.Debit,Array.AsReadOnly(p.Tags));}
            catch(Exception ex){Log("event=combat.action-observer-failed play="+p.Play+" reason="+ex.GetBaseException().Message);}
            finally{DispatchQuote=priorQuote;DispatchPlay=priorId;}
        }
        private sealed partial class Bound
        {
            public Result<StepId> PlayCard(IStagingContext stage,CardPlayRequest request)
            {
                if(request?.Quote==null || request.CostChange!=null || stage==null || !stage.Scope.Equals(request.Quote.Battle))
                    return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"The quote and parent transaction must refer to the same battle.");
                var quote=request.Quote;
                return world.Stage(access,stage,quote.Owner,quote.Revision,"play/"+quote.InstanceId,(b,x)=>
                {
                    if(!world.PriceReady(b.Scope))return CostLedger.Fail(CoreErrorCode.SourceUnavailable,PendingNativeCost);
                    var now=Quote(b,x,quote.InstanceId,quote.IntentId);
                    if(!now.IsSuccess)return Result<Unit>.Failure(now.Error);
                    if(quote.AvailableEnergy!=now.Value.AvailableEnergy || quote.Debit!=now.Value.Debit || quote.Threshold!=now.Value.Threshold ||
                        !CostLedger.SameQuoteSources(quote,now.Value))
                        return CostLedger.Fail(CoreErrorCode.StaleRevision,"The frozen quote changed.");
                    return Playable(x,x.Find(quote.InstanceId),quote,request.TargetInstance);
                },(b,x)=>
                {
                    var previous=world.command;world.command=(stage.Operation,request);
                    try{world.Source!.Play(quote.InstanceId,request.TargetInstance);}
                    finally{world.command=previous;}
                    if(!b.Plays.TryGetValue(stage.Operation,out var outcome) || outcome.Status==CardPlayStatus.Rejected)
                        throw new InvalidOperationException(outcome?.Reason??"Native play receipt was not observed.");
                });
            }
            public Result<CardPlayReceipt> GetPlay(ScopeRef battle,OwnerRef owner,OperationId operation)=>world.Query(access,battle,owner,(b,x)=>
                b.Plays.TryGetValue(operation,out var value)?Result<CardPlayReceipt>.Success(value):Result<CardPlayReceipt>.Failure(CoreErrorCode.SourceUnavailable,"Unknown physical card play."));
        }
    }
}
