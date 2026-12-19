using System;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;

namespace Aura.Core.GUI;

/// <summary>One settings tab and one toolbox per host. A page holds routes, never business state.</summary>
internal sealed class GuiNavigation
{
    private readonly GuiCatalog catalog;
    private readonly ScopeCatalog scopes;
    private readonly SessionAccess host;
    internal GuiRegistration LobbyToolbox {get;}
    private GuiCatalog.Item? sessionHome;
    private bool nativeSelected;
    private GuiCatalog.Route? DirectoryHome=>catalog.Routes(GuiArea.SettingsHome).FirstOrDefault(r=>r.Entry.LeaveSettings!=null);
    internal string Title=>TitleIn(null);
    internal string TitleIn(string? language)
    {
        var directory=DirectoryHome;
        if(language!=null&&directory?.Entry.LocalizedTitle is {} title)return title.Resolve(language);
        return directory?.Entry.Title??"";
    }
    internal bool Available=>DirectoryHome!=null;

    internal GuiNavigation(ViewHost viewHost,ScopeCatalog scopes,SessionAccess host,IChoiceApi choices)
    {
        catalog=viewHost.Gui;var views=viewHost.Bind(host);this.scopes=scopes;this.host=host;
        catalog.InputBusy=()=>choices.HasPendingInput;
        var button=((IGuiSource)views).Gui.Register(new GuiFloatingButtonSpec("Toolbox","工具箱","toolbox"),_=>Result<Unit>.Success(Unit.Value));
        if(!button.IsSuccess)throw new InvalidOperationException(button.Error.Message);
        LobbyToolbox=button.Value;
        var map=((IGuiSource)views).Gui.Register(new GuiFloatingButtonSpec("MapToolbox","工具箱","toolbox",
            host:ViewSurface.Map,lifetime:ScopeKind.Adventure),_=>Result<Unit>.Success(Unit.Value));
        if(!map.IsSuccess)throw new InvalidOperationException(map.Error.Message);
        var fight=((IGuiSource)views).Gui.Register(new GuiFloatingButtonSpec("BattleToolbox","工具箱","toolbox",
            host:ViewSurface.BattleHud,lifetime:ScopeKind.Battle),_=>Result<Unit>.Success(Unit.Value));
        if(!fight.IsSuccess)throw new InvalidOperationException(fight.Error.Message);
        catalog.Changed+=Changed;
        scopes.Changed+=ScopeChanged;
        host.OnClose(()=>{catalog.Changed-=Changed;scopes.Changed-=ScopeChanged;});
    }
    private void Changed()
    {
        if(nativeSelected&&sessionHome!=DirectoryHome?.Item)LeaveSettings(true);
    }
    private void ScopeChanged(ScopeChange change)
    {
        if(change.Scope.Kind is not (ScopeKind.Battle or ScopeKind.Adventure or ScopeKind.Lobby))return;
        catalog.CheckOpenTool();
        catalog.ValidateFloating();Changed();
    }
    internal Result<Unit> Settings()
    {
        var route=DirectoryHome;
        if(nativeSelected&&route!=null&&route.Item==catalog.SettingsOwner)return Result<Unit>.Success(Unit.Value);
        if(nativeSelected)LeaveSettings(false);
        if(route==null)return Result<Unit>.Failure(CoreErrorCode.CapabilityUnavailable,"尚未安装设置管理器。");
        nativeSelected=true;
        if(sessionHome!=null&&sessionHome!=route.Item)catalog.NotifyLeave(sessionHome,true);
        sessionHome=route.Item;catalog.SettingsOwner=sessionHome;
        var result=catalog.Invoke(route);
        if(!result.IsSuccess)LeaveSettings(false);
        return result;
    }
    internal void LeaveSettings(bool end)
    {
        if(!nativeSelected&&!end)return;
        nativeSelected=false;
        catalog.LeaveTool(end);catalog.SettingsOwner=null;
        if(sessionHome!=null)catalog.NotifyLeave(sessionHome,end);
        if(end)sessionHome=null;
    }
    internal void HideSettings()=>LeaveSettings(true);
    internal void RebindSelected()
    {
        if(nativeSelected&&DirectoryHome?.Item!=catalog.SettingsOwner)Settings();
    }
    internal bool CanMount(ViewHost.View view,ScopeRef? scope=null)
    {
        var surface=view.Definition.Mount.Surface;
        if(surface==ViewSurface.FloatingDetail)return catalog.CanMountDetail(view,scope);
        if(surface is not (ViewSurface.SettingsPage or ViewSurface.SettingsDetail))return true;
        if(!nativeSelected)return false;
        var item=surface==ViewSurface.SettingsPage?catalog.SettingsOwner:catalog.InlineTool;
        if(item==null)return false;
        return view.Id.Provider.Equals(item.Owner.Provider)&&view.Id.LocalId==item.Entry!.SettingsView&&
            view.Owners.OrderBy(p=>p.Key.Module.Value,StringComparer.Ordinal).First().Key==item.Owner&&
            (!scope.HasValue||surface!=ViewSurface.SettingsDetail||scope.Equals(catalog.InlineScope));
    }
}
