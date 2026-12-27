using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Foundation.Storage;
using Newtonsoft.Json;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class FieldPermit
        {
            public string Id="",Room="",Nonce="",Member="",Target="",Field="",Signature="",Buff="",Ward="",From="",To="";
            public string CapBuff="",CapSource="";
            public int HealPercent,CapAmount;
            public long Members,Revision;
            public int Birth,Stacks;
        }
        private sealed class FieldOrder
        {
            public string Id="";
            public long Ordinal;
            public int Round;
            public FieldPermit Permit=null!;
        }
        private sealed class OwnerReceipt
        {
            public string Id="",Permit="",Room="",Actor="",Outcome="",ParentOrder="",ChildOverflow="";
            public long Members;
            public int Before,Input,Cap,Prior=-1,After=-1,Requested;
            public int MaximumHealth=-1,HealthBefore=-1,HealthAfter=-1,HealRequested,BonusBefore=-1,BonusAfter=-1;
            public string HealStatus="",BonusStatus="";
            public bool Round;
        }
        private sealed class ReceiptDelivery
        {
            internal OwnerReceipt Receipt=null!;internal NetworkTicket? Ticket;
            internal double Retry;
        }
        private IDisposable? fieldWriteProjection;
        private readonly Dictionary<(ScopeRef Scope,string Id),FieldPermit> fieldPermits=new Dictionary<(ScopeRef,string),FieldPermit>();
        private readonly Dictionary<(ScopeRef Scope,string Id),FieldOrder> fieldOrders=new Dictionary<(ScopeRef,string),FieldOrder>();
        private readonly Dictionary<(ScopeRef Scope,string Id),OwnerReceipt> fieldCompletions=new Dictionary<(ScopeRef,string),OwnerReceipt>();
        private readonly Dictionary<(ScopeRef Scope,string Id),ReceiptDelivery> fieldReturn=new Dictionary<(ScopeRef,string),ReceiptDelivery>();
        private readonly Dictionary<(ScopeRef Scope,string Seat),long> fieldOrderHead=new Dictionary<(ScopeRef,string),long>();
        private readonly Dictionary<(ScopeRef Scope,string Seat),long> fieldOrderRead=new Dictionary<(ScopeRef,string),long>();

        private static string PermitId(FieldPermit p)=>AtomicFileStore.Key(JsonConvert.SerializeObject(new object[]{
            p.Room,p.Members,p.Nonce,p.Member,p.Target,p.Birth,p.Field,p.Signature,p.Revision,p.Stacks,p.Buff,p.Ward,p.From,p.To,
            p.HealPercent,p.CapBuff,p.CapAmount,p.CapSource}));
        private static string FieldSeat(FieldPermit p)=>p.Nonce+"/"+p.Member;
        private bool CurrentSeat(ScopeRef scope,FieldPermit p)
        {
            var room=network.CurrentMembership;
            return scopes.IsLive(scope)&&cards.Current.Equals(scope)&&p.Room==room.RoomId&&p.Members==room.Generation&&
                fieldSlots.TryGetValue(scope,out var s)&&s.Nonce==p.Nonce;
        }
        private FieldPermit? HostPermit(ScopeRef scope,Slot slot,StatusManager target,FieldRule rule)
        {
            string? member=FieldOwner(target);var parameters=rule.Spec.Effects;
            if(member==null||parameters==null||slot.State.Field!=rule.Spec.Field||slot.State.Stacks<1)return null;
            ObserveFieldBody(target);
            if(!fieldBodies.TryGetValue((scope,target.InstanceId),out var body)||!ReferenceEquals(body.Status,target))return null;
            var p=new FieldPermit{Room=slot.Room,Members=slot.Membership,Nonce=slot.Nonce,Member=member,Target=target.InstanceId,
                Birth=body.Birth,Field=slot.State.Field,Signature=rule.Signature,Revision=slot.State.Revision,Stacks=slot.State.Stacks,
                Buff=parameters.RoundBuff??"",Ward=parameters.ProtectedBy??"",From=parameters.OverflowFrom??"",To=parameters.OverflowTo??""};
            p.HealPercent=parameters.HealPercentPerStack;
            if(parameters.AtMaximumBuff is string extra&&slot.State.Stacks==rule.Spec.Maximum)
            {
                p.CapBuff=extra;p.CapAmount=parameters.AtMaximumAmount;
                p.CapSource=HealingBonusSource(extra);
            }
            p.Id=PermitId(p);
            if(fieldPermits.TryGetValue((scope,p.Id),out var original))return original;
            fieldPermits.Add((scope,p.Id),p);return p;
        }
        private bool MatchesFieldBody(ScopeRef scope,FieldPermit permit,StatusManager native)
        {
            ObserveFieldBody(native);
            return permit.Target==native.InstanceId&&permit.Member==FieldOwner(native)&&fieldBodies.TryGetValue((scope,permit.Target),out var original)&&
                original.Birth==permit.Birth&&ReferenceEquals(original.Status,native);
        }
        private FieldPermit? OriginalFieldPermit(ScopeRef scope,StatusManager target)
        {
            if(executingFieldPermit is FieldPermit exact&&CurrentSeat(scope,exact)&&MatchesFieldBody(scope,exact,target))return exact;
            Slot slot;
            if(IsFieldAuthority)slot=FieldSlot(scope);
            else if(!fieldSlots.TryGetValue(scope,out slot)||slot.Room!=network.CurrentMembership.RoomId||slot.Membership!=network.CurrentMembership.Generation)return null;
            if(!fieldRules.TryGetValue(slot.State.Field,out var rule)||slot.State.Stacks<1)return null;
            if(IsFieldAuthority)return HostPermit(scope,slot,target,rule);
            return fieldPermits.Values.FirstOrDefault(p=>p.Nonce==slot.Nonce&&p.Revision==slot.State.Revision&&p.Signature==rule.Signature&&
                p.Member==scopes.LocalPlayer.Id&&MatchesFieldBody(scope,p,target));
        }
        private void IssueFieldRound(ScopeRef scope,FieldPermit permit)
        {
            var seat=(scope,FieldSeat(permit));fieldOrderHead.TryGetValue(seat,out long prior);
            var row=new FieldOrder{Id=Guid.NewGuid().ToString("N"),Ordinal=checked(prior+1),Permit=permit,Round=opening?.Number??0};
            fieldOrderHead[seat]=row.Ordinal;fieldOrders[(scope,row.Id)]=row;
            if(opening is {Issued:true,Ready:false} window&&scope.Equals(window.Scope))window.Orders.Add(row.Id);
            if(permit.Member==scopes.LocalPlayer.Id)ApplyRoundOrder(scope,row);
        }
        private static OwnerReceipt NewFieldReceipt(FieldPermit p,string id,bool round)=>new OwnerReceipt{
            Id=id,Permit=p.Id,Room=p.Room,Members=p.Members,Actor=p.Member,Round=round};
        private void ApplyRoundOrder(ScopeRef scope,FieldOrder row)
        {
            var p=row.Permit;
            if(p.Member!=scopes.LocalPlayer.Id||!CurrentSeat(scope,p)||fieldCompletions.ContainsKey((scope,row.Id))||fieldReturn.ContainsKey((scope,row.Id)))return;
            var seat=(scope,FieldSeat(p));fieldOrderRead.TryGetValue(seat,out long prior);if(row.Ordinal!=prior+1)return;
            if(opening is not {} round||!round.Scope.Equals(scope)||row.Round>round.Number)return;
            // Reserve this original before native AddBuff can reenter a round or a projection.
            fieldOrderRead[seat]=row.Ordinal;
            var receipt=NewFieldReceipt(p,row.Id,true);receipt.Requested=p.Stacks;
            if(row.Round!=round.Number||round.Ready||!ReferenceEquals(round.Turn,NativeTurn.GetValue(round.Fight)))
            {receipt.Outcome="OriginalTargetUnavailable";CompleteOwnerWrite(scope,receipt);return;}
            var fight=FightManager.Instance;
            if(fight==null||fight.IsFake||fight.statuses==null||!fight.statuses.TryGetValue(p.Target,out var body)||!Living(fight,body)||
                !MatchesFieldBody(scope,p,body)||!IsLocalBuffOwner(body))
            {receipt.Outcome="OriginalTargetUnavailable";CompleteOwnerWrite(scope,receipt);return;}
            if(Protected(body,p)){receipt.Outcome="Protected";CompleteOwnerWrite(scope,receipt);return;}
            if(p.HealPercent>0){ApplyFieldHealing(scope,p,body,receipt);return;}
            ApplyOnOwner(scope,p,body,receipt,p.Buff,p.Stacks);
        }
        private void ApplyOnOwner(ScopeRef scope,FieldPermit p,StatusManager native,OwnerReceipt receipt,string buff,int amount)
        {
            receipt.Requested=amount;
            if(!NativeBuffExists(buff)){receipt.Outcome="MissingBuff";CompleteOwnerWrite(scope,receipt);return;}
            var previous=executingFieldPermit;var previousBar=awaitingRoundBar;var previousReceipt=executingRoundReceipt;
            executingFieldPermit=p;awaitingRoundBar=receipt.Round;executingRoundReceipt=receipt.Round?receipt:null;
            try
            {
                receipt.Prior=native.GetBuff(buff)?.buffConfig?.Level??0;
                if(native.AddBuff(buff,amount)==null){receipt.Outcome="ObservationIncomplete";return;}
                receipt.After=native.GetBuff(buff)?.buffConfig?.Level??0;
                receipt.Outcome="NativeReturned";
            }
            catch(Exception error)
            {
                receipt.Outcome="ObservationIncomplete";
                Diag.For(log, "field.owner-write-failed")?.Write(("original", receipt.Id), ("reason", error.GetBaseException()));
            }
            finally{executingFieldPermit=previous;awaitingRoundBar=previousBar;executingRoundReceipt=previousReceipt;CompleteOwnerWrite(scope,receipt);}
        }
        private void CompleteOwnerWrite(ScopeRef scope,OwnerReceipt receipt)
        {
            if(IsFieldAuthority)StoreFieldCompletion(scope,receipt);
            else fieldReturn[(scope,receipt.Id)]=new ReceiptDelivery{Receipt=receipt};
        }
        private void StoreFieldCompletion(ScopeRef scope,OwnerReceipt receipt)
        {
            if(fieldCompletions.ContainsKey((scope,receipt.Id)))return;
            fieldCompletions[(scope,receipt.Id)]=receipt;
            ConfirmLateReceipt(scope,receipt);
            Diag.For(log, "field.owner-receipt")?.Write(
                ("original", receipt.Id), ("permit", receipt.Permit), ("actor", receipt.Actor),
                ("round", receipt.Round), ("requested", receipt.Requested), ("before", receipt.Prior),
                ("after", receipt.After), ("result", receipt.Outcome));
            if(receipt.Round)network.ProjectionsChanged();
        }
        private void ConfigureFieldWrites()
        {
            var action=commands.RegisterNetworkAction<OwnerReceipt>(new NetworkActionSpec("NativeFieldOwnerReceipt",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Field.AuthenticatedStatusOwner.v1","Field.RecordOriginalWrite.v1","Field.OwnerReceipt.v1"),ValidateFieldReceipt,(stage,context)=>{
                var p=context.Payload;
                if(fieldCompletions.ContainsKey((context.Scope,p.Id)))return NetworkCommandWire.TextReceipt(p.Id);
                var change=transactions.StageMemory(system,stage,"career/field-write/"+p.Id,()=>ValidateFieldReceipt(context),()=>StoreFieldCompletion(context.Scope,p));
                return change.IsSuccess?NetworkCommandWire.TextReceipt(p.Id):Result<string>.Failure(change.Error);
            });
            if(!action.IsSuccess)throw new InvalidOperationException(action.Error.Message);
            ConfigureOverflowAdmission();
            fieldWriteProjection=network.RegisterMemberProjection("Combat.FieldOwner.v1",PublishFieldWrites,ReceiveFieldWrites);
        }
        private Result<Unit> ValidateFieldReceipt(NetworkActionContext<OwnerReceipt> c)
        {
            var p=c.Payload;var m=network.CurrentMembership;
            if(p==null||!m.Connected||!m.IsHost||!scopes.IsLive(c.Scope)||c.Scope.Kind!=ScopeKind.Battle||p.Room!=m.RoomId||p.Members!=m.Generation||
                c.Player.Id!=p.Actor||!Guid.TryParseExact(p.Id,"N",out _)||c.IntentId!="field-owner/"+p.Id||p.Permit==null||
                !fieldPermits.TryGetValue((c.Scope,p.Permit),out var permit)||permit.Member!=p.Actor||permit.Room!=p.Room||permit.Members!=p.Members)
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"The original room, field permit and native owner must agree.");
            if(fieldCompletions.TryGetValue((c.Scope,p.Id),out var old))
                return JsonConvert.SerializeObject(old)==JsonConvert.SerializeObject(p)?Result<Unit>.Success(Unit.Value):
                    Result<Unit>.Failure(CoreErrorCode.Conflict,"This original field write already has a different receipt.");
            if(p.Round)
            {
                if(!fieldOrders.TryGetValue((c.Scope,p.Id),out var order)||order.Permit.Id!=p.Permit||p.Requested!=permit.Stacks)
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"No matching host round order for this original unit.");
                if(permit.HealPercent>0)return ValidateFieldHealing(permit,p);
            }
            else if(!overflowAdmissions.TryGetValue((c.Scope,p.Id),out var input)||!SameOverflow(input,p)||fieldOrders.ContainsKey((c.Scope,p.Id))||permit.To.Length==0||p.Cap<1||p.Before<0||p.Before>p.Cap||p.Input<1||p.Requested<1||
                p.Requested!=Math.Min(int.MaxValue,(long)p.Before+p.Input-p.Cap))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"The original clamped input does not account for this overflow.");
            if(p.Outcome!="NativeReturned"&&p.Outcome!="MissingBuff"&&p.Outcome!="ObservationIncomplete"&&
                (p.Outcome!="Protected"&&p.Outcome!="OriginalTargetUnavailable")||
                p.Outcome=="NativeReturned"&&(p.Prior<0||p.After<0))
                return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Missing actual write outcome.");
            return Result<Unit>.Success(Unit.Value);
        }
        private IReadOnlyDictionary<string,string> PublishFieldWrites(ScopeRef scope,string member)
        {
            var result=new Dictionary<string,string>();
            if(scope.Kind!=ScopeKind.Battle||!IsFieldAuthority||FightManager.Instance is not FightManager f||f.IsFake||f.statuses==null)return result;
            var slot=FieldSlot(scope);
            if(fieldRules.TryGetValue(slot.State.Field,out var rule)&&rule.Spec.Effects!=null&&slot.State.Stacks>0)
                foreach(var body in f.statuses.Values.Where(u=>u!=null&&Living(f,u)&&FieldOwner(u)==member).Distinct())
                {
                    var p=HostPermit(scope,slot,body,rule);if(p!=null)result["p/"+p.Id]=JsonConvert.SerializeObject(p);
                }
            foreach(var row in fieldOrders.Where(x=>x.Key.Scope.Equals(scope)&&x.Value.Permit.Nonce==slot.Nonce&&x.Value.Permit.Member==member&&
                !fieldCompletions.ContainsKey(x.Key)).Select(x=>x.Value))
                result["r/"+row.Id]=JsonConvert.SerializeObject(row);
            return result;
        }
        private void ReceiveFieldWrites(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            var room=network.CurrentMembership;
            if(!room.Connected||room.IsHost||scope.Kind!=ScopeKind.Battle)return;
            foreach(var item in delta.Where(x=>x.Value!=null))
            {
                bool order=item.Key.StartsWith("r/",StringComparison.Ordinal);
                if(!order&&!item.Key.StartsWith("p/",StringComparison.Ordinal))continue;
                var row=order?JsonConvert.DeserializeObject<FieldOrder>(item.Value!):null;
                var p=order?row?.Permit:JsonConvert.DeserializeObject<FieldPermit>(item.Value!);
                if(p==null||p.Room!=room.RoomId||p.Members!=room.Generation||p.Member!=scopes.LocalPlayer.Id||p.Birth<1||p.Stacks<1||
                    !Guid.TryParseExact(p.Nonce,"N",out _)||p.Id!=PermitId(p)||!ValidId(p.Target)||
                    (order?row==null||row.Round<1||row.Ordinal<1||!Guid.TryParseExact(row.Id,"N",out _)||item.Key!="r/"+row.Id:item.Key!="p/"+p.Id))continue;
                fieldPermits[(scope,p.Id)]=p;
                if(row!=null&&!fieldCompletions.ContainsKey((scope,row.Id)))fieldOrders[(scope,row.Id)]=row;
            }
        }
        private void PumpFieldWrites()
        {
            if(cards.Current is not ScopeRef scope||!scopes.IsLive(scope)||FightManager.Instance is not FightManager fight||fight.IsFake)return;
            var room=network.CurrentMembership;
            if(fight.statuses!=null)foreach(var body in fight.statuses.Values)
            {
                if(body==null||string.IsNullOrEmpty(body.InstanceId))continue;
                ObserveFieldBody(body);
            }
            ReadExistingRoundBuffs(fight);
            bool refresh=fieldBodiesDirty;fieldBodiesDirty=false;
            if(IsFieldAuthority){if(refresh&&room.Connected)network.ProjectionsChanged();return;}
            PumpOverflowAdmissions(scope);
            foreach(var order in fieldOrders.Where(x=>x.Key.Scope.Equals(scope)).Select(x=>x.Value).OrderBy(x=>x.Ordinal).ToArray())ApplyRoundOrder(scope,order);
            foreach(var kv in fieldReturn.Where(x=>x.Key.Scope.Equals(scope)).ToArray())
            {
                var delivery=kv.Value;var receipt=delivery.Receipt;
                if(receipt.Room!=room.RoomId||receipt.Members!=room.Generation||receipt.Actor!=room.LocalMember)
                {fieldReturn.Remove(kv.Key);continue;}
                if(delivery.Retry>UnityEngine.Time.realtimeSinceStartup)continue;
                delivery.Retry=UnityEngine.Time.realtimeSinceStartup+.5;
                if(delivery.Ticket!=null)
                {
                    var previous=commands.GetNetworkResult(delivery.Ticket);
                    if(previous.IsSuccess&&previous.Value.Status!=OperationStatus.Accepted)
                    {
                        if(previous.Value.Status==OperationStatus.Committed)fieldCompletions[kv.Key]=receipt;
                        else
                        {
                            if(!string.IsNullOrEmpty(receipt.ChildOverflow))pendingOverflows.Remove((scope,receipt.ChildOverflow));
                            Diag.For(log, "field.owner-receipt-rejected")?.Write(("original", receipt.Id), ("reason", previous.Value.Status));
                        }
                        fieldReturn.Remove(kv.Key);continue;
                    }
                }
                var sent=commands.SubmitNetworkAction(new NetworkActionRequest<OwnerReceipt>(system.Provider.Value+"/NativeFieldOwnerReceipt",1,scope,"field-owner/"+receipt.Id,receipt));
                if(sent.IsSuccess)delivery.Ticket=sent.Value;
            }
        }
        private void ReleaseFieldWrites(ScopeRef scope)
        {
            ReleaseOverflowAdmissions(scope);
            foreach(var k in fieldBodies.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldBodies.Remove(k);
            foreach(var k in fieldPermits.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldPermits.Remove(k);
            foreach(var k in fieldOrders.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldOrders.Remove(k);
            foreach(var k in fieldCompletions.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldCompletions.Remove(k);
            foreach(var k in fieldReturn.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldReturn.Remove(k);
            foreach(var k in fieldOrderHead.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldOrderHead.Remove(k);
            foreach(var k in fieldOrderRead.Keys.Where(k=>k.Scope.Equals(scope)).ToArray())fieldOrderRead.Remove(k);
        }
    }
}
