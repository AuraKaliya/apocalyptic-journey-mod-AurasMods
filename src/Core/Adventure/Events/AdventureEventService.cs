using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Events;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Registration;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Adventure.Events
{
    internal interface IEventWindow
    {
        string Definition { get; }
        string Node { get; }
        string Save { get; }
        int Wallet { get; }
        EventOption[] Options();
        IEnumerable<int> NativeBranches();
        bool HasBranch(string definition);
        bool IsChoosing { get; }
        bool Ended { get; }
        bool HasPlainEntry { get; }
        bool IsPlainExit(EventOption option);
        void PrepareEntry();
        void Run(EventOption option);
        void FinishTeam();
        void Enter();
        void BindOriginal(EventPageModel page,Action<string> choose);
        void Show(EventPageModel page,Action<string> choose);
        void Notify(string message);
    }

    internal sealed class AdventureEventService
    {
        internal event Action<ScopeRef,string,string>? PresentedChoice;
        private readonly ScopeCatalog scopes;
        private readonly RegistrationRegistry registry;
        private readonly OperationCoordinator operations;
        private readonly SessionAccess host;
        private readonly IOperationApi control;
        private readonly NetworkActionService network;
        private readonly INetworkActionApi sender;
        private readonly IDisposable projection;
        private readonly string action;
        private readonly EventChoiceJournal journal;
        private readonly Action<string> log;
        private readonly Func<string> hostSave;
        private readonly Dictionary<string,int> visits=new Dictionary<string,int>(StringComparer.Ordinal);
        private readonly HashSet<string> enteringEmpty=new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<OperationId,EventChoiceReceipt> results=new Dictionary<OperationId,EventChoiceReceipt>();
        private readonly Dictionary<string,string> decisions=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> published=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> replicated=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> hostSessions=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly Dictionary<string,string> peerSessions=new Dictionary<string,string>(StringComparer.Ordinal);
        private readonly HashSet<string> followed=new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<(SessionAccess Caller,ScopeRef Adventure,string Intent),(string Page,string Option,long Revision,NetworkTicket Ticket)> tickets=
            new Dictionary<(SessionAccess,ScopeRef,string),(string,string,long,NetworkTicket)>();
        private readonly Dictionary<string,EventBallot> ballots=new Dictionary<string,EventBallot>(StringComparer.Ordinal);
        private EventPageModel? page;
        private IEventWindow? window;
        private RegistrationFrame? editing;
        private NativeEventHooks? native;
        private bool closed;
        private string sharedSave="";
        internal AdventureEventService(ScopeCatalog scopes,RegistrationRegistry registry,OperationCoordinator operations,NetworkActionService network,string dataRoot,Action<string> log,Func<string>? hostSave=null)
        {
            this.scopes=scopes;this.registry=registry;this.operations=operations;this.network=network;journal=new EventChoiceJournal(dataRoot);this.log=log;this.hostSave=hostSave??HostSave;
            host=new SessionAccess(scopes,"Core","AdventureEvents",log);control=operations.Bind(host);sender=network.Bind(host);
            var spec=new NetworkActionSpec("EventVote",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,"CurrentEventVote.v1","TallyEventVote.v1");
            action=sender.RegisterNetworkAction<VoteRequest>(spec,ValidateVote,StoreVote).Value.Action;
            projection=network.RegisterProjection("Adventure.EventDecisions",scope=>
                {var rows=new Dictionary<string,string>(StringComparer.Ordinal);if(scope.Kind==ScopeKind.Adventure){foreach(var p in published)rows[p.Key]=p.Value;
                    foreach(var p in hostSessions)rows["@session/"+p.Key]=p.Value;string id=this.hostSave();if(id.Length>0)rows["@save"]=id;}return rows;},
                (scope,changes)=>{if(scope.Kind!=ScopeKind.Adventure)return;foreach(var change in changes){if(change.Key=="@save"){sharedSave=change.Value??"";continue;}
                    if(change.Key.StartsWith("@session/",StringComparison.Ordinal)){string name=change.Key.Substring(9);if(change.Value==null)peerSessions.Remove(name);else peerSessions[name]=change.Value;continue;}
                    if(change.Value==null)replicated.Remove(change.Key);else replicated[change.Key]=change.Value;}});
            scopes.Released+=ScopeClosed;network.Ticked+=DeliverDecision;
        }
        internal IEventApi Bind(SessionAccess access)=>new Api(this,access);
        internal void AttachNative(){native??=new NativeEventHooks(this,log);}
        internal ScopeRef? HostedAdventure()
        {
            if(closed||!host.IsAuthority||!host.HasLocalPlayer)return null;
            var runs=scopes.OfKind(ScopeKind.Adventure);
            return runs.Count==1?runs[0]:null;
        }
        internal bool Owns(IEventWindow expected)=>ReferenceEquals(window,expected) && page!=null;
        private static string HostSave(){var save=Data.Save.GameSaveManager.GetNowSave();return save==null||string.IsNullOrEmpty(save.Name)||string.IsNullOrEmpty(save.CreatedTime)?"":AtomicFileStore.Key(save.Name+"\n"+save.CreatedTime);}
        internal string SaveIdentity()=>network.CurrentMembership.Connected&&!network.CurrentMembership.IsHost?sharedSave:hostSave();
        internal void LockChoice(IEventWindow source,int index)
        {
            if(OwnsWindow(source))page!.LockBranch(index);
        }
        internal void BindOriginal(IEventWindow nativeWindow)
        {
            if(!ReferenceEquals(window,nativeWindow)||page==null)return;
            // Once a Core room is connected a delayed @save must not leave vanilla listeners unguarded.
            if(nativeWindow.Save.Length==0&&!network.CurrentMembership.Connected)return;
            var captured=page;
            nativeWindow.BindOriginal(captured,id=>Click(captured,id));
            RestoreEntry(captured,nativeWindow);
        }
        private void CheckRecovery(EventPageModel model,IEventWindow actual)
        {
            if(model.Decision.Kind!=EventDecision.Personal||model.Save.Length==0||model.Options.Count==0)return;
            try
            {
                var state=journal.Inspect(model);
                if(state==EventRecovery.None)return;
                if(model.HasExit)LimitToExit(model,actual);
                else if(state==EventRecovery.EntryReady&&!model.SupportsContinuation&&actual.HasPlainEntry)
                    model.RestoreEntry=true;
                else return;
                Diag.For(log,"event.exit-only")?.Write(("page",model.Id),("reason",state));
            }
            catch(Exception ex){Diag.For(log,"event.journal-unavailable")?.Write(("page",model.Id),("reason",ex.GetBaseException()));}
        }
        private static void LimitToExit(EventPageModel model,IEventWindow actual)
        {
            model.LimitToExit();
            if(actual is NativeEventWindow view)view.SyncDisabled(model);
        }
        private void BindPendingSave(EventPageModel model,IEventWindow actual)
        {
            if(model.Save.Length!=0||!network.CurrentMembership.Connected)return;
            string save=actual.Save;
            if(save.Length==0)return;
            model.Save=save;
            CheckRecovery(model,actual);
        }
        private void RestoreEntry(EventPageModel model,IEventWindow actual)
        {
            // EndEvent needs a populated choiceList and a real button as the template.
            if(!model.RestoreEntry||!ReferenceEquals(model,page)||model.Submitted||!actual.IsChoosing||
                actual.Save!=model.Save||!actual.HasPlainEntry)return;
            try
            {
                actual.PrepareEntry();
                if(!actual.Ended)throw new InvalidOperationException("Event entry was not prepared.");
                model.Submitted=true;
            }
            catch(Exception ex){Diag.For(log,"event.native-read-failed")?.Write(("page",model.Id),("reason",ex.GetBaseException()));}
        }
        internal bool Open(IEventWindow actual)
        {
            if(closed || !scopes.ProfileReady)return false;
            var parents=scopes.OfKind(ScopeKind.Adventure);if(parents.Count!=1)return false;
            End();window=actual;string key=actual.Node+"/"+actual.Definition;
            visits.TryGetValue(key,out int n);visits[key]=++n;string pageId=key+"/"+n;
            var open=host.OpenInteraction(parents[0],host.LocalPlayer,"Event/"+pageId);
            if(!open.IsSuccess){window=null;return false;}
            var model=new EventPageModel(pageId,actual.Definition,parents[0],open.Value,host.LocalPlayer,actual.Options(),actual.NativeBranches());page=model;
            model.Save=actual.Save;
            model.CaptureExits(actual.IsPlainExit);
            if(actual is NativeEventWindow bound)native?.AcceptWindow(bound);
            var begun=control.BeginOperation(new OperationRequest(model.Interaction,"options/"+pageId,model.Owner,"Adventure.EventOptions"));
            if(!begun.IsSuccess||!begun.Value.IsNew)return false;
            var frame=registry.Capture(model.Interaction,begun.Value.Operation,new Revision(model.Version),actual.Definition);
            var accepted=new List<(string Provider,EventChanges Change)>();var rejected=new HashSet<string>(StringComparer.Ordinal);
            editing=frame;
            try { frame.Transform(AdventureEventPoints.BeforeOptions,model.Snapshot,(p,e)=>{rejected.Add(p.Value);Diag.For(log, "event.edit-rejected")?.Write(("provider", p), ("reason", e.Message));},(p,change)=>accepted.Add((p.Value,change))); }
            finally {editing=null;}
            bool edited=false;
            foreach(var group in accepted.Where(x=>!rejected.Contains(x.Provider)).GroupBy(x=>x.Provider,StringComparer.Ordinal))
            {
                long before=model.Version;var r=model.Apply(group.Key,group.Select(p=>p.Change),actual.HasBranch);if(r.IsSuccess)edited|=model.Version!=before;
                else Diag.For(log, "event.edit-rejected")?.Write(("provider", group.Key), ("reason", r.Error.Message));
            }
            control.Commit(begun.Value.Transaction!);
            CheckRecovery(model,actual);
            if(model.Decision.Kind!=EventDecision.Personal&&network.CurrentMembership.IsHost)hostSessions[model.TeamEvent]=model.Id;
            network.ProjectionsChanged();
            Diag.For(log, "event.open")?.Write(
                ("id", pageId), ("player", model.Owner.Id), ("choices", model.Options.Count),
                ("decision", model.Decision.Kind));
            if(!edited)return false;
            if(model.Options.Count==0 && model.OnEmpty!=EmptyEventAction.Block)
            {
                if(!enteringEmpty.Add(model.Definition))
                {
                    model.BlockEmpty("空事件分支重复进入 "+model.Definition);
                    Diag.For(log, "event.empty-cycle")?.Write(("page", model.Id));actual.Show(model,id=>Click(model,id));return true;
                }
                try{if(model.OnEmpty==EmptyEventAction.NativeEntry)actual.Enter();else actual.Run(new EventOption("Core/Empty",actual.Definition,model.EmptyArgument));}
                finally{enteringEmpty.Remove(model.Definition);}
            }
            else {actual.Show(model,id=>Click(model,id));RestoreEntry(model,actual);}
            return true;
        }
        private void Click(EventPageModel model,string id)
        {
            if(!ReferenceEquals(model,page)||model.Submitted)return;
            BindPendingSave(model,window!);
            if(model.RestoreEntry){RestoreEntry(model,window!);return;}
            if(model.Decision.Kind==EventDecision.Personal||!network.CurrentMembership.Connected)
            {
                var r=Choose(host,model.Snapshot(),id,model.ClickIntent(),false);
                if(!r.IsSuccess){Diag.For(log, "event.choice-rejected")?.Write(("reason", r.Error.Message));window?.Notify("选项未生效　"+r.Error.Message);}
                else if(r.Value.Status==EventChoiceState.NeedsReconciliation&&ReferenceEquals(model,page))
                    window?.Notify("选择结果待核对，已暂停重复结算。");
            }
            else
            {
                var r=Send(host,model.Snapshot(),id,model.VoteIntent(id));
                if(!r.IsSuccess){Diag.For(log, "event.vote-rejected")?.Write(("reason", r.Error.Message));window?.Notify("投票未提交　"+r.Error.Message);}
                else window?.Notify("已投票，等待队伍决定。达成条件前可以改选。");
            }
        }
        private Result<Unit> Guard(SessionAccess access,EventPage snapshot)
        {
            if(snapshot==null)return Bad("An event page is required.");
            var ready=access.CheckWrite(snapshot.Interaction);if(!ready.IsSuccess)return ready;
            return page!=null && snapshot.Interaction.Equals(page.Interaction)&&snapshot.Player.Equals(access.LocalPlayer)&&snapshot.Revision.Value==page.Version ?
                Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(CoreErrorCode.StaleRevision,"The event page changed.");
        }
        private Result<EventChoiceReceipt> Choose(SessionAccess access,EventPage snapshot,string id,string intent,bool team)
        {
            if(snapshot==null||string.IsNullOrWhiteSpace(id)||string.IsNullOrWhiteSpace(intent))return Result<EventChoiceReceipt>.Failure(CoreErrorCode.InvalidInput,"Missing event option or intent.");
            // Use the adventure scope so a synchronous script can close the interaction or open its next page.
            if(!snapshot.Player.Equals(access.LocalPlayer))return Result<EventChoiceReceipt>.Failure(CoreErrorCode.NotAuthorized,"The event belongs to another player.");
            var api=operations.Bind(access);
            var start=api.BeginOperation(new OperationRequest(snapshot.Adventure,intent,snapshot.Player,"Adventure.EventChoice",
                JsonConvert.SerializeObject(new {Page=snapshot.PageId,Option=id,Version=snapshot.Revision.Value,Team=team})));
            if(!start.IsSuccess)return Result<EventChoiceReceipt>.Failure(start.Error);
            var op=start.Value.Operation;
            if(!start.Value.IsNew)return ReadReceipt(access,snapshot.Adventure,op);
            var tx=start.Value.Transaction!;
            Result<EventChoiceReceipt> Reject(CoreError error)
            {api.Cancel(tx,CancelReason.PrerequisiteLost);return Result<EventChoiceReceipt>.Failure(error);}
            var check=Guard(access,snapshot);if(!check.IsSuccess)return Reject(check.Error);
            var model=page!;var actual=window!;var option=model.Options.FirstOrDefault(o=>o.Id==id);
            if(option==null||option.DisabledReason!=null)return Reject(new CoreError(CoreErrorCode.InvalidInput,option?.DisabledReason??"Option no longer exists."));
            bool offline=!network.CurrentMembership.Connected;
            if(!offline&&(model.Decision.Kind!=EventDecision.Personal)!=team||
                offline&&model.Decision.Kind==EventDecision.DesignatedMember&&model.Decision.Member!=model.Owner.Id)
                return Reject(new CoreError(CoreErrorCode.NotAuthorized,"This event requires its designated decision path."));
            bool followHost=team&&network.CurrentMembership.Connected&&!network.CurrentMembership.IsHost;
            bool recovering=false;
            Result<Unit> Available()
            {
                if(!ReferenceEquals(page,model)||model.Submitted||!actual.IsChoosing)
                    return Result<Unit>.Failure(CoreErrorCode.Conflict,"当前事件选择已结束或正在结算。");
                if(!followHost&&actual.Wallet<option.Gold)return Bad("当前金币不足。");
                string save=actual.Save;
                if(save.Length==0||model.Save!=save)
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"无法确认当前冒险存档。");
                try{recovering=journal.Inspect(model,op)!=EventRecovery.None;}
                catch(Exception ex)
                {
                    Diag.For(log,"event.journal-unavailable")?.Write(("page",model.Id),("reason",ex.GetBaseException()));
                    return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"无法核对事件记录，已暂停结算。");
                }
                if(recovering&&(model.Decision.Kind!=EventDecision.Personal||!model.IsExit(option)||!actual.IsPlainExit(option)))
                    return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"上次选择已记录，无法重复结算。");
                return Result<Unit>.Success(Unit.Value);
            }
            var frame=registry.Capture(model.Adventure,op,new Revision(model.Version),model.Definition);
            var staged=operations.StageNativeStep(access,tx,"event/"+model.Id,Available,()=>
            {
                int before=actual.Wallet;
                void Record(EventChoiceState status,int after,string reason="")
                {var result=new EventChoiceReceipt(model.Id,id,model.Owner,op,status,before,after,reason);
                    bool entryReady=status==EventChoiceState.Submitted&&model.Decision.Kind==EventDecision.Personal&&
                        OwnsWindow(actual)&&actual.Ended&&actual.HasPlainEntry;
                    journal.Write(model.Save,result,entryReady);
                    results[op]=result;}
                Record(EventChoiceState.NeedsReconciliation,before,"Native branch has not returned.");
                model.Submitted=true;
                try
                {
                    if(followHost)actual.FinishTeam();else actual.Run(option);
                    if(!followHost&&OwnsWindow(actual)&&actual.IsChoosing)
                    {
                        if(model.IsExit(option))throw new InvalidOperationException("Native EndEvent did not finish the page.");
                        if(model.Decision.Kind!=EventDecision.Personal&&model.SupportsContinuation&&option.NativeIndex.HasValue)
                        {
                            // One winning team choice, then the host still has to confirm Entry.
                            actual.PrepareEntry();
                            if(!actual.Ended)throw new InvalidOperationException("Team event entry was not prepared.");
                        }
                    }
                    Record(followHost?EventChoiceState.WaitingForParty:EventChoiceState.Submitted,actual.Wallet);
                }
                catch(Exception ex){Record(EventChoiceState.NeedsReconciliation,actual.Wallet,ex.GetBaseException().Message);throw;}
            });
            if(!staged.IsSuccess){api.Cancel(tx,CancelReason.PrerequisiteLost);return Result<EventChoiceReceipt>.Failure(staged.Error);}
            var receipt=api.Commit(tx);if(!receipt.IsSuccess)return Result<EventChoiceReceipt>.Failure(receipt.Error);
            if(!results.TryGetValue(op,out var completed))return Result<EventChoiceReceipt>.Failure(CoreErrorCode.Conflict,receipt.Value.Reason);
            bool committed=receipt.Value.Status==OperationStatus.Committed;
            if(committed&&!recovering)
            {
                frame.Append(AdventureEventPoints.AfterChoice,()=>completed,receipt.Value,operations.RunChild);
                try{PresentedChoice?.Invoke(model.Adventure,model.Definition,op.Value);}
                catch(Exception ex){Diag.For(log, "events.presentation-observer-failed")?.Write(("reason", ex.GetBaseException()));}
            }
            // EndEvent leaves the window alive for Entry. A child Init may also reuse its view.
            // Hold the submission guard through all callbacks, and advance only this exact page.
            if(option.NativeIndex.HasValue&&ReferenceEquals(page,model)&&OwnsWindow(actual)&&
               model.Decision.Kind==EventDecision.Personal&&model.SupportsContinuation&&actual.IsChoosing)
            {
                if(committed&&!recovering&&!model.IsExit(option))model.Continue(op.Value);
                else if(!committed&&model.HasExit){LimitToExit(model,actual);model.Submitted=false;}
            }
            Diag.For(log, "event.choice")?.Write(
                ("page", model.Id), ("player", model.Owner.Id), ("option", id),
                ("operation", op), ("status", completed.Status), ("revision",snapshot.Revision.Value),
                ("continuing",!model.Submitted), ("recoveryExit",recovering));
            return Result<EventChoiceReceipt>.Success(completed);
        }
        private sealed class VoteRequest{public string Page="",Option="";public long Revision;}
        private Result<Unit> ValidateVote(NetworkActionContext<VoteRequest> c)
        {var p=page;return p==null||c.Payload==null||p.Id!=c.Payload.Page||p.Version!=c.Payload.Revision||p.Decision.Kind==EventDecision.Personal||
            !p.Options.Any(o=>o.Id==c.Payload.Option&&o.DisabledReason==null&&o.Gold<=window!.Wallet)?Bad("Event vote is obsolete, unaffordable or ineligible."):Result<Unit>.Success(Unit.Value);}
        private Result<string> StoreVote(IStagingContext stage,NetworkActionContext<VoteRequest> c)
        {
            var current=page!;var room=network.CurrentMembership;
            if(!ballots.TryGetValue(current.Id,out var vote))ballots[current.Id]=vote=new EventBallot();
            var valid=vote.Check(current.Decision,room.HostMember,room.Members,c.Player.Id,c.Payload.Option);
            if(!valid.IsSuccess)return Result<string>.Failure(valid.Error);
            var step=operations.StageMemory(host,stage,"event/vote/"+current.Id,()=>ValidateVote(c),()=>
            {var chosen=vote.Vote(current.Decision,room.HostMember,room.Members,c.Player.Id,c.Payload.Option);
                if(!chosen.IsSuccess)throw new InvalidOperationException(chosen.Error.Message);if(chosen.Value!=null)decisions[current.Id]=chosen.Value;},network.ProjectionsChanged);
            return step.IsSuccess?Result<string>.Success(new JObject{["page"]=current.Id,["voter"]=c.Player.Id,["option"]=c.Payload.Option}.ToString()):Result<string>.Failure(step.Error);
        }
        private Result<NetworkTicket> Send(SessionAccess access,EventPage snapshot,string id,string intent)
        {
            if(snapshot==null||string.IsNullOrWhiteSpace(id)||string.IsNullOrWhiteSpace(intent))return Result<NetworkTicket>.Failure(CoreErrorCode.InvalidInput,"Missing event page, option or intent.");
            var health=access.CheckRead(snapshot.Adventure);if(!health.IsSuccess)return Result<NetworkTicket>.Failure(health.Error);
            if(!snapshot.Player.Equals(access.LocalPlayer))return Result<NetworkTicket>.Failure(CoreErrorCode.NotAuthorized,"Another player's event is private.");
            var key=(access,snapshot.Adventure,intent);
            if(tickets.TryGetValue(key,out var old))return old.Page==snapshot.PageId&&old.Option==id&&old.Revision==snapshot.Revision.Value
                ?Result<NetworkTicket>.Success(old.Ticket):Result<NetworkTicket>.Failure(CoreErrorCode.Conflict,"The vote intent already has a different choice.");
            var ready=Guard(access,snapshot);if(!ready.IsSuccess)return Result<NetworkTicket>.Failure(ready.Error);
            string? team=TeamSession(page!);
            if(team==null)return Result<NetworkTicket>.Failure(CoreErrorCode.SourceUnavailable,"Waiting for the host's event session.");
            var sent=network.Bind(access).SubmitNetworkAction(new NetworkActionRequest<VoteRequest>(action,1,snapshot.Adventure,intent,new VoteRequest{Page=team,Option=id,Revision=snapshot.Revision.Value}));
            if(sent.IsSuccess)tickets[key]=(snapshot.PageId,id,snapshot.Revision.Value,sent.Value);
            return sent;
        }
        private string? TeamSession(EventPageModel p)
        {
            if(network.CurrentMembership.IsHost)return p.Id;
            if(!peerSessions.TryGetValue(p.TeamEvent,out string id)||followed.Contains(id))return null;
            return id;
        }
        private void DeliverDecision()
        {var p=page;if(p==null||p.Submitted||window==null)return;
            if(p.Save.Length==0)
            {
                BindPendingSave(p,window);
                if(p.RestoreEntry){RestoreEntry(p,window);return;}
            }
            if(p.Decision.Kind==EventDecision.Personal)return;
            var room=network.CurrentMembership;
            if(room.IsHost&&ballots.TryGetValue(p.Id,out var ballot)&&!decisions.ContainsKey(p.Id))
            {var winner=ballot.Resolve(p.Decision,room.HostMember,room.Members);if(winner!=null){decisions[p.Id]=winner;network.ProjectionsChanged();}}
            var rows=room.IsHost?decisions:replicated;string? session=TeamSession(p);
            if(session!=null&&rows.TryGetValue(session,out string id))
            {
                if(room.IsHost&&window!=null&&p.Options.Any(o=>o.Id==id&&o.Gold>window.Wallet))
                {decisions.Remove(p.Id);ballots.Remove(p.Id);return;}
                ClickTeam(p,session,id);
            }}
        private void ClickTeam(EventPageModel p,string session,string id)
        {
            // A temporary readiness failure must not consume the one stable host decision intent.
            if(window==null||!window.IsChoosing||p.Save.Length==0||p.Save!=window.Save)return;
            var result=Choose(host,p.Snapshot(),id,"team/"+p.Id,true);
            if(!result.IsSuccess){Diag.For(log, "event.team-rejected")?.Write(("reason", result.Error.Message));return;}
            if(network.CurrentMembership.IsHost&&result.Value.Status==EventChoiceState.Submitted)
            {published[p.Id]=id;network.ProjectionsChanged();}
            else if(result.Value.Status==EventChoiceState.WaitingForParty)followed.Add(session);
        }
        internal bool OwnsWindow(IEventWindow candidate)=>ReferenceEquals(window,candidate)&&page!=null&&scopes.IsLive(page.Interaction);
        private void ReleaseWindow(){var old=window;page=null;window=null;if(old is NativeEventWindow view)native?.ReleaseWindow(view);}
        internal void End(){var old=page;ReleaseWindow();if(old!=null&&scopes.IsLive(old.Interaction))scopes.Close(old.Interaction);}
        private void ScopeClosed(ScopeRef scope){if(page?.Interaction.Equals(scope)==true)ReleaseWindow();
            if(scope.Kind==ScopeKind.Adventure){native?.ReleaseWait(scope);visits.Clear();results.Clear();ballots.Clear();decisions.Clear();published.Clear();replicated.Clear();
                hostSessions.Clear();peerSessions.Clear();followed.Clear();tickets.Clear();sharedSave="";} }
        private Result<EventChoiceReceipt> ReadReceipt(SessionAccess access,ScopeRef adventure,OperationId op)
        {
            var ready=access.CheckRead(adventure);if(!ready.IsSuccess)return Result<EventChoiceReceipt>.Failure(ready.Error);
            if(adventure.Kind!=ScopeKind.Adventure||string.IsNullOrWhiteSpace(op.Value))return Result<EventChoiceReceipt>.Failure(CoreErrorCode.InvalidInput,"An adventure and original operation ID are required.");
            if(results.TryGetValue(op,out var record)&&record.Player.Equals(access.LocalPlayer))return Result<EventChoiceReceipt>.Success(record);
            try {
                var row=journal.Find(SaveIdentity(),access.LocalPlayer,op);
                return row==null?Result<EventChoiceReceipt>.Failure(CoreErrorCode.SourceUnavailable,"No receipt for this adventure and player."):
                    Result<EventChoiceReceipt>.Success(row);}
            catch(Exception ex){return Result<EventChoiceReceipt>.Failure(CoreErrorCode.NeedsReconciliation,ex.GetBaseException().Message);}
        }
        internal void Close(){if(closed)return;closed=true;native?.Dispose();End();scopes.Released-=ScopeClosed;network.Ticked-=DeliverDecision;projection.Dispose();host.Close();}
        private static Result<Unit> Bad(string why)=>Result<Unit>.Failure(CoreErrorCode.InvalidInput,why);
        private sealed class Api:IEventApi
        {
            private readonly AdventureEventService world;private readonly SessionAccess access;
            internal Api(AdventureEventService world,SessionAccess access){this.world=world;this.access=access;}
            public Result<EventPage> GetEventOptions(ScopeRef adventure,OwnerRef player){var r=access.CheckRead(adventure);if(!r.IsSuccess)return Result<EventPage>.Failure(r.Error);
                if(!player.Equals(access.LocalPlayer))return Result<EventPage>.Failure(CoreErrorCode.NotAuthorized,"Another player's event is private.");
                return world.page!=null&&world.scopes.Contains(adventure,world.page.Interaction)?Result<EventPage>.Success(world.page.Snapshot()):Result<EventPage>.Failure(CoreErrorCode.SourceUnavailable,"No active event here.");}
            public Result<EventChanges> SetEventOptions(EditToken token,Revision expected,EventChanges edits){var f=world.editing;if(f==null||edits==null)return Result<EventChanges>.Failure(CoreErrorCode.NotAuthorized,"The event edit window is closed.");
                var r=RegistrationFrame.CheckEdit(token,access,f.Scope,f.Operation,AdventureEventPoints.BeforeOptions.Id);return !r.IsSuccess?Result<EventChanges>.Failure(r.Error):expected.Equals(f.Revision)?Result<EventChanges>.Success(edits):Result<EventChanges>.Failure(CoreErrorCode.StaleRevision,"Event options changed.");}
            public Result<EventChoiceReceipt> Choose(EventPage page,string optionId,string intentId)=>world.Choose(access,page,optionId,intentId,false);
            public Result<EventChoiceReceipt> GetChoiceReceipt(ScopeRef adventure,OperationId operation)=>world.ReadReceipt(access,adventure,operation);
            public Result<NetworkTicket> SubmitTeamChoice(EventPage page,string optionId,string intentId)=>world.Send(access,page,optionId,intentId);
        }
    }
}
