using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Newtonsoft.Json;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        private sealed class ActionWire
        {
            public string Id="",Native="",Token="",Owner="",Controller="",Individual="",Card="",Target="",Executor="";
            public string Room="",IntentKey="",IntentResult="";public long Membership,Slot;public CombatTeam Team,Side;public bool Skipped;
            public string? ControlOrigin,FormOrigin;
            public IntentWrite[] TargetWrites=Array.Empty<IntentWrite>();
            [JsonIgnore] public bool CheckTarget;
        }
        private readonly Dictionary<(ScopeRef,string),ActionWire> reports=new Dictionary<(ScopeRef,string),ActionWire>();
        private readonly Dictionary<(ScopeRef,string),ActionWire> pendingReports=new Dictionary<(ScopeRef,string),ActionWire>();
        private readonly Dictionary<(ScopeRef,string),NetworkTicket> reportTickets=new Dictionary<(ScopeRef,string),NetworkTicket>();
        private readonly Dictionary<(ScopeRef,string),ActionWire> witnesses=new Dictionary<(ScopeRef,string),ActionWire>();
        private readonly Dictionary<(ScopeRef,string),long> reportExpiry=new Dictionary<(ScopeRef,string),long>();
        internal Action<ScopeRef,string,string,string,string,string,string,string,string>? Interaction;
        private void ObserveAction(ScopeRef scope,ActionWire action)=>Interaction?.Invoke(scope,action.Id,action.Skipped?"Skipped":"Action",
            action.Card,action.Target,action.Owner,action.Controller,action.Executor,action.Native);
        private void ObserveUnit(Actor actor,string kind)
        {
            var d=actor.Data;
            Interaction?.Invoke(actor.Unit.Battle,d.Token+"/"+Invariant(d.Sequence),kind,d.Definition,d.Side.ToString(),d.Owner,d.Controller,"",d.Native);
        }
        private void RecordAction(Actor actor,CompanionActionFact f,long sequence)
        {
            var w=new ActionWire{Id=f.ActionId,Native=f.Unit.InstanceId,Token=actor.Data.Token,Owner=f.OriginalOwner?.Id??"",Controller=f.Controller?.Id??"",Individual=f.Individual??"",
                Card=f.CardDefinition,Target=f.Target??"",Executor=f.Executor,Slot=sequence,Team=f.OriginalTeam,Side=f.ActingTeam,Skipped=f.Skipped,
                Room=room,Membership=roomGeneration,ControlOrigin=f.ControlStep,FormOrigin=f.BorrowedStep};
            ObserveAction(f.Unit.Battle,w);
            var key=(f.Unit.Battle,f.ActionId);if(scopes.IsAuthority){reports[key]=w;dirty=true;}
            else {pendingReports[key]=w;reportExpiry[key]=ProjectionAfter(30000);}
            Diag.For(log, "companion.action")?.Write(
                ("action", w.Id), ("unit", w.Native), ("originalOwner", w.Owner),
                ("controller", w.Controller), ("executor", w.Executor), ("target", w.Target),
                ("skipped", w.Skipped));
        }
        private Result<Unit> CheckReport(NetworkActionContext<ActionWire> c)
        {
            var f=c.Payload;
            if(f==null||!Digest(f.Id)||f.Executor!=c.Player.Id||f.Slot<1||!Named(f.Token)||!Named(f.Card)||Hash(f.Token,Invariant(f.Slot),f.Card)!=f.Id)
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"Invalid action or reporting endpoint.");
            if(!expectedReports.TryGetValue((c.Scope,f.Id),out var original))return Fail<Unit>(CoreErrorCode.SourceUnavailable,"The host has not observed the original action slot.");
            if(original.ControlOrigin!=f.ControlOrigin||original.FormOrigin!=f.FormOrigin)return Fail<Unit>(CoreErrorCode.Conflict,"The original card effect step has changed.");
            if(original.Room!=room||original.Membership!=roomGeneration||f.Room!=room||f.Membership!=roomGeneration||
                original.Token!=f.Token||original.Native!=f.Native||original.Slot!=f.Slot||original.Executor!=f.Executor||original.Owner!=f.Owner||original.Controller!=f.Controller||
                original.Team!=f.Team||original.Side!=f.Side||original.Individual!=f.Individual||original.Card!=f.Card)
                return Fail<Unit>(CoreErrorCode.NotAuthorized,"The report differs from the host's original card, owner, controller, side or execution endpoint.");
            if(original.CheckTarget&&(original.Skipped!=f.Skipped||original.Target!=f.Target))
                return Fail<Unit>(CoreErrorCode.Conflict,"The original action's frozen target or skip decision differs from the host witness.");
            if(f.IntentKey.Length>0&&(!intentWitnesses.TryGetValue((c.Scope,f.Id),out var plan)||f.IntentKey!=plan.Key||plan.Room!=room||
                plan.Members!=roomGeneration||f.Skipped||f.IntentResult is not ("Applied" or "NeedsReconciliation" or "AwaitingTargets" or "AwaitingElements")||
                !actors.TryGetValue((c.Scope,f.Native),out var actor)||!ValidReportedWrites(actor,plan,f)))
                return Fail<Unit>(CoreErrorCode.Conflict,"回报与房主批准的原精灵意图不符。");
            if(reports.TryGetValue((c.Scope,f.Id),out var prior)&&JsonConvert.SerializeObject(prior)!=JsonConvert.SerializeObject(f))
                return Fail<Unit>(CoreErrorCode.Conflict,"The original action has different evidence.");
            return Ok();
        }
        private Result<string> StageReport(IStagingContext stage,NetworkActionContext<ActionWire> command)
        {
            var r=operations.StageMemory(authority!,stage,"companion/action/"+command.Payload.Id,()=>CheckReport(command),()=>
            {var f=command.Payload;reports[(command.Scope,f.Id)]=f;ImportAction(command.Scope,f);
             if(f.IntentKey.Length>0&&intentWitnesses.TryGetValue((command.Scope,f.Id),out var plan)&&actions.TryGetValue((command.Scope,f.Id),out var fact)&&
                 actors.TryGetValue((command.Scope,f.Native),out var actor))FinishOrRoute(command.Scope,actor,fact,plan,f.IntentResult,f.TargetWrites);
             dirty=true;});
            return r.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(r.Error);
        }
        private void ImportAction(ScopeRef b,ActionWire f)
        {
            if(!actors.TryGetValue((b,f.Native),out var a)||a.Data.Token!=f.Token)return;
            if(!actions.ContainsKey((b,f.Id)))ObserveAction(b,f);
            actions[(b,f.Id)]=new CompanionActionFact(f.Id,a.Unit,Player(f.Owner),Player(f.Controller),f.Team,f.Side,f.Individual.Length>0?f.Individual:null,f.Card,
                f.Target.Length>0?f.Target:null,f.Executor,f.Skipped){ControlStep=f.ControlOrigin,BorrowedStep=f.FormOrigin};
        }
        private IReadOnlyDictionary<string,string> PublishBattle(ScopeRef scope,string member)
        {
            var values=new Dictionary<string,string>(StringComparer.Ordinal);
            if(closed||!scopes.IsAuthority)return values;
            if(scope.Kind==ScopeKind.Adventure){var key=AdventureKey(scope);if(key.IsSuccess){values["save"]=key.Value;try{WriteGrowthProjection(values,member,key.Value);}catch(Exception e){GrowthIssue(e);}}return values;}
            if(scope.Kind!=ScopeKind.Battle)return values;
            WriteCarryCards(scope,member,values);
            foreach(var item in elementIssued.Where(i=>i.Key.Scope.Equals(scope)&&i.Value.Writer==member))values["element/"+item.Key.Id]=JsonConvert.SerializeObject(item.Value);
            foreach(var item in intentWriteOrders.Where(i=>i.Key.Scope.Equals(scope)&&i.Value.Recipient==member))values["intent-write/"+item.Key.Id]=JsonConvert.SerializeObject(item.Value);
            foreach(var item in shields.Where(i=>i.Key.Item1.Equals(scope)&&i.Value.Recipient==member))values["training-shield/"+item.Value.Id]=JsonConvert.SerializeObject(item.Value);
            foreach(var outcome in intentOutcomes.Where(i=>i.Key.Scope.Equals(scope)))values["intent-result/"+outcome.Key.Key]=outcome.Value?"ok":"rejected";
            foreach(var item in intentPlayerProofs.Where(t=>t.Key.Scope.Equals(scope)))values["intent-player/"+item.Key.Member]=JsonConvert.SerializeObject(item.Value);
            WriteSetOwners(scope,member,values);
            WriteSchoolSurvey(scope,member,values);
            foreach(var pair in roleCompletions.Where(p=>p.Key.Scope.Equals(scope)))values["role-done/"+pair.Value.Key]=JsonConvert.SerializeObject(pair.Value);
            foreach(var item in cardTargets.Where(t=>t.Key.Battle.Equals(scope)))values["target/"+item.Key.Instance]=JsonConvert.SerializeObject(item.Value);
            foreach(var row in actors.Values.Where(a=>!a.Admitting&&a.Unit.Battle.Equals(scope)).Select(a=>a.Data)
                .Concat(retiredUnits.Where(p=>p.Key.Item1.Equals(scope)).Select(p=>p.Value)).Concat(pendingUnits.Where(p=>p.Key.Item1.Equals(scope)).Select(p=>p.Value)))
            {
                if(row.RoleMaximum>0&&!row.Retired&&RoleBody(row.Native) is {} body)
                    row.SeatBuffs=Combat.Careers.NativeCareerStatusImage.SeatDisplay(body);
                values["unit/"+row.Token]=JsonConvert.SerializeObject(row);
            }
            foreach(var r in reports.Where(p=>p.Key.Item1.Equals(scope)))values["action/"+r.Key.Item2]=JsonConvert.SerializeObject(r.Value);
            foreach(var w in expectedReports.Where(p=>p.Key.Item1.Equals(scope)&&p.Value.Executor==member&&p.Value.Room==room&&p.Value.Membership==roomGeneration&&!reports.ContainsKey(p.Key)))
                values["witness/"+w.Key.Item2]=JsonConvert.SerializeObject(w.Value);
            return values;
        }
        private void ReceiveBattle(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
        {
            if(scope.Kind==ScopeKind.Adventure)
            {if(delta.TryGetValue("save",out var key)){if(Digest(key))saves[scope]=key!;else saves.Remove(scope);}ReadGrowthProjection(scope,delta);return;}
            if(scope.Kind!=ScopeKind.Battle)return;
            foreach(var item in delta)
            {
                if(item.Key.StartsWith("element/",StringComparison.Ordinal)){ReceiveElement(scope,item.Key.Substring(8),item.Value);continue;}
                if(item.Key.StartsWith("training-scan/",StringComparison.Ordinal)){ReadSchoolSurvey(scope,item.Key.Substring(14),item.Value);continue;}
                if(item.Key.StartsWith("training-shield/",StringComparison.Ordinal)){ReadShield(scope,item.Key.Substring(16),item.Value);continue;}
                if(item.Key.StartsWith("intent-write/",StringComparison.Ordinal)){ReadOwnedWrite(scope,item.Key.Substring(13),item.Value);continue;}
                if(item.Key.StartsWith("intent-result/",StringComparison.Ordinal))
                {var key=item.Key.Substring(14);if(Digest(key)&&item.Value is "ok" or "rejected"){intentOutcomes[(scope,key)]=item.Value=="ok";foreach(var d in plannerDecks.Values.Where(v=>v.Used.Contains(key)))d.Executed[key]=item.Value=="ok";}continue;}
                if(item.Key.StartsWith("intent-player/",StringComparison.Ordinal)){AcceptIntentPlayer(scope,item.Key.Substring(14),item.Value);continue;}
                if(item.Key.StartsWith("gear-owner/",StringComparison.Ordinal)){ReadSetOwner(scope,item.Key.Substring(11),item.Value);continue;}
                if(item.Key.StartsWith("role-done/",StringComparison.Ordinal)){ReadRoleCompletion(scope,item.Key.Substring(10),item.Value);continue;}
                if(item.Key.StartsWith("carry/",StringComparison.Ordinal)){ReadCarryCard(scope,item.Key.Substring(6),item.Value);continue;}
                if(item.Key.StartsWith("target/",StringComparison.Ordinal)){AcceptCardTarget(scope,item.Key.Substring(7),item.Value);continue;}
                if(item.Value==null&&item.Key.StartsWith("unit/",StringComparison.Ordinal))
                {
                    string token=item.Key.Substring(5);
                    foreach(var row in replicas.Where(p=>p.Key.Item1.Equals(scope)&&p.Value.Token==token).ToArray())
                    {
                        replicas.Remove(row.Key);
                        if(actors.TryGetValue(row.Key,out var provisional)&&provisional.Data.Token==token&&provisional.Data.Preparing)
                        {provisional.Data.Uncertain=true;provisional.Data.Preparing=false;}
                    }
                    continue;
                }
                if(item.Value==null)continue;
                if(item.Key.StartsWith("unit/",StringComparison.Ordinal))
                {
                    var d=JsonConvert.DeserializeObject<WireUnit>(item.Value);
                    if(d==null||!Named(d.Token)||!Named(d.Native)||item.Key!="unit/"+d.Token || d.RoleSkillClock==null ||
                        d.SeatBuffs!=null&&(d.SeatBuffs.Count>512||d.SeatBuffs.Any(pair=>!Named(pair.Key)||pair.Value<0))||
                        d.RoleSkillClock.Count>512||d.RoleSkillClock.Any(k=>!Named(k.Key)||k.Value<0))continue;
                    var key=(scope,d.Native);var token=(scope,d.Token);
                    if(d.Retired)
                    {
                        if(retiredUnits.TryGetValue(token,out var retired)&&retired.Sequence>d.Sequence)continue;
                        retiredUnits[token]=d;
                        if(replicas.TryGetValue(key,out var current)&&current.Token==d.Token)replicas.Remove(key);
                        ApplyReplica(scope,d);
                    }
                    else if(!retiredUnits.ContainsKey(token)&&(!replicas.TryGetValue(key,out var previous)||previous.Token!=d.Token||previous.Sequence<=d.Sequence))
                    {replicas[key]=d;ApplyReplica(scope,d);}
                }
                else if(item.Key.StartsWith("witness/",StringComparison.Ordinal))
                {
                    var w=JsonConvert.DeserializeObject<ActionWire>(item.Value);
                    if(w!=null&&Digest(w.Id)&&item.Key=="witness/"+w.Id&&w.Executor==network?.CurrentMembership.LocalMember)
                        witnesses[(scope,w.Id)]=w;
                }
                else if(item.Key.StartsWith("action/",StringComparison.Ordinal))
                {
                    var f=JsonConvert.DeserializeObject<ActionWire>(item.Value);
                    if(f==null||!Digest(f.Id)||item.Key!="action/"+f.Id)continue;reports[(scope,f.Id)]=f;ImportAction(scope,f);
                }
            }
        }
        private readonly Dictionary<(ScopeRef Scope,string Token),long> replicaRetries=new();
        private void ApplyReplica(ScopeRef scope,WireUnit d)
        {
            if(native is not NativeCompanions n)return;
            actors.TryGetValue((scope,d.Native),out var actor);
            if(d.Retired)
            {
                if(actor==null||actor.Data.Token!=d.Token)return;
                var old=actor.Data;actor.Data=d;
                if(!old.Retired&&d.Exit!=CompanionExit.BattleEnded&&n.TryUnit(d.Native,out var o)&&o is Partner&&ReferenceEquals(o,actor.Model))
                    n.Withdraw(o,d.Exit);
                ReleaseSeat(actor);
                actor.Borrowed?.Restore(false);actor.Borrowed=null;RememberExit(scope,actor);return;
            }
            if(actor?.LocalRetired==true&&actor.Data.Token==d.Token)return;
            if(d.RoleMaximum>0&&d.RoleCareer.Length>0)
            {
                if(actor==null&&FightManager.Instance?.statuses.ContainsKey(d.Owner)==true&&Witch.UI.UIManager.Instance?.GetUI<Witch.UI.Window.FightUI>("FightUI")!=null)
                {
                    // One unavailable replica must not abort the other updates in this message.
                    var key=(scope,d.Token);
                    if(replicaRetries.TryGetValue(key,out var after)&&ProjectionNow<after)return;
                    try{InstallSeat(scope,d,null);replicaRetries.Remove(key);}
                    catch(Exception error)
                    {
                        if(!replicaRetries.ContainsKey(key))
                            Diag.For(log,"companion.seat-replica-pending")?.Write(("unit",d.Native),("reason",error.GetBaseException()));
                        replicaRetries[key]=ProjectionAfter(2000);
                    }
                }
                else if(actor!=null&&actor.Data.Token==d.Token&&actor.Data.Sequence<=d.Sequence)
                {
                    bool updated=!ReferenceEquals(actor.Data,d);
                    actor.Data=d;
                    if(updated&&actor.VerifiedReplica&&actor.Seat?.Status is StatusManager status)BindSeatDisplay(status,d);
                    RefreshSeatAppearance(actor);
                }
                return;
            }
            if(!n.TryUnit(d.Native,out var model)||model.Id!=d.Definition)return;
            var state=snapshot(scope);var live=state.IsSuccess?state.Value.Units.FirstOrDefault(u=>u.InstanceId==d.Native&&!u.Dead):null;
            if(live==null||actor!=null&&actor.Data.Token==d.Token&&actor.Data.Sequence>d.Sequence)return;
            if(actor!=null&&actor.VerifiedReplica&&actor.Data.Token!=d.Token&&ReferenceEquals(actor.Model,model)&&Same(live.Unit,actor.Unit))return;
            if(actor!=null&&actor.VerifiedReplica&&actor.Data.Token==d.Token&&(!ReferenceEquals(actor.Model,model)||!Same(live.Unit,actor.Unit)))return;
            // A carry restore may compare against an earlier placeholder birth.
            // Advance that snapshot only across our own one-time initialization,
            // and only when the owner still observes the exact untouched body.
            bool refreshBirth=false;
            if(model is Partner placeholder&&d.AttachedToOwner&&n.AwaitingOpening(placeholder))
            {
                if(d.Preparing||d.Uncertain)return;
                if(d.UseCarriedBody&&d.Owner==scopes.LocalPlayer.Id&&carryBirths.TryGetValue(placeholder,out var initial)&&
                    placeholder.Status is StatusManager existing&&existing.LastStatusDataVersion==0)
                {
                    try{refreshBirth=initial.Digest()==ReadCarryBody(placeholder,true,0,0).Digest();}
                    catch(Exception error){AttachmentIssue(d.Native,error);}
                }
            }
            Install(scope,live.Unit,d);actor=actors[(scope,d.Native)];actor.VerifiedReplica=true;
            if(model is Partner follower&&d.AttachedToOwner&&!d.Uncertain)
                BindAttachment(n,follower,d,true);
            if(model is Partner declared&&d.CapturedForm&&d.IntentDeckSource.Length!=0&&InstallIntentDeck(declared))
            {
                if(d.IntentState!=null)RestoreIntentState(actor,d.IntentState,d.IntentRemaining);
                RetainDeliveryOrigins(actor);
                if(refreshBirth&&!n.AwaitingOpening(declared))ObserveCarryBirth(declared);
            }
            if(model is Partner roleBody&&d.RoleCareer.Length!=0&&actor.AppliedRole!=d.RoleSource)
            {n.RoleAppearance(roleBody,d.RoleCareer,d.RoleModel);actor.AppliedRole=d.RoleSource;}
            string form=FormKey(d);
            if(actor.AppliedForm!=form)
            {
                actor.Borrowed?.Restore();actor.Borrowed=null;actor.AppliedForm="";
                if(form.Length>0&&d.Form!=null)
                {actor.Borrowed=new NativeCompanions.Form(n,model,d.Form,d.Traits);actor.AppliedForm=form;}
            }
            if(Redirected(d)||d.Intent.Length!=0)ReviewIntent(model);
        }
        private long ProjectionNow=>network?.MonotonicNow??System.Diagnostics.Stopwatch.GetTimestamp();
        private long ProjectionAfter(int milliseconds)=>ProjectionNow+System.Diagnostics.Stopwatch.Frequency*milliseconds/1000;
        private void BattleTick()
        {
            if(closed||network==null||native==null||authority==null||!authority.IsProfileReady||!network.CurrentMembership.Connected||ProjectionNow<nextScan)return;
            nextScan=ProjectionAfter(150);
            try{PinAdventureTeams();TickGrowth();}catch(Exception error){GrowthIssue(error);}
            if(Battle is not ScopeRef b)return;
            TickStopRequests(b);
            TickSetOwners(b);
            try{TickCarryCards(b);}catch(Exception error){Diag.For(log, "companion.entry-card-unavailable")?.Write(("reason", error.GetBaseException()));}
            RefreshCardTargets(b);
            RefreshIntentPlayers(b);
            TickIntentWrites(b);TickElements(b);
            TickSchool(b);
            TickSchoolSurvey(b);
            if(scopes.IsAuthority)foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(b)&&a.ControlMarker!=null).ToArray())ObserveControlMarker(actor);
            if(scopes.IsAuthority)foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(b)&&a.CancelledMarker!=null).ToArray())RetryCancelledMarker(actor);
            if(!scopes.IsAuthority)
            {
                foreach(var e in replicas.Where(x=>x.Key.Item1.Equals(b)).ToArray())ApplyReplica(b,e.Value);
                foreach(var e in reports.Where(x=>x.Key.Item1.Equals(b)))ImportAction(b,e.Value);
                foreach(var p in pendingReports.Where(x=>x.Key.Item1.Equals(b)).ToArray())
                {
                    if(reportTickets.TryGetValue(p.Key,out var ticket))
                    {
                        var done=sender!.GetNetworkResult(ticket);if(done.IsSuccess&&done.Value.Status!=OperationStatus.Accepted)
                        {if(done.Value.Status!=OperationStatus.Committed)Diag.For(log, "companion.action-rejected")?.Write(("action", p.Key.Item2), ("reason", done.Value.Error?.Message));CloseReport(p.Key);}
                    }
                    else if(witnesses.ContainsKey(p.Key))
                    {
                        var sent=sender!.SubmitNetworkAction(new NetworkActionRequest<ActionWire>(commandPrefix+"CompanionActionFact",1,b,"action/"+p.Key.Item2,p.Value));
                        if(sent.IsSuccess)reportTickets[p.Key]=sent.Value;
                    }
                    if(reportExpiry.TryGetValue(p.Key,out var until)&&ProjectionNow>=until)
                    {Diag.For(log, "companion.action-unconfirmed")?.Write(("action", p.Key.Item2), ("reason", "MissingOriginalHostReceipt"));CloseReport(p.Key);}
                }
            }
            foreach(var unit in actors.Values.Where(a=>a.Unit.Battle.Equals(b)&&!a.Data.Retired&&a.Data.OpeningEffects.Count>0&&a.Model is Partner).ToArray())
                try{ApplyEquipmentOpening((Partner)unit.Model!);}catch(Exception e){GearIssue("本人精灵原身体",e);}
            AdvanceEffects(b);TickSeats(b);AdvanceReturns(b);
            if(dirty){dirty=false;if(scopes.IsAuthority)network.ProjectionsChanged();}
        }
        private void CloseReport((ScopeRef,string) key)
        {pendingReports.Remove(key);reportTickets.Remove(key);witnesses.Remove(key);reportExpiry.Remove(key);}
    }
}
