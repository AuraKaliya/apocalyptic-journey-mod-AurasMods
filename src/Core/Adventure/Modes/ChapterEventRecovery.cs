using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Adventure.Modes;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Witch;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    // The game advances the cursor as soon as it sends RpcLoadMap. A story
    // acknowledgement saves this advanced cursor even before the event exits.
    private const string PendingEvent="Aura.RouteEvent/1";
    private string? restoringEvent,leavingEvent;
    private readonly HashSet<string> eventExits=new(StringComparer.Ordinal);
    private int waitCount;
    private void ResetEventExit()
    {
        restoringEvent=leavingEvent=null;
        waitCount=0;eventExits.Clear();
    }
    internal static string EventIdentity(string save,string mode,FixedRouteNode node)=>
        OpeningOrder.Hash(new object[]{save,mode,node.Chapter,node.Position,node.Map,node.Content});
    internal static FixedRouteNode? PendingSlot(ModePlan plan,string save,int level,string? token)=>
        token==null?null:plan.Spec.Route?.Nodes.SingleOrDefault(n=>n.Kind==RouteNodeKind.Story&&
            n.Chapter*ChapterLayout.Size+n.Position+1==level&&EventIdentity(save,plan.ModeId,n)==token);

    private FixedRouteNode? ReadPendingEvent()
    {
        if(installedPlan?.Spec.Route==null||boundMap==null||!NetworkServer.active||
            GameSaveManager.GetNowSave()?.GameVars?.TryGetValue(PendingEvent,out var token)!=true)return null;
        return PendingSlot(installedPlan,World.CurrentSave,boundMap.Level,token);
    }
    private void RememberEvent(FixedRouteNode slot)
    {
        if(slot.BeforeDialogue==null&&slot.AfterDialogue==null)return;
        // SaveStory writes this marker and the story state in the same native save.
        GameSaveManager.GetNowSave().GameVars[PendingEvent]=EventIdentity(World.CurrentSave,installedPlan!.ModeId,slot);
        ResetEventExit();
    }
    private static void ObserveChapterExit(NetworkBehaviour __0,NetworkConnectionToClient __2)
    {
        if(CurrentRoute(out var h)==null||!ReferenceEquals(h!.boundMap,__0)||h.ReadPendingEvent()==null||
            __2?.identity?.GetComponent<PlayerManager>()?.PlayerId is not string player||string.IsNullOrEmpty(player))return;
        h.eventExits.Add(player);
        h.waitCount=Math.Max(h.waitCount,NetworkServer.connections.Count);
    }
    // The native disconnect callback only checks an open host EventUI. If the
    // host exited first, reconcile actual senders after the member list shrinks.
    internal void CheckChapterExit()
    {
        if(waitCount==0||!NetworkServer.active||NetworkServer.connections.Count>=waitCount||
            !eventExits.Contains(World.LocalMember)||boundMap==null||boundMap.eventDone<=0||
            boundMap.eventWait<NetworkServer.connections.Count||ReadPendingEvent()==null||
            UIManager.Instance?.GetUI<Witch.UI.Window.EventUI>("EventUI")!=null)return;
        var members=World.VerifiedFinaleMembers();
        if(members.Length==0||members.Length!=NetworkServer.connections.Count||!members.All(eventExits.Contains))return;
        leavingEvent=GameSaveManager.GetNowSave().GameVars[PendingEvent];
        ForgetEvent();
        boundMap.RpcTryChange();
        FightManager.Instance?.ResetWaitCount();
    }
    // EndEvent merely creates the exit button. Only this native quorum sends
    // RpcTryChange after everyone has left the actual event.
    private static void CompleteChapterEvent(MapManager __instance)
    {
        if(CurrentRoute(out var h)==null||!ReferenceEquals(h!.boundMap,__instance)||!NetworkServer.active||
            __instance.eventWait<NetworkServer.connections.Count||__instance.eventDone<=0||h.ReadPendingEvent()==null)return;
        h.leavingEvent=GameSaveManager.GetNowSave().GameVars[PendingEvent];
        try{h.ForgetEvent();}
        catch(Exception error){h.ChapterFailure(error);}
    }
    private void ForgetEvent()
    {
        var save=GameSaveManager.GetNowSave();
        if(leavingEvent==null||!save.GameVars.TryGetValue(PendingEvent,out var token)||token!=leavingEvent)return;
        save.GameVars.Remove(PendingEvent);
        try
        {
            NativeAdventureSave.Write(save);
            if(WalletNative.ReadAdventure(save).Data["GameVars"]?[PendingEvent]!=null)
                throw new InvalidOperationException("尚未确认本次回忆已离开。");
            ResetEventExit();
        }
        catch{save.GameVars[PendingEvent]=token;throw;}
    }
    private bool ResumeChapterEvent(NormalMapManager manager)
    {
        if(ReadPendingEvent() is not FixedRouteNode slot)return false;
        try
        {
            if(leavingEvent!=null){ForgetEvent();return false;}
            var token=GameSaveManager.GetNowSave().GameVars[PendingEvent];
            if(restoringEvent==token)return true;
            var original=SavedCell(GameSaveManager.GetNode(),manager.Level-1);
            if(!Matches(original,slot)||original.NodeDice==null||NativeRow(slot)==null)
                throw new InvalidOperationException("无法核对上次未完成的回忆节点。");
            manager.NowDice=original.NodeDice;
            boundMap!.RpcSyncDice(JsonConvert.SerializeObject(manager.NowDice));
            restoringEvent=token;
            boundMap.RpcLoadMap("event",slot.Content);
            Diag.For(World.Log,"mode.route-enter")?.Write(("mode",installedPlan!.ModeId),("level",manager.Level-1),("content",slot.Content));
        }
        catch(Exception error)
        {
            restoringEvent=null;ChapterFailure(error);UIManager.Instance?.ShowTip(chapterError);
        }
        return true;
    }
}
