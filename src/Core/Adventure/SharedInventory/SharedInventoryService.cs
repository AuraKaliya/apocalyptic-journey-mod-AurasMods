using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.SharedInventory;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.SharedInventory
{
    internal sealed partial class SharedInventoryService
    {
        private const string InventoryChannel="Adventure.SharedInventory.v1";
        private const string SystemId="Core/SharedInventory",MealStock=ISharedInventoryApi.NativeFood;
        private readonly ScopeCatalog scopes;
        private readonly NetworkActionService network;
        private readonly OperationCoordinator operations;
        private readonly SharedLedger journal;
        private readonly SessionAccess owner;
        private readonly INetworkActionApi commands;
        private readonly IDisposable projection;
        private readonly Action<string> log;
        private ISharedFoodHost? host;
        private SharedBook? book;
        private ScopeRef? bound;
        private string room="",save="";
        private int rest;
        private string foodGeneration="";
        private readonly Dictionary<string,StockView> views=new Dictionary<string,StockView>(StringComparer.Ordinal);
        private readonly Dictionary<string,ClaimRecord> copies=new Dictionary<string,ClaimRecord>(StringComparer.Ordinal);
        private readonly Dictionary<string,Declaration> declarations=new Dictionary<string,Declaration>(StringComparer.Ordinal);
        private sealed class Declaration
        {
            internal readonly string Signature,Id;
            internal readonly StockItem[] Items;
            internal readonly Dictionary<SessionAccess,Action> Holders=new Dictionary<SessionAccess,Action>();
            internal Declaration(string id,string signature,StockItem[] items){Id=id;Signature=signature;Items=items;}
        }
        private bool closed,pumping,projectionDirty,notificationsPending;
        private long nextSample;
        internal Action? StockChanged;
        private readonly List<(SessionAccess Owner,ScopeRef Scope,Action Notify,Action Release)> listeners=new List<(SessionAccess,ScopeRef,Action,Action)>();
        private readonly Dictionary<string,string> acknowledgments=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly Dictionary<ScopeRef,Dictionary<string,string>> wireCache=new Dictionary<ScopeRef,Dictionary<string,string>>();
        private readonly Dictionary<string,string> replicaData=new Dictionary<string,string>(StringComparer.Ordinal);
        internal SharedInventoryService(ScopeCatalog scopes,OperationCoordinator operations,NetworkActionService network,string dataRoot,Action<string> log,ISharedFoodHost? host=null)
        {
            this.scopes=scopes;this.operations=operations;this.network=network;this.log=log;this.host=host;journal=new SharedLedger(dataRoot);
            owner=new SessionAccess(scopes,SystemId,"Authority",log);commands=network.Bind(owner);
            Register<ClaimRequest>("Claim",Validate,Stage);Register<Confirmation>("ConfirmMeal",ValidateAck,StageAck);
            projection=network.RegisterMemberProjection(InventoryChannel,(scope,_)=>Project(scope),Accept,replace:(scope,rows)=>AcceptRows(scope,rows,true));
            scopes.Released+=CloseScope;network.MembershipChanged+=MembersChanged;network.Ticked+=Tick;
        }
        private void Register<T>(string action,Func<NetworkActionContext<T>,Result<Unit>> validate,Func<IStagingContext,NetworkActionContext<T>,Result<string>> stage)
        {
            var registered=commands.RegisterNetworkAction(new NetworkActionSpec(action,1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
                "Authenticated."+action,"Apply."+action,"SharedInventory.v1"),validate,stage);
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        }
        internal void AttachNative()=>host??=new NativeSharedFood();
        internal ISharedInventoryApi Bind(SessionAccess access)=>new Api(this,access,network.Bind(access));
        internal void CloseScope(ScopeRef scope)
        {foreach(var sub in listeners.Where(s=>s.Scope.Equals(scope)).ToArray())sub.Release();if(bound.HasValue&&bound.Value.Equals(scope))Reset();}
        private void MembersChanged(NetworkMembership membership)
        {
            notificationsPending=true;
            if(room!=membership.RoomId){Reset();room=membership.RoomId;}
            acknowledgments.Clear();
        }
        private void Reset()
        {
            foreach(var known in declarations.Values)foreach(var holder in known.Holders)holder.Key.RemoveCleanup(holder.Value);
            bound=null;save="";book=null;rest=0;foodGeneration="";views.Clear();copies.Clear();declarations.Clear();wireCache.Clear();replicaData.Clear();acknowledgments.Clear();notificationsPending=true;
        }
        internal void Close()
        {
            if(closed)return;closed=true;scopes.Released-=CloseScope;network.MembershipChanged-=MembersChanged;network.Ticked-=Tick;
            projection.Dispose();foreach(var sub in listeners.ToArray())sub.Release();owner.Close();Reset();host=null;
        }
        private bool Host=>network.CurrentMembership.IsHost&&scopes.IsAuthority;
        private ScopeRef? ActiveScope()
        {var list=scopes.Find(ScopeKind.Adventure,scopes.Root,OwnerRef.System);return list.Count==1?list[0]:(ScopeRef?)null;}
        private static Result<T> Error<T>(CoreErrorCode code,string reason)=>Result<T>.Failure(code,reason);
        private static Result<Unit> Pass()=>Result<Unit>.Success(Unit.Value);
        private static bool Key(string? id)=>!string.IsNullOrWhiteSpace(id)&&id!.Length<=160&&!id.Any(char.IsControl);
        private Result<Unit> Prepare(ScopeRef scope)
        {
            if(closed||scope.Kind!=ScopeKind.Adventure||!scopes.IsLive(scope)||!scope.Owner.Equals(OwnerRef.System))return Error<Unit>(CoreErrorCode.ScopeClosed,"The originating adventure has ended.");
            var membership=network.CurrentMembership;
            if(host==null||!membership.Connected||!owner.IsProfileReady||!owner.HasLocalPlayer||owner.LocalPlayer.Id!=membership.LocalMember||host.Player!=membership.LocalMember)
                return Error<Unit>(CoreErrorCode.SourceUnavailable,"No authenticated native adventure role is ready.");
            if(room!=membership.RoomId){Reset();room=membership.RoomId;}
            if(bound.HasValue&&!bound.Value.Equals(scope))Reset();bound=scope;
            if(Host)
            {
                string native=host.HostSave;if(string.IsNullOrEmpty(native))return Error<Unit>(CoreErrorCode.SourceUnavailable,"The native host save is unavailable.");
                string key=SharedLedger.Key(membership.HostMember,native);
                if(book==null||save!=key){var loaded=journal.Open(key,membership.HostMember);if(save!=""&&save!=key){Reset();bound=scope;}book=loaded;save=key;Dirty();}
                SyncStocks();
            }
            return Pass();
        }
        private void Dirty(){projectionDirty=true;notificationsPending=true;wireCache.Clear();}
        private void Persist()
        {
            try{journal.Write(book!);}
            catch{book=null;views.Clear();throw;}
            finally{Dirty();}
        }
        private void SyncStocks()
        {
            int native=host!.RestWindow;
            if(rest!=native){rest=native;foodGeneration=native==0?"":Guid.NewGuid().ToString("N");views.Remove(MealStock);Dirty();}
            if(rest!=0)UpdateView(MealStock,foodGeneration,SharedItemKind.NativeFood,host.ReadStock().ToArray());
            foreach(var declared in declarations.Values)
            {
                var assigned=new HashSet<string>(book!.Claims.Values.Where(c=>c.Stock==declared.Id).SelectMany(c=>c.Entries).Where(e=>e.Removed).Select(e=>e.Item.Id),StringComparer.Ordinal);
                UpdateView(declared.Id,SharedLedger.Key(save,declared.Id,declared.Signature),SharedItemKind.Entitlement,declared.Items.Where(i=>!assigned.Contains(i.Id)).ToArray());
            }
        }
        private void UpdateView(string stock,string gen,SharedItemKind kind,StockItem[] items)
        {
            if(items.Select(i=>i.Id).Distinct(StringComparer.Ordinal).Count()!=items.Length)throw new InvalidDataException("Duplicate native shared inventory identity.");
            views.TryGetValue(stock,out var previous);
            if(previous!=null&&previous.Generation==gen&&previous.Items.Length==items.Length&&previous.Items.Zip(items,(a,b)=>a.Id==b.Id&&a.Definition==b.Definition&&a.Name==b.Name&&a.Hp==b.Hp&&a.Max==b.Max).All(x=>x))return;
            views[stock]=new StockView{Id=stock,Generation=gen,Kind=kind,Revision=previous?.Generation==gen?previous.Revision+1:1,Items=items};Dirty();
        }
        private void Tick()
        {
            if(closed||pumping||host==null||!network.CurrentMembership.Connected)return;
            if(host is NativeSharedFood)
            {
                long now=System.Diagnostics.Stopwatch.GetTimestamp();if(now<nextSample&&!projectionDirty&&!notificationsPending)return;
                nextSample=now+System.Diagnostics.Stopwatch.Frequency/4;
            }
            var adventure=ActiveScope();if(!adventure.HasValue)return;pumping=true;
            try
            {
                if(!Prepare(adventure.Value).IsSuccess)return;
                if(Host)RecoverReserved();
                DeliverPending(adventure.Value);
                if(Host&&projectionDirty){projectionDirty=false;network.ProjectionsChanged();}
                if(notificationsPending)
                {
                    notificationsPending=false;StockChanged?.Invoke();
                    foreach(var item in listeners.Where(s=>s.Scope.Equals(adventure.Value)).ToArray())
                        try{using var guard=ExecutionGuard.Restrict(item.Owner);item.Notify();}
                        catch(Exception ex){Diag.For(log, "shared-inventory.observer-failed")?.Write(("reason", ex.GetBaseException()));}
                }
            }
            catch(Exception ex){Diag.For(log, "shared-inventory.deferred")?.Write(("reason", ex.GetBaseException()));}
            finally{pumping=false;}
        }
        private IReadOnlyDictionary<string,string> Project(ScopeRef scope)
        {
            if(!Host||book==null||!bound.HasValue||!bound.Value.Equals(scope))return new Dictionary<string,string>();
            if(wireCache.TryGetValue(scope,out var cached))return cached;
            var rows=new Dictionary<string,string>{["save"]=save};
            foreach(var entry in views.Values)
            {
                var header=new StockView{Id=entry.Id,Generation=entry.Generation,Revision=entry.Revision,Kind=entry.Kind};
                rows["s/"+SharedLedger.Key(entry.Id)]=SharedLedger.Json(header);
                for(int i=0;i<entry.Items.Length;i++)rows["i/"+SharedLedger.Key(entry.Id,entry.Items[i].Id)]=new JArray(entry.Id,i,JObject.FromObject(entry.Items[i])).ToString(Newtonsoft.Json.Formatting.None);
            }
            foreach(var claim in book.Claims.Values)
            {
                var header=new ClaimRecord{Id=claim.Id,Save=save,Operation=claim.Operation,Stock=claim.Stock,Kind=claim.Kind,Actor=claim.Actor,Recipient=claim.Recipient,Sequence=claim.Sequence};
                rows["c/"+claim.Id]=SharedLedger.Json(header);
                for(int i=0;i<claim.Entries.Count;i++)
                {
                    var entry=claim.Entries[i];var general=new MealEntry{Item=entry.Item,State=entry.State,Removed=entry.Removed,Reason=entry.Reason,EvidenceRevision=entry.EvidenceRevision};
                    rows["e/"+claim.Id+"/"+i]=SharedLedger.Json(general);
                }
            }
            wireCache[scope]=rows;return rows;
        }
        internal bool IsLocalAuthority=>Host;
        internal Result<Unit> RefreshClaims(ScopeRef scope)
        {
            if(!Host)return network.RequestProjection(InventoryChannel,scope);
            Dirty();return Pass();
        }
        private void Accept(ScopeRef scope,IReadOnlyDictionary<string,string?> changed)=>AcceptRows(scope,changed,false);
        private void AcceptRows(ScopeRef scope,IReadOnlyDictionary<string,string?> changed,bool replace)
        {
            if(Host||scope.Kind!=ScopeKind.Adventure||!network.CurrentMembership.Connected||!scopes.IsLive(scope))return;
            if(bound.HasValue&&!bound.Value.Equals(scope))Reset();bound=scope;
            if(replace)replicaData.Clear();
            foreach(var row in changed){if(row.Value==null)replicaData.Remove(row.Key);else replicaData[row.Key]=row.Value;}
            notificationsPending=true;
            if(!replicaData.TryGetValue("save",out var key)){save="";views.Clear();copies.Clear();return;}
            var nextViews=new Dictionary<string,StockView>();var claims=new Dictionary<string,ClaimRecord>();
            foreach(var row in replicaData)
            {
                if(row.Key.StartsWith("s/",StringComparison.Ordinal)){var stock=SharedLedger.Decode<StockView>(row.Value);nextViews.Add(stock.Id,stock);}
                if(row.Key.StartsWith("c/",StringComparison.Ordinal)){var claim=SharedLedger.Decode<ClaimRecord>(row.Value);claims.Add(claim.Id,claim);}
            }
            foreach(var group in replicaData.Where(p=>p.Key.StartsWith("i/",StringComparison.Ordinal)).Select(p=>(JArray)OperationJournal.Parse(p.Value)).GroupBy(a=>(string)a[0]!))
                if(nextViews.TryGetValue(group.Key,out var stock))stock.Items=group.OrderBy(a=>(int)a[1]!).Select(a=>a[2]!.ToObject<StockItem>()!).ToArray();
            foreach(var group in replicaData.Where(p=>p.Key.StartsWith("e/",StringComparison.Ordinal)).GroupBy(p=>p.Key.Split('/')[1]))
                if(claims.TryGetValue(group.Key,out var claim))claim.Entries=group.OrderBy(p=>int.Parse(p.Key.Split('/')[2])).Select(p=>SharedLedger.Decode<MealEntry>(p.Value)).ToList();
            save=key;views.Clear();copies.Clear();foreach(var p in nextViews)views.Add(p.Key,p.Value);foreach(var p in claims)copies.Add(p.Key,p.Value);
        }
    }
}
