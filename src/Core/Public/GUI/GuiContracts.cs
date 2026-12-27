using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.GUI;

/// <summary>Core resolves the native host, active scope, placement and input. No Unity references leave Core.</summary>
public enum GuiArea { SettingsHome, Settings, Toolbox, ArchiveManagement, MapTopBar, Library, MainMenu, FloatingButton, MapAction }
public enum ComponentVisibility { Module, Provider, Public }
public enum GuiWindowKind { Page, Floating, Modal, Hud, Inspector, Native, MapWindow }

public class GuiEntry
{
    public string Id { get; }
    public string Title { get; }
    public GuiText? LocalizedTitle {get;private set;}
    public GuiEntry WithLocalizedTitle(GuiText title)
    {var copy=(GuiEntry)MemberwiseClone();copy.LocalizedTitle=title;return copy;}
    public bool WideDetail {get;private set;}
    public GuiEntry WithWideDetail()
    {var copy=(GuiEntry)MemberwiseClone();copy.WideDetail=true;return copy;}
    public GuiArea Area { get; }
    public ScopeKind Lifetime { get; }
    public int Order { get; }
    public string Group { get; }
    public string Icon { get; protected set; }="";
    public const string DefaultToolbar="Core/Toolbox";
    public string Toolbar { get; protected set; }=DefaultToolbar;
    public string? DetailView { get; protected set; }
    internal Action? LeaveFloating { get; private set; }
    public GuiEntry(string id,string title,int order,string icon,string detailView,Action close,string toolbar=DefaultToolbar,ScopeKind lifetime=ScopeKind.Lobby)
        :this(id,title,GuiArea.Toolbox,lifetime,order)
    {Icon=icon;DetailView=detailView;Toolbar=toolbar;LeaveFloating=close??throw new ArgumentNullException(nameof(close));}
    /// <summary>Shown on hover and selection. Re-evaluated at activation. A disabled entry cannot submit.</summary>
    public Func<GuiContext,GuiEntryState>? State {get;protected set;}
    public ViewTheme? Theme { get; }
    /// <summary>For a settings home or tool. False leaves the page, true ends the settings window session.</summary>
    public Action<bool>? LeaveSettings { get; }
    public bool InlineDetail { get; }
    public string? SettingsView { get; }
    public GuiEntry(string id,string title,GuiArea area,Action<bool> leaveSettings,bool inlineDetail=false,
        ScopeKind lifetime=ScopeKind.Runtime,int order=100,string group="",string? settingsView=null)
        :this(id,title,area,lifetime,order,group)
    {LeaveSettings=leaveSettings??throw new ArgumentNullException(nameof(leaveSettings));InlineDetail=inlineDetail;SettingsView=settingsView;}
    public GuiEntry(string id,string title,GuiArea area,ScopeKind lifetime=ScopeKind.Runtime,
        int order=100,string group="",ViewTheme? theme=null)
    { Id=id;Title=title;Area=area;Lifetime=lifetime;Order=order;Group=group;Theme=theme; }
}

/// <summary>The original scope and selection are rechecked on click. Selection is an identifier, never a capability.</summary>
public sealed class GuiContext
{
    public ScopeRef Scope { get; }
    public string Selected { get; }
    public string Source { get; }
    internal GuiContext(ScopeRef scope,string selected,string source)
    {Scope=scope;Selected=selected;Source=source;}
}

/// <summary>A passive prefab from the publisher's manifest. Slots are named descendant TMP text paths.</summary>
public sealed class GuiComponentSpec
{
    public string Id { get; }
    public Version Version { get; }
    public ComponentVisibility Visibility { get; }
    public string Bundle { get; }
    public string Prefab { get; }
    public IReadOnlyList<string> Slots { get; }
    public GuiComponentSpec(string id,Version version,ComponentVisibility visibility,string bundle,string prefab,params string[] slots)
    {Id=id;Version=version;Visibility=visibility;Bundle=bundle;Prefab=prefab;Slots=Array.AsReadOnly(slots.ToArray());}
}

public sealed class GuiRegistration
{
    public string Provider { get; }
    public string Id { get; }
    public long Revision { get; }
    internal GuiRegistration(string provider,string id,long revision){Provider=provider;Id=id;Revision=revision;}
}

/// <summary>A resolved immutable reference. The renderer revalidates the consumer, provider and instance before use.</summary>
public sealed class GuiTemplate
{
    public GuiRegistration Registration { get; }
    public GuiComponentSpec Spec { get; }
    internal object Consumer { get; }
    internal GuiTemplate(GuiRegistration registration,GuiComponentSpec spec,object consumer)
    {Registration=registration;Spec=spec;Consumer=consumer;}
    public ViewComponent Bind(string key,string fallback,params string[] values) => new ViewComponent(key,this,fallback,values);
}

/// <summary>Session-owned registrations. Same identity and declaration reuse a handle. Changes need the current handle.</summary>
public interface IGuiSource { IGuiApi Gui { get; } }

/// <summary>A snapshot of a settings route. Opening rechecks its registration, scope, visibility and the current home.</summary>
public sealed class GuiSettingsTool
{
    public string Key { get; }
    public string Title { get; }
    public string Group { get; }
    public string Unavailable { get; }
    public bool Inline { get; }
    internal object? Binding { get; }
    internal GuiSettingsTool(string key,GuiEntry entry,object? binding,string reason)
    {Key=key;Title=entry.Title;Group=entry.Group;Inline=entry.InlineDetail;Binding=binding;Unavailable=reason;}
}

/// <summary>Available on the session GUI service. A settings home owns navigation during its visible session.</summary>
public interface IGuiSettingsDirectory
{
    IReadOnlyList<GuiSettingsTool> SettingsTools();
    Result<Unit> OpenTool(GuiSettingsTool tool);
    void ReturnFromTool();
    string? CurrentTool { get; }
    IDisposable ObserveTools(Action changed);
}

public interface IGuiApi
{
    Result<GuiRegistration> Register(GuiEntry entry,Func<GuiContext,Result<Unit>> open,Func<GuiContext,bool>? visible=null);
    Result<GuiRegistration> Update(GuiRegistration current,GuiEntry entry,Func<GuiContext,Result<Unit>> open,Func<GuiContext,bool>? visible=null);
    Result<GuiRegistration> Publish(GuiComponentSpec component);
    Result<GuiRegistration> Update(GuiRegistration current,GuiComponentSpec component);
    Result<GuiTemplate> Resolve(string provider,string id,Version minimum);
    Result<Unit> Unregister(GuiRegistration handle);
    Result<Unit> Invalidate(GuiRegistration handle);
}
