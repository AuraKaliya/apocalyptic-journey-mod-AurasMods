using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Core.Presentation;
using Witch.UI.Window;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class AdventureModeService
{
    internal int ReadyOpenings(string[] members)
    {
        var plan=OpeningMode(ActiveScope);
        if(plan==null||!FirstMap)return members.Length;
        return members.Count(member=>OpeningComplete(plan,member,HostRole(member)));
    }
    private bool OpeningComplete(ModePlan plan,string member,RoleTable? role)
    {
        var order=OriginalOrder(plan.ModeId,member);
        return role?.IsStarted==true&&role.Id==member&&
            (order?.Committed==true&&OpeningNativeRole.CurrentReceipt(role,order)||order==null&&!NeedsOpening(plan,role));
    }
}

internal sealed partial class NativeModes
{
    // Ephemeral, per-connection acknowledgement. A victory is recorded before native rewards,
    // so a saved or server-cached role is not evidence that its owner has returned to the map.
    private readonly Dictionary<string,string> readyCosts=new(StringComparer.Ordinal);
    private string readyOrder="";
    private string readyGeneration="";
    private bool ClearMap()
    {
        var ui=UIManager.Instance;
        return ui!=null&&World.EncounterBattle==null&&ui.GetUI<MapSelectUI>("MapSelectUI") is {} view&&
            OwnsView(view)&&NativeMapTopBar.Visible(ui)!=null;
    }
    private void SelectReadiness(string id)
    {
        string generation=World.ExpeditionMembership;
        if(readyOrder==id&&readyGeneration==generation)return;
        readyOrder=id;readyGeneration=generation;readyCosts.Clear();
    }
    private bool ReadyForCosts(ExpeditionDecision row,RoleTable? role)
    {
        SelectReadiness(row.Id);
        return role?.IsStarted==true&&ExpeditionGrant.Identified(role)&&readyCosts.TryGetValue(role.Id,out string stamp)&&
            stamp==ExpeditionGrant.InventoryKey(role);
    }
    private void ReportMapReturn(ExpeditionDecision[] rows)
    {
        var row=rows.FirstOrDefault(d=>d.Hazard&&!d.Accepted&&!d.SharedApplied);
        if(row==null){SelectReadiness("");return;}
        var role=RoleTable.Instance;
        if(role?.IsStarted!=true||role.Id!=World.LocalMember||!ExpeditionGrant.Identified(role)||!ClearMap())return;
        var key=ExpeditionGrant.InventoryKey(role);
        SelectReadiness(row.Id);
        if(World.IsRemote)
        {
            if(remoteProgress.ReadyKey!=key)
                World.SubmitExpeditionProgress(row,"ready",0,"",key,role);
        }
        else if(!readyCosts.TryGetValue(role.Id,out var prior)||prior!=key)
        {
            readyCosts[role.Id]=key;World.PublishFinale();
        }
    }
    private Result<Unit> ObserveMapReturn(ExpeditionDecision row,string actor,ExpeditionAnswer a,bool write)
    {
        if(!row.Hazard||row.Accepted||row.SharedApplied||a.PhysicalStep!=""||a.Slot!=0||a.Draws!=null||
            a.Intent!=OpeningOrder.Hash(new object?[]{row.Operation(actor),"ready",0,"",a.Target,null}))
            return AdventureModeService.No(CoreErrorCode.Conflict,"原震荡状态已改变。");
        var role=AdventureModeService.OriginalExpeditionRole(actor);
        if(role?.IsStarted!=true||role.Id!=actor||!ExpeditionGrant.Identified(role)||a.Target!=ExpeditionGrant.InventoryKey(role))
            return AdventureModeService.No(CoreErrorCode.StaleRevision,"正在核对退出战后奖励时的装备与主牌组。");
        if(write)
        {
            SelectReadiness(row.Id);
            readyCosts[actor]=a.Target;World.PublishFinale();
        }
        return AdventureModeService.Ok();
    }
}
