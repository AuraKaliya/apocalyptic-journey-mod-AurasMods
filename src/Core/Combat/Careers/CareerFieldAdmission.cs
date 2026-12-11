using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private bool awaitingRoundBar;
        internal string? BindRoundBar(StatusManager? target,string buff,int amount)
        {
            var receipt=executingRoundReceipt;var permit=executingFieldPermit;
            if(!awaitingRoundBar||receipt==null||permit==null||target==null||permit.Target!=target.InstanceId||permit.Buff!=buff||receipt.Requested!=amount)return null;
            awaitingRoundBar=false;return receipt.Id;
        }
        private OwnerReceipt? executingRoundReceipt;
        private sealed class PendingOverflow
        {
            internal OwnerReceipt Input=null!;
            internal FieldPermit Permit=null!;
            internal StatusManager Body=null!;
            internal NetworkTicket? Ticket;
            internal double Retry;
        }
        private readonly Dictionary<(ScopeRef Scope,string Id),OwnerReceipt> overflowAdmissions=new Dictionary<(ScopeRef,string),OwnerReceipt>();
        private readonly Dictionary<(ScopeRef Scope,string Id),PendingOverflow> pendingOverflows=new Dictionary<(ScopeRef,string),PendingOverflow>();
        private static bool SameOverflow(OwnerReceipt a,OwnerReceipt b)=>a.Id==b.Id&&a.Permit==b.Permit&&a.Room==b.Room&&a.Members==b.Members&&
            a.Actor==b.Actor&&a.Before==b.Before&&a.Input==b.Input&&a.Cap==b.Cap&&a.Requested==b.Requested&&a.ParentOrder==b.ParentOrder;
        private Result<Unit> AdmitOverflow(ScopeRef scope,string member,OwnerReceipt input)
        {
            if(input==null||!Guid.TryParseExact(input.Id,"N",out _)||input.Permit==null||input.ParentOrder==null||input.Actor!=member||input.Round||
                !fieldPermits.TryGetValue((scope,input.Permit),out var permit)||!CurrentSeat(scope,permit)||permit.Member!=member||
                input.Room!=permit.Room||input.Members!=permit.Members||permit.To.Length==0||input.Cap<1||input.Input<1||input.Before<0||input.Before>input.Cap||
                input.Requested<1||input.Requested!=Math.Min(int.MaxValue,(long)input.Before+input.Input-input.Cap))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The original overflow evidence or its native owner is unavailable.");
            if(overflowAdmissions.TryGetValue((scope,input.Id),out var accepted))
                return SameOverflow(accepted,input)?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"The overflow input changed.");
            var slot=FieldSlot(scope);
            bool originalRound=input.ParentOrder.Length>0&&fieldOrders.TryGetValue((scope,input.ParentOrder),out var order)&&order.Permit.Id==permit.Id&&
                input.Input==permit.Stacks&&
                ((fieldCompletions.TryGetValue((scope,input.ParentOrder),out var parent)&&parent.Round&&parent.ChildOverflow==input.Id)||
                (executingRoundReceipt?.Id==input.ParentOrder&&executingRoundReceipt.ChildOverflow==input.Id));
            bool current=slot.State.Field==permit.Field&&slot.State.Revision==permit.Revision&&
                fieldRules.TryGetValue(permit.Field,out var rule)&&rule.Signature==permit.Signature;
            if(!originalRound&&!current)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The host replaced the original field before admitting this input.");
            var fight=FightManager.Instance;
            if(fight==null||fight.statuses==null||!fight.statuses.TryGetValue(permit.Target,out var body)||!Living(fight,body)||!MatchesFieldBody(scope,permit,body))
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The original unit left before the overflow was admitted.");
            return Result<Unit>.Success(Unit.Value);
        }
        private void ConfigureOverflowAdmission()
        {
            Result<Unit> Validate(NetworkActionContext<OwnerReceipt> c)
            {
                if(c.Payload==null||c.IntentId!="field-overflow/"+c.Payload.Id||!IsFieldAuthority)
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"Invalid field overflow intent.");
                return AdmitOverflow(c.Scope,c.Player.Id,c.Payload);
            }
            var registration=commands.RegisterNetworkAction<OwnerReceipt>(new NetworkActionSpec("AdmitFieldOverflow",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Field.OriginalOverflow.v1","Field.ConfirmCurrentField.v1","Field.OverflowPermit.v1"),Validate,(stage,c)=>{
                var input=c.Payload;
                var write=transactions.StageMemory(system,stage,"field/overflow/"+input.Id,()=>Validate(c),()=>overflowAdmissions[(c.Scope,input.Id)]=input);
                return write.IsSuccess?NetworkCommandWire.TextReceipt(input.Id):Result<string>.Failure(write.Error);
            });
            if(!registration.IsSuccess)throw new InvalidOperationException(registration.Error.Message);
        }
        private void RequestOverflow(ScopeRef scope,FieldPermit permit,StatusManager body,OwnerReceipt input)
        {
            if(IsFieldAuthority)
            {
                var valid=AdmitOverflow(scope,permit.Member,input);
                if(valid.IsSuccess){overflowAdmissions[(scope,input.Id)]=input;ApplyOnOwner(scope,permit,body,input,permit.To,input.Requested);}
                else Diag.For(log, "field.overflow-declined")?.Write(("original", input.Id), ("reason", valid.Error.Message));
                return;
            }
            pendingOverflows[(scope,input.Id)]=new PendingOverflow{Input=input,Permit=permit,Body=body};
        }
        private void PumpOverflowAdmissions(ScopeRef scope)
        {
            foreach(var item in pendingOverflows.Where(x=>x.Key.Scope.Equals(scope)).ToArray())
            {
                var job=item.Value;var input=job.Input;
                if(!CurrentSeat(scope,job.Permit)){pendingOverflows.Remove(item.Key);continue;}
                if(input.ParentOrder.Length>0&&!fieldCompletions.ContainsKey((scope,input.ParentOrder)))continue;
                if(UnityEngine.Time.realtimeSinceStartup<job.Retry)continue;
                job.Retry=UnityEngine.Time.realtimeSinceStartup+.2;
                if(job.Ticket==null)
                {
                    var sent=commands.SubmitNetworkAction(new NetworkActionRequest<OwnerReceipt>(system.Provider.Value+"/AdmitFieldOverflow",1,scope,"field-overflow/"+input.Id,input));
                    if(sent.IsSuccess)job.Ticket=sent.Value;
                    continue;
                }
                var result=commands.GetNetworkResult(job.Ticket);
                if(!result.IsSuccess){job.Ticket=null;continue;}
                if(result.Value.Status==OperationStatus.Accepted)continue;
                pendingOverflows.Remove(item.Key);
                if(result.Value.Status!=OperationStatus.Committed)
                {Diag.For(log, "field.overflow-declined")?.Write(("original", input.Id), ("reason", result.Value.Status));continue;}
                var fight=FightManager.Instance;
                if(fight==null||!Living(fight,job.Body)||!MatchesFieldBody(scope,job.Permit,job.Body)||!IsLocalBuffOwner(job.Body))
                {input.Outcome="OriginalTargetUnavailable";CompleteOwnerWrite(scope,input);continue;}
                if(Protected(job.Body,job.Permit)){input.Outcome="Protected";CompleteOwnerWrite(scope,input);continue;}
                ApplyOnOwner(scope,job.Permit,job.Body,input,job.Permit.To,input.Requested);
            }
        }
        private void ReleaseOverflowAdmissions(ScopeRef scope)
        {
            foreach(var k in pendingOverflows.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())pendingOverflows.Remove(k);
            foreach(var k in overflowAdmissions.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())overflowAdmissions.Remove(k);
        }
    }
}
