using System;
using System.IO;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using HarmonyLib;
using Witch.Core;
using Witch.UI.Window;

namespace Aura.Core.Adventure.Modes;

internal sealed partial class NativeModes
{
    // The first new SaveInfo exists in memory before the game has a role. Keep the previous
    // slot current until the first complete host snapshot is durably verified.
    sealed class RunSeat
    {
        internal readonly AdventureRunStore Store;
        internal readonly string Id;
        internal string Expected;
        internal bool Pending;
        internal string? Unconfirmed;
        internal SaveInfo? Selected;
        internal RunSeat(AdventureRunStore store,AdventureSaveSummary source,SaveInfo? selected)
        {
            Store=store;Selected=selected;
            Id=selected==null?Guid.NewGuid().ToString("N"):source.SaveId;
            Expected=source.Stamp;Pending=selected==null;
        }
    }
    RunSeat? seat,entering;
    void AttachIndexed()
    {
        patches.Patch(AccessTools.Method(typeof(SaveInfo),nameof(SaveInfo.Load),new[]{typeof(string)}),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(LoadIndexed)));
        patches.Patch(AccessTools.Method(typeof(SaveInfo),nameof(SaveInfo.Delete)),
            prefix:new HarmonyMethod(typeof(NativeModes),nameof(FinishIndexed)));
    }
    bool Managed(string id)=>World.Lookup(id) is {} plan&&World.Indexed(plan);
    static bool ManagedName(string name)
    {
        var h=current;
        return h!=null&&name!=null&&(h.seat?.Selected?.Name==name||name.StartsWith("AuraMode.",StringComparison.Ordinal)&&
            RegisteredModes().Any(p=>h.World.Indexed(p)&&AdventureRunStore.Matches(name,p.ModeId)));
    }
    static bool ReservedForImport(string name,string path)
    {
        if(ManagedName(name))return true;
        var h=current;
        if(h==null||!AdventureModeService.Bases.Any(id=>OriginalName(name,id)))return false;
        var plans=RegisteredModes();
        if(!plans.Any(p=>h.World.Indexed(p)&&OriginalName(name,p.Spec.BaseMode)))return false;
        string? marker=AdventureRunStore.WrapperMarker(path);
        return marker!=null&&plans.Any(p=>p.ModeId==marker&&h.World.Indexed(p)&&OriginalName(name,p.Spec.BaseMode));
    }
    bool Owns(RunSeat slot)=>!IsRemote&&World.HostAccess.IsAuthority&&World.HostAccess.HasLocalPlayer&&
        slot.Store.Owner==World.HostAccess.LocalPlayer.Id&&slot.Store.Owner==GameRuntimeData.Instance?.PlayerId&&
        Managed(slot.Store.Mode);
    RunSeat RequireSeat(SaveInfo save)
    {
        if(seat==null||!ReferenceEquals(seat.Selected,save)||!ReferenceEquals(GameSaveManager.GetNowSave(),save)||
            !Owns(seat)||Attr(save)!=seat.Store.Mode)throw new InvalidOperationException("当前冒险的存档归属已改变。");
        return seat;
    }
    static bool LoadIndexed(string __0,ref SaveInfo __result)
    {
        if(!ManagedName(__0))return true;
        var h=current!;
        __result=null!;
        if(h.seat is {} slot&&slot.Selected?.Name==__0&&h.Owns(slot))
        {
            var live=slot.Store.Inspect();
            if(live.Entry?.Id==slot.Id&&live.Save?.Name==__0&&live.Save.CreatedTime==slot.Selected.CreatedTime)
            {
                if(slot.Unconfirmed!=null&&AtomicFileStore.Key(live.Json)==slot.Unconfirmed)
                {
                    slot.Expected=live.Summary.Stamp;slot.Pending=false;slot.Unconfirmed=null;
                }
                __result=live.Save;
            }
        }
        return false;
    }
    internal static string ReceiptPath(SaveInfo save)=>ManagedName(save.Name)
        ?current!.RequireSeat(save).Store.ReadPath(save):AtomicFileStore.Resolve(SaveInfo.SavePath,save.Name+".sav");
    internal static bool WriteIndexed(SaveInfo save,string json)
    {
        if(!ManagedName(save.Name))return false;
        var slot=current!.RequireSeat(save);
        try
        {
            slot.Expected=slot.Store.Write(save,json,slot.Id,slot.Expected,slot.Pending);
            slot.Unconfirmed=null;
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException)
        {
            // The native payload may have committed before index publication failed.
            // Only the exact same payload may advance the writer's expected revision.
            slot.Unconfirmed=AtomicFileStore.Key(json);
            SaveInfo disk=null!;
            try{LoadIndexed(save.Name,ref disk);}
            catch(Exception retry) when(retry is IOException or UnauthorizedAccessException)
            {Diag.For(current.World.Log,"mode.save-unavailable")?.Write(("mode",slot.Store.Mode),("reason",retry));}
            throw;
        }
        if(slot.Pending)
        {
            slot.Pending=false;
            Diag.For(current.World.Log,"mode.save-selection")?.Write(("mode",slot.Store.Mode),("status","created"),("save",slot.Id));
        }
        return true;
    }
    static bool FinishIndexed(SaveInfo __instance)
    {
        if(!ManagedName(__instance.Name))return true;
        var h=current!;
        if(h.seat is {} slot&&ReferenceEquals(slot.Selected,__instance)&&h.Owns(slot)&&
            ReferenceEquals(GameSaveManager.GetNowSave(),__instance))
        {
            if(!slot.Pending)slot.Store.End(__instance,slot.Id,slot.Expected);
            ModeChoiceUI.beforeSave.Remove(slot.Store.Mode);
            h.seat=null;
        }
        return false;
    }
    // A failed first write has no durable "before" fields to compare. Retry it before
    // any transaction changes the role, records an attempted order or issues a receipt.
    internal static void EnsureRunBaseline(SaveInfo save)
    {
        if(current?.seat is not {Pending:true} slot||!ReferenceEquals(slot.Selected,save))return;
        if(!slot.Store.Playable(save))throw new IOException("等待房主角色完成开局后再保存。");
        NativeAdventureSave.Write(save);
        if(slot.Pending)throw new IOException("尚未确认首份冒险进度。");
    }
    static void ReadyForFirstSave(ModHookContext _)=>Call(h=>
    {
        if(h.seat is {Pending:true,Selected:{} save} slot&&h.Owns(slot)&&slot.Store.Playable(save))
            RouteSave(save);
    });
    internal Result<Unit> RequestSave(string id,AdventureSaveSummary expected,SaveCommand command)
    {
        if(command==SaveCommand.Save)
        {
            if(seat is {Selected:{} save} slot&&slot.Store.Mode==id&&slot.Id==expected.SaveId)
            {NativeAdventureSave.Write(save);return AdventureModeService.Ok();}
            return AdventureModeService.No(CoreErrorCode.ScopeClosed,"该冒险未运行。");
        }
        var menu=Witch.UI.UIManager.Instance?.GetUI<ModeChoiceUI>("ModeChoiceUI");
        if(menu==null||!menu.isActiveAndEnabled||!menu.canClick||World.MenuChoices?.HasPendingInput!=false||
            World.Lookup(id) is not {} plan||!World.Indexed(plan))
            return AdventureModeService.No(CoreErrorCode.ScopeClosed,"请先打开模式选择。");
        return ChooseIndexed(menu,plan,expected,command);
    }
    Result<Unit> ChooseIndexed(ModeChoiceUI ui,ModePlan plan,AdventureSaveSummary? expected=null,SaveCommand? command=null)
    {
        var files=World.RunFiles(plan);
        var summary=files.Inspect().Summary;
        if(expected!=null&&expected.Stamp!=summary.Stamp)return AdventureModeService.No(CoreErrorCode.StaleRevision,"存档已经改变。");
        Diag.For(World.Log,"mode.save-selection")?.Write(("mode",plan.ModeId),("status",summary.Status),("revision",summary.Revision));
        Result<Unit> Act(string choice)
        {
            if(choice=="Keep")return AdventureModeService.Ok();
            if(ui==null||!ui.isActiveAndEnabled||!ui.canClick||IsRemote||!ReferenceEquals(current,this)||
                World.Lookup(plan.ModeId) is not {} now||!now.Revision.Equals(plan.Revision)||!World.Indexed(now))
                return AdventureModeService.No(CoreErrorCode.ScopeClosed,"模式选择已关闭。");
            try
            {
                var active=World.RunFiles(now);
                var live=active.Inspect().Summary;
                if(live.Stamp!=summary.Stamp||live.Status!=summary.Status)
                    return AdventureModeService.No(CoreErrorCode.StaleRevision,"存档已经改变，请重新选择模式。");
                if(choice=="New")return Prompt(true);
                if(choice=="Continue"&&live.CanContinue)
                {
                    var read=active.Continue(live);
                    entering=new RunSeat(active,read.Summary,read.Save);
                    ModeChoiceUI.beforeSave[now.ModeId]=read.Save;
                    ui.ReturnGame(now.ModeId);
                }
                else if(choice=="Start")
                {
                    entering=new RunSeat(active,live,null);
                    ui.CreateNewSave(now.ModeId);
                }
                else return AdventureModeService.No(CoreErrorCode.InvalidInput,"无效的存档操作。");
                return AdventureModeService.Ok();
            }
            catch(Exception ex){return SelectionFailed(plan.ModeId,ex);}
            finally{entering=null;}
        }
        Result<Unit> Prompt(bool replace)=>ShowModePrompt(ui,IndexedDialog(plan,summary,replace),Act);
        if(command==SaveCommand.Continue)return Act("Continue");
        if(summary.Status==AdventureSaveStatus.Empty&&command==null)return Act("Start");
        return Prompt(command==SaveCommand.New||!summary.CanContinue);
    }
    Result<Unit> SelectionFailed(string id,Exception ex)
    {
        Diag.For(World.Log,"mode.save-unavailable")?.Write(("mode",id),("reason",ex.GetBaseException()));
        return AdventureModeService.No(CoreErrorCode.SourceUnavailable,"存档暂时无法访问，已保留原件。请检查目录权限后重试。");
    }
}
