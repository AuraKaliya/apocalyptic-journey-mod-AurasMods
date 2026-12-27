using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.Combat.Effects;
using Newtonsoft.Json;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private sealed class SetImpact
    {
        public string Id="",Unit="",Token="",Wearer="",Victim="",Birth="",Operation="",Step="",Room="";
        public long Membership;
        public int Health,Shield,Applied;
        internal string Terms()=>Hash(Token,Victim,Birth,Operation,Step,Room,Invariant(Membership));
    }
    private sealed class SetRequest
    {
        public string Id="",Unit="",Token="",Wearer="",Room="",Gear="";
        public long Membership;
        public int Turn,Batch;
        internal string Terms()=>Hash(Token,Wearer,Gear,Room,Invariant(Membership),Invariant(Batch),Invariant(Turn));
    }
    private sealed class SetAnswer
    {
        public string Id="",Outcome="";
        public int Health,Maximum,Shield;
        public Dictionary<string,SetShieldChange> Advanced=new(StringComparer.Ordinal);
        public SetImpact[] Hits=Array.Empty<SetImpact>();
    }
    private sealed class SetShieldChange
    {
        public int Requested,Before,After;
        public string Kind="";
        public bool Uncertain;
    }
    private sealed class UnboundSetHit
    {
        internal SetImpact Evidence=null!;
        internal StatusManager Original=null!;
        internal CombatUnitRef Target=null!;
    }
    private sealed class SetState
    {
        internal readonly Dictionary<string,SetRequest> Requests=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,SetAnswer> Results=new(StringComparer.Ordinal),Local=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,UnboundSetHit> Unbound=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,long> AwaitingProjection=new(StringComparer.Ordinal);
        internal readonly Dictionary<string,SetImpact> Waiting=new(StringComparer.Ordinal);
        internal readonly Dictionary<(string Token,string Rule),int> Ready=new();
        internal readonly Dictionary<string,NetworkTicket> Tickets=new(StringComparer.Ordinal);
        internal readonly HashSet<string> Confirmed=new(StringComparer.Ordinal),Expired=new(StringComparer.Ordinal);
    }
    private readonly Dictionary<ScopeRef,SetState> setStates=new();
    private SetState StateForSets(ScopeRef scope)
    {if(!setStates.TryGetValue(scope,out var state))setStates.Add(scope,state=new SetState());return state;}
    private void ClearSetOwners(ScopeRef scope)=>setStates.Remove(scope);
    private void RegisterSetOwners()
    {
        RegisterCommand<SetImpact>("SetImpact",c=>CheckImpact(c.Scope,c.Player.Id,c.Payload),(stage,c)=>
        {
            var result=operations.StageMemory(authority!,stage,"gear-hit/"+c.Payload.Id,()=>CheckImpact(c.Scope,c.Player.Id,c.Payload),()=>{AcceptSetHit(c.Scope,c.Payload);MarkSetAdmission(c.Scope,c.Payload.Unit,c.AdmissionSequence);});
            return result.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(result.Error);
        });
        RegisterCommand<SetAnswer>("SetOwner",c=>CheckSetAnswer(c.Scope,c.Player.Id,c.Payload),(stage,c)=>
        {
            var result=operations.StageMemory(authority!,stage,"gear-prelude/"+c.Payload.Id,()=>CheckSetAnswer(c.Scope,c.Player.Id,c.Payload),()=>{AcceptSetAnswer(c.Scope,c.Payload);MarkSetAdmission(c.Scope,StateForSets(c.Scope).Requests[c.Payload.Id].Unit,c.AdmissionSequence);});
            return result.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(result.Error);
        });
    }
    private void MarkSetAdmission(ScopeRef scope,string unit,long order)
    {
        var data=actors[(scope,unit)].Data;
        data.SetSettledThrough=Math.Max(data.SetSettledThrough,order);data.Sequence++;dirty=true;
    }
    private bool PendingSetSettlement(Actor actor)
    {
        if(PendingSchoolSettlement(actor))return true;
        if(!setStates.TryGetValue(actor.Unit.Battle,out var state))return false;
        string token=actor.Data.Token;
        return state.Unbound.Values.Any(v=>v.Evidence.Token==token)||state.Waiting.Values.Any(v=>v.Token==token)||
            state.Requests.Values.Any(v=>v.Token==token&&!state.Results.ContainsKey(v.Id)&&!state.Expired.Contains(v.Id))||
            state.Local.Values.Any(v=>state.Requests.TryGetValue(v.Id,out var req)&&req.Token==token&&!scopes.IsAuthority)||
            state.AwaitingProjection.TryGetValue(token,out long order)&&actor.Data.SetSettledThrough<order;
    }
    internal void CaptureSetHit(CombatSettlement hit,CombatHostUnit observed)
    {
        try
        {
            if(authority==null||hit.Kind!=CombatEffectKind.Damage||hit.Outcome!=CombatOutcome.Applied||hit.HitInput==null||
                hit.HealthLost<=0&&hit.ShieldAbsorbed<=0&&hit.Applied.GetValueOrDefault()<=0||observed.Identity is not StatusManager body||
                !NativeCompanions.IsRoleWriter(body)||Battle is not ScopeRef b||!b.Equals(hit.Target.Battle)||FightManager.Instance==null||FightManager.Instance.IsFake)return;
            string who=authority.LocalPlayer.Id;
            foreach(var a in actors.Values.Where(a=>a.Unit.Battle.Equals(b)&&a.Data.Owner==who&&!a.Data.Retired&&!a.LocalRetired&&
                a.Model!=null&&a.Data.SetActions.Any(r=>r.Trigger==SetTrigger.HitPower||r.Trigger==SetTrigger.ProtectOwner)))
            {
                bool self=ReferenceEquals(a.Model!.Status,body),owner=body.InstanceId==who;
                if(!self&&!owner)continue;
                var evidence=new SetImpact{Unit=a.Unit.InstanceId,Token=a.Data.Token,Wearer=who,Victim=body.InstanceId,
                    Birth=self?a.Data.Token:OriginalTargetStamp(a,body),Operation=hit.Operation.Value,Step=hit.Step.Value,
                    Room=room,Membership=roomGeneration,Health=hit.HealthLost,Shield=hit.ShieldAbsorbed,Applied=hit.Applied.GetValueOrDefault()};
                var state=StateForSets(b);
                if(string.IsNullOrEmpty(evidence.Birth))
                {
                    string key=Hash(evidence.Token,evidence.Operation,evidence.Step,evidence.Victim);
                    state.Unbound.TryAdd(key,new UnboundSetHit{Evidence=evidence,Original=body,Target=hit.Target});
                }
                else QueueSetHit(b,state,evidence);
            }
        }catch(Exception ex){GearIssue("装备原受击",ex);}
    }
    private void QueueSetHit(ScopeRef scope,SetState state,SetImpact evidence)
    {
        evidence.Id=evidence.Terms();
        if(state.Confirmed.Contains(evidence.Id))return;
        if(scopes.IsAuthority&&CheckImpact(scope,evidence.Wearer,evidence).IsSuccess)AcceptSetHit(scope,evidence);
        else state.Waiting.TryAdd(evidence.Id,evidence);
    }
    private void BindSetHits(ScopeRef scope,SetState state)
    {
        if(state.Unbound.Count==0)return;
        var visible=snapshot(scope);
        foreach(var pair in state.Unbound.ToArray())
        {
            var saved=pair.Value;var hit=saved.Evidence;
            if(!actors.TryGetValue((scope,hit.Unit),out var actor)||actor.Data.Token!=hit.Token||actor.Data.Retired||
                !ReferenceEquals(RoleBody(hit.Victim),saved.Original)||!Alive(saved.Original)||
                visible.IsSuccess&&!visible.Value.Units.Any(u=>Same(u.Unit,saved.Target)))
            {
                state.Unbound.Remove(pair.Key);Diag.For(log, "equipment.hit-original-lost")?.Write(("original", hit.Operation), ("step", hit.Step));continue;
            }
            if(!visible.IsSuccess)continue;
            string birth=OriginalTargetStamp(actor,saved.Original);
            if(birth.Length==0)continue;
            state.Unbound.Remove(pair.Key);hit.Birth=birth;QueueSetHit(scope,state,hit);
        }
    }
    private Result<Unit> CheckImpact(ScopeRef scope,string member,SetImpact v)
    {
        if(v==null||!Named(v.Operation)||!Named(v.Step)||!Digest(v.Id)||v.Id!=v.Terms()||v.Wearer!=member||room!=v.Room||
            v.Membership!=roomGeneration||v.Health<0||v.Shield<0||v.Health==0&&v.Shield==0&&v.Applied<=0||
            !actors.TryGetValue((scope,v.Unit),out var a)||a.Data.Token!=v.Token||a.Data.Owner!=member||a.Data.Retired||
            a.Data.SetActions.Length==0||a.Model==null)
            return Fail<Unit>(CoreErrorCode.ScopeClosed,"穿戴者或原受击凭据已经失效。");
        if(v.Victim==a.Unit.InstanceId&&v.Birth==a.Data.Token)return Ok();
        if(v.Victim==member&&RoleBody(member) is StatusManager real&&OriginalTargetStamp(a,real)==v.Birth)return Ok();
        return Fail<Unit>(CoreErrorCode.NotAuthorized,"受击目标与本人或本人原精灵不一致。");
    }
    private void AcceptSetHit(ScopeRef scope,SetImpact v)
    {
        var state=StateForSets(scope);if(!state.Confirmed.Add(v.Id))return;
        var data=actors[(scope,v.Unit)].Data;
        if(SetHit(data,v.Victim==v.Unit,v.Victim==v.Wearer)){data.Sequence++;dirty=true;}
        state.Waiting.Remove(v.Id);
    }

    // Wait before the host invokes OtherObj.SetAction for this exact batch. All owners receive their orders concurrently.
    internal IEnumerator PrepareSetOwners(FightManager fight)
    {
        if(!scopes.IsAuthority||fight==null||fight.IsFake||FightUI.IsReset||Battle is not ScopeRef scope||authority==null||
            UIManager.Instance?.GetUI<FightUI>("FightUI")==null||EnemyManager.Instance==null||EnemyManager.enemyCount<=0)yield break;
        var state=StateForSets(scope);var requested=new List<SetRequest>();
        object epoch=fight.TempVarsMap;int batch=checked((int)IntentRevision.GetValue(fight)+1);
        foreach(var a in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&!a.Data.Retired&&!a.LocalRetired&&a.Model is Partner&&
            a.Data.SetActions.Any(r=>r.Trigger is SetTrigger.LowHealth or SetTrigger.HitPower or SetTrigger.ProtectOwner or SetTrigger.WhenUnshielded)&&fight.ActionQueue.Contains((FightObject)a.Model)).ToArray())
        {
            if(!plannerDecks.TryGetValue((Partner)a.Model!,out var deck))continue;
            var req=new SetRequest{Unit=a.Unit.InstanceId,Token=a.Data.Token,Gear=a.Data.Fingerprint,Wearer=a.Data.Owner,
                Room=room,Membership=roomGeneration,Batch=batch,Turn=checked(deck.Turn+1)};
            req.Id=req.Terms();state.Requests[req.Id]=req;requested.Add(req);
            if(req.Wearer==authority.LocalPlayer.Id)PerformSetPrelude(scope,state,req);
        }
        if(requested.Count==0)yield break;
        network?.ProjectionsChanged();long until=RuntimeClock.AfterSeconds(4).Ticks;
        while(scopes.IsLive(scope)&&ReferenceEquals(FightManager.Instance,fight)&&ReferenceEquals(fight.TempVarsMap,epoch)&&!FightUI.IsReset&&
            requested.Any(r=>r.Room==room&&r.Membership==roomGeneration&&!state.Results.ContainsKey(r.Id))&&RuntimeClock.Elapsed.Ticks<until)yield return null;
        foreach(var req in requested.Where(r=>!state.Results.ContainsKey(r.Id)))
        {
            state.Expired.Add(req.Id);Diag.For(log, "equipment.owner-prelude-unavailable")?.Write(("unit", req.Unit), ("batch", batch), ("original", req.Id));
        }
        network?.ProjectionsChanged();
    }
    private void WriteSetOwners(ScopeRef scope,string member,Dictionary<string,string> values)
    {
        if(!setStates.TryGetValue(scope,out var state))return;
        foreach(var r in state.Requests.Values)
            if(r.Wearer==member&&!state.Results.ContainsKey(r.Id)&&!state.Expired.Contains(r.Id)&&r.Room==room&&r.Membership==roomGeneration)
                values["gear-owner/"+r.Id]=JsonConvert.SerializeObject(r);
    }
    private void ReadSetOwner(ScopeRef scope,string id,string? text)
    {
        if(!Digest(id)||authority==null)return;var state=StateForSets(scope);
        if(text==null){state.Expired.Add(id);return;}
        try
        {
            var r=JsonConvert.DeserializeObject<SetRequest>(text);
            if(r!=null&&r.Id==id&&r.Id==r.Terms()&&r.Wearer==authority.LocalPlayer.Id&&r.Room==room&&r.Membership==roomGeneration)
                state.Requests.TryAdd(id,r);
        }catch(JsonException ex){GearIssue("装备开轮原单",ex);}
    }
    private void TickSetOwners(ScopeRef scope)
    {
        if(!setStates.TryGetValue(scope,out var state)||authority==null)return;
        BindSetHits(scope,state);
        if(scopes.IsAuthority)foreach(var pending in state.Waiting.Values.ToArray())
            if(CheckImpact(scope,pending.Wearer,pending).IsSuccess)AcceptSetHit(scope,pending);
        foreach(var r in state.Requests.Values.Where(r=>r.Wearer==authority.LocalPlayer.Id&&!state.Expired.Contains(r.Id)&&!state.Results.ContainsKey(r.Id)).ToArray())
            PerformSetPrelude(scope,state,r);
        if(scopes.IsAuthority)return;
        foreach(var hit in state.Waiting.Values.ToArray())SendSetPart(scope,state,"SetImpact",hit.Id,hit.Token,hit,()=>state.Waiting.Remove(hit.Id));
        foreach(var r in state.Local.Values.ToArray())SendSetPart(scope,state,"SetOwner",r.Id,state.Requests[r.Id].Token,r,()=>{state.Local.Remove(r.Id);state.Expired.Add(r.Id);});
    }
    private void SendSetPart<T>(ScopeRef scope,SetState state,string command,string id,string token,T value,Action done)
    {
        if(state.Tickets.TryGetValue(id,out var ticket))
        {
            var result=sender!.GetNetworkResult(ticket);if(!result.IsSuccess||result.Value.Status==OperationStatus.Accepted)return;
            if(result.Value.Status!=OperationStatus.Committed)Diag.For(log, "equipment.owner-rejected")?.Write(("original", id), ("reason", result.Value.Error?.Message));
            else
            {
                state.AwaitingProjection.TryGetValue(token,out long observed);
                state.AwaitingProjection[token]=Math.Max(observed,result.Value.AdmissionSequence);
            }
            state.Tickets.Remove(id);done();return;
        }
        var submit=sender!.SubmitNetworkAction(new NetworkActionRequest<T>(commandPrefix+command,1,scope,"equipment/"+id,value));
        if(submit.IsSuccess)state.Tickets[id]=submit.Value;
    }
    private void PerformSetPrelude(ScopeRef scope,SetState state,SetRequest r)
    {
        if(state.Local.ContainsKey(r.Id)||r.Room!=room||r.Membership!=roomGeneration||!actors.TryGetValue((scope,r.Unit),out var a)||
            a.Data.Token!=r.Token||a.Data.Fingerprint!=r.Gear||a.Data.Owner!=r.Wearer||a.Data.Retired||a.LocalRetired||a.Model?.Status is not StatusManager body||
            !Alive(body)||!ReferenceEquals(RoleBody(r.Unit),body)||!NativeCompanions.IsRoleWriter(body)||FightUI.IsReset||body.IsApplyingAuthoritativeStatus)return;
        var reply=new SetAnswer{Id=r.Id,Outcome="Applied"};
        // Seal entry before calling the native setter, which can re-enter combat listeners.
        state.Local.Add(r.Id,reply);
        try
        {
            var fight=FightManager.Instance;
            if(fight==null||OwnerBatchPublished(fight,r.Batch))
            {reply.Outcome="Missed";return;}
            foreach(var rule in a.Data.SetActions.Where(v=>v.Trigger==SetTrigger.WhenUnshielded))
                if(body.Defend<=0&&Counter(a.Data,rule,"readyTurn")<=r.Turn&&
                    (!state.Ready.TryGetValue((r.Token,rule.Key),out int previous)||previous<=r.Turn))
                {
                    int amount=Math.Max(1,checked((int)((long)a.Data.Defense*Math.Max(1,rule.Amount)/100)));
                    ApplySetShield(body,amount,change=>
                    {
                        change.Uncertain=true;reply.Advanced.Add(rule.Key,change);
                        state.Ready[(r.Token,rule.Key)]=checked(r.Turn+Math.Max(1,rule.Secondary));
                    });
                }
            reply.Health=body.CurHp;reply.Maximum=body.MaxHp;reply.Shield=body.Defend;
            reply.Hits=state.Waiting.Values.Where(h=>h.Token==r.Token).Take(256).ToArray();
        }
        catch(Exception e){reply.Outcome="Uncertain";GearIssue("原持有者的开轮步骤",e);}
        finally {if(scopes.IsAuthority&&CheckSetAnswer(scope,r.Wearer,reply).IsSuccess)AcceptSetAnswer(scope,reply);}
    }
    private static readonly System.Reflection.FieldInfo AppliedOwnerBatch=HarmonyLib.AccessTools.Field(typeof(FightManager),"lastAppliedActionIntentBatchRevision");
    private static readonly System.Reflection.FieldInfo PendingOwnerBatch=HarmonyLib.AccessTools.Field(typeof(FightManager),"pendingActionIntentBatchRevision");
    private static bool OwnerBatchPublished(FightManager fight,int batch)=>(int)AppliedOwnerBatch.GetValue(fight)>=batch||(int)PendingOwnerBatch.GetValue(fight)>=batch;
    private static void ApplySetShield(StatusManager body,int amount,Action<SetShieldChange> entering)
    {
        var change=new SetShieldChange{Requested=amount};
        var eclipse=body.GetBuff("buff_eclipsedmoon")?.buffConfig;
        if(eclipse!=null)
        {
            int heal=checked((int)Math.Ceiling(amount*(.5+eclipse.Level*.05)));
            if(heal<=0)return;
            change.Kind="Heal";change.Before=body.CurHp;
            change.After=change.Before;entering(change);
            try {body.Heal(heal,"Heal");} finally {change.After=body.CurHp;}
        }
        else
        {
            float factor=body.dynamicVariables.TryGetValue("DefendPercent",out var v)?v:1f;
            if(float.IsNaN(factor)||float.IsInfinity(factor)||factor<=0)return;
            int add=checked((int)(amount*factor));if(add<=0)return;
            change.Kind="Shield";change.Before=body.Defend;
            int target=checked(body.Defend+add);
            change.After=change.Before;entering(change);
            try {body.Defend=target;} finally {change.After=body.Defend;}
        }
        body.UpdateStatus(true);change.Uncertain=false;
    }
    private static bool MatchesSetChange(WireUnit unit,string key,SetShieldChange change)
    {
        var rule=unit.SetActions.SingleOrDefault(x=>x.Key==key&&x.Trigger==SetTrigger.WhenUnshielded);
        if(rule==null||change==null||change.Before<0||change.After<0)return false;
        long expected=Math.Max(1,(long)unit.Defense*Math.Max(1,rule.Amount)/100);
        return change.Requested==expected&&(change.Kind=="Shield"&&change.Before==0&&(change.After>0||change.Uncertain)||
            change.Kind=="Heal"&&(change.After>=change.Before||change.Uncertain));
    }
    private Result<Unit> CheckSetAnswer(ScopeRef scope,string senderId,SetAnswer v)
    {
        if(v==null||!Digest(v.Id)||!setStates.TryGetValue(scope,out var s)||!s.Requests.TryGetValue(v.Id,out var r)||
            r.Wearer!=senderId||r.Room!=room||r.Membership!=roomGeneration||!actors.TryGetValue((scope,r.Unit),out var a)||
            a.Data.Token!=r.Token||a.Data.Retired||a.Data.Fingerprint!=r.Gear||(v.Outcome!="Applied"&&v.Outcome!="Uncertain"&&v.Outcome!="Missed")||
            v.Hits==null||v.Hits.Length>256||v.Advanced==null||v.Advanced.Count>a.Data.SetActions.Length||
            v.Outcome=="Applied"&&(v.Health<0||v.Maximum<=0||v.Health>v.Maximum||v.Shield<0)||
            v.Outcome=="Missed"&&v.Advanced.Count!=0||v.Outcome=="Applied"&&v.Advanced.Values.Any(x=>x==null||x.Uncertain)||v.Advanced.Any(k=>!MatchesSetChange(a.Data,k.Key,k.Value))||
            v.Hits.Any(h=>h.Token!=r.Token||!CheckImpact(scope,senderId,h).IsSuccess))
            return Fail<Unit>(CoreErrorCode.Conflict,"原身体、装备或开轮回执无法核对。");
        return Ok();
    }
    private void AcceptSetAnswer(ScopeRef scope,SetAnswer v)
    {
        var s=StateForSets(scope);if(!s.Results.TryAdd(v.Id,v))return;
        var r=s.Requests[v.Id];var unit=actors[(scope,r.Unit)].Data;
        foreach(var hit in v.Hits)AcceptSetHit(scope,hit);
        foreach(var key in v.Advanced.Keys)
        {var rule=unit.SetActions.Single(x=>x.Key==key);Count(unit,rule,"readyTurn",Math.Max(Counter(unit,rule,"readyTurn"),checked(r.Turn+Math.Max(1,rule.Secondary))));}
        unit.Sequence++;dirty=true;network?.ProjectionsChanged();
    }
    private SetAnswer? SetOwnerValues(Actor a,int turn)
    {
        if(!setStates.TryGetValue(a.Unit.Battle,out var s)||FightManager.Instance is not FightManager fight)return null;
        int batch=(int)IntentRevision.GetValue(fight);
        var r=s.Requests.Values.LastOrDefault(r=>r.Token==a.Data.Token&&r.Gear==a.Data.Fingerprint&&r.Room==room&&r.Membership==roomGeneration&&r.Turn==turn&&r.Batch==batch);
        return r!=null&&s.Results.TryGetValue(r.Id,out var value)&&value.Outcome=="Applied"?value:null;
    }
}
