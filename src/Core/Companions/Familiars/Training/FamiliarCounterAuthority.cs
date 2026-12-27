using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Data.Save;
using Newtonsoft.Json;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private sealed class CounterReply
    {
        public string Id="",Save="",Site="",Stage="",Prior="",Permit="";
        public string? Before;
    }
    private readonly Dictionary<ScopeRef,CounterOrder> remoteCounters=new();
    private readonly Dictionary<(string Save,string Member,string Field),CounterHead> confirmedCounterHeads=new();
    private IDisposable? counterSubscription,counterDisplaySubscription;
    private NetworkTicket? counterTicket;private string counterTicketKey="";
    private TimeSpan nextCounterTick;
    private void AttachDefeatCounters(OperationCoordinator operations)
    {
        var r=commands.RegisterNetworkAction<CounterReply>(new NetworkActionSpec("FamiliarDefeatCounter",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
            "Familiar.CounterOriginalRole.v1","Familiar.CounterNativeFields.v1","Familiar.CounterSaved.v1"),CanAnswerCounter,(stage,c)=>
        {
            var apply=operations.StageNativeStep(host,stage,"familiar/defeat-counter/"+c.Payload.Id,()=>CanAnswerCounter(c),()=>AcceptCounter(c));
            return apply.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Id):Result<string>.Failure(apply.Error);
        });
        if(!r.IsSuccess)throw new InvalidOperationException(r.Error.Message);
        counterSubscription=network.RegisterMemberProjection("Companions.DefeatCounter.v1",PublishCounter,ReceiveCounter);
        counterDisplaySubscription=network.RegisterMemberProjection("Companions.DefeatCountStatus.v1",PublishCounterDisplay,ReceiveCounterDisplay);
        battleEffects.OriginalEnemyRetiring+=NoteCounterEnemy;network.Ticked+=TickCounters;scopes.Changed+=OpenCounters;scopes.Released+=CloseCounters;
    }
    private void DetachDefeatCounters()
    {
        counterSubscription?.Dispose();counterDisplaySubscription?.Dispose();
        battleEffects.OriginalEnemyRetiring-=NoteCounterEnemy;network.Ticked-=TickCounters;scopes.Changed-=OpenCounters;scopes.Released-=CloseCounters;
        counterRules.Clear();battleCounters.Clear();counterOpenings.Clear();remoteCounters.Clear();displayCounters.Clear();shownCounterStatus.Clear();
        confirmedCounterHeads.Clear();counters.Clear();uncopiedCounters.Clear();originalCounterBodies.Clear();waitingCounterStatus.Clear();counterFile=null;
    }
    private void ForgetCounterRoom(ScopeRef s)
    {
        remoteCounters.Remove(s);
        foreach(var k in originalCounterBodies.Keys.Where(k=>k.Scope.Equals(s)).ToArray())originalCounterBodies.Remove(k);
        foreach(var k in waitingCounterStatus.Keys.Where(k=>k.Scope.Equals(s)).ToArray())
        {waitingCounterStatus.Remove(k);Diag.For(log, "familiar.counter-status-unavailable")?.Write(("order", k.Id), ("reason", "OriginalBattleEnded"));}
        foreach(var k in displayCounters.Keys.Where(k=>k.Scope.Equals(s)).ToArray())displayCounters.Remove(k);
        shownCounterStatus.RemoveWhere(k=>k.Scope.Equals(s));
        if(s.Kind==ScopeKind.Adventure){counterTicket=null;counterTicketKey="";}
    }
    private IReadOnlyDictionary<string,string> PublishCounter(ScopeRef scope,string member)
    {
        var parts=new Dictionary<string,string>();
        if(scope.Kind!=ScopeKind.Adventure||!scopes.IsAuthority||WalletNative.CurrentSave() is not SaveInfo save||!OpenCounterFile(save))return parts;
        if(NextCounter(member) is CounterOrder row&&row.Stage is "Ready" or "Authorized"&&CounterPermitOnDisk(save,row))
        {
            var viewed=row.Copy();viewed.Terms.Clear();parts["order"]=JsonConvert.SerializeObject(viewed);
        }
        return parts;
    }
    private bool CounterPermitOnDisk(SaveInfo save,CounterOrder row)
    {
        var disk=WalletNative.ReadAdventure(save).Data;
        return (string?)disk["GameVars"]?[row.Address]==JsonConvert.SerializeObject(row)&&
            controllers.OriginalCounterSeat(save,disk,row.Encounter,row.Player,row.Choice)==true;
    }
    private void ReceiveCounter(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(scope.Kind!=ScopeKind.Adventure||scopes.IsAuthority||!delta.TryGetValue("order",out var raw))return;
        remoteCounters.Remove(scope);if(raw==null)return;
        var r=JsonConvert.DeserializeObject<CounterOrder>(raw);
        if(r!=null&&r.Id==r.Identity()&&r.Player==network.CurrentMembership.LocalMember&&r.Amount>0&&r.Stage is "Ready" or "Authorized")remoteCounters[scope]=r;
    }
    private Result<Unit> CanAnswerCounter(NetworkActionContext<CounterReply> c)
    {
        var p=c.Payload;
        if(p==null||c.Scope.Kind!=ScopeKind.Adventure||!scopes.IsLive(c.Scope)||WalletNative.CurrentSave() is not SaveInfo save||!OpenCounterFile(save)||
            !counters.TryGetValue(p.Id,out var r)||r.Save!=p.Save||c.Player.Id!=r.Player||!Signed(p.Site)||
            !save.roleTable.TryGetValue(r.Player,out var role)||role.Id!=r.Player)
            return TrainingFail<Unit>(CoreErrorCode.NotAuthorized,"计数原单、存档或真实玩家不相符。");
        var disk=WalletNative.ReadAdventure(save).Data;
        if((string?)disk["GameVars"]?[r.Address]!=JsonConvert.SerializeObject(r)||controllers.OriginalCounterSeat(save,disk,r.Encounter,r.Player,r.Choice)!=true)
            return TrainingFail<Unit>(CoreErrorCode.NeedsReconciliation,"当前原冒险缺少同一份计数许可或原参战者回执。");
        if(r.Stage=="Done")return p.Stage=="done"&&p.Permit==r.Proposal()&&r.Site==p.Site?Trained():TrainingFail<Unit>(CoreErrorCode.Conflict,"原计数已结。");
        if(NextCounter(r.Player)?.Id!=r.Id)return TrainingFail<Unit>(CoreErrorCode.StaleRevision,"等待本人较早的计数步骤。");
        var mark=ReadCounterHead(RawCounter(role,CounterMarker(r.Field)),r.Save,r.Player,r.Field);
        if(p.Stage=="prepare"&&r.Stage=="Ready"||p.Stage=="refresh"&&r.Stage=="Authorized"&&r.Site==p.Site&&p.Permit==r.Proposal()&&mark?.Order!=r.Id)
            return RawCounter(role,r.Field)==p.Before&&CounterHeadId(mark)==p.Prior?Trained():TrainingFail<Unit>(CoreErrorCode.StaleRevision,"房主尚未收到原玩家的当前角色值。");
        if(p.Stage=="done"&&r.Stage=="Authorized"&&p.Site==r.Site&&p.Permit==r.Proposal()&&mark?.Order==r.Id&&mark.Proof==r.Proposal()&&
            mark.Sequence==r.Sequence&&mark.Value==RawCounter(role,r.Field)&&mark.Revision>=1&&(mark.Revision>1||mark.Value==r.After.ToString(CultureInfo.InvariantCulture)))return Trained();
        return TrainingFail<Unit>(CoreErrorCode.NeedsReconciliation,"原角色、批准前态与实际写入章尚未对齐。");
    }
    private void AcceptCounter(NetworkActionContext<CounterReply> c)
    {
        var p=c.Payload;var save=WalletNative.CurrentSave()!;var r=counters[p.Id];if(r.Stage=="Done")return;
        var next=r.Copy();
        if(p.Stage=="done")
        {
            var role=save.roleTable[r.Player];next.Stage="Done";next.Confirmation=r.Proposal();next.Snapshot=RawCounter(role,CounterMarker(r.Field))!;
            ArchiveCounter(next,true);SaveCounter(save,next,role);OfferCounterStatus(next);
            Diag.For(log, "familiar.counter-saved")?.Write(
                ("original", r.Original), ("step", r.Step), ("order", r.Id),
                ("owner", r.Player), ("authorized", r.Amount), ("base", r.Before),
                ("result", r.After), ("current", RawCounter(role,r.Field)));
            return;
        }
        next.Before=p.Before;next.Prior=p.Prior;next.Site=p.Site;next.Authorization=checked(r.Authorization+1);next.After=(int)Math.Min(int.MaxValue,(long)OriginalCount(p.Before)+r.Amount);
        next.Stage="Authorized";SaveCounter(save,next);
    }
    private void TickCounters()
    {
        if(InsideCounter||RuntimeClock.Elapsed<nextCounterTick)return;
        InsideCounter=true;nextCounterTick=RuntimeClock.AfterMilliseconds(150);
        try
        {
            ObserveCounterStatuses();
            if(TrainingAdventure() is not ScopeRef scope||!host.HasLocalPlayer||RoleTable.Instance is not RoleTable me||me.Id!=host.LocalPlayer.Id)return;
            CounterOrder? r;
            if(scopes.IsAuthority)
            {
                var save=WalletNative.CurrentSave();if(save==null||!OpenCounterFile(save))return;
                foreach(var issue in uncopiedCounters.Values.Where(o=>o.Save==counterSave).ToArray())
                    try{SaveCapturedCounter(save,issue);}catch(Exception e){CounterIssue(issue.Id+" "+e.GetBaseException().Message);}
                foreach(var pending in counters.Values.Where(o=>o.Stage=="Eligibility").ToArray())
                    try{CheckEligibility(save,pending);}catch(Exception e){CounterIssue(pending.Id+" "+e.GetBaseException().Message);}
                r=NextCounter(me.Id);
                if(r!=null&&r.Stage is "Ready" or "Authorized"&&!CounterPermitOnDisk(save,r))return;
            }
            else {remoteCounters.TryGetValue(scope,out r);}
            if(r==null||r.Stage is not ("Ready" or "Authorized")||NativeModes.HoldsRoleForOriginalOperation(me.Id))return;
            var privateRecord=Attempt(r,r.Stage=="Ready");var field=CounterMarker(r.Field);
            StampLocalCounter(me);
            var raw=RawCounter(me,r.Field);var h=ReadCounterHead(RawCounter(me,field),r.Save,r.Player,r.Field);
            var reply=new CounterReply{Id=r.Id,Save=r.Save,Site=privateRecord.Site,Before=raw,Prior=CounterHeadId(h)};
            if(r.Stage=="Ready")reply.Stage="prepare";
            else
            {
                reply.Permit=r.Proposal();
                bool wrote=h?.Order==r.Id&&h.Proof==reply.Permit&&h.Value==raw;
                if(!wrote&&h?.Order!=r.Id&&(raw!=r.Before||reply.Prior!=r.Prior))
                {
                    if(privateRecord.Proof!="")throw new InvalidDataException("本人已进入该计数写入，当前身体与原前后态不符。");
                    reply.Stage="refresh";
                }
                else
                {
                    if(!wrote)
                    {
                        if(raw!=r.Before||CounterHeadId(h)!=r.Prior)throw new InvalidDataException("原计数的同单回执与身体实值不一致。");
                        MarkCounterAttempt(r,privateRecord);
                        string value=r.After.ToString(CultureInfo.InvariantCulture);
                        var stamp=new CounterHead{Save=r.Save,Owner=r.Player,Field=r.Field,Order=r.Id,Proof=reply.Permit,Sequence=r.Sequence,Revision=1,Value=value};
                        RawCounter(me,r.Field,value);RawCounter(me,field,stamp.Encode());
                    }
                    else if(privateRecord.Proof!=reply.Permit)throw new InvalidDataException("等待该计数原操作的本人写入凭据。");
                    reply.Stage="done";
                }
            }
            GameSaveManager.UpdateRoles(me);
            if(!scopes.IsAuthority)PlayerManager.Instance?.CmdSyncRoleTable(me);
            string stable=FamiliarTrainingStore.Key(r.Id,r.Authorization,reply.Stage,reply.Site,reply.Prior,new[]{reply.Before});
            if(counterTicketKey==stable&&counterTicket!=null)
            {
                var observed=commands.GetNetworkResult(counterTicket);
                if(observed.IsSuccess&&observed.Value.Status is OperationStatus.Accepted or OperationStatus.Committed)return;
            }
            var sent=commands.SubmitNetworkAction(new NetworkActionRequest<CounterReply>("Core/FamiliarDefeatCounter",1,scope,"familiar/counter/"+stable+"/"+Guid.NewGuid().ToString("N"),reply));
            if(sent.IsSuccess){counterTicketKey=stable;counterTicket=sent.Value;}
        }
        catch(Exception e){CounterIssue(e.GetBaseException().Message);}
        finally{InsideCounter=false;}
    }
}
