using System;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.GUI;

internal sealed partial class GuiCatalog
{
    internal Route? Expanded {get;private set;}
    internal Route? Detail {get;private set;}
    internal Func<bool>? InputBusy;
    internal Func<Route,Route?,bool>? ToolbarInteractive;
    internal Func<Route,ViewHost.View?> FindDetail=null!;
    private OwnerRef? detailPlayer;
    private void FloatingChanged()=>Changed?.Invoke();
    private static bool ValidFloating(GuiEntry e)
    {
        if(e is GuiFloatingButtonSpec button)return Path(e.Icon)&&Enum.IsDefined(typeof(GuiDockEdge),button.Dock)&&
            (button.IsToolbox||(button.Host,button.Lifetime) is (ViewSurface.Lobby,ScopeKind.Lobby) or (ViewSurface.Map,ScopeKind.Adventure) or (ViewSurface.BattleHud,ScopeKind.Battle));
        if(e.Area==GuiArea.FloatingButton)return false;
        if(e is GuiMapEntry)return e.Icon.Length==0||Path(e.Icon);
        if(e is GuiAdventureReader)return Name(e.DetailView)&&Path(e.Icon)&&e.Toolbar==GuiEntry.DefaultToolbar;
        if(e is GuiMapTool)return Path(e.Toolbar)&&Path(e.Icon)&&(e.DetailView==null||Name(e.DetailView));
        return e.Area!=GuiArea.Toolbox||e.DetailView==null||Name(e.DetailView)&&Path(e.Icon)&&Path(e.Toolbar);
    }
    private static bool FloatingEqual(GuiEntry a,GuiEntry b)=>a.GetType()==b.GetType()&&a.State==b.State&&a.Icon==b.Icon&&a.DetailView==b.DetailView&&a.Toolbar==b.Toolbar&&
        (a as GuiMapTool)?.Browsing==(b as GuiMapTool)?.Browsing&&a.WideDetail==b.WideDetail&&(a as GuiFloatingButtonSpec)?.Host==(b as GuiFloatingButtonSpec)?.Host&&(a as GuiFloatingButtonSpec)?.Dock==(b as GuiFloatingButtonSpec)?.Dock&&
        (a as GuiFloatingButtonSpec)?.Movable==(b as GuiFloatingButtonSpec)?.Movable;
    internal bool HasFloatingHost(ViewSurface surface)=>items.Values.Any(i=>i.Owner.IsActive&&
        i.Entry is GuiFloatingButtonSpec b&&(b.IsToolbox?toolboxEligible&&(Toolbox?.Host==surface||
            Toolbox==null&&surface==ViewSurface.Lobby&&scopes.HasKind(ScopeKind.Lobby)):b.Host==surface));
    private void RetireFloating(Item item)
    {
        if(resumeReader?.Reader==item)resumeReader=null;
        if(Expanded?.Item==item)CollapseFloating();else if(Detail?.Item==item)CloseFloatingDetail();
    }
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
        try
        {
            using var guard=old.Entry is GuiAdventureReader?ExecutionGuard.Restrict(old.Item.Owner):null;
            old.Entry.LeaveFloating?.Invoke();
        }
        catch(Exception e){Diag.For(log,"gui.entry.unavailable")?.Write(("provider",old.Item.Owner.Provider),("view",old.Entry.Id),("reason",e.GetBaseException()));}
    }
    internal void CollapseFloating()
    {resumeReader=null;if(Expanded==null)return;Expanded=null;CloseFloatingDetail();FloatingChanged();}
    private static bool MatchesDetail(Route tool,ViewHost.View view)=>view.ActiveOwner==tool.Item.Owner&&
        view.Id.LocalId==tool.Entry.DetailView&&view.Definition.Mount.Surface==ViewSurface.FloatingDetail&&
        view.Definition.Lifetime==(tool.Entry is GuiAdventureReader?ScopeKind.Runtime:tool.Context.Scope.Kind);
    private bool DetailAvailable(Route tool)=>tool.Entry.DetailView==null||FindDetail(tool) is {} view&&MatchesDetail(tool,view);
    internal bool Offers(Route launcher,Route tool)=>tool.Entry.Toolbar==launcher.Key&&
        (tool.Entry.DetailView==null&&tool.Entry is not GuiMapTool||tool.Context.Scope.Equals(launcher.Context.Scope))&&
        DetailAvailable(tool);
    private bool HasTools(Route launcher)=>Routes(GuiArea.Toolbox).Any(r=>Offers(launcher,r)&&CanUseLauncher(launcher,r));
    // A parent adventure or lobby may be live behind the currently interactive surface.
    private bool CanUseLauncher(Route button,Route? tool=null)
    {
        if(InputBusy?.Invoke()==true)return false;
        if(button.Stage==null&&(button.Host!=ViewSurface.BattleHud&&scopes.HasKind(ScopeKind.Battle)||
            button.Host==ViewSurface.Lobby&&scopes.HasKind(ScopeKind.Adventure)))return false;
        return ToolbarInteractive?.Invoke(button,tool)!=false;
    }
    private bool CanSwitch(Route launcher,Route tool)=>Expanded==launcher&&Detail==null&&
        CheckRoute(launcher).IsSuccess&&CheckRoute(tool).IsSuccess&&CanUseLauncher(launcher,tool)&&
        DetailAvailable(tool);
    private Result<Unit> Expand(Route route,bool expanded)
    {
        var valid=CheckRoute(route);if(!valid.IsSuccess)return valid;
        if(expanded&&!CanUseLauncher(route))return Result<Unit>.Failure(CoreErrorCode.Conflict,"当前页面无法操作该工具栏。");
        if(expanded&&Expanded?.Item==route.Item&&Expanded.Context.Scope.Equals(route.Context.Scope))return Result<Unit>.Success(Unit.Value);
        if(!expanded){if(Expanded?.Item==route.Item)CollapseFloating();return Result<Unit>.Success(Unit.Value);}
        if(!HasTools(route))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"没有可用的工具。");
        if(Expanded!=null)
        {
            CollapseFloating();
            if(Expanded!=null||!CheckRoute(route).IsSuccess||!HasTools(route)||!CanUseLauncher(route))
                return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前工具栏已经改变。");
        }
        Expanded=route;FloatingChanged();return Result<Unit>.Success(Unit.Value);
    }
    internal Result<Unit> ToggleButton(Route button)
    {
        if(button.Stage!=null&&button.Stage!=Toolbox)return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"工具箱所在阶段已改变。");
        if(Expanded?.Item==button.Item)return Expand(button,false);
        if(!CanUseLauncher(button))return Result<Unit>.Failure(CoreErrorCode.Conflict,"当前页面无法操作该工具栏。");
        var result=Invoke(button);return result.IsSuccess?Expand(button,true):result;
    }
    internal Result<Unit> ToggleTool(Route tool)
    {
        var launcher=Expanded;
        if(launcher==null||!Offers(launcher,tool)||
            !CheckRoute(launcher).IsSuccess||!CanUseLauncher(launcher,tool))return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"工具栏已关闭或正在选择。");
        var valid=CheckRoute(tool);if(!valid.IsSuccess)return valid;
        resumeReader=null;
        bool same=Detail?.Item==tool.Item;CloseFloatingDetail();
        if(same)return Result<Unit>.Success(Unit.Value);
        // Leaving a detail can synchronously open a mandatory choice, change the page or replace the view.
        if(!CanSwitch(launcher,tool))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"当前工具栏已经改变。");
        var result=Invoke(tool);
        if(result.IsSuccess&&tool.Entry.DetailView!=null)
        {
            if(!CanSwitch(launcher,tool))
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
    internal bool HasValidDetail()=>Detail is {} tool&&Expanded is {} button&&SamePlayer(tool)&&
        CheckRoute(button).IsSuccess&&CheckRoute(tool).IsSuccess;
    internal bool CanSubmitDetail()=>InputBusy?.Invoke()!=true&&HasValidDetail();
    internal void DetailBindingChanged(ViewHost.View view)
    {
        if(Detail is {} tool&&view.Id.Provider.Equals(tool.Item.Owner.Provider)&&view.Id.LocalId==tool.Entry.DetailView&&
            !MatchesDetail(tool,view))
            CloseFloatingDetail();
    }
    internal bool CanMountDetail(ViewHost.View view,ScopeRef? scope)=>Detail is {} r&&Expanded is {} button&&button.Key==r.Entry.Toolbar&&
        (button.Stage==null||button.Stage==Toolbox&&r.Stage==Toolbox)&&
        button.Context.Scope.Equals(r.Context.Scope)&&SamePlayer(r)&&MatchesDetail(r,view)&&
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
