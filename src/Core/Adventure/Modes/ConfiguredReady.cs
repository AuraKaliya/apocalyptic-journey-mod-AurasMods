using System;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using HarmonyLib;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    private bool checkingDeparture;
    private static bool BeforeHostDeparture(GameEntryUI __instance)
    {
        var h=current;var role=RoleTable.Instance;
        if(h==null||h.IsRemote||role==null||role.IsStarted||IsRestored(h,role))return true;
        var plan=h.World.Plan(h.World.HostAccess,h.World.ActiveScope);
        if(!plan.IsSuccess)return h.RejectLaunch(plan.Error.Message);
        if(!h.World.OrdinaryMode(plan.Value))return true;
        h.checkingDeparture=true;
        try
        {
            var room=h.World.ConfigurationLobby;
            if(!room.HasValue)return h.RejectLaunch("当前备战房间未就绪。");
            var configured=h.World.ConfigureReadyNow(room.Value,role);
            if(configured.IsSuccess&&configured.Value)return true;
            StartInProgress.SetValue(__instance,false);
            return h.RejectLaunch(configured.IsSuccess?"开局方案尚未就绪。":configured.Error.Message);
        }
        finally{h.checkingDeparture=false;}
    }
    private static readonly System.Reflection.FieldInfo NativePrepared=AccessTools.Field(typeof(GameEntryUI),"HasPrepared");
    private GameEntryUI? waitingReady;
    private ScopeRef waitingRoom;
    private string waitingPlayer="";
    private long readyDeadline,nextReady;
    private void EndReadyWait(){waitingReady=null;waitingPlayer="";}
    internal void CancelReady(){EndReadyWait();World.Loadout.Discard();}
    internal void RecheckOwnReady(string reason)
    {
        if(!IsRemote||RoleTable.Instance?.IsStarted!=false||PlayerManager.Instance==null||
            OrdinaryWindow() is not GameEntryUI ui||!World.OrdinaryPreparationActive()||StartInProgress.GetValue(ui) is true)return;
        bool ready=SelfReady.GetValue(ui) is true;
        if(!ready&&waitingReady==null)return;
        CancelReady();
        if(ready)ui.ChangeReady(false);
        ExplainStart(reason);
    }
    private static readonly System.Reflection.MethodInfo ReadyDisplay=AccessTools.Method(typeof(GameEntryUI),"ApplyReadyButtonState");
    private static void RestoreReadyDisplay(GameEntryUI ui)
    {
        var button=ui.transform.Find("ForeBack/Button");
        if(button!=null)ReadyDisplay.Invoke(ui,new object[]{button,SelfReady.GetValue(ui) is true,false});
    }
    private bool ConfigureReady(RoleTable role)
    {
        var ui=OrdinaryWindow();
        if(ui==null||PlayerManager.Instance==null||NativePrepared.GetValue(ui) is false||SelfReady.GetValue(ui) is true)return true;
        var live=World.ConfigurationLobby;
        if(!live.HasValue)return ExplainStart("当前备战房间未就绪。");
        var room=live.Value;
        // A cancel is local first. Wait for the server to clear the old ready bit before
        // attempting another submission, even when two clicks occur within one round trip.
        var result=ReadyInLobby(role.Id)?Result<bool>.Success(false):World.ConfigureReadyNow(room,role);
        if(!result.IsSuccess){CancelReady();return ExplainStart(result.Error.Message);}
        if(result.Value){EndReadyWait();return true;}
        if(waitingReady!=ui){readyDeadline=System.Diagnostics.Stopwatch.GetTimestamp()+20*System.Diagnostics.Stopwatch.Frequency;nextReady=System.Diagnostics.Stopwatch.GetTimestamp();waitingRoom=room;waitingPlayer=role.Id;}
        waitingReady=ui;return false;
    }
    internal void ContinueConfiguredReady()
    {
        var ui=waitingReady;
        if(ui==null||System.Diagnostics.Stopwatch.GetTimestamp()<nextReady)return;
        nextReady=System.Diagnostics.Stopwatch.GetTimestamp()+System.Diagnostics.Stopwatch.Frequency/5;
        var role=RoleTable.Instance;
        if(!ui.isActiveAndEnabled||ui!=OrdinaryWindow()||role==null||role.Id!=waitingPlayer||role.IsStarted||
            !World.ConfigurationLobby.Equals(waitingRoom)){CancelReady();return;}
        var plan=World.Plan(World.HostAccess,waitingRoom);
        if(plan.IsSuccess&&!World.OrdinaryMode(plan.Value)){CancelReady();ui.ChangeReady(true);return;}
        if(System.Diagnostics.Stopwatch.GetTimestamp()>=readyDeadline){CancelReady();ExplainStart("房主尚未确认开局配置，请稍后重新准备。");return;}
        if(ConfigureReady(role))ui.ChangeReady(true);
    }
}
internal sealed partial class AdventureModeService
{
    internal ScopeRef? ConfigurationLobby=>LiveScope(ScopeKind.Lobby);
    internal bool OrdinaryPreparationActive()=> (openingProfiles.Count!=0||randomOption!=null)&&ConfigurationLobby is {} room&&OrdinaryLobby(room)&&
        !ordinaryRoleRestored&&replicaWorld!=false;
    private void TickConfiguredReady(){CheckChangedProfiles();native?.ContinueConfiguredReady();}
    internal Result<bool> ConfigureReadyNow(ScopeRef room,RoleTable role)
    {
        if(ordinaryPending.HasValue&&!OrdinaryReady(out var reason))
            return ordinaryPending.HasValue?Result<bool>.Success(false):Result<bool>.Failure(CoreErrorCode.Conflict,reason);
        return SubmitConfigured(room);
    }
}
