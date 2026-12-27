using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Adventure.SharedInventory
{
    internal sealed partial class SharedInventoryService
    {
        private sealed class Api:ISharedInventoryApi
        {
            private readonly SharedInventoryService world;
            private readonly SessionAccess access;
            private readonly INetworkActionApi calls;
            internal Api(SharedInventoryService world,SessionAccess access,INetworkActionApi calls){this.world=world;this.access=access;this.calls=calls;}
            private Result<T> Read<T>(ScopeRef scope,Func<Result<T>> read,bool writes=false)
            {
                var allowed=writes?access.CheckWrite(scope):access.CheckRead(scope);if(!allowed.IsSuccess)return Result<T>.Failure(allowed.Error);
                try{var ready=world.Prepare(scope);return ready.IsSuccess?read():Result<T>.Failure(ready.Error);}
                catch(Exception ex){return Error<T>(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
            }
            private static SharedInventorySnapshot Snapshot(ScopeRef scope,StockView view)=>new SharedInventorySnapshot(scope,view.Id,view.Generation,view.Revision,view.Kind,view.Items.Select(i=>i.Public()));
            private static bool ValidStock(string id,IReadOnlyList<SharedItem>? items)=>Key(id)&&!id.Contains("/")&&items!=null&&
                items.All(i=>i!=null&&Key(i.InstanceId)&&Key(i.DefinitionId)&&Key(i.Name))&&items.Select(i=>i.InstanceId).Distinct(StringComparer.Ordinal).Count()==items.Count;
            private void Hold(Declaration declaration)
            {
                if(declaration.Holders.ContainsKey(access))return;
                void Release()
                {
                    access.RemoveCleanup(Release);if(!declaration.Holders.Remove(access)||declaration.Holders.Count!=0)return;
                    if(world.declarations.TryGetValue(declaration.Id,out var current)&&ReferenceEquals(current,declaration))
                    {world.declarations.Remove(declaration.Id);world.views.Remove(declaration.Id);world.Dirty();}
                }
                declaration.Holders.Add(access,Release);access.OnClose(Release);
            }
            public Result<SharedInventorySnapshot> RegisterStock(ScopeRef adventure,string localId,IReadOnlyList<SharedItem> items)=>Read(adventure,()=>{
                if(access.IsTool())return Error<SharedInventorySnapshot>(CoreErrorCode.NotAuthorized,"工具不能登记共享物品。");
                if(!world.Host)return Error<SharedInventorySnapshot>(CoreErrorCode.NotAuthorized,"Only the host may offer a shared entitlement stock.");
                if(!ValidStock(localId,items))return Error<SharedInventorySnapshot>(CoreErrorCode.InvalidInput,"Each offered entitlement needs a unique stable instance and definition.");
                string id=access.Provider.Value+"/"+localId;
                if(id==MealStock)return Error<SharedInventorySnapshot>(CoreErrorCode.NotAuthorized,"The game's native shared food identity is reserved.");
                var stock=items.Select(i=>new StockItem{Id=i.InstanceId,Definition=i.DefinitionId,Name=i.Name}).ToArray();
                var fingerprint=SharedLedger.Key(SharedLedger.Json(stock));
                if(world.book!.Declarations.TryGetValue(id,out var old)&&old!=fingerprint)return Error<SharedInventorySnapshot>(CoreErrorCode.Conflict,"This adventure already received a different declaration under that stock ID.");
                if(!world.declarations.TryGetValue(id,out var declaration))
                {
                    declaration=new Declaration(id,fingerprint,stock);world.declarations.Add(id,declaration);
                    if(old==null){world.book.Declarations.Add(id,fingerprint);try{world.Persist();}catch{world.declarations.Remove(id);throw;}}
                }
                Hold(declaration);
                world.SyncStocks();return Result<SharedInventorySnapshot>.Success(Snapshot(adventure,world.views[id]));
            },true);
            public Result<Unit> WithdrawStock(ScopeRef adventure,string localId)=>Read(adventure,()=>{
                if(!world.Host||!world.declarations.TryGetValue(access.Provider.Value+"/"+localId,out var owned)||!owned.Holders.TryGetValue(access,out var release))
                    return Error<Unit>(CoreErrorCode.NotAuthorized,"No stock registration is held by this module.");
                release();return Pass();
            },true);
            public Result<SharedInventorySnapshot> UpdateStock(SharedInventorySnapshot current,string localId,IReadOnlyList<SharedItem> items)
            {
                if(current==null||!ValidStock(localId,items))return Error<SharedInventorySnapshot>(CoreErrorCode.InvalidInput,"Supply the original stock and stable offered items.");
                return Read(current.Adventure,()=>{
                    string id=access.Provider.Value+"/"+localId;
                    if(!world.Host||current.Stock!=id||!world.declarations.TryGetValue(id,out var owned)||!owned.Holders.ContainsKey(access))return Error<SharedInventorySnapshot>(CoreErrorCode.NotAuthorized,"Only a holder can update its own stock.");
                    if(!world.views.TryGetValue(id,out var original)||original.Generation!=current.Generation||original.Revision!=current.Revision.Value)
                        return Error<SharedInventorySnapshot>(CoreErrorCode.StaleRevision,"The offered stock changed.");
                    var edited=items.Select(i=>new StockItem{Id=i.InstanceId,Definition=i.DefinitionId,Name=i.Name}).ToArray();var signature=SharedLedger.Key(SharedLedger.Json(edited));
                    if(signature==owned.Signature)return Result<SharedInventorySnapshot>.Success(Snapshot(current.Adventure,original));
                    if(owned.Holders.Count!=1)return Error<SharedInventorySnapshot>(CoreErrorCode.Conflict,"Another module still holds the original declaration.");
                    var allocated=world.book!.Claims.Values.Where(c=>c.Stock==id).SelectMany(c=>c.Entries).Where(e=>e.Removed);
                    if(allocated.Any(e=>edited.Any(i=>i.Id==e.Item.Id&&i.Definition!=e.Item.Definition)))return Error<SharedInventorySnapshot>(CoreErrorCode.Conflict,"An assigned instance cannot become a different item.");
                    world.book.Declarations[id]=signature;world.Persist();owned.Holders[access]();var next=new Declaration(id,signature,edited);world.declarations[id]=next;Hold(next);
                    world.SyncStocks();return Result<SharedInventorySnapshot>.Success(Snapshot(current.Adventure,world.views[id]));
                },true);
            }
            public Result<IReadOnlyList<SharedInventorySnapshot>> GetInventories(ScopeRef adventure)=>Read(adventure,()=>
                Result<IReadOnlyList<SharedInventorySnapshot>>.Success(Array.AsReadOnly(world.views.Values.OrderBy(s=>s.Id,StringComparer.Ordinal).Select(s=>Snapshot(adventure,s)).ToArray())));
            public Result<SharedInventorySnapshot> GetInventory(ScopeRef adventure,string stock)=>Read(adventure,()=>!Key(stock)||!world.views.TryGetValue(stock,out var view)?
                Error<SharedInventorySnapshot>(CoreErrorCode.SourceUnavailable,"No active offer by that shared stock identity."):Result<SharedInventorySnapshot>.Success(Snapshot(adventure,view)));
            public Result<IReadOnlyList<OwnerRef>> GetBeneficiaries(ScopeRef adventure)=>Read(adventure,()=>Result<IReadOnlyList<OwnerRef>>.Success(Array.AsReadOnly(
                world.network.CurrentMembership.Members.Where(id=>world.Host||id==access.LocalPlayer.Id).Select(id=>new OwnerRef(OwnerKind.Player,id)).ToArray())));
            public Result<NetworkTicket> Claim(SharedInventorySnapshot snapshot,IReadOnlyList<string> instanceIds,OwnerRef beneficiary,string intentId)
            {
                if(snapshot==null||instanceIds==null||instanceIds.Count<1||instanceIds.Count>64||instanceIds.Any(i=>!Key(i))||instanceIds.Distinct().Count()!=instanceIds.Count||
                    beneficiary.Kind!=OwnerKind.Player||!Key(beneficiary.Id)||!Key(intentId))return Error<NetworkTicket>(CoreErrorCode.InvalidInput,"The original stock, concrete item IDs, recipient and named intent are required.");
                return Read(snapshot.Adventure,()=>calls.SubmitNetworkAction(new NetworkActionRequest<ClaimRequest>(SystemId+"/Claim",1,snapshot.Adventure,intentId,
                    new ClaimRequest{Stock=snapshot.Stock,Generation=snapshot.Generation,Revision=snapshot.Revision.Value,Items=instanceIds.ToArray(),Beneficiary=beneficiary.Id})),true);
            }
            public Result<NetworkActionReceipt> GetResult(NetworkTicket ticket)=>calls.GetNetworkResult(ticket);
            private IEnumerable<ClaimRecord> Records=>world.Host?world.book!.Claims.Values:world.copies.Values;
            private SharedClaim LocalSnapshot(ClaimRecord claim)
            {
                if(world.Host)return claim.Snapshot(true);
                var rows=new List<SharedClaimItem>();
                foreach(var entry in claim.Entries)
                {
                    if(claim.Recipient==access.LocalPlayer.Id&&claim.Kind==SharedItemKind.NativeFood)
                    {
                        var proof=world.journal.ReadProof(claim.Save,claim.Recipient,claim.Id,entry.Item.Id);
                        rows.Add(new SharedClaimItem(entry.Item.Id,entry.Item.Definition,entry.State,entry.Removed,entry.Reason,proof?.Before,proof?.After));
                    }
                    else rows.Add(entry.Snapshot(false));
                }
                return new SharedClaim(claim.Id,claim.Stock,claim.Actor,claim.Recipient,new OperationId(claim.Operation),claim.Sequence,rows);
            }
            public Result<SharedClaim> GetClaim(ScopeRef adventure,string claimId)=>Read(adventure,()=>{
                var item=Records.FirstOrDefault(c=>c.Id==claimId);if(item==null)return Error<SharedClaim>(CoreErrorCode.SourceUnavailable,"No original claim under this adventure.");
                if(!world.Host&&item.Actor!=access.LocalPlayer.Id&&item.Recipient!=access.LocalPlayer.Id)return Error<SharedClaim>(CoreErrorCode.NotAuthorized,"Only the host, requesting player and beneficiary can read this claim.");
                return Result<SharedClaim>.Success(LocalSnapshot(item));
            });
            public Result<IReadOnlyList<SharedClaim>> GetMyClaims(ScopeRef adventure)=>Read(adventure,()=>Result<IReadOnlyList<SharedClaim>>.Success(Array.AsReadOnly(
                Records.Where(c=>c.Recipient==access.LocalPlayer.Id||c.Actor==access.LocalPlayer.Id).OrderBy(c=>c.Sequence).Select(LocalSnapshot).ToArray())));
            public Result<IDisposable> Observe(ScopeRef adventure,Action changed)=>Read(adventure,()=>{
                if(changed==null)return Error<IDisposable>(CoreErrorCode.InvalidInput,"A shared inventory observer is required.");
                Action release=null!;release=()=>{world.listeners.RemoveAll(s=>s.Release==release);access.RemoveCleanup(release);};
                world.listeners.Add((access,adventure,changed,release));access.OnClose(release);return Result<IDisposable>.Success(new ReleaseAction(release));
            },true);
        }
    }
}
