using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Presentation
{
    internal sealed partial class ChoiceRouter
    {
        // Only a consumer that has not published any write may keep its choice open.
        internal sealed class RetrySelection : Exception
        {
            internal RetrySelection(string message,Exception cause):base(message,cause){}
        }
        internal sealed class Entry
        {
            internal readonly SessionAccess Owner;
            internal readonly ScopeRef Parent;
            private ChoiceRequest? definition;
            internal ChoiceRequest Definition=>definition??throw new InvalidOperationException("Choice has finished.");
            internal Func<string,Result<Unit>>? Submit;
            internal Action<ChoiceState>? Listener;
            internal ChoiceState State;
            internal bool Submitting;
            internal CardOffer? Cards;
            internal string Trace = "";
            internal Entry(SessionAccess owner,ChoiceRequest definition,ScopeRef scope,Func<string,Result<Unit>> submit,Action<ChoiceState>? listener)
            { Owner=owner; Parent=definition.Parent;this.definition=definition; State=new ChoiceState(scope,ChoiceStatus.Queued); Submit=submit; Listener=listener; }
            internal void ReleaseCallbacks(){definition=null;Submit=null;Listener=null;Cards?.Release();Cards=null;}
        }
        private sealed class Reader { internal readonly ScopeRef Parent; internal Reader(ScopeRef parent)=>Parent=parent; }
        private readonly List<Entry> queue = new List<Entry>();
        private readonly Dictionary<ScopeRef,Entry> entries = new Dictionary<ScopeRef,Entry>();
        private readonly HashSet<Reader> readers = new HashSet<Reader>();
        internal readonly SortedDictionary<string,(string Label,Action<ScopeRef> Open)> Inspectors=new SortedDictionary<string,(string,Action<ScopeRef>)>(StringComparer.Ordinal);
        private readonly ConcurrentQueue<Action> mainThread = new ConcurrentQueue<Action>();
        private readonly ScopeCatalog scopes;
        private readonly Action<string> log;
        internal long Revision { get; private set; }
        internal Action<ScopeRef,string,string>? RecordDecision;
        internal bool Pending=>queue.Count!=0;
        internal bool HasBattleInput(ScopeRef battle)=>queue.Any(e=>e.Parent.Equals(battle));
        internal Entry? Active => queue.FirstOrDefault(e => e.State.Status==ChoiceStatus.Active);
        internal ChoiceRouter(ScopeCatalog scopes,Action<string> log)
        { this.scopes=scopes; this.log=log; scopes.Released+=OnScopeClosed; }
        private readonly Dictionary<SessionAccess,IChoiceApi> services=new();
        internal IChoiceApi Bind(SessionAccess owner)
        {
            if(services.TryGetValue(owner,out var bound))return bound;
            owner.OnClose(() =>
            {
                services.Remove(owner);
                foreach (var entry in entries.Values.Where(e=>e.Owner==owner).ToArray())
                {
                    if(queue.Remove(entry)){entry.ReleaseCallbacks();scopes.Close(entry.State.Request);}
                    entries.Remove(entry.State.Request);
                }
                Promote();
            });
            return services[owner]=new Service(this,owner);
        }
        internal void Tick() { while (mainThread.TryDequeue(out var action)) action(); }
        private void Notify(Entry entry,ChoiceStatus status,string selected="",string reason="")
        {
            using var trace=Diag.Owner(log)?.ResumeTrace(entry.Trace);
            entry.State=new ChoiceState(entry.State.Request,status,selected,reason);
            Diag.For(log,"gui.choice.status")?.Write(("provider",entry.Owner.Provider),("module",entry.Owner.Module),
                ("scope",entry.State.Request.InstanceId),("scopeKind",ScopeKind.Interaction),("status",status));
            if(status==ChoiceStatus.Active||status==ChoiceStatus.Submitted)
                RecordDecision?.Invoke(entry.Parent,status==ChoiceStatus.Active?"choice":"selected",entry.Definition.Id+"/"+selected);
            Revision++;
            var listener=entry.Listener;
            if(status==ChoiceStatus.Submitted || status==ChoiceStatus.Cancelled || status==ChoiceStatus.Invalidated)entry.ReleaseCallbacks();
            if(listener==null || !entry.Owner.IsActive)return;
            try {using (ExecutionGuard.Restrict(entry.Owner)) listener(entry.State);}
            catch(Exception ex){Diag.For(log, "choice.observer-failed")?.Write(("reason", ex.GetBaseException()));}
        }
        private void Promote()
        {
            if(queue.Count==0){Revision++;return;}
            var next=queue[0];
            var status=readers.Count==0 ? ChoiceStatus.Active : ChoiceStatus.Suspended;
            if(next.State.Status!=status) Notify(next,status);
        }
        private void Finish(Entry entry,ChoiceStatus status,string selected="",string reason="")
        {
            queue.Remove(entry);
            Notify(entry,status,selected,reason);
            scopes.Close(entry.State.Request);
            Promote();
        }
        private void OnScopeClosed(ScopeRef scope)
        {
            if(entries.TryGetValue(scope,out var entry) && queue.Remove(entry))
                Notify(entry,ChoiceStatus.Invalidated,reason:"ScopeClosed");
            foreach(var ended in entries.Values.Where(e=>e.Parent.Equals(scope)).ToArray())
            {
                if(queue.Remove(ended))Notify(ended,ChoiceStatus.Invalidated,reason:"ParentClosed");
                entries.Remove(ended.State.Request);
            }
            readers.RemoveWhere(r=>r.Parent.Equals(scope));
            Promote();
        }
        internal void Close() { scopes.Released-=OnScopeClosed;foreach(var entry in queue)entry.ReleaseCallbacks();queue.Clear(); readers.Clear(); entries.Clear();services.Clear(); Inspectors.Clear(); }

        private sealed partial class Service : IChoiceApi,IChoiceViewLifetime,ICardSelectionApi
        {
            private readonly ChoiceRouter router;
            private readonly SessionAccess owner;
            internal Service(ChoiceRouter router,SessionAccess owner){this.router=router;this.owner=owner;}
            public bool HasPendingInput => owner.IsActive && router.queue.Count!=0;
            public Result<Unit> RegisterInspector(string id,string label,Action<ScopeRef> open)
            {
                var check=owner.CheckControl();if(!check.IsSuccess)return check;
                if(string.IsNullOrWhiteSpace(id)||string.IsNullOrWhiteSpace(label)||open==null)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Invalid inspector.");
                var key=owner.Provider.Value+"/"+owner.Module.Value+"/"+id;
                if(router.Inspectors.TryGetValue(key,out var old))return old.Label==label?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.Conflict,"Inspector declaration differs.");
                router.Inspectors.Add(key,(label,open));router.Revision++;
                owner.OnClose(()=>{router.Inspectors.Remove(key);router.Revision++;});return Result<Unit>.Success(Unit.Value);
            }
            public Result<ScopeRef> Request(ChoiceRequest request,Func<string,Result<Unit>> submit,Action<ChoiceState>? changed=null)
            {
                if(request==null || submit==null || string.IsNullOrWhiteSpace(request.Id) || string.IsNullOrWhiteSpace(request.Title) ||
                    request.Options.Count==0 || request.Options.Any(o=>o==null || string.IsNullOrWhiteSpace(o.Id) || string.IsNullOrWhiteSpace(o.Label)) ||
                    request.Options.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()!=request.Options.Count)
                    return Result<ScopeRef>.Failure(CoreErrorCode.InvalidInput,"Invalid choice or duplicate option.");
                var check=owner.CheckWrite(request.Parent);
                if(!check.IsSuccess)return Result<ScopeRef>.Failure(check.Error);
                router.Tick();
                var scope=owner.OpenInteraction(request.Parent,owner.LocalPlayer,"Choice/"+request.Id);
                if(!scope.IsSuccess)return scope;
                if(router.entries.TryGetValue(scope.Value,out var existing))
                {
                    var old=existing.Definition;
                    if(old.Title!=request.Title || old.DialogMessage!=request.DialogMessage || old.Destructive!=request.Destructive ||
                        old.CanCancel!=request.CanCancel || old.AllowReselect!=request.AllowReselect || old.AllowInspection!=request.AllowInspection ||
                        !old.Options.Select(o=>(o.Id,o.Label)).SequenceEqual(request.Options.Select(o=>(o.Id,o.Label))))
                        return Result<ScopeRef>.Failure(CoreErrorCode.Conflict,"This open choice already has a different declaration.");
                    return scope;
                }
                var entry=new Entry(owner,request,scope.Value,submit,changed);
                var diagnostics=Diag.Owner(router.log);
                if(diagnostics!=null)entry.Trace=diagnostics.CurrentTrace.Length!=0?diagnostics.CurrentTrace:scope.Value.InstanceId;
                router.entries.Add(scope.Value,entry); router.queue.Add(entry);
                if(router.queue.Count>1)router.Notify(entry,ChoiceStatus.Queued);
                router.Promote();
                return scope;
            }
            private Result<Entry> Resolve(ScopeRef scope,bool active)
            {
                var check=active ? owner.CheckControl() : owner.CheckRead(owner.Runtime);
                if(!check.IsSuccess)return Result<Entry>.Failure(check.Error);
                router.Tick();
                if(!router.entries.TryGetValue(scope,out var entry))return Result<Entry>.Failure(CoreErrorCode.ScopeClosed,"Choice has expired.");
                if(entry.Owner!=owner)return Result<Entry>.Failure(CoreErrorCode.NotAuthorized,"This choice belongs to another issuer.");
                if(active && (entry!=router.Active || entry.Submitting))return Result<Entry>.Failure(CoreErrorCode.Conflict,"Choice does not currently own input.");
                return Result<Entry>.Success(entry);
            }
            public Result<ChoiceState> Read(ScopeRef request)
            {var found=Resolve(request,false);return found.IsSuccess ? Result<ChoiceState>.Success(found.Value.State) : Result<ChoiceState>.Failure(found.Error);}
            public Result<ChoiceState> Confirm(ScopeRef request,string selectedId)
            {
                var found=Resolve(request,true);
                if(!found.IsSuccess)return Result<ChoiceState>.Failure(found.Error);
                var entry=found.Value;
                if(entry.Cards!=null)return router.SubmitCards(entry,new[]{selectedId},false);
                if(!entry.Definition.Options.Any(o=>o.Id==selectedId))return Result<ChoiceState>.Failure(CoreErrorCode.InvalidInput,"Unknown choice option.");
                Result<Unit> applied;
                using var trace=Diag.Owner(router.log)?.ResumeTrace(entry.Trace);
                entry.Submitting=true;
                try {applied=entry.Submit!(selectedId)??Result<Unit>.Failure(CoreErrorCode.InvalidInput,"Missing choice result.");}
                catch(RetrySelection retry){return Result<ChoiceState>.Failure(CoreErrorCode.SourceUnavailable,retry.Message);}
                catch(Exception ex){applied=Result<Unit>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
                finally{entry.Submitting=false;}
                if(!applied.IsSuccess)
                {
                    if(router.queue.Contains(entry) && !entry.Definition.AllowReselect)router.Finish(entry,ChoiceStatus.Invalidated,reason:applied.Error.Message);
                    return Result<ChoiceState>.Failure(applied.Error);
                }
                if(router.queue.Contains(entry))router.Finish(entry,ChoiceStatus.Submitted,selectedId);
                return Result<ChoiceState>.Success(entry.State);
            }
            public Result<ChoiceState> Cancel(ScopeRef request)
            {
                var found=Resolve(request,true);
                if(!found.IsSuccess)return Result<ChoiceState>.Failure(found.Error);
                if(!found.Value.Definition.CanCancel)return Result<ChoiceState>.Failure(CoreErrorCode.NotAuthorized,"This choice is required.");
                if(found.Value.Cards!=null)return router.SubmitCards(found.Value,Array.Empty<string>(),true);
                router.Finish(found.Value,ChoiceStatus.Cancelled);
                return Result<ChoiceState>.Success(found.Value.State);
            }
            public Result<IDisposable> TrackChoice(ScopeRef request)
            {
                var permission=owner.CheckControl();if(!permission.IsSuccess)return Result<IDisposable>.Failure(permission.Error);
                var found=Resolve(request,false);if(!found.IsSuccess)return Result<IDisposable>.Failure(found.Error);
                var entry=found.Value;
                if(!router.queue.Contains(entry)||!entry.Definition.CanCancel)
                    return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"只能绑定本人仍可取消的选择。");
                return Result<IDisposable>.Success(new ReleaseAction(()=>router.mainThread.Enqueue(()=>{
                    if(entry.Submitting||!router.queue.Contains(entry))return;
                    if(entry.Cards?.Spec.SelectFirstShownOnCancel==true)
                    {
                        if(entry==router.Active)router.SubmitCards(entry,Array.Empty<string>(),true);
                        return;
                    }
                    router.Finish(entry,ChoiceStatus.Cancelled,reason:"ViewClosed");
                })));
            }
            public Result<IDisposable> OpenReadOnly(ScopeRef parent)
            {
                var check=owner.CheckWrite(parent);
                if(!check.IsSuccess)return Result<IDisposable>.Failure(check.Error);
                if(router.queue.Count>0&&!router.queue[0].Definition.AllowInspection)return Result<IDisposable>.Failure(CoreErrorCode.NotAuthorized,"This choice requires uninterrupted input.");
                var reader=new Reader(parent);
                router.readers.Add(reader);router.Promote();
                Action? release=null;
                release=()=>{
                    void Drop(){owner.RemoveCleanup(release!);if(router.readers.Remove(reader))router.Promote();}
                    if(Thread.CurrentThread.ManagedThreadId==router.scopes.ThreadId)Drop();else router.mainThread.Enqueue(Drop);
                };
                owner.OnClose(release);
                return Result<IDisposable>.Success(new ReleaseAction(release));
            }
        }
        // Use the existing module lifetime. Binding a new service on every book open would add cleanup handlers.
        internal Result<IDisposable> Inspect(SessionAccess owner) => new Service(this,owner).OpenReadOnly(owner.Runtime);
        internal Result<ChoiceState> Input(Entry entry,string? option) =>
            option==null ? new Service(this,entry.Owner).Cancel(entry.State.Request) : new Service(this,entry.Owner).Confirm(entry.State.Request,option);
    }
}
