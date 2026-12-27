using System;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Companions.Collection
{
    internal sealed partial class CompanionCaptureService
    {
        private void AdvanceOwner()
        {
            string player=network.CurrentMembership.LocalMember;
            foreach(var original in ForOwner(player).Where(o=>o.Work.Length!=0).ToArray())
            {
                var order=Host?RecheckPending(original):original;
                string key=order.Id+"/"+order.Work;
                if(sends.TryGetValue(key,out long next)&&RuntimeClock.Elapsed.Ticks<next)continue;
                sends[key]=RuntimeClock.AfterSeconds(1).Ticks;
                var proof=PersonalStep(order);
                if(proof==null)continue;
                if(order.Work=="hold")continue;
                string intent=CaptureLedger.Key(order.Id,proof.Stage,proof.Result,proof.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),proof.WorldEpoch.ToString(System.Globalization.CultureInfo.InvariantCulture),proof.Reason);
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<Acknowledgment>(Provider+"/CaptureFileProof",1,scopes.Root,intent,proof));
                if(!sent.IsSuccess&&sent.Error.Code!=CoreErrorCode.SourceUnavailable)Diag.For(log, "capture.file-ack-deferred")?.Write(("capture", order.Id), ("reason", sent.Error.Message));
            }
        }
        internal static bool PermanentCaptureFailure(string work,CoreError error)=>
            error.Code is CoreErrorCode.StaleRevision or CoreErrorCode.InvalidInput or CoreErrorCode.UnsupportedVersion||
            work=="reserve"&&error.Code==CoreErrorCode.Conflict&&error.FieldPath==CompanionCollectionFile.CapacityField;
        private Acknowledgment? PersonalStep(CaptureOrder row)
        {
            var actual=documents.GetCaptureEvidence(row.Collection,row.Id);
            if(!actual.IsSuccess&&!CompanionCollectionFile.Absent(actual.Error))return Ack(row,"uncertain",0,actual.Error.Message);
            if(actual.IsSuccess&&!Matches(row,actual.Value))return Ack(row,"uncertain",0,"The existing individual belongs to a different capture identity.");
            var current=actual.IsSuccess?(CaptureFileState?)actual.Value.State:null;
            if(current.HasValue&&Satisfies(row.Work,current.Value))return Ack(row,current.Value.ToString(),actual.Value.FileRevision.Value,"");
            if(!actual.IsSuccess&&CompanionCollectionFile.Absent(actual.Error)&&row.Work=="release")return Ack(row,"absent",0,"");
            string step=row.WorldEpoch==0?row.Work:row.Work+"/"+row.WorldEpoch.ToString(System.Globalization.CultureInfo.InvariantCulture);
            var retry=ledger.ReadAttempt(row,step);
            if(retry.Permanent||retry.Used>=3)
            {
                string state=current==CaptureFileState.Reserved?"failed-reserved":"uncertain";
                if(row.Work=="reserve"&&retry.Permanent&&!current.HasValue&&CompanionCollectionFile.Absent(actual.Error))state="refused";
                return Ack(row,state,actual.IsSuccess?actual.Value.FileRevision.Value:0,retry.Error.Length>0?retry.Error:"The persisted file-attempt allowance was exhausted.");
            }
            long now=DateTime.UtcNow.Ticks;if(now<retry.RetryAfter)return null;
            // Debit a retry before writing, so process death cannot reset the retry allowance. Always consult fresh file evidence first.
            retry.Used++;retry.RetryAfter=DateTime.UtcNow.AddMilliseconds(250*(1<<(retry.Used-1))).Ticks;ledger.Save(retry);
            Diag.For(log, "capture.file-attempt")?.Write(
                ("operation", row.Operation), ("capture", row.Id), ("owner", row.Player),
                ("file", row.Collection), ("stage", row.Work), ("attempt", retry.Used),
                ("remaining", (3-retry.Used)));
            var player=owner.LocalPlayer;
            Result<CaptureFileEvidence> change;
            try
            {
                switch(row.Work)
                {
                    case "reserve":change=collections.Reserve(player,row.Collection,row.Id,row.Target,row.Species,new Revision(row.ExpectedRevision));break;
                    case "individual":change=collections.PrepareIndividual(player,row);break;
                    case "release":change=collections.ApplyDecision(player,row.Collection,row.Id,row.Target,row.Species,false);break;
                    case "settle":change=collections.CompleteSettlement(player,row);break;
                    case "hold":change=collections.SuspendSettlement(player,row.Collection,row.Id,row.Target,row.Species);break;
                    default:return Ack(row,"uncertain",0,"Unrecognised capture file step.");
                }
            }
            catch(Exception ex){retry.Error=ex.GetBaseException().Message;ledger.Save(retry);return null;}
            if(change.IsSuccess&&Matches(row,change.Value)&&Satisfies(row.Work,change.Value.State))return Ack(row,change.Value.State.ToString(),change.Value.FileRevision.Value,"");
            if(!change.IsSuccess)
            {
                retry.Error=change.Error.Message;retry.Permanent=PermanentCaptureFailure(row.Work,change.Error);
            }
            else {retry.Error="The file turned out to be in a different original settlement state.";retry.Permanent=true;}
            ledger.Save(retry);return null;
        }
        private static bool Satisfies(string stage,CaptureFileState state)=>stage switch
        {
            "reserve"=>state==CaptureFileState.Reserved,
            "individual"=>state is CaptureFileState.AwaitingWorld or CaptureFileState.Owned or CaptureFileState.Consumed,
            "release"=>state is CaptureFileState.Released or CaptureFileState.AwaitingWorld or CaptureFileState.Owned or CaptureFileState.Consumed,
            "settle"=>state is CaptureFileState.Owned or CaptureFileState.Consumed,
            "hold"=>state==CaptureFileState.AwaitingWorld,
            _=>false
        };
        private static bool Matches(CaptureOrder row,CaptureFileEvidence e)=>e.Capture==row.Id&&e.Collection==row.Collection&&e.Owner.Id==row.Player&&e.TargetGeneration==row.Target&&e.Individual==row.Individual;
        private static Acknowledgment Ack(CaptureOrder r,string result,long revision,string why)=>new Acknowledgment{Save=r.Save,Capture=r.Id,Individual=r.Individual,Target=r.Target,
            Collection=r.Collection,Stage=r.Work,Result=result,Revision=revision,WorldEpoch=r.WorldEpoch,Reason=why.Length<=400?why:why.Substring(0,400)};
        private Result<Unit> ValidateAck(NetworkActionContext<Acknowledgment> command)
        {
            var a=command.Payload;
            if(!Host||!Prepare()||book==null||a.Save!=save||!CaptureLedger.DigestId(a.Capture)||!book.Orders.TryGetValue(a.Capture,out var r)||
                r.Player!=command.Player.Id||a.Collection!=r.Collection||a.Individual!=r.Individual||a.Target!=r.Target||!network.CurrentMembership.Members.Contains(r.Player))
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"Only the original connected collection owner can attest this file step.");
            if(a.Stage!=r.Work||a.WorldEpoch!=r.WorldEpoch)return Fail<Unit>(CoreErrorCode.StaleRevision,"The original capture has advanced. Read its latest receipt.");
            if(a.Stage=="settle"&&RecheckPending(r).Work!="settle")return Fail<Unit>(CoreErrorCode.NeedsReconciliation,"The selected native save cannot confirm its original capture retirement.");
            if(a.Revision<0||a.Reason==null||a.Reason.Length>400)return Fail<Unit>(CoreErrorCode.InvalidInput,"Malformed capture document evidence.");
            if(Enum.TryParse(a.Result,out CaptureFileState state)&&Enum.IsDefined(typeof(CaptureFileState),state)&&a.Result==state.ToString())
                return Satisfies(a.Stage,state)&&a.Revision>0&&a.Revision>=r.FileRevision&&
                    (a.Stage!="reserve"||a.Revision>r.ExpectedRevision)&&(a.Stage!="individual"||a.Revision>r.FileRevision||r.Status==CaptureStatus.NeedsReconciliation)
                    ?Ok():Fail<Unit>(CoreErrorCode.Conflict,"The owned document has an incompatible state or revision.");
            if(a.Result=="uncertain"&&Named(a.Reason,400)||a.Result=="refused"&&a.Stage=="reserve"&&Named(a.Reason,400)||
                a.Result=="failed-reserved"&&a.Revision>0&&Named(a.Reason,400)||a.Result=="absent"&&a.Stage=="release"&&r.FileRevision==0)return Ok();
            return Fail<Unit>(CoreErrorCode.InvalidInput,"This proof cannot advance the current capture step.");
        }
        private Result<string> StageAck(IStagingContext stage,NetworkActionContext<Acknowledgment> command)
        {
            var a=command.Payload;var staged=operations.StageNativeStep(owner,stage,"capture/"+a.Capture,()=>ValidateAck(command),()=>ApplyAck(book!.Orders[a.Capture],a));
            return staged.IsSuccess?Result<string>.Success("{\"received\":true}"):Result<string>.Failure(staged.Error);
        }
        private void ApplyAck(CaptureOrder original,Acknowledgment a)
        {
            var r=original.Copy();r.Reason=a.Reason;
            switch(a.Result)
            {
                case "refused":r.Status=CaptureStatus.Rejected;r.Work="";break;
                case "uncertain":r.Status=CaptureStatus.NeedsReconciliation;break;
                case "failed-reserved":
                    if(!r.StartedRemoval&&(a.Stage=="individual"||a.Stage=="reserve")){r.Status=CaptureStatus.ReleasingSlot;r.Work="release";}
                    else r.Status=CaptureStatus.NeedsReconciliation;
                    break;
                case nameof(CaptureFileState.Reserved):
                    r.FileRevision=a.Revision;RollOnce(r);break;
                case nameof(CaptureFileState.AwaitingWorld):
                case nameof(CaptureFileState.Owned):
                case nameof(CaptureFileState.Consumed):
                    r.FileRevision=a.Revision;
                    if(!r.Passed){r.Status=CaptureStatus.NeedsReconciliation;r.Reason="The file has an individual without its original successful roll.";break;}
                    if(r.Retired&&a.Stage=="settle"){r.Work="";r.FileSettled=true;r.Status=CaptureStatus.Captured;}
                    else {r.Work="";r.Status=CaptureStatus.AwaitingRetirement;}
                    break;
                case nameof(CaptureFileState.Released):
                case "absent":
                    r.FileRevision=Math.Max(r.FileRevision,a.Revision);r.Work="";
                    r.Status=r.Roll.HasValue&&!r.Passed?CaptureStatus.RollFailed:CaptureStatus.Rejected;r.Reason=original.Reason;break;
            }
            if(CaptureLedger.Json(r)!=CaptureLedger.Json(original))Store(r);
        }
        private void RollOnce(CaptureOrder row)
        {
            ObserveTargets();
            if(row.Roll.HasValue)throw new InvalidOperationException("The original draw was already recorded.");
            if(!targets.TryGetValue(row.Target,out var t)||Battle?.InstanceId!=row.Battle||DateTime.UtcNow.Ticks>row.Deadline||
                book!.Orders.Values.Any(other=>other.Id!=row.Id&&other.Target==row.Target&&(other.HoldsTarget||other.Retired))||
                Remaining(row.Player,row.Battle,row.Policy,row.Budget)<RequiredPoints(row.AdmissionHp.HasValue?row.Chance:Chance(row.BaseChance,row.Bonus,t),row.SuccessCost,row.FailureCost))
            {row.Status=CaptureStatus.ReleasingSlot;row.Work="release";row.Reason="目标代次、尝试点或名额预检时间已失效，未掷骰。";return;}
            if(!row.AdmissionHp.HasValue)row.Chance=Chance(row.BaseChance,row.Bonus,t);
            row.Roll=CaptureLedger.Roll(book!,row.Id);row.Passed=row.Roll.Value<row.Chance;
            row.Cost=row.Passed?row.SuccessCost:row.FailureCost;row.Status=row.Passed?CaptureStatus.AwaitingIndividual:CaptureStatus.ReleasingSlot;
            row.Work=row.Passed?"individual":"release";row.Reason=row.Passed?"":"捕获检定未通过。";
        }
        private static int RequiredPoints(int chance,int success,int failure)=>chance==0?failure:chance==10000?success:Math.Max(success,failure);
    }
}
