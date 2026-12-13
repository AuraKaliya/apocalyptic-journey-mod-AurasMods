#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Collections;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Careers;
using UnityEngine;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class NativeCompanions
{
    // OtherPlayer normally means a human client. Only the host owns the private
    // combat state of these dynamically admitted teammates.
    private static void SeatWriter(StatusManager __instance,ref bool __result)
    {
        if(!__result&&active?.world.OwnsSeat(__instance)==true)__result=true;
    }
    private sealed class SeatWait
    {
        internal readonly FightManager Fight;
        internal readonly int Batch;
        internal readonly object Epoch;
        internal SeatWait(FightManager fight)
        {Fight=fight;Batch=CompanionProjectionService.BatchOf(fight);Epoch=fight.TempVarsMap;}
        internal bool Matches(FightManager fight)=>fight!=null&&ReferenceEquals(Fight,fight)&&
            ReferenceEquals(fight.TempVarsMap,Epoch)&&Batch==CompanionProjectionService.BatchOf(fight);
    }
    private SeatWait? pendingSeats;
    private bool releasingSeats;
    internal void ResetSeatWait(){pendingSeats=null;releasingSeats=false;}
    private static bool WaitForSeats(FightManager __instance)
    {
        var host=active;
        if(host==null||host.releasingSeats||!__instance.isServer)return true;
        if(host.pendingSeats?.Matches(__instance)==true)return false;
        if(!host.world.WaitingSeats(__instance))return true;
        var wait=host.pendingSeats=new SeatWait(__instance);
        try
        {
            if(__instance.StartCoroutine(host.FinishSeats(wait))!=null)return false;
        }
        catch(Exception error){host.world.SeatWaitError(error);}
        if(host.pendingSeats==wait)host.pendingSeats=null;
        host.world.WaitingSeats(__instance,true);
        return true;
    }
    private IEnumerator FinishSeats(SeatWait wait)
    {
        var fight=wait.Fight;
        bool Live()=>active==this&&pendingSeats==wait&&wait.Matches(FightManager.Instance)&&
            fight.isServer&&fight.fightType==FightType.Player&&!FightUI.IsReset;
        // A full action budget at the normal 150 ms cadence takes about 19 s. No stalled endpoint
        // may pin the native turn. Scope reset invalidates this particular continuation.
        var timer=System.Diagnostics.Stopwatch.StartNew();
        try
        {
            do
            {
                long next=timer.ElapsedMilliseconds+100;
                do
                {
                    yield return null;
                    if(!Live())yield break;
                }while(timer.ElapsedMilliseconds<next);
            }while(world.WaitingSeats(fight,timer.Elapsed.TotalSeconds>=30));
            if(!Live())yield break;
            releasingSeats=true;
            try{fight.EndPlayerturn();}
            finally{releasingSeats=false;}
        }
        finally{if(pendingSeats==wait)pendingSeats=null;}
    }
    private static void SeatBar(BuffBarUI __instance, ref bool __result)
    {
        if(__result&&__instance?.status is StatusManager body&&active?.world.OwnsSeat(body)==true)__result=false;
    }
}

internal sealed partial class CompanionProjectionService
{
    private readonly HashSet<StatusManager> ownedSeats=new();
    internal bool OwnsSeat(StatusManager body)=>ownedSeats.Contains(body)&&FightManager.Instance?.isServer==true&&
        FightManager.Instance.statuses.TryGetValue(body.InstanceId,out var actual)&&ReferenceEquals(body,actual);
    private OtherPlayer InstallSeat(ScopeRef scope,WireUnit d,RoleBattleSnapshot? state)
    {
        var fight=FightManager.Instance;
        var view=UIManager.Instance?.GetUI<FightUI>("FightUI");
        if(fight==null||view==null||fight.IsFake||FightUI.IsReset||fight.roleQueue.Count>=4||
            fight.roleQueue.Any(x=>x.InstanceId==d.Native)||fight.statuses.ContainsKey(d.Native)||
            !fight.statuses.TryGetValue(d.Owner,out var caster)||d.Health<=0||d.RoleMaximum<d.Health||
            (state!=null)!=fight.isServer)throw new InvalidOperationException("原战斗玩家位不可用。");
        var role=new FightManager.RoleData(d.Native){MaxHp=d.RoleMaximum,CurHp=d.Health,Defend=d.Defense,State=d.RoleState,
            career=new DataConfig(d.RoleCareer,DataType.Career)};
        var clone=UnityEngine.Object.Instantiate(ResourceLoader.Load("Model/player")) as GameObject;
        if(clone==null)throw new InvalidOperationException("缺少原生玩家模型。");
        fight.roleQueue.Add(role);
        try
        {
            clone.transform.localScale=Vector3.one;
            var body=clone.AddComponent<OtherPlayer>();body.Init(d.Native);
            var status=(StatusManager)body.Status;
            fight.statuses.Add(d.Native,status);
            if(state!=null)ownedSeats.Add(status);
            body.InitBound();
            status.animatedState=IStatusManager.AnimatedState.Idle;
            var offset=caster.transform.position;
            offset.x-=1.7f;status.SetPosition(offset);
            if(!view.StatusList.Contains(status))view.StatusList.Add(status);
            if(state!=null)
            {
                if(!NativeCompanions.IsRoleWriter(status))throw new InvalidOperationException("未能取得队友的状态写入权。");
                NativeCareerStatusImage.RestoreSeat(status,state.Buffs);
            }
            status.Defend=d.Defense;status.state=d.RoleState;
            if(fight.isServer)fight.statusData[d.Native]=new StatusDataTransfer(status);
            var unit=Require(snapshot(scope)).Units.Single(u=>u.InstanceId==d.Native);
            Install(scope,unit.Unit,d);
            var actor=actors[(scope,d.Native)];actor.Seat=body;actor.VerifiedReplica=state==null;
            return body;
        }
        catch
        {
            fight.roleQueue.Remove(role);
            if(fight.statuses.TryGetValue(d.Native,out var spawned)&&spawned.gameObject==clone)
            {ownedSeats.Remove(spawned);view.StatusList.Remove(spawned);fight.statuses.Remove(d.Native);fight.statusData.Remove(d.Native);}
            UnityEngine.Object.Destroy(clone);
            throw;
        }
    }
    private void ReleaseSeat(Actor actor)
    {
        var seat=actor.Seat;actor.Seat=null;
        if(ReferenceEquals(seat,null))return;
        string id=actor.Data.Native;
        var fight=FightManager.Instance;
        if(fight!=null&&fight.statuses.TryGetValue(id,out var body)&&ReferenceEquals(body.fatherObject,seat))
        {
            CareerScriptBridge.Current?.ReleaseSeatRanks(actor.Unit.Battle,body);
            ownedSeats.Remove(body);
            fight.statuses.Remove(id);fight.statusData.Remove(id);
            fight.roleQueue.RemoveAll(row=>row.InstanceId==id);
            UIManager.Instance?.GetUI<FightUI>("FightUI")?.StatusList.Remove(body);
        }
        ownedSeats.RemoveWhere(body=>body==null||ReferenceEquals(body.fatherObject,seat));
        if(seat!=null)UnityEngine.Object.Destroy(seat.gameObject);
    }
    internal void SeatWaitError(Exception error)=>Diag.For(log,"companion.seat-wait-failed")?.Write(("reason",error.GetBaseException()));
    private bool CanAdvance(ScopeRef scope,FightManager fight,int batch,Actor actor,RoleDeck deck)=>
        scopes.IsAuthority&&scopes.IsLive(scope)&&fight!=null&&fight==FightManager.Instance&&fight.isServer&&
        !fight.IsFake&&!FightUI.IsReset&&fight.fightType==FightType.Player&&BatchOf(fight)==batch&&
        network?.CurrentMembership.Connected==true&&authority!=null&&authority.IsProfileReady&&
        !actor.Data.Retired&&actor.Data.RoleWriter==authority.LocalPlayer.Id&&actor.Seat!=null&&
        ReferenceEquals(actor.Seat,deck.Body)&&actor.Seat.Status is StatusManager body&&!body.isResurrecting&&
        ReferenceEquals(body,RoleBody(actor.Data.Native))&&OwnsSeat(body)&&NativeCompanions.IsRoleWriter(body);
    private void EndUnavailable(Actor actor,RoleDeck deck,int batch,string reason)
    {
        if(deck.CompletedBatch==batch)return;
        deck.CompletedBatch=batch;
        if(actor.Seat!=null&&ReferenceEquals(actor.Seat,deck.Body))actor.Seat.isEnd=true;
        Diag.For(log,"companion.seat-turn-ended")?.Write(("unit",actor.Data.Native),("batch",batch),("reason",reason));
    }
    internal bool WaitingSeats(FightManager fight,bool expired=false)
    {
        try{return CheckSeats(fight,expired);}
        catch(Exception error){SeatWaitError(error);return false;}
    }
    private bool CheckSeats(FightManager fight,bool expired)
    {
        if(Battle is not ScopeRef scope||!scopes.IsAuthority||fight.fightType!=FightType.Player||fight.IsFake||FightUI.IsReset)return false;
        int batch=BatchOf(fight);bool waiting=false;
        foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&!a.Data.Retired&&a.Data.RoleMaximum>0).ToArray())
        {
            if(!roleDecks.TryGetValue((scope,actor.Data.Token),out var deck)||deck.CompletedBatch==batch)continue;
            bool CanFinish()=>CanAdvance(scope,fight,batch,actor,deck);
            if(!CanFinish()){EndUnavailable(actor,deck,batch,"SeatUnavailable");continue;}
            if(!expired){waiting=true;continue;}
            deck.StopBatch=batch;
            if(!deck.Playing&&deck.Batch==batch&&actor.Seat is {} seat)
            {
                Diag.For(log,"companion.seat-timeout")?.Write(("unit",actor.Data.Native),("batch",batch));
                RunRole(seat,actor,deck,scope,CanFinish,batch);
            }
            if(deck.CompletedBatch!=batch)EndUnavailable(actor,deck,batch,"SeatWaitDeadline");
        }
        return waiting;
    }

    private sealed class EndSeat { public int Batch; }
    private readonly Dictionary<(ScopeRef Scope,string Player),int> stoppedSeats=new();
    private Result<Unit> CheckEndSeat(NetworkActionContext<EndSeat> c)
    {
        var fight=FightManager.Instance;
        return fight!=null&&Battle is ScopeRef b&&c.Scope.Equals(b)&&fight.isServer&&fight.fightType==FightType.Player&&
            c.Payload.Batch==BatchOf(fight)&&fight.TempRoleList.ContainsKey(c.Player.Id)&&RoleBody(c.Player.Id)!=null
            ?Ok():Fail<Unit>(CoreErrorCode.Conflict,"结束请求与当前玩家或回合不符。");
    }
    private Result<string> StageEndSeat(IStagingContext stage,NetworkActionContext<EndSeat> c)
    {
        var staged=operations.StageMemory(authority!,stage,"companion/stop/"+c.Player.Id,()=>CheckEndSeat(c),
            ()=>stoppedSeats[(c.Scope,c.Player.Id)]=c.Payload.Batch);
        return staged.IsSuccess?Result<string>.Success("{}"):Result<string>.Failure(staged.Error);
    }
    private sealed class StopRequest
    {
        internal int Batch,Attempts;
        internal long Generation;
        internal string Room="";
        internal DateTime Retry;
        internal NetworkTicket? Ticket;
    }
    private readonly Dictionary<(ScopeRef Scope,string Player),StopRequest> pendingStops=new();
    private void StopMySeat(ScopeRef scope,OwnerRef player)
    {
        var fight=FightManager.Instance;
        if(fight==null||fight.fightType!=FightType.Player||fight.IsFake||FightUI.IsReset||!scopes.IsLive(scope)||
            !player.Equals(scopes.LocalPlayer)||RoleBody(player.Id)==null)return;
        int batch=BatchOf(fight);
        if(scopes.IsAuthority)stoppedSeats[(scope,player.Id)]=batch;
        else if(network!=null&&(!pendingStops.TryGetValue((scope,player.Id),out var previous)||previous.Batch!=batch))
        {
            var member=network.CurrentMembership;
            pendingStops[(scope,player.Id)]=new StopRequest{Batch=batch,Generation=member.Generation,Room=member.RoomId};
            TickStopRequests(scope);
        }
    }
    // The native end request proceeds independently. A resend retains the same intent and can never end a later turn.
    private void TickStopRequests(ScopeRef scope)
    {
        if(pendingStops.Count==0||network==null||sender==null)return;
        var fight=FightManager.Instance;var member=network.CurrentMembership;
        foreach(var entry in pendingStops.Where(p=>p.Key.Scope.Equals(scope)).ToArray())
        {
            var request=entry.Value;string player=entry.Key.Player;
            void Close(string reason)
            {
                pendingStops.Remove(entry.Key);
                Diag.For(log,"companion.seat-stop")?.Write(("owner",player),("batch",request.Batch),("result",reason));
            }
            if(fight==null||fight.fightType!=FightType.Player||request.Batch!=BatchOf(fight)||!member.Connected||
                member.RoomId!=request.Room||member.Generation!=request.Generation||scopes.IsAuthority||!scopes.IsLive(scope))
            {Close("OriginalContextEnded");continue;}
            if(request.Ticket!=null)
            {
                var receipt=sender.GetNetworkResult(request.Ticket);
                if(receipt.IsSuccess&&receipt.Value.Status!=OperationStatus.Accepted)
                {Close(receipt.Value.Error?.Message??receipt.Value.Status.ToString());continue;}
            }
            if(DateTime.UtcNow<request.Retry)continue;
            if(request.Attempts>=2){Close("HostReceiptUnconfirmed");continue;}
            request.Attempts++;request.Retry=DateTime.UtcNow.AddSeconds(2);
            var sent=sender.SubmitNetworkAction(new NetworkActionRequest<EndSeat>(commandPrefix+"EndSeat",1,scope,
                "end/"+player+"/"+Invariant(request.Batch),new EndSeat{Batch=request.Batch}));
            if(sent.IsSuccess)request.Ticket=sent.Value;
            else if(request.Attempts==2&&request.Ticket==null)Close(sent.Error.Message);
        }
    }

    internal Action? CaptureSeatStack(StatusManager body,string buff,CareerStackGain gain)
    {
        if(!OwnsSeat(body)||Battle is not ScopeRef scope||!actors.TryGetValue((scope,body.InstanceId),out var actor)||
            !roleDecks.TryGetValue((scope,actor.Data.Token),out var deck)||actor.Data.Retired)return null;
        return ()=>
        {
            if(OwnsSeat(body)&&scopes.IsLive(scope)&&!actor.Data.Retired&&ReferenceEquals(deck.Body,actor.Seat))
                SeatStatus(body,CareerMoment.StackGained,buff,gain);
        };
    }

    internal void DrawPlayerSeats(ScopeRef scope,int count)
    {
        if(!scopes.IsAuthority||count<=0||FightManager.Instance is not {} fight||!fight.isServer)return;
        foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&a.Seat!=null&&!a.Data.Retired).ToArray())
        {
            var seat=actor.Seat!;
            bool Live()=>scopes.IsLive(scope)&&fight==FightManager.Instance&&seat!=null&&!actor.Data.Retired&&
                ReferenceEquals(seat.Status,RoleBody(actor.Data.Native))&&!FightUI.IsReset;
            if(Live()&&roleDecks.TryGetValue((scope,actor.Data.Token),out var deck)&&!deck.Playing)
                RunRole(seat,actor,deck,scope,Live,BatchOf(fight),count);
        }
    }

    private void TickSeats(ScopeRef scope)
    {
        var fight=FightManager.Instance;
        if(!scopes.IsAuthority||fight==null||!fight.isServer||fight.IsFake||FightUI.IsReset)return;
        foreach(var actor in actors.Values.Where(a=>a.Unit.Battle.Equals(scope)&&!a.Data.Retired&&a.Data.RoleMaximum>0).ToArray())
        {
            var seat=actor.Seat;
            if(seat!=null&&seat.Status is StatusManager {isResurrecting:true})continue;
            if(seat==null||RoleBody(actor.Data.Native)==null)
            {
                FinishExit(scope,actor,CompanionExit.Defeated,true);
                roleDecks.Remove((scope,actor.Data.Token));ReleaseSeat(actor);continue;
            }
            if(fight.fightType!=FightType.Player||CareerScriptBridge.Current?.OpeningPending==true||!roleDecks.TryGetValue((scope,actor.Data.Token),out var deck)||deck.Playing)continue;
            int batch=BatchOf(fight);
            if(deck.CompletedBatch==batch)continue;
            if(stoppedSeats.TryGetValue((scope,deck.Owner),out int end)&&end==batch)deck.StopBatch=batch;
            bool Alive()=>CanAdvance(scope,fight,batch,actor,deck);
            if(!Alive()){EndUnavailable(actor,deck,batch,"SeatUnavailable");continue;}
            try{RunRole(seat,actor,deck,scope,Alive,batch);}
            catch(Exception error)
            {
                deck.Playing=false;
                EndUnavailable(actor,deck,batch,error.GetBaseException().Message);
            }
        }
    }
}
