using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Shop;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Shop
{
    internal sealed partial class ShopService
    {
        private readonly ScopeCatalog scopes;
        private readonly OperationCoordinator operations;
        private readonly RegistrationRegistry registry;
        private readonly SessionAccess host;
        private readonly IOperationApi hostOps;
        private readonly IChoiceApi choices;
        internal readonly ShopChoiceJournal Journal;
        internal readonly ShopSettlementJournal Settlements;
        private readonly Action<string> log;
        private readonly Dictionary<IShopWindow,Window> windows=new Dictionary<IShopWindow,Window>();
        private readonly Dictionary<string,Window> live=new Dictionary<string,Window>(StringComparer.Ordinal);
        private readonly Dictionary<OperationId,Order> orders=new Dictionary<OperationId,Order>();
        private readonly Dictionary<OperationId,ScopeRef> displayedChoices=new Dictionary<OperationId,ScopeRef>();
        internal Func<IShopAccount?> ActiveAccount=()=>null;
        private NativeShopHooks? native;
        private long nextRevision;
        private bool closed;

        internal ShopService(ScopeCatalog scopes,OperationCoordinator operations,RegistrationRegistry registry,ChoiceRouter router,string dataRoot,Action<string> log)
        {
            this.scopes=scopes;this.operations=operations;this.registry=registry;this.log=log;
            host=new SessionAccess(scopes,"Core/Shop","Native",log);hostOps=operations.Bind(host);choices=router.Bind(host);
            Journal=new ShopChoiceJournal(dataRoot,log);Settlements=new ShopSettlementJournal(dataRoot,log);scopes.Released+=ScopeEnded;
        }
        internal IShopApi Bind(SessionAccess access)=>new Api(this,access,operations.Bind(access));
        internal void AttachNative(){if(!closed&&native==null)native=NativeShopHooks.Attach(this,log);}
        internal void Close()
        {
            if(closed)return;closed=true;native?.Dispose();native=null;
            foreach(var window in windows.Keys.ToArray())End(window);
            scopes.Released-=ScopeEnded;displayedChoices.Clear();orders.Clear();host.Close();
        }
        private void ScopeEnded(ScopeRef scope)
        {
            foreach(var pair in displayedChoices.Where(p=>p.Value.Equals(scope)).ToArray())displayedChoices.Remove(pair.Key);
            foreach(var order in orders.Values.Where(o=>o.Window.Ref.Scope.Equals(scope)&&
                (o.Receipt?.Status==ShopTradeStatus.AwaitingTarget||o.Receipt?.Status==ShopTradeStatus.AwaitingConfirmation)).ToArray())
            {
                order.Receipt=Outcome(order,ShopTradeStatus.Cancelled,"The original shop closed.");ReleasePrompt(order);Log(order.Receipt);
            }
            foreach(var window in windows.Values.Where(w=>w.Ref.Scope.Equals(scope)).ToArray()){windows.Remove(window.Backend);live.Remove(window.Ref.Id);}
            foreach(var order in orders.Where(p=>p.Value.Window.Ref.Adventure.Equals(scope)).ToArray())orders.Remove(order.Key);
        }
        internal void End(IShopWindow backend)
        {if(windows.TryGetValue(backend,out var window))scopes.Close(window.Ref.Scope);}
        private sealed class Binding
        {
            internal readonly string Id;
            internal ShopLine Native;
            internal Binding(ShopLine line){Id=Guid.NewGuid().ToString("N");Native=line;}
            internal ShopEntry Snapshot()=>new ShopEntry(Id,Native.Definition,Native.Instance,Native.Title,Native.Kind,Native.Price);
        }
        private sealed class Window
        {
            internal readonly IShopWindow Backend;
            internal readonly ShopRef Ref;
            internal readonly Dictionary<string,Binding> Rows=new Dictionary<string,Binding>(StringComparer.Ordinal);
            internal readonly HashSet<string> Consumed=new HashSet<string>(StringComparer.Ordinal);
            internal string[] Order=Array.Empty<string>();
            internal long Revision;
            internal bool Publishing;
            internal Window(IShopWindow backend,ShopRef reference){Backend=backend;Ref=reference;}
        }
        private sealed class Order
        {
            internal readonly Window Window;
            internal readonly ShopQuote Quote;
            internal readonly OperationId Id;
            internal readonly RegistrationFrame Frame;
            internal readonly Dictionary<ShopTradeStatus,RegistrationFrame> Facts=new Dictionary<ShopTradeStatus,RegistrationFrame>();
            internal readonly SessionAccess Caller;
            internal ShopReceipt? Receipt;
            internal int Price,Before;
            internal bool FixedPrice,Settling;
            internal ShopLine? Line;
            internal Order(Window window,ShopQuote quote,OperationId id,RegistrationFrame frame,SessionAccess caller)
            {Window=window;Quote=quote;Id=id;Frame=frame;Caller=caller;}
        }
        private ScopeRef? Adventure()
        {var adventures=scopes.OfKind(ScopeKind.Adventure);return adventures.Count==1?adventures[0]:(ScopeRef?)null;}
        internal ShopRef? Discover(IShopWindow backend,bool rebuild)
        {
            if(closed||!backend.Active||!host.HasLocalPlayer||backend.Account.Player!=host.LocalPlayer.Id||Adventure() is not ScopeRef adventure)return null;
            if(!windows.TryGetValue(backend,out var window))
            {
                string id=Guid.NewGuid().ToString("N");var scope=scopes.Open(ScopeKind.Interaction,adventure,host.LocalPlayer,"Shop/"+id,"Shop.Open");
                window=new Window(backend,new ShopRef(id,backend.Name,adventure,scope,host.LocalPlayer));
                windows.Add(backend,window);live.Add(id,window);rebuild=true;
            }
            if(rebuild){window.Rows.Clear();window.Consumed.Clear();window.Order=Array.Empty<string>();window.Revision=++nextRevision;}
            Synchronize(window);
            if(rebuild&&!window.Publishing)PublishShelf(window);
            return window.Ref;
        }
        private void Synchronize(Window window)
        {
            var lines=window.Backend.Lines().Where(l=>!window.Consumed.Contains(l.Key)).ToArray();
            if(lines.Select(l=>l.Key).Distinct(StringComparer.Ordinal).Count()!=lines.Length)throw new InvalidOperationException("Duplicate materialized shop row identity.");
            string[] order=lines.Select(l=>l.Key).ToArray();
            if(!window.Order.SequenceEqual(order,StringComparer.Ordinal))
            {
                foreach(string key in window.Rows.Keys.Except(order,StringComparer.Ordinal).ToArray())window.Rows.Remove(key);
                window.Revision=++nextRevision;window.Order=order;
            }
            foreach(var line in lines)
            {
                if(window.Rows.TryGetValue(line.Key,out var binding))binding.Native=line;
                else window.Rows.Add(line.Key,new Binding(line));
            }
        }
        private ShopShelf Shelf(Window w)
        {
            Synchronize(w);
            return new ShopShelf(w.Ref,new Revision(w.Revision),w.Order.Select(k=>w.Rows[k].Snapshot()),w.Backend.Account.Money,
                w.Backend.Refreshes,w.Backend.RefreshLimit,w.Backend.RefreshCost);
        }
        private Result<Window> Locate(SessionAccess access,ShopRef shop)
        {
            if(shop==null)return Result<Window>.Failure(CoreErrorCode.InvalidInput,"Missing shop.");
            var allowed=access.CheckRead(shop.Scope);if(!allowed.IsSuccess)return Result<Window>.Failure(allowed.Error);
            if(!access.HasLocalPlayer||!access.LocalPlayer.Equals(shop.Owner))return Result<Window>.Failure(CoreErrorCode.NotAuthorized,"The original payer is unavailable.");
            if(!live.TryGetValue(shop.Id,out var window)||!ReferenceEquals(window.Ref,shop)||!window.Backend.Active||
                window.Backend.Account.Player!=access.LocalPlayer.Id)return Result<Window>.Failure(CoreErrorCode.ScopeClosed,"The original shop has closed.");
            return Result<Window>.Success(window);
        }
        private static Binding? Find(Window window,string id)=>window.Rows.Values.FirstOrDefault(r=>r.Id==id);
        internal ShopQuote? QuoteNative(IShopWindow backend,string nativeKey)
        {
            var w=Discover(backend,false);
            if(w==null||!live.TryGetValue(w.Id,out var window)||!window.Rows.TryGetValue(nativeKey,out var binding))return null;
            var e=binding.Snapshot();return new ShopQuote(w,e,w.Owner,new Revision(window.Revision),e.Price);
        }
        internal IReadOnlyList<(ShopLine Line,ShopQuote Quote)> NativeButtons(IShopWindow backend,out ShopQuote? refresh)
        {
            refresh=null;
            if(!windows.TryGetValue(backend,out var w))return Array.Empty<(ShopLine,ShopQuote)>();
            Synchronize(w);var revision=new Revision(w.Revision);
            refresh=new ShopQuote(w.Ref,null,w.Ref.Owner,revision,backend.RefreshCost);
            return w.Order.Select(key=>{
                var binding=w.Rows[key];var entry=binding.Snapshot();
                return(binding.Native,new ShopQuote(w.Ref,entry,w.Ref.Owner,revision,entry.Price));
            }).ToArray();
        }
        internal Result<ShopReceipt> Click(ShopQuote quote)=>Submit(host,hostOps,quote,"click/"+Guid.NewGuid().ToString("N"),quote.IsRefresh);
        private void PublishShelf(Window window)
        {
            window.Publishing=true;
            try
            {
                var opened=hostOps.BeginOperation(new OperationRequest(window.Ref.Scope,"shelf/"+window.Revision,window.Ref.Owner,"Shop.Materialize"));
                if(!opened.IsSuccess||!opened.Value.IsNew)return;
                var tx=opened.Value.Transaction!;
                var frame=registry.Capture(window.Ref.Scope,tx.Operation,new Revision(window.Revision),window.Backend.Name);
                var rejected=new HashSet<string>(StringComparer.Ordinal);
                var contributions=new List<(string Provider,ShopEdit Edit)>();
                void Reject(ProviderId provider,CoreError error)
                {
                    rejected.Add(provider.Value);
                    Diag.For(log, "shop.stock-provider-rejected")?.Write(("provider", provider.Value), ("shop", window.Ref.Id), ("reason", error.Message));
                }
                var baseline=Shelf(window);
                var patches=frame.Transform(ShopPoints.BeforeShelf,()=>baseline,Reject,
                    (provider,patch)=>contributions.Add((provider.Value,patch)));
                if(!patches.IsSuccess){hostOps.Cancel(tx,CancelReason.PrerequisiteLost);Diag.For(log, "shop.edit-rejected")?.Write(("reason", patches.Error.Message));return;}
                var accepted=new List<(string Provider,ShopEdit Edit,IReadOnlyList<ShelfChange> Plan)>();
                foreach(var group in contributions.GroupBy(c=>c.Provider,StringComparer.Ordinal))
                {
                    if(rejected.Contains(group.Key))continue;
                    if(group.Any(c=>c.Edit==null)){Reject(new ProviderId(group.Key),new CoreError(CoreErrorCode.InvalidInput,"A stock provider returned a missing edit."));continue;}
                    var edit=new ShopEdit(group.SelectMany(c=>c.Edit.Changes).ToArray());
                    try
                    {
                        var plan=ResolveChanges(window,edit);
                        if(plan.IsSuccess)accepted.Add((group.Key,edit,plan.Value));else Reject(new ProviderId(group.Key),plan.Error);
                    }
                    catch(Exception ex){Reject(new ProviderId(group.Key),new CoreError(CoreErrorCode.InvalidInput,ex.GetBaseException().Message));}
                }
                var targets=accepted.SelectMany(batch=>batch.Plan.Where(p=>p.Target!=null).Select(p=>(Provider:batch.Provider,Key:p.Target!.Key)));
                foreach(var conflict in targets.GroupBy(p=>p.Key,StringComparer.Ordinal).Where(g=>g.Count()>1))
                {
                    foreach(var item in conflict)rejected.Add(item.Provider);
                    Diag.For(log, "shop.stock-conflict")?.Write(
                        ("shop", window.Ref.Id), ("item", conflict.Key), ("providers", string.Join(",",conflict.Select(x=>x.Provider))));
                }
                var combined=new ShopEdit(accepted.Where(c=>!rejected.Contains(c.Provider)).SelectMany(c=>c.Edit.Changes).ToArray());
                if(combined.Changes.Count>0)
                {
                    var staged=StageChanges(host,tx,window,new Revision(window.Revision),combined);
                    if(!staged.IsSuccess){hostOps.Cancel(tx,CancelReason.PrerequisiteLost);Diag.For(log, "shop.edit-rejected")?.Write(("reason", staged.Error.Message));return;}
                }
                var done=hostOps.Commit(tx);
                if(!done.IsSuccess)Diag.For(log, "shop.edit-rejected")?.Write(("reason", done.Error.Message));
            }
            finally{window.Publishing=false;}
        }
        private static Result<IReadOnlyList<ShelfChange>> ResolveChanges(Window window,ShopEdit edit)
        {
            var resolved=new List<ShelfChange>();var touched=new HashSet<string>(StringComparer.Ordinal);
            foreach(var change in edit.Changes)
            {
                if(change==null||!Enum.IsDefined(typeof(ShopChangeKind),change.Change)||!Enum.IsDefined(typeof(ShopItemKind),change.Kind)||
                    change.Price<0||change.Index< -1||(change.Change==ShopChangeKind.Move&&change.Index<0))
                    return Failed<IReadOnlyList<ShelfChange>>(CoreErrorCode.InvalidInput,"Invalid shelf change.");
                var target=change.Change==ShopChangeKind.Insert?null:Find(window,change.EntryId);
                if(change.Change!=ShopChangeKind.Insert&&(target==null||!touched.Add(change.EntryId)))
                    return Failed<IReadOnlyList<ShelfChange>>(CoreErrorCode.Conflict,"Missing or multiply edited shelf row: "+change.EntryId);
                if(change.Change==ShopChangeKind.SetPrice&&!change.Price.HasValue)
                    return Failed<IReadOnlyList<ShelfChange>>(CoreErrorCode.InvalidInput,"A new price is required.");
                resolved.Add(new ShelfChange(change,target?.Native));
            }
            var checkedRows=window.Backend.CheckChanges(resolved);
            return checkedRows.IsSuccess?Result<IReadOnlyList<ShelfChange>>.Success(resolved):Result<IReadOnlyList<ShelfChange>>.Failure(checkedRows.Error);
        }
        private Result<StepId> StageChanges(SessionAccess access,IStagingContext stage,Window w,Revision expected,ShopEdit edit)
        {
            var check=operations.ValidateStaging(access,stage);if(!check.IsSuccess)return Result<StepId>.Failure(check.Error);
            if(!Matches(check.Value,w))return Result<StepId>.Failure(CoreErrorCode.NotAuthorized,"The transaction is outside this shop.");
            if(edit==null||edit.Changes.Count==0)return Result<StepId>.Failure(CoreErrorCode.InvalidInput,"An edit must contain shelf changes.");
            IReadOnlyList<ShelfChange> resolved=Array.Empty<ShelfChange>();
            Result<Unit> Validate()
            {
                var active=Locate(access,w.Ref);if(!active.IsSuccess)return Result<Unit>.Failure(active.Error);
                Synchronize(w);
                if(w.Revision!=expected.Value)return Result<Unit>.Failure(new CoreError(CoreErrorCode.StaleRevision,"The original shelf changed.","shelf",w.Revision,new[]{w.Ref.Id}));
                var plan=ResolveChanges(w,edit);if(!plan.IsSuccess)return Result<Unit>.Failure(plan.Error);
                resolved=plan.Value;return Result<Unit>.Success(Unit.Value);
            }
            var first=Validate();if(!first.IsSuccess)return Result<StepId>.Failure(first.Error);
            return operations.StageNativeStep(access,stage,"Shop/Shelf/"+w.Ref.Id,Validate,()=>{
                w.Backend.ApplyChanges(resolved);Synchronize(w);w.Revision=++nextRevision;native?.BindButtons(w.Backend);
            },()=>{},()=>{},()=>w.Revision);
        }
        private static bool Matches(ScopeRef supplied,Window w)=>supplied.Equals(w.Ref.Scope)||supplied.Equals(w.Ref.Adventure);
        private static Result<T> Failed<T>(CoreErrorCode code,string reason)=>Result<T>.Failure(code,reason);
        private sealed class Api : IShopApi
        {
            private readonly ShopService service;private readonly SessionAccess access;private readonly IOperationApi ops;
            internal Api(ShopService service,SessionAccess access,IOperationApi ops){this.service=service;this.access=access;this.ops=ops;}
            public Result<IReadOnlyList<ShopRef>> GetShops(ScopeRef adventure)
            {
                var live=access.CheckRead(adventure);if(!live.IsSuccess)return Result<IReadOnlyList<ShopRef>>.Failure(live.Error);
                if(adventure.Kind!=ScopeKind.Adventure)return Failed<IReadOnlyList<ShopRef>>(CoreErrorCode.InvalidInput,"An adventure is required.");
                return Result<IReadOnlyList<ShopRef>>.Success(Array.AsReadOnly(service.windows.Values.Where(w=>w.Backend.Active&&w.Ref.Adventure.Equals(adventure)&&
                    w.Ref.Owner.Equals(access.LocalPlayer)).OrderBy(w=>w.Ref.Id,StringComparer.Ordinal).Select(w=>w.Ref).ToArray()));
            }
            public Result<ShopShelf> GetShopEntries(ShopRef shop){var w=service.Locate(access,shop);return w.IsSuccess?Result<ShopShelf>.Success(service.Shelf(w.Value)):Result<ShopShelf>.Failure(w.Error);}
            public Result<ShopQuote> GetQuote(ShopRef shop,string entryId,OwnerRef actor)
            {
                var s=GetShopEntries(shop);if(!s.IsSuccess)return Result<ShopQuote>.Failure(s.Error);
                if(!actor.Equals(access.LocalPlayer))return Failed<ShopQuote>(CoreErrorCode.NotAuthorized,"A shop quote is private to its actual player.");
                var e=s.Value.Entries.SingleOrDefault(x=>x.Id==entryId);return e==null?Failed<ShopQuote>(CoreErrorCode.ScopeClosed,"Original shop row is no longer on sale."):
                    Result<ShopQuote>.Success(new ShopQuote(shop,e,actor,s.Value.Revision,e.Price));
            }
            public Result<ShopQuote> GetRefreshQuote(ShopRef shop,OwnerRef actor)
            {
                var s=GetShopEntries(shop);if(!s.IsSuccess)return Result<ShopQuote>.Failure(s.Error);
                return actor.Equals(access.LocalPlayer)?Result<ShopQuote>.Success(new ShopQuote(shop,null,actor,s.Value.Revision,s.Value.RefreshCost)):
                    Failed<ShopQuote>(CoreErrorCode.NotAuthorized,"Foreign payer.");
            }
            public Result<StepId> SetShopEntries(IStagingContext stage,ShopRef shop,Revision expected,ShopEdit changes)
            {var w=service.Locate(access,shop);return w.IsSuccess?service.StageChanges(access,stage,w.Value,expected,changes):Result<StepId>.Failure(w.Error);}
            public Result<ShopReceipt> Trade(ShopQuote quote,string intentId)=>service.Submit(access,ops,quote,intentId,false);
            public Result<ShopReceipt> RefreshShop(ShopQuote quote,string intentId)=>service.Submit(access,ops,quote,intentId,true);
            public Result<StepId> Trade(IStagingContext stage,ShopQuote quote,int quantity=1)=>quantity==1?service.Stage(access,stage,quote,false):
                Failed<StepId>(CoreErrorCode.InvalidInput,"Each shelf entry represents one native item.");
            public Result<StepId> RefreshShop(IStagingContext stage,ShopQuote quote)=>service.Stage(access,stage,quote,true);
            public Result<ShopReceipt> GetTradeReceipt(OperationId operation)=>service.ReadReceipt(access,operation);
            public Result<ShopReceipt> ConfirmTrade(OperationId operation,string selection)=>service.Confirm(access,operation,selection);
            public Result<ShopReceipt> CancelTrade(OperationId operation)=>service.Cancel(access,operation);
            public Result<IReadOnlyList<ShopReceipt>> GetPendingChoices(ScopeRef adventure)=>service.Pending(access,adventure);
            public Result<ShopReceipt> ResumeChoice(ScopeRef adventure,OperationId operation)=>service.Resume(access,adventure,operation);
        }
    }
}
