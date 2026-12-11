using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.SharedInventory
{
    internal sealed partial class SharedInventoryService
    {
        private sealed class ClaimRequest
        {public string Stock="",Generation="",Beneficiary="";public long Revision;public string[] Items=Array.Empty<string>();}
        private sealed class Confirmation
        {public string Claim="",Item="";public SharedClaimState State;public long Revision;public MealVitals? Before,After;}
        internal string ClaimIdentity(string player,string intent)=>SharedLedger.Key(save,player,intent);
        private string ClaimKey(NetworkActionContext<ClaimRequest> action)=>ClaimIdentity(action.Player.Id,action.IntentId);
        private static string Fingerprint(ClaimRequest req)=>SharedLedger.Key(req.Stock,req.Generation,req.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture),req.Beneficiary,SharedLedger.Json(req.Items));
        private Result<Unit> Validate(NetworkActionContext<ClaimRequest> action)
        {
            var ready=Prepare(action.Scope);if(!ready.IsSuccess)return ready;
            var req=action.Payload;var membership=network.CurrentMembership;
            if(!Host||!Key(req.Stock)||!Key(req.Generation)||!Key(req.Beneficiary)||req.Revision<1||req.Items==null||req.Items.Length<1||req.Items.Length>64||req.Items.Any(id=>!Key(id))||req.Items.Distinct().Count()!=req.Items.Length)
                return Error<Unit>(CoreErrorCode.InvalidInput,"Malformed shared inventory request.");
            if(!membership.Members.Contains(req.Beneficiary)||!action.IsHostPlayer&&action.Player.Id!=req.Beneficiary)return Error<Unit>(CoreErrorCode.NotAuthorized,"Only the recipient or host can claim a live member's share.");
            if(book!.Claims.TryGetValue(ClaimKey(action),out var old))return old.Fingerprint==Fingerprint(req)?Pass():Error<Unit>(CoreErrorCode.Conflict,"The same intent already names different items or a different recipient.");
            if(!views.TryGetValue(req.Stock,out var view)||view.Generation!=req.Generation)return Error<Unit>(CoreErrorCode.ScopeClosed,"The offered inventory closed or was replaced.");
            if(req.Items.All(id=>view.Items.All(i=>i.Id!=id)))return Error<Unit>(CoreErrorCode.SourceUnavailable,view.Kind==SharedItemKind.NativeFood?"食物已被取用。":"共享物品已被领取。");
            return view.Revision!=req.Revision?Error<Unit>(CoreErrorCode.StaleRevision,"The shared inventory changed. Read its current revision."):Pass();
        }
        private Result<string> Stage(IStagingContext write,NetworkActionContext<ClaimRequest> action)
        {
            var req=action.Payload;string id=ClaimKey(action);
            if(book!.Claims.TryGetValue(id,out var original))return Result<string>.Success(ClaimJson(original));
            var view=views[req.Stock];
            var record=new ClaimRecord{Id=id,Save=save,Stock=req.Stock,Generation=req.Generation,Kind=view.Kind,Actor=action.Player.Id,Recipient=req.Beneficiary,
                Operation=write.Operation.Value,Sequence=action.AdmissionSequence,Fingerprint=Fingerprint(req)};
            foreach(string item in req.Items)
            {
                var actual=view.Items.SingleOrDefault(x=>x.Id==item);
                record.Entries.Add(actual==null?new MealEntry{Item=new StockItem{Id=item},State=SharedClaimState.Rejected,Reason="The original item was already taken."}:
                    new MealEntry{Item=actual,State=SharedClaimState.Reserved});
            }
            var stage=operations.StageNativeStep(owner,write,"SharedInventory/"+SharedLedger.Key(save,req.Stock),()=>Validate(action),()=>{
                book.Claims.Add(id,record);
                if(record.Kind==SharedItemKind.Entitlement)
                    foreach(var entry in record.Entries.Where(e=>e.State==SharedClaimState.Reserved)){entry.Removed=true;entry.State=SharedClaimState.Delivered;}
                Persist();
                if(record.Kind==SharedItemKind.NativeFood)TakeReserved(record);
                SyncStocks();
                Diag.For(log, "shared-inventory.claim")?.Write(
                    ("id", id), ("actor", action.Player.Id), ("beneficiary", req.Beneficiary),
                    ("admission", record.Sequence), ("stock", record.Stock), ("items", string.Join(",",record.Entries.Select(e=>e.Item.Id+"/"+e.State))));
            });
            return stage.IsSuccess?Result<string>.Success(ClaimJson(record)):Result<string>.Failure(stage.Error);
        }
        private static string ClaimJson(ClaimRecord claim)=>new JObject{["claimId"]=claim.Id,["operation"]=claim.Operation,["beneficiary"]=claim.Recipient,["admission"]=claim.Sequence}.ToString(Formatting.None);
        private void RecoverReserved()
        {
            foreach(var record in book!.Claims.Values.Where(c=>c.Entries.Any(e=>e.State==SharedClaimState.Reserved)).ToArray())
                if(record.Kind==SharedItemKind.NativeFood&&network.CurrentMembership.Members.Contains(record.Recipient))TakeReserved(record);
            if(host is INativeMealCheckpoint checkpoint)
            foreach(var record in book.Claims.Values.Where(c=>c.Kind==SharedItemKind.NativeFood))
            foreach(var entry in record.Entries.Where(e=>e.AwaitingNativeCheckpoint&&e.Before!=null&&e.After!=null))
            {
                var proof=new MealProof{Save=record.Save,Player=record.Recipient,Claim=record.Id,Item=entry.Item.Id,State=SharedClaimState.Delivered,Before=entry.Before,After=entry.After};
                var saved=checkpoint.Checkpoint(NativeMark(record,entry,record.Recipient),proof);if(!saved.IsSuccess)continue;
                entry.AwaitingNativeCheckpoint=false;entry.State=SharedClaimState.Delivered;entry.EvidenceRevision++;entry.Reason="";Persist();
            }
        }
        private void TakeReserved(ClaimRecord record)
        {
            foreach(var entry in record.Entries.Where(e=>e.State==SharedClaimState.Reserved).ToArray())
            {
                // A reset may generate an entirely new stock. Only the exact original instance proves that the first write is still needed.
                if(host!.RestWindow==0)continue;
                var stock=host.ReadStock().SingleOrDefault(i=>i.Id==entry.Item.Id);
                if(stock==null||stock.Definition!=entry.Item.Definition||stock.Hp!=entry.Item.Hp||stock.Max!=entry.Item.Max)
                {entry.State=SharedClaimState.NeedsReconciliation;entry.Reason="The original food was reserved, but its native disposition is unknown.";Persist();continue;}
                Result<Unit> result;
                try{result=host.Remove(entry.Item,record.Recipient);}
                catch(Exception ex){result=Error<Unit>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
                if(result.IsSuccess){entry.Removed=true;entry.State=SharedClaimState.AwaitingBeneficiary;}
                else{entry.State=SharedClaimState.NeedsReconciliation;entry.Reason=result.Error.Message;}
                Persist();
            }
        }
        private void DeliverPending(ScopeRef scope)
        {
            string player=network.CurrentMembership.LocalMember;if(string.IsNullOrEmpty(save)||host!.Player!=player)return;
            var claims=Host?book!.Claims.Values:copies.Values;
            foreach(var record in claims.Where(c=>c.Save==save&&c.Kind==SharedItemKind.NativeFood&&c.Recipient==player).ToArray())
            foreach(var entry in record.Entries.Where(e=>e.Removed&&e.State!=SharedClaimState.Rejected).ToArray())
            {
                var ackKey=SharedLedger.Key(record.Id,entry.Item.Id);var markKey=NativeMark(record,entry,player);string? mark=host.ReadMark(markKey);
                string version=entry.EvidenceRevision+"/"+entry.State+"/"+mark;
                if(acknowledgments.TryGetValue(ackKey,out var observed)&&observed==version)continue;
                if(entry.State==SharedClaimState.NeedsReconciliation&&string.IsNullOrEmpty(mark)){acknowledgments[ackKey]=version;continue;}
                var proof=DeliverOnce(record,entry,player);
                if(proof.State==entry.State){acknowledgments[ackKey]=version;continue;}
                var confirm=new Confirmation{Claim=record.Id,Item=entry.Item.Id,State=proof.State,Before=proof.Before,After=proof.After,Revision=entry.EvidenceRevision};
                var request=new NetworkActionRequest<Confirmation>(SystemId+"/ConfirmMeal",1,scope,"meal/"+ackKey+"/"+entry.EvidenceRevision+"/"+(int)proof.State,confirm);
                var sent=commands.SubmitNetworkAction(request);if(!sent.IsSuccess)continue;
                acknowledgments[ackKey]=version;
                IDisposable? observer=null;bool terminal=false;
                var watched=commands.ObserveNetworkResult(sent.Value,r=>{
                    if(r.Status==OperationStatus.Accepted)return;terminal=true;observer?.Dispose();
                    if(r.Status!=OperationStatus.Committed)Diag.For(log, "shared-inventory.confirm-deferred")?.Write(("claim", record.Id), ("reason", r.Error?.Message));
                });
                if(watched.IsSuccess){observer=watched.Value;if(terminal)observer.Dispose();}
            }
        }
        private static string NativeMark(ClaimRecord record,MealEntry entry,string player)=>"Aura.Core.SharedInventory."+SharedLedger.Key(record.Save,player,record.Id,entry.Item.Id);
        private MealProof DeliverOnce(ClaimRecord record,MealEntry entry,string player)
        {
            var key=NativeMark(record,entry,player);
            var durable=journal.ReadProof(record.Save,player,record.Id,entry.Item.Id);
            string? mark=host!.ReadMark(key);
            if(!string.IsNullOrEmpty(mark))
            {
                var embedded=SharedLedger.Decode<MealProof>(mark!);
                if(embedded.Claim!=record.Id||embedded.Item!=entry.Item.Id||embedded.Save!=record.Save||embedded.Player!=player||
                    embedded.State!=SharedClaimState.Delivered||embedded.Before==null||embedded.After==null)throw new InvalidDataException("The native meal evidence has a different identity.");
                if(durable?.State!=SharedClaimState.Delivered)journal.WriteProof(embedded);return embedded;
            }
            if(durable!=null||entry.State==SharedClaimState.Delivered)
            {
                // No present wallet/health value can prove this particular meal was applied or rolled back.
                durable??=new MealProof{Save=record.Save,Player=player,Claim=record.Id,Item=entry.Item.Id,Before=entry.Before??host.ReadVitals()};
                if(durable.State!=SharedClaimState.NeedsReconciliation){durable.State=SharedClaimState.NeedsReconciliation;journal.WriteProof(durable);}return durable;
            }
            var proof=new MealProof{Save=record.Save,Player=player,Claim=record.Id,Item=entry.Item.Id,Before=host.ReadVitals()};
            journal.WriteProof(proof);
            try
            {
                host.Apply(entry.Item,player);proof.After=host.ReadVitals();proof.State=SharedClaimState.Delivered;
                host.Mark(key,SharedLedger.Json(proof));
            }
            catch(Exception ex){proof.State=SharedClaimState.NeedsReconciliation;Diag.For(log, "shared-inventory.benefit-uncertain")?.Write(("claim", record.Id), ("reason", ex.GetBaseException()));}
            journal.WriteProof(proof);
            Diag.For(log, "shared-inventory.native-benefit")?.Write(
                ("claim", record.Id), ("item", entry.Item.Id), ("player", player),
                ("before", proof.Before.Health + "/" + proof.Before.Maximum), ("after", proof.After?.Health + "/" + proof.After?.Maximum), ("state", proof.State));
            return proof;
        }
        private Result<Unit> ValidateAck(NetworkActionContext<Confirmation> action)
        {
            var ready=Prepare(action.Scope);if(!ready.IsSuccess)return ready;var msg=action.Payload;
            if(!Host||!Key(msg.Claim)||!Key(msg.Item)||!book!.Claims.TryGetValue(msg.Claim,out var claim)||claim.Recipient!=action.Player.Id||claim.Kind!=SharedItemKind.NativeFood)
                return Error<Unit>(CoreErrorCode.NotAuthorized,"Only the original meal recipient may acknowledge this claim.");
            var entry=claim.Entries.SingleOrDefault(e=>e.Item.Id==msg.Item);
            if(entry==null||!entry.Removed||msg.Before==null||msg.State!=SharedClaimState.Delivered&&msg.State!=SharedClaimState.NeedsReconciliation||msg.State==SharedClaimState.Delivered&&msg.After==null)
                return Error<Unit>(CoreErrorCode.InvalidInput,"Meal evidence does not match a removed native item.");
            if(entry.State==msg.State&&SharedLedger.Json(entry.Before)==SharedLedger.Json(msg.Before)&&SharedLedger.Json(entry.After)==SharedLedger.Json(msg.After))return Pass();
            if(msg.Revision!=entry.EvidenceRevision)return Error<Unit>(CoreErrorCode.StaleRevision,"Meal receipt evidence has changed.");
            if(entry.State==SharedClaimState.NeedsReconciliation&&msg.State==SharedClaimState.Delivered)
                return (entry.Before==null||SharedLedger.Json(entry.Before)==SharedLedger.Json(msg.Before))&&(entry.After==null||SharedLedger.Json(entry.After)==SharedLedger.Json(msg.After))?Pass():
                    Error<Unit>(CoreErrorCode.Conflict,"The recovered meal marker disagrees with the original observed beneficiary values.");
            return entry.State==SharedClaimState.AwaitingBeneficiary||entry.State==SharedClaimState.Delivered&&msg.State==SharedClaimState.NeedsReconciliation?Pass():
                Error<Unit>(CoreErrorCode.Conflict,"The meal already has a different settlement.");
        }
        private Result<string> StageAck(IStagingContext write,NetworkActionContext<Confirmation> action)
        {
            var msg=action.Payload;var claim=book!.Claims[msg.Claim];var entry=claim.Entries.Single(e=>e.Item.Id==msg.Item);
            if(entry.State==msg.State)return Result<string>.Success(ClaimJson(claim));
            var stage=operations.StageNativeStep(owner,write,"SharedInventory/Acknowledge/"+msg.Claim,()=>ValidateAck(action),()=>{
                var next=msg.State;string reason=next==SharedClaimState.NeedsReconciliation?"Native beneficiary evidence requires reconciliation.":"";
                if(next==SharedClaimState.Delivered&&host is INativeMealCheckpoint checkpoint)
                {
                    var proof=new MealProof{Save=claim.Save,Player=claim.Recipient,Claim=claim.Id,Item=entry.Item.Id,State=next,Before=msg.Before,After=msg.After};
                    var saved=checkpoint.Checkpoint(NativeMark(claim,entry,claim.Recipient),proof);
                    entry.AwaitingNativeCheckpoint=!saved.IsSuccess;
                    if(!saved.IsSuccess){next=SharedClaimState.NeedsReconciliation;reason=saved.Error.Message;}
                }
                else entry.AwaitingNativeCheckpoint=false;
                if(entry.State==next&&entry.Reason==reason)return;
                entry.State=next;entry.EvidenceRevision++;entry.Before??=msg.Before;entry.After??=msg.After;entry.Reason=reason;Persist();
            });return stage.IsSuccess?Result<string>.Success(ClaimJson(claim)):Result<string>.Failure(stage.Error);
        }
    }
}
