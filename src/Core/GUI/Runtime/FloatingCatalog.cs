using System;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;

namespace Aura.Core.GUI;

internal sealed partial class GuiCatalog
{
    internal Route? Expanded {get;private set;}
    internal Route? Detail {get;private set;}
    internal Func<bool>? InputBusy;
    private OwnerRef? detailPlayer;
    private void FloatingChanged()=>Changed?.Invoke();
    private static bool ValidFloating(GuiEntry e)
    {
        if(e is GuiFloatingButtonSpec button)return Path(e.Icon)&&Enum.IsDefined(typeof(GuiDockEdge),button.Dock)&&
            (button.Host,button.Lifetime) is (ViewSurface.Lobby,ScopeKind.Lobby) or (ViewSurface.Map,ScopeKind.Adventure) or (ViewSurface.BattleHud,ScopeKind.Battle);
        if(e.Area==GuiArea.FloatingButton)return false;
        if(e is GuiMapEntry)return e.Icon.Length==0||Path(e.Icon);
        if(e is GuiMapTool)return Path(e.Toolbar)&&Path(e.Icon)&&(e.DetailView==null||Name(e.DetailView));
        return e.Area!=GuiArea.Toolbox||e.DetailView==null||Name(e.DetailView)&&Path(e.Icon)&&Path(e.Toolbar);
    }
    private static bool FloatingEqual(GuiEntry a,GuiEntry b)=>a.GetType()==b.GetType()&&a.State==b.State&&a.Icon==b.Icon&&a.DetailView==b.DetailView&&a.Toolbar==b.Toolbar&&
        (a as GuiMapTool)?.Browsing==(b as GuiMapTool)?.Browsing&&a.WideDetail==b.WideDetail&&(a as GuiFloatingButtonSpec)?.Host==(b as GuiFloatingButtonSpec)?.Host&&(a as GuiFloatingButtonSpec)?.Dock==(b as GuiFloatingButtonSpec)?.Dock&&
        (a as GuiFloatingButtonSpec)?.Movable==(b as GuiFloatingButtonSpec)?.Movable;
    internal bool HasFloatingHost(ViewSurface surface)=>items.Values.Any(i=>i.Owner.IsActive&&i.Entry is GuiFloatingButtonSpec b&&b.Host==surface);
    private void RetireFloating(Item item)
    {if(Expanded?.Item==item)CollapseFloating();else if(Detail?.Item==item)CloseFloatingDetail();}
    internal void ValidateFloating()
    {
        if(Expanded is {} open&&!Allowed(open)){CollapseFloating();return;}
        if(Detail is {} tool&&(!Allowed(tool)||!SamePlayer(tool)))CloseFloatingDetail();
    }
    internal void CloseFloatingDetail()
    {
        if(Detail==null)return;
        var old=Detail;Detail=null;detailPlayer=null;
        LeaveDetail(old);
        FloatingChanged();
    }
    private void LeaveDetail(Route old)
    {
        try{old.Entry.LeaveFloating?.Invoke();}
        catch(Exception e){Diag.For(log,"gui.entry.unavailable")?.Write(("provider",old.Item.Owner.Provider),("view",old.Entry.Id),("reason",e.GetBaseException()));}
    }
    internal void CollapseFloating()
    {if(Expanded==null)return;Expanded=null;CloseFloatingDetail();FloatingChanged();}
    private bool HasTools(Route launcher)=>Routes(GuiArea.Toolbox).Any(r=>r.Entry.Toolbar==launcher.Key&&
        (r.Entry.DetailView==null&&r.Entry is not GuiMapTool||r.Context.Scope.Equals(launcher.Context.Scope)));
    private Result<Unit> Expand(Route route,bool expanded)
    {
        var valid=CheckRoute(route);if(!valid.IsSuccess)return valid;
        if(expanded&&InputBusy?.Invoke()==true)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前输入。");
        if(expanded&&Expanded?.Item==route.Item&&Expanded.Context.Scope.Equals(route.Context.Scope))return Result<Unit>.Success(Unit.Value);
        if(!expanded){if(Expanded?.Item==route.Item)CollapseFloating();return Result<Unit>.Success(Unit.Value);}
        if(!HasTools(route))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"没有可用的工具。");
        if(Expanded!=null)
        {
            CollapseFloating();
            if(Expanded!=null||!CheckRoute(route).IsSuccess||!HasTools(route)||InputBusy?.Invoke()==true)
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前工具栏已经改变。");
        }
        Expanded=route;FloatingChanged();return Result<Unit>.Success(Unit.Value);
    }
    internal Result<Unit> ToggleButton(Route button)
    {
        if(Expanded?.Item==button.Item)return Expand(button,false);
        if(InputBusy?.Invoke()==true)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前输入。");
        var result=Invoke(button);return result.IsSuccess?Expand(button,true):result;
    }
    internal Result<Unit> ToggleTool(Route tool)
    {
        var launcher=Expanded;
        if(launcher==null||(tool.Entry.DetailView!=null||tool.Entry is GuiMapTool)&&!launcher.Context.Scope.Equals(tool.Context.Scope)||launcher.Key!=tool.Entry.Toolbar||
            !CheckRoute(launcher).IsSuccess||InputBusy?.Invoke()==true)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"工具栏已关闭或正在选择。");
        var valid=CheckRoute(tool);if(!valid.IsSuccess)return valid;
        bool same=Detail?.Item==tool.Item;CloseFloatingDetail();
        if(same)return Result<Unit>.Success(Unit.Value);
        if(Expanded!=launcher||Detail!=null)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前工具栏已经改变。");
        var result=Invoke(tool);
        if(result.IsSuccess&&tool.Entry.DetailView!=null)
        {
            if(Expanded!=launcher||Detail!=null||!CheckRoute(launcher).IsSuccess||!CheckRoute(tool).IsSuccess)
            {
                // The provider has opened its view but lost the slot before we could mount it.
                // A reentrant open of the same view now owns that state.
                if(Detail is not {} live||live.Item.Owner!=tool.Item.Owner||live.Entry.DetailView!=tool.Entry.DetailView||
                    !live.Context.Scope.Equals(tool.Context.Scope))LeaveDetail(tool);
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前工具栏已经改变。");
            }
            Detail=tool;detailPlayer=tool.Item.Owner.HasLocalPlayer?tool.Item.Owner.LocalPlayer:(OwnerRef?)null;FloatingChanged();
        }
        if(result.IsSuccess&&tool.Entry is GuiMapTool&&tool.Entry.DetailView==null&&Expanded==launcher)CollapseFloating();
        return result;
    }
    private bool SamePlayer(Route route)=>Nullable.Equals(detailPlayer,route.Item.Owner.HasLocalPlayer?route.Item.Owner.LocalPlayer:(OwnerRef?)null);
    internal bool CanSubmitDetail()=>Detail is {} tool&&Expanded is {} button&&SamePlayer(tool)&&CheckRoute(button).IsSuccess&&CheckRoute(tool).IsSuccess;
    internal bool CanMountDetail(ViewHost.View view,ScopeRef? scope)=>Detail is {} r&&Expanded is {} button&&button.Key==r.Entry.Toolbar&&
        button.Context.Scope.Equals(r.Context.Scope)&&SamePlayer(r)&&r.Entry.DetailView==view.Id.LocalId&&
        view.Id.Provider.Equals(r.Item.Owner.Provider)&&view.Owners.OrderBy(p=>p.Key.Module.Value,StringComparer.Ordinal).First().Key==r.Item.Owner&&
        (!scope.HasValue||scope.Equals(r.Context.Scope));
    private sealed partial class Api
    {
        public Result<Unit> SetExpanded(GuiRegistration button,ScopeRef room,bool expanded)
        {
            var route=host.Routes(GuiArea.FloatingButton).FirstOrDefault(r=>r.Item.Handle==button&&r.Item.Owner==owner&&r.Context.Scope.Equals(room));
            return route!=null?host.Expand(route,expanded):Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原悬浮按钮已失效。");
        }
        public Result<Unit> CloseDetail(GuiRegistration tool,ScopeRef room)
        {
            var check=owner.CheckWrite(room);if(!check.IsSuccess)return check;
            if(host.Detail is not {} route||route.Item.Handle!=tool||route.Item.Owner!=owner||!route.Context.Scope.Equals(room))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前工具小窗已经改变。");
            host.CloseFloatingDetail();return Result<Unit>.Success(Unit.Value);
        }
    }
}
