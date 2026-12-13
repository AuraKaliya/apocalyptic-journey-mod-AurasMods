#nullable enable
using System;
using System.Globalization;
using System.Linq;
using System.Reflection;
using Fight.ObjTarget;
using Mirror;
using Witch.UI.Window;

namespace Aura.Core.Companions;

internal sealed partial class NativeCompanions
{
    private void AttachSeatDelivery()
    {
        Hook(typeof(ScriptExecutor),nameof(ScriptExecutor.TrySendOnlineEvent),pre:nameof(LocalSeatEvent),
            args:new[]{typeof(string),typeof(string[])});
        var command=typeof(FightManager).GetMethods(BindingFlags.NonPublic|BindingFlags.Instance)
            .Single(m=>m.Name.StartsWith("UserCode_CmdSendEvent__",StringComparison.Ordinal));
        Hook(typeof(FightManager),command.Name,pre:nameof(RouteSeatEvent));
    }

    // A seat is a local combatant on the host only. Do not add it to any human's
    // RoleStatusMap, which also drives native wallet, hand and turn ownership.
    private static bool LocalSeatEvent(ScriptExecutor __instance,ref bool __result)
    {
        if(__instance.status is not StatusManager body||active?.world.OwnsSeat(body)!=true)return true;
        __result=false;
        return false;
    }
    private static bool RouteSeatEvent(FightManager __instance,string __0,string __1,string __2,string __3,byte[] __4,string[] __5)
    {
        if(__instance!=FightManager.Instance||!__instance.isServer||__instance.IsFake||FightUI.IsReset||
            string.IsNullOrEmpty(__1)||!__instance.statuses.TryGetValue(__1,out var target)||active?.world.OwnsSeat(target)!=true)
            return true;
        // Preserve the game's original event queue, source and delivery order. A late
        // packet for a retired seat cannot be delivered to a replacement character.
        if(NetworkServer.localConnection!=null)
            __instance.EnqueueEvent(new ObjTargetAction().Create(__1,__2,__0,__3,__4,__5),NetworkServer.localConnection);
        return false;
    }

    internal static bool SeatResource(IStatusManager target,string verb,int amount)=>
        active?.world.ApplySeatResource(target,verb,amount)==true;
}

internal sealed partial class CompanionProjectionService
{
    internal bool ApplySeatResource(IStatusManager target,string verb,int amount)
    {
        if(target is not StatusManager body||!OwnsSeat(body))return false;
        if(LiveSeatDeck(body) is not {} deck||body.CurHp<=0||FightUI.IsReset||
            FightManager.Instance is not {} fight||fight.IsFake||Battle is not {} scope)return true;
        if(verb!="draw")
        {
            int after=(int)Math.Clamp(verb=="set"?amount:(long)deck.Energy+amount,0,deck.MaxEnergy);
            if(after!=deck.Energy){deck.Energy=after;deck.Revision++;}
            return true;
        }
        if(amount<=0)return true;
        if(seatStatusFrames.TryGetValue(body,out var create))create().Draw(amount);
        else if(!deck.Playing&&actors.TryGetValue((scope,body.InstanceId),out var actor)&&actor.Seat is {} seat)
        {
            var epoch=fight.TempVarsMap;
            bool Live()=>fight==FightManager.Instance&&!FightUI.IsReset&&ReferenceEquals(fight.TempVarsMap,epoch)&&
                ReferenceEquals(LiveSeatDeck(body),deck);
            RunRole(seat,actor,deck,scope,Live,BatchOf(fight),requestedDraw:amount);
        }
        return true;
    }
}
