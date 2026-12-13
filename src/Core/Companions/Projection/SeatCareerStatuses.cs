#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Careers;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class NativeCompanions
{
    private static void SeatMarkerCleared(BuffItem __instance)
    {
        if(active!=null&&__instance.status is StatusManager body&&active.world.OwnsSeat(body))
            active.world.RestoreExpiredForm(body,__instance);
    }
    internal static void ObserveSeatStatus(IStatusManager target,CareerMoment moment,string id)
    {
        if(target is StatusManager body)active?.world.ObserveSeatStatus(body,moment,id);
    }
}

internal sealed partial class CompanionProjectionService
{
    // The card's ClearScript still sees the old entry in BuffDic. Restore the original
    // career only after the native body has actually detached this exact marker.
    internal void RestoreExpiredForm(StatusManager body,IBuffItem marker)
    {
        if(FightUI.IsReset||LiveSeatDeck(body) is not {} deck||!ReferenceEquals(marker,deck.Forms.Marker)||
            ReferenceEquals(body.GetBuff(deck.Forms.Carrier),marker)||FightManager.Instance is not {} fight||fight.IsFake||
            Battle is not {} battle||!actors.TryGetValue((battle,body.InstanceId),out var actor)||actor.Seat is not {} seat)return;
        if(seatStatusFrames.TryGetValue(body,out var create)){RefreshSeatForm(actor,deck,create);return;}
        var epoch=fight.TempVarsMap;
        bool Live()=>!FightUI.IsReset&&ReferenceEquals(fight,FightManager.Instance)&&ReferenceEquals(epoch,fight.TempVarsMap)&&
            scopes.IsLive(battle)&&ReferenceEquals(LiveSeatDeck(body),deck);
        if(!deck.Playing&&Live())RunRole(seat,actor,deck,battle,Live,BatchOf(fight),0,f=>RefreshSeatForm(actor,deck,f));
    }
    // A native status can be granted during another seat's action. Reuse the original
    // seat's selection, random and hand callbacks without resuming its decision loop.
    private readonly Dictionary<IStatusManager,Func<RoleProgramFrame>> seatStatusFrames=new();
    private readonly HashSet<(StatusManager Body,CareerMoment Moment,string Id)> pendingSeatStatuses=new();

    private sealed class SeatStatusBinding:IDisposable
    {
        private readonly Action release;
        internal SeatStatusBinding(Action release)=>this.release=release;
        public void Dispose()=>release();
    }
    private IDisposable BindSeatStatusFrame(IStatusManager body,Func<RoleProgramFrame> create)
    {
        seatStatusFrames.Add(body,create);
        return new SeatStatusBinding(()=>seatStatusFrames.Remove(body));
    }

    internal void ObserveSeatStatus(StatusManager target,CareerMoment moment,string id)
    {
        if(ownedSeats.Count==0||!scopes.IsAuthority||FightUI.IsReset||NativeCareerStatusImage.Restoring(target,id))return;
        if(ownedSeats.Contains(target))SeatStatus(target,moment,id);
        else if(moment==CareerMoment.BuffChanged&&target.fatherObject is Enemy)
            foreach(var seat in ownedSeats.ToArray())SeatStatus(seat,moment,id);
    }

    private void SeatStatus(StatusManager body,CareerMoment moment,string id,CareerStackGain? gain=null)
    {
        var fight=FightManager.Instance;
        if(fight==null||fight.IsFake||Battle is not {} battle||body==null||body.CurHp<=0||
            LiveSeatDeck(body) is not {} deck||!actors.TryGetValue((battle,body.InstanceId),out var actor)||
            actor.Seat is not {} seat||!pendingSeatStatuses.Add((body,moment,id)))return;
        try
        {
            var epoch=fight.TempVarsMap;
            bool Live()=>!FightUI.IsReset&&ReferenceEquals(fight,FightManager.Instance)&&ReferenceEquals(epoch,fight.TempVarsMap)&&
                scopes.IsLive(battle)&&body!=null&&body.CurHp>0&&ReferenceEquals(LiveSeatDeck(body),deck);
            void Deliver(Func<RoleProgramFrame> create)
            {
                if(!Live())return;
                var frame=create();
                frame.Action=Hash(deck.Token,"status",moment.ToString(),id,Invariant(++deck.Attempts));
                SeatMoment(frame,moment,id,grant:gain);
            }
            if(seatStatusFrames.TryGetValue(body,out var current))Deliver(current);
            else if(!deck.Playing&&Live())RunRole(seat,actor,deck,battle,Live,BatchOf(fight),requestedDraw:0,statusCallback:Deliver);
        }
        finally{pendingSeatStatuses.Remove((body,moment,id));}
    }
}
