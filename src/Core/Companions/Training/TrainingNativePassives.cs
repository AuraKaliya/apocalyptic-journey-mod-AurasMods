using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Newtonsoft.Json;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class SchoolContact
    {
        public string Id="",Actor="",ActorStamp="",Target="",Stamp="",Member="",Room="",Term="",Event="",Witness="";
        public int Hp,Maximum;public long Generation;
        internal string Identity()=>Hash("training-contact",Room,Invariant(Generation),Actor,ActorStamp,Target,Stamp,Member,Term,Event,Witness);
    }
    private sealed class SchoolShield
    {
        public string Id="",Actor="",Stamp="",Recipient="",Term="",Room="",Reason="",Trigger="";
        public int Turn,Amount,Batch;public long Members,Until;
        internal string Identity()=>Hash("training-barrier",Actor,Stamp,Recipient,Term,Room,Invariant(Members),Reason,Trigger,Invariant(Turn),Invariant(Amount),Invariant(Batch));
    }
    private sealed class ShieldAnswer
    {
        public string Id="",Result="",Reason="";
        public int Before,After,HpBefore,HpAfter;public bool Observed,Entered;
    }
    private readonly Dictionary<(ScopeRef,string),SchoolContact> localContacts=new();
    private readonly Dictionary<(ScopeRef,string),NetworkTicket> contactOffers=new();
    private readonly HashSet<(ScopeRef,string)> hostContacts=new();
    private readonly Dictionary<(ScopeRef,string),SchoolShield> shields=new(),ownedShields=new();
    private readonly Dictionary<(ScopeRef,string),ShieldAnswer> personalShields=new(),finishedShields=new();
    private readonly Dictionary<(ScopeRef,string),NetworkTicket> shieldTickets=new();
    private readonly Dictionary<(ScopeRef,string),long> contactExpires=new();
    private readonly HashSet<(ScopeRef,string)> pendingSchoolTriggers=new();
    private readonly Dictionary<(ScopeRef,string),(SchoolContact Contact,Actor Actor,StatusManager Target,FightObject Father,FightManager Fight,object Epoch,CombatUnitRef? Unit)> unboundContacts=new();
    private readonly HashSet<(ScopeRef,string)> deliveredStudy=new();
    private readonly Dictionary<(ScopeRef,string),long> waitingStudyProjection=new();
    private bool PendingSchoolSettlement(Actor actor)
    {
        var scope=actor.Unit.Battle;string token=actor.Data.Token;
        return actor.Data.SchoolPending>0||unboundContacts.Values.Any(v=>ReferenceEquals(v.Actor,actor))||
            localContacts.Any(v=>v.Key.Item1.Equals(scope)&&v.Value.ActorStamp==token&&!hostContacts.Contains(v.Key)&&!deliveredStudy.Contains(v.Key))||
            shields.Any(v=>v.Key.Item1.Equals(scope)&&v.Value.Stamp==token)||
            ownedShields.Any(v=>v.Key.Item1.Equals(scope)&&v.Value.Stamp==token&&!deliveredStudy.Contains(v.Key))||
            waitingStudyProjection.TryGetValue((scope,token),out var order)&&actor.Data.SetSettledThrough<order;
    }
    private bool SameSchool(Actor a,IntentDeck d,string stamp,string term)=>a.Data.School!=null&&a.Data.Token==stamp&&!a.Data.Retired&&
        d.Token==stamp&&term.Length>0&&term==d.School.Term&&term==PassiveTerm(a.Data.School);
    internal string[] BeginSchoolPreparation(FightManager fight)
    {
        if(!scopes.IsAuthority||Battle is not ScopeRef scope||fight==null||!ReferenceEquals(FightManager.Instance,fight)||fight.IsFake||FightUI.IsReset||
            EnemyManager.Instance?.enemyList==null||EnemyManager.Instance.enemyList.Count==0||EnemyManager.enemyCount<=0||Witch.UI.UIManager.Instance?.GetUI<FightUI>("FightUI")==null)return Array.Empty<string>();
        int batch=checked((int)IntentRevision.GetValue(fight)+1);var result=new List<string>();
        foreach(var p in fight.ActionQueue.OfType<Partner>().Distinct().ToArray())
        {
            if(p==null||!Alive(p.Status as StatusManager)||p.MaxActionCount<=0||!plannerDecks.TryGetValue(p,out var d)||d.Passive is not { } rule||
                ActorFor(p) is not Actor a||a.Data.Retired||Redirected(a.Data)||d.Turn+1<d.School.Ready||
                rule.Handler is not ("stable-structure" or "species.guard-cycle"))continue;
            string trigger=Hash("original-batch",a.Data.Token,Invariant(batch));var id=AuthorizeShield(scope,a,d,"Prepare",trigger,d.Turn+1,batch);
            if(id!=null)result.Add(id);
        }
        return result.ToArray();
    }
    internal bool WaitingSchoolPreparation(FightManager fight,string[] ids)
    {
        if(ids.Length==0||Battle is not ScopeRef battle||!ReferenceEquals(fight,FightManager.Instance)||fight.IsFake||FightUI.IsReset)return false;
        TickSchool(battle);return ids.Any(id=>shields.ContainsKey((battle,id)));
    }
    internal void ObserveSchoolContact(StatusManager body,string kind)
    {try{SchoolContactAt(body,kind);}catch(Exception e){Diag.For(log, "companion.training-observation-unavailable")?.Write(("reason", e.GetBaseException()));}}
    private void SchoolContactAt(StatusManager body,string kind)
    {
        if(body==null||!NativeCompanions.IsRoleWriter(body)||FightManager.Instance is not FightManager f||f.IsFake||FightUI.IsReset||
            !ReferenceEquals(RoleBody(body.InstanceId),body)||Battle is not ScopeRef scope||network==null||body.MaxHp<=0||!Alive(body))return;
        string member=network.CurrentMembership.LocalMember;
        if(NativeIntentOwner(body)!=member)return;
        foreach(var a in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&!a.Data.Retired&&a.Model is Partner&&a.Data.School!=null).ToArray())
        {
            var p=(Partner)a.Model!;
            if(!plannerDecks.TryGetValue(p,out var d)||d.Passive==null||!PlannerOwns(p,d.Deck))continue;
            string handler=d.Passive.Handler;
            bool relevant=handler is "guardian-contract" or "species.owner-guard"?body.InstanceId==a.Data.Owner:
                handler is "species.first-hit-ward" or "emergency-barrier"&&ReferenceEquals(p.Status,body);
            if(!relevant)continue;
            string stamp=ReferenceEquals(p.Status,body)?a.Data.Token:OriginalTargetStamp(a,body);
            var contact=new SchoolContact{Actor=a.Unit.InstanceId,ActorStamp=a.Data.Token,Target=body.InstanceId,Stamp=stamp,Term=d.School.Term,Member=member,
                Room=room,Generation=roomGeneration,Event=kind,Witness=Guid.NewGuid().ToString("N"),Hp=body.CurHp,Maximum=body.MaxHp};
            if(stamp.Length==0)
            {
                var seen=snapshot(scope);var local=seen.IsSuccess?seen.Value.Units.FirstOrDefault(u=>u.InstanceId==body.InstanceId)?.Unit:null;
                unboundContacts[(scope,contact.Witness)]=(contact,a,body,body.fatherObject,f,f.TempVarsMap,local);continue;
            }
            QueueSchoolContact(scope,contact);
        }
    }
    private void QueueSchoolContact(ScopeRef scope,SchoolContact contact)
    {
        contact.Id=contact.Identity();var key=(scope,contact.Id);localContacts[key]=contact;contactExpires[key]=RuntimeClock.AfterSeconds(30).Ticks;
        if(scopes.IsAuthority&&ValidateContact(scope,contact.Member,contact).IsSuccess)CommitContact(scope,contact);
    }
    private void BindSchoolContacts(ScopeRef scope)
    {
        foreach(var pending in unboundContacts.Where(k=>k.Key.Item1.Equals(scope)).ToArray())
        {
            var old=pending.Value;var h=old.Contact;var actual=snapshot(scope);
            if(!ReferenceEquals(FightManager.Instance,old.Fight)||!ReferenceEquals(old.Fight.TempVarsMap,old.Epoch)||!ReferenceEquals(RoleBody(h.Target),old.Target)||
                !ReferenceEquals(old.Target.fatherObject,old.Father)||!Alive(old.Target)||old.Actor.Data.Retired||old.Actor.Data.Token!=h.ActorStamp||
                h.Room!=room||h.Generation!=roomGeneration||old.Unit!=null&&actual.IsSuccess&&!actual.Value.Units.Any(v=>Same(v.Unit,old.Unit)))
            {unboundContacts.Remove(pending.Key);Diag.For(log, "companion.training-contact-lost")?.Write(("original", h.Witness));continue;}
            string stamp=OriginalTargetStamp(old.Actor,old.Target);if(stamp.Length==0)continue;
            h.Stamp=stamp;unboundContacts.Remove(pending.Key);QueueSchoolContact(scope,h);
        }
    }
    private Result<Unit> ValidateContact(ScopeRef scope,string member,SchoolContact h)
    {
        if(h==null||h.Member!=member||h.Room!=room||h.Generation!=roomGeneration||h.Id!=h.Identity()||!Guid.TryParseExact(h.Witness,"N",out _)||
            h.Event is not ("Hit" or "State")||h.Maximum<1||h.Hp<1||!actors.TryGetValue((scope,h.Actor),out var a)||a.Model is not Partner p||
            !plannerDecks.TryGetValue(p,out var d)||!SameSchool(a,d,h.ActorStamp,h.Term)||d.Passive==null||RoleBody(h.Target) is not StatusManager body||
            NativeIntentOwner(body)!=member||(ReferenceEquals(p.Status,body)?a.Data.Token:OriginalTargetStamp(a,body))!=h.Stamp)
            return Fail<Unit>(CoreErrorCode.StaleRevision,"训练所见的本人、原身体或被动来源已变。");
        bool owner=d.Passive.Handler is "guardian-contract" or "species.owner-guard";
        return (owner?body.InstanceId==a.Data.Owner:d.Passive.Handler is "emergency-barrier" or "species.first-hit-ward"&&ReferenceEquals(p.Status,body))?
            Ok():Fail<Unit>(CoreErrorCode.NotAuthorized,"此被动不接收该身体的原事件。");
    }
    private void CommitContact(ScopeRef scope,SchoolContact h)
    {
        if(!hostContacts.Add((scope,h.Id))||!actors.TryGetValue((scope,h.Actor),out var a)||a.Model is not Partner p||!plannerDecks.TryGetValue(p,out var d)||d.Passive==null)return;
        var s=d.School;var rule=d.Passive;
        if(rule.Handler is "guardian-contract" or "species.owner-guard")s.Armed=true;
        else if(rule.Handler=="emergency-barrier"&&!s.BarrierUsed&&100L*h.Hp<=40L*h.Maximum)
            AuthorizeShield(scope,a,d,"Emergency",h.Id,d.Turn);
        else if(rule.Handler=="species.first-hit-ward"&&++s.Hits>=Math.Max(1,rule.Threshold))
        {s.Hits=0;AuthorizeShield(scope,a,d,"FirstHit",h.Id,d.Turn);}
        TouchSchool(a);
    }
    private void TouchSchool(Actor a)
    {a.Data.IntentState=CurrentIntentState(a);a.Data.Sequence++;dirty=true;network?.ProjectionsChanged();}
    private Result<Unit> CheckSchoolContact(NetworkActionContext<SchoolContact> c)=>ValidateContact(c.Scope,c.Player.Id,c.Payload);
    private Result<string> StageSchoolContact(IStagingContext stage,NetworkActionContext<SchoolContact> c)
    {
        var h=c.Payload;var result=operations.StageMemory(authority!,stage,"training-contact/"+h.Id,()=>CheckSchoolContact(c),
            ()=>{CommitContact(c.Scope,h);MarkSetAdmission(c.Scope,h.Actor,c.AdmissionSequence);});
        return result.IsSuccess?NetworkCommandWire.TextReceipt(h.Id):Result<string>.Failure(result.Error);
    }
    private string? AuthorizeShield(ScopeRef scope,Actor a,IntentDeck d,string reason,string trigger,int turn,int batch=0)
    {
        int amount=SchoolBarrier(d,a.Data.Defense,reason=="Prepare");
        if(amount<=0||a.Model?.Status is not StatusManager self||network==null||!Alive(self))return null;
        string member=NativeIntentOwner(self);if(!network.CurrentMembership.Members.Contains(member))return null;
        var w=new SchoolShield{Actor=a.Unit.InstanceId,Stamp=a.Data.Token,Recipient=member,Term=d.School.Term,Room=room,Members=roomGeneration,
            Reason=reason,Trigger=trigger,Turn=turn,Amount=amount,Batch=batch,Until=DateTime.UtcNow.AddSeconds(12).Ticks};
        w.Id=w.Identity();var key=(scope,w.Id);
        if(reason=="Emergency"&&shields.Values.Any(g=>g.Stamp==w.Stamp&&g.Term==w.Term&&g.Reason==reason))return null;
        if(pendingSchoolTriggers.Add(key))
        {
            shields[key]=w;if(member==network.CurrentMembership.LocalMember)ownedShields[key]=w;
            a.Data.SchoolPending++;TouchSchool(a);
        }
        return w.Id;
    }
    private ShieldAnswer ApplyShield(ScopeRef scope,SchoolShield w)
    {
        var a=new ShieldAnswer{Id=w.Id,Result="OriginalUnavailable"};personalShields[(scope,w.Id)]=a;
        if(w.Room!=room||w.Members!=roomGeneration||DateTime.UtcNow.Ticks>w.Until||!actors.TryGetValue((scope,w.Actor),out var actor)||actor.Model is not Partner unit||
            !plannerDecks.TryGetValue(unit,out var d)||!SameSchool(actor,d,w.Stamp,w.Term)||unit.Status is not StatusManager self||!ReferenceEquals(RoleBody(w.Actor),self)||
            !Alive(self)||!NativeCompanions.IsRoleWriter(self)||NativeIntentOwner(self)!=w.Recipient||network?.CurrentMembership.LocalMember!=w.Recipient||
            self.IsApplyingAuthoritativeStatus||w.Amount!=SchoolBarrier(d,actor.Data.Defense,w.Reason=="Prepare")||w.Amount<1)return a;
        if(w.Reason=="Prepare")
        {
            var fight=FightManager.Instance;
            if(fight==null||w.Batch<1||OwnerBatchPublished(fight,w.Batch)||self.Defend>0){a.Result="ConditionChanged";return a;}
        }
        else if(!localContacts.TryGetValue((scope,w.Trigger),out var eventRow)||eventRow.ActorStamp!=w.Stamp||eventRow.Stamp!=actor.Data.Token)return a;
        a.Before=self.Defend;a.HpBefore=self.CurHp;
        try
        {
            ApplySetShield(self,w.Amount,_=>a.Entered=true);a.Result=a.Entered?"Applied":"ConditionChanged";
        }
        catch(Exception error){a.Result="NeedsReconciliation";a.Reason=error.GetBaseException().Message;}
        finally
        {
            try{a.After=self.Defend;a.HpAfter=self.CurHp;a.Observed=true;}
            catch(Exception error){a.Result="NeedsReconciliation";a.Reason=error.GetBaseException().Message;}
        }
        return a;
    }
    private Result<Unit> CheckShieldAnswer(NetworkActionContext<ShieldAnswer> c)
    {
        var a=c.Payload;if(a==null||!shields.TryGetValue((c.Scope,a.Id),out var w)||w.Recipient!=c.Player.Id||w.Room!=room||w.Members!=roomGeneration||
            a.Result is not ("Applied" or "OriginalUnavailable" or "NeedsReconciliation" or "ConditionChanged")||a.Result=="Applied"&&(!a.Entered||!a.Observed)||
            a.Result is "OriginalUnavailable" or "ConditionChanged"&&a.Entered)
            return Fail<Unit>(CoreErrorCode.NotAuthorized,"原观测和申请的真实写入者无法配对。");return Ok();
    }
    private Result<string> StageShieldAnswer(IStagingContext stage,NetworkActionContext<ShieldAnswer> c)
    {
        var a=c.Payload;var result=operations.StageMemory(authority!,stage,"training-shield/"+a.Id,()=>CheckShieldAnswer(c),()=>
        {
            var order=shields[(c.Scope,a.Id)];finishedShields[(c.Scope,a.Id)]=a;FinishShield(c.Scope,order,a);
            MarkSetAdmission(c.Scope,order.Actor,c.AdmissionSequence);
        });
        return result.IsSuccess?NetworkCommandWire.TextReceipt(a.Id):Result<string>.Failure(result.Error);
    }
    private void ReadShield(ScopeRef scope,string key,string? value)
    {
        var at=(scope,key);if(value==null)
        {
            if(!personalShields.ContainsKey(at)||deliveredStudy.Contains(at))ownedShields.Remove(at);
            return;
        }
        var w=JsonConvert.DeserializeObject<SchoolShield>(value);
        if(w!=null&&w.Id==key&&w.Id==w.Identity()&&w.Recipient==network?.CurrentMembership.LocalMember&&w.Room==room&&w.Members==roomGeneration)ownedShields[at]=w;
    }
    private void SendStudy<T>(ScopeRef scope,string cmd,string id,string token,T data,Dictionary<(ScopeRef,string),NetworkTicket> tickets)
    {
        if(sender==null)return;var key=(scope,id);if(deliveredStudy.Contains(key))return;
        if(tickets.TryGetValue(key,out var prior))
        {
            var status=sender.GetNetworkResult(prior);if(!status.IsSuccess||status.Value.Status==OperationStatus.Accepted)return;
            if(status.Value.Status==OperationStatus.Committed)
            {
                deliveredStudy.Add(key);var original=(scope,token);waitingStudyProjection.TryGetValue(original,out long order);
                waitingStudyProjection[original]=Math.Max(order,status.Value.AdmissionSequence);
            }
            else {deliveredStudy.Add(key);Diag.For(log, "companion.training-rejected")?.Write(("original", id), ("reason", status.Value.Error?.Message));}
            tickets.Remove(key);return;
        }
        var sent=sender.SubmitNetworkAction(new NetworkActionRequest<T>(commandPrefix+cmd,1,scope,cmd+"/"+id,data));
        if(sent.IsSuccess)tickets[key]=sent.Value;
    }
    private void TickSchool(ScopeRef scope)
    {
        BindSchoolContacts(scope);
        long now=RuntimeClock.Elapsed.Ticks;
        foreach(var e in localContacts.Where(p=>p.Key.Item1.Equals(scope)).ToArray())
        {
            if(!contactExpires.TryGetValue(e.Key,out long until)||now>until){localContacts.Remove(e.Key);contactExpires.Remove(e.Key);contactOffers.Remove(e.Key);continue;}
            if(!scopes.IsAuthority)SendStudy(scope,"SchoolContact",e.Value.Id,e.Value.ActorStamp,e.Value,contactOffers);
            else if(!hostContacts.Contains(e.Key)&&ValidateContact(scope,e.Value.Member,e.Value).IsSuccess)CommitContact(scope,e.Value);
        }
        foreach(var e in ownedShields.Where(p=>p.Key.Item1.Equals(scope)).ToArray())
        {
            var w=e.Value;if(!personalShields.TryGetValue(e.Key,out var answer))
            {answer=ApplyShield(scope,w);personalShields[e.Key]=answer;}
            if(scopes.IsAuthority)finishedShields[e.Key]=answer;
            else {SendStudy(scope,"SchoolShield",w.Id,w.Stamp,answer,shieldTickets);if(deliveredStudy.Contains(e.Key))ownedShields.Remove(e.Key);}
        }
        if(!scopes.IsAuthority)return;
        foreach(var e in shields.Where(p=>p.Key.Item1.Equals(scope)).ToArray())
        {
            var w=e.Value;finishedShields.TryGetValue(e.Key,out var answer);if(answer==null&&DateTime.UtcNow.Ticks<=w.Until)continue;
            FinishShield(scope,w,answer);
        }
    }
    private void FinishShield(ScopeRef scope,SchoolShield w,ShieldAnswer? answer)
    {
        var key=(scope,w.Id);shields.Remove(key);ownedShields.Remove(key);
        if(actors.TryGetValue((scope,w.Actor),out var actor)&&actor.Model is Partner p&&plannerDecks.TryGetValue(p,out var d)&&SameSchool(actor,d,w.Stamp,w.Term)&&d.Passive!=null)
        {
            // A timed-out owner may have entered the native setter. Reserve that use while keeping the original evidence visible.
            if(answer==null||answer.Entered)
            {
                if(w.Reason=="Emergency")d.School.BarrierUsed=true;
                if(w.Reason=="Prepare")d.School.Ready=Math.Max(d.School.Ready,w.Turn+(d.Passive.Handler=="stable-structure"?3:Math.Max(2,d.Passive.Threshold)));
            }
            actor.Data.SchoolPending=Math.Max(0,actor.Data.SchoolPending-1);TouchSchool(actor);
        }
        Diag.For(log, "companion.training-shield")?.Write(
            ("original", w.Id), ("trigger", w.Trigger), ("receiver", w.Recipient),
            ("result", (answer?.Result??"NeedsReconciliation")), ("entered", answer?.Entered), ("observed", answer?.Observed),
            ("shield", answer?.Before + "/" + answer?.After), ("hp", answer?.HpBefore + "/" + answer?.HpAfter));
        dirty=true;network?.ProjectionsChanged();
    }
    private void CloseSchool(ScopeRef scope)
    {
        CloseSchoolSurvey(scope);
        foreach(var remove in new Action[]{()=>RemoveScope(localContacts),()=>RemoveScope(contactOffers),()=>RemoveScope(contactExpires),
            ()=>RemoveScope(unboundContacts),()=>RemoveScope(waitingStudyProjection),()=>RemoveScope(shields),()=>RemoveScope(ownedShields),()=>RemoveScope(personalShields),()=>RemoveScope(finishedShields),()=>RemoveScope(shieldTickets)})remove();
        deliveredStudy.RemoveWhere(k=>k.Item1.Equals(scope));
        hostContacts.RemoveWhere(key=>key.Item1.Equals(scope));pendingSchoolTriggers.RemoveWhere(key=>key.Item1.Equals(scope));
        void RemoveScope<T>(Dictionary<(ScopeRef,string),T> cache){foreach(var id in cache.Keys.Where(k=>k.Item1.Equals(scope)).ToArray())cache.Remove(id);}
    }
}
