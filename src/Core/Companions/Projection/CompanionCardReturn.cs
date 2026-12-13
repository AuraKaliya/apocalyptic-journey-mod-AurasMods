using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class CombatCardService
    {
        internal Result<CardPlayReceipt> OriginalSummonCard(SessionAccess actor,ScopeRef scope,string play)
            =>Query(actor,scope,actor.LocalPlayer,(b,x)=>b.Plays.Values.FirstOrDefault(p=>p.PlayId==play&&p.Status!=CardPlayStatus.Rejected) is CardPlayReceipt receipt?
                Result<CardPlayReceipt>.Success(receipt):Result<CardPlayReceipt>.Failure(CoreErrorCode.SourceUnavailable,"Original physical card play is not available on the owning endpoint."));
        internal Result<StepId> ReturnToPile(SessionAccess owner,IStagingContext tx,Revision expected,string instance,CardZone source,CardZone destination,PilePosition pos)
            =>Stage(owner,tx,owner.LocalPlayer,expected,"companion-return/"+instance,(b,x)=>
            {
                var row=x.Find(instance);if(row==null||row.Zone!=source)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The original physical card has left its declared source.");
                if(destination!=CardZone.DrawPile&&destination!=CardZone.Discard&&destination!=CardZone.Removed)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Unsupported pile.");
                return Result<Unit>.Success(Unit.Value);
            },(b,x)=>Source!.Move(instance,destination,pos));
    }
}

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private sealed class ReturnAnswer
        {public string Exit="",Token="",Play="",Detail="";public CompanionReturnStatus Status;public CardZone? Zone;}
        private sealed class LocalReturn {internal OperationId? Operation;internal ReturnAnswer? Answer;internal NetworkTicket? Ticket;internal long After;}
        private readonly Dictionary<(ScopeRef,string),LocalReturn> replies=new Dictionary<(ScopeRef,string),LocalReturn>();
        private void FinishExit(ScopeRef battle,Actor a,CompanionExit reason,bool broadcast)
        {
            var d=a.Data;if(d.Retired)return;
            a.Borrowed?.Restore(false);a.Borrowed=null;a.AppliedForm="";
            d.Retired=true;d.Exit=reason;d.ExitId=Hash(d.Token,"exit");d.Sequence++;
            if(scopes.IsAuthority&&d.RoleMaximum>0&&reason!=CompanionExit.BattleEnded)
                ReleaseSeatControls(battle,d.Native);
            RetireCarry(battle,d,reason);
            d.ReturnStatus=d.Return==null||d.Play.Length==0||!d.Return.Reasons.Contains(reason)?CompanionReturnStatus.Undeclared:
                reason==CompanionExit.BattleEnded?CompanionReturnStatus.Skipped:CompanionReturnStatus.AwaitingOwner;
            d.Detail=d.ReturnStatus==CompanionReturnStatus.Skipped?"The native battle zones have already closed.":"";
            retiredUnits[(battle,d.Token)]=d;RememberExit(battle,a);if(broadcast)dirty=true;
            Diag.For(log, "companion.exit")?.Write(
                ("battle", battle.InstanceId), ("unit", d.Native), ("generation", a.Unit.Generation),
                ("exit", d.ExitId), ("reason", reason), ("sourcePlay", d.Play),
                ("return", d.ReturnStatus));
        }
        private void RememberExit(ScopeRef b,Actor a)
        {
            var d=a.Data;ObserveUnit(a,"Exit/"+d.Exit+"/"+d.ReturnStatus);exits[(b,d.Native,a.Unit.Generation)]=new CompanionExitReceipt(a.Unit,d.Exit,d.ExitId,d.ReturnStatus,d.Play.Length==0?null:d.Play,d.Destination,d.Detail);
        }
        private static ReturnAnswer Answer(WireUnit d,CompanionReturnStatus state,string reason,CardZone? destination=null)=>new ReturnAnswer{Exit=d.ExitId,Token=d.Token,Play=d.Play,Status=state,Detail=reason,Zone=destination};
        private ReturnAnswer? TryReturn(ScopeRef scope,WireUnit d,LocalReturn job)
        {
            if(cards==null||authority==null||d.Return==null)return Answer(d,CompanionReturnStatus.Skipped,"The source declaration or card service is unavailable.");
            var owner=authority.LocalPlayer;var api=cards.Bind(authority);var txApi=operations.Bind(authority);
            var play=cards.OriginalSummonCard(authority,scope,d.Play);
            if(!play.IsSuccess)return Answer(d,CompanionReturnStatus.NeedsReconciliation,play.Error.Message);
            var zones=api.GetCardZones(scope,owner);if(!zones.IsSuccess)return Answer(d,CompanionReturnStatus.NeedsReconciliation,zones.Error.Message);
            var card=zones.Value.Cards.SingleOrDefault(c=>c.InstanceId==play.Value.InstanceId);
            if(!job.Operation.HasValue)
            {
                if(card==null||card.Zone!=d.Return.Source)return Answer(d,CompanionReturnStatus.Skipped,"The original physical card is outside its declared source.",card?.Zone);
                if(card.NativeId!=d.Return.CardDefinition)return Answer(d,CompanionReturnStatus.Skipped,"The original physical summon card was transformed before its return.",card.Zone);
                var begin=txApi.BeginOperation(new OperationRequest(scope,"companion/return/"+d.ExitId,owner,"Companions.Return",
                    JsonConvert.SerializeObject(new{d.Token,d.Play,card.InstanceId,rule=d.Return})));
                if(!begin.IsSuccess)return Answer(d,CompanionReturnStatus.NeedsReconciliation,begin.Error.Message);
                job.Operation=begin.Value.Operation;
                if(begin.Value.IsNew)
                {
                    var tx=begin.Value.Transaction!;
                    var staged=d.Return.Destination==CardZone.Hand?
                        api.RequestHandEntry(tx,owner,zones.Value.Revision,new HandEntryRequest(HandEntryKind.Take,card.InstanceId,source:d.Return.Source),d.Return.Overflow):
                        cards.ReturnToPile(authority,tx,zones.Value.Revision,card.InstanceId,d.Return.Source,d.Return.Destination,d.Return.Position);
                    if(!staged.IsSuccess){txApi.Cancel(tx,CancelReason.PrerequisiteLost);return Answer(d,CompanionReturnStatus.Skipped,staged.Error.Message,card.Zone);}
                    var commit=txApi.Commit(tx);if(!commit.IsSuccess)return Answer(d,CompanionReturnStatus.NeedsReconciliation,commit.Error.Message);
                }
            }
            var receipt=txApi.GetOperationResult(job.Operation!.Value);
            if(!receipt.IsSuccess||receipt.Value.Status!=OperationStatus.Committed)return Answer(d,CompanionReturnStatus.NeedsReconciliation,receipt.IsSuccess?receipt.Value.Reason:receipt.Error.Message);
            if(d.Return.Destination!=CardZone.Hand)
            {
                var actual=api.GetCardZones(scope,owner);
                var after=actual.IsSuccess?actual.Value.Cards.SingleOrDefault(c=>c.InstanceId==play.Value.InstanceId)?.Zone:null;
                return after==d.Return.Destination?Answer(d,CompanionReturnStatus.Applied,"",after):Answer(d,CompanionReturnStatus.NeedsReconciliation,"The original card's destination disagrees with its receipt.",after);
            }
            var result=api.GetHandEntry(scope,owner,job.Operation.Value);
            if(!result.IsSuccess)return Answer(d,CompanionReturnStatus.NeedsReconciliation,result.Error.Message);
            var line=result.Value.Lines.FirstOrDefault(l=>l.InstanceId==play.Value.InstanceId);
            if(line==null)return Answer(d,CompanionReturnStatus.NeedsReconciliation,"No move was recorded for the original card.");
            var status=line.Outcome switch{HandOutcome.Queued or HandOutcome.Waiting=>CompanionReturnStatus.WaitingForHand,
                HandOutcome.Entered or HandOutcome.Replaced or HandOutcome.Routed or HandOutcome.Removed=>CompanionReturnStatus.Applied,
                HandOutcome.NeedsReconciliation=>CompanionReturnStatus.NeedsReconciliation,_=>CompanionReturnStatus.Skipped};
            return Answer(d,status,line.Reason,line.Destination);
        }
        private void AdvanceReturns(ScopeRef scope)
        {
            if(authority==null||sender==null)return;
            foreach(var d in retiredUnits.Where(p=>p.Key.Item1.Equals(scope)).Select(p=>p.Value).Where(d=>d.Owner==authority.LocalPlayer.Id&&
                (d.ReturnStatus==CompanionReturnStatus.AwaitingOwner||d.ReturnStatus==CompanionReturnStatus.WaitingForHand)).ToArray())
            {
                var key=(scope,d.ExitId);if(!replies.TryGetValue(key,out var job)){job=new LocalReturn();replies[key]=job;}
                if(job.After>DateTime.UtcNow.Ticks)continue;job.After=DateTime.UtcNow.AddMilliseconds(300).Ticks;
                var response=TryReturn(scope,d,job);
                if(response==null)continue;
                if(scopes.IsAuthority){if(d.ReturnStatus!=response.Status||d.Destination!=response.Zone)ApplyReturn(scope,d,response);continue;}
                if(job.Answer==null||job.Answer.Status!=response.Status){job.Answer=response;job.Ticket=null;}
                if(job.Ticket!=null){var status=sender.GetNetworkResult(job.Ticket);if(!status.IsSuccess||status.Value.Status==OperationStatus.Accepted)continue;if(status.Value.Status==OperationStatus.Committed)continue;job.Ticket=null;}
                var sent=sender.SubmitNetworkAction(new NetworkActionRequest<ReturnAnswer>(commandPrefix+"CardReturn",1,scope,"return/"+d.ExitId+"/"+response.Status,response));
                if(sent.IsSuccess)job.Ticket=sent.Value;
            }
        }
        private Result<Unit> CheckReturn(NetworkActionContext<ReturnAnswer> c)
        {
            var p=c.Payload;if(p==null||!Named(p.Token)||!retiredUnits.TryGetValue((c.Scope,p.Token),out var d)||!d.Retired||d.Owner!=c.Player.Id||p.Exit!=d.ExitId||p.Play!=d.Play||
                d.Return==null||!d.Return.Reasons.Contains(d.Exit))return Fail<Unit>(CoreErrorCode.NotAuthorized,"The sender does not own the original summon card and exit.");
            if(p.Status!=CompanionReturnStatus.Applied&&p.Status!=CompanionReturnStatus.WaitingForHand&&p.Status!=CompanionReturnStatus.Skipped&&p.Status!=CompanionReturnStatus.NeedsReconciliation||
                p.Detail==null||p.Detail.Length>600||p.Zone.HasValue&&!Enum.IsDefined(typeof(CardZone),p.Zone.Value)||p.Status==CompanionReturnStatus.Applied&&!p.Zone.HasValue)
                return Fail<Unit>(CoreErrorCode.InvalidInput,"Invalid owner card-return result.");
            if(d.ReturnStatus!=CompanionReturnStatus.AwaitingOwner&&d.ReturnStatus!=CompanionReturnStatus.WaitingForHand&&d.ReturnStatus!=p.Status)
                return Fail<Unit>(CoreErrorCode.Conflict,"The original card return has already finished.");
            return Ok();
        }
        private Result<string> StageReturn(IStagingContext st,NetworkActionContext<ReturnAnswer> c)
        {
            var res=operations.StageMemory(authority!,st,"companion/return-proof/"+c.Payload.Exit,()=>CheckReturn(c),()=>ApplyReturn(c.Scope,retiredUnits[(c.Scope,c.Payload.Token)],c.Payload));
            return res.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(res.Error);
        }
        private void ApplyReturn(ScopeRef b,WireUnit d,ReturnAnswer p)
        {
            d.ReturnStatus=p.Status;d.Destination=p.Zone;d.Detail=p.Detail;d.Sequence++;dirty=true;
            if(actors.TryGetValue((b,d.Native),out var a)&&a.Data.Token==d.Token)RememberExit(b,a);
            Diag.For(log, "companion.card-return")?.Write(
                ("exit", d.ExitId), ("play", d.Play), ("owner", d.Owner),
                ("result", d.ReturnStatus), ("zone", d.Destination), ("reason", d.Detail));
        }
    }
}
