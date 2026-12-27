using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.GUI;

internal sealed partial class GuiCatalog
{
    internal sealed class Item
    {
        internal (ScopeRef Scope,bool Right,float Height)? Dock;
        internal readonly SessionAccess Owner;
        internal readonly GuiRegistration Handle;
        internal readonly GuiEntry? Entry;
        internal readonly GuiComponentSpec? Spec;
        internal readonly Func<GuiContext,Result<Unit>>? Open;
        internal readonly Func<GuiContext,bool>? Visible;
        internal Item(SessionAccess owner,GuiRegistration handle,GuiEntry? entry,GuiComponentSpec? spec,
            Func<GuiContext,Result<Unit>>? open,Func<GuiContext,bool>? visible)
        {Owner=owner;Handle=handle;Entry=entry;Spec=spec;Open=open;Visible=visible;}
    }
    internal sealed class Route
    {
        internal readonly Item Item;
        internal readonly GuiContext Context;
        internal readonly ToolboxStage? Stage;
        internal ViewSurface Host=>Stage?.Host??((GuiFloatingButtonSpec)Entry).Host;
        internal bool Browsing=>Entry is GuiAdventureReader or GuiMapTool {Browsing:true};
        internal GuiEntry Entry=>Item.Entry!;
        internal string Key=>Item.Handle.Provider+"/"+Item.Handle.Id;
        internal Route(Item item,GuiContext context,ToolboxStage? stage=null){Item=item;Context=context;Stage=stage;}
    }
    private readonly Dictionary<(string Provider,bool Template,string Id),Item> items=new();
    private readonly HashSet<SessionAccess> bound=new();
    private readonly ScopeCatalog scopes;
    private readonly Action<string> log;
    internal Item? SettingsOwner;
    private Route? openedTool;
    private OwnerRef? toolPlayer;
    internal Item? InlineTool=>openedTool?.Entry.InlineDetail==true?openedTool.Item:null;
    internal ScopeRef? InlineScope=>InlineTool!=null?openedTool!.Context.Scope:null;
    internal void CheckOpenTool()
    {
        if(openedTool is {} r && (!scopes.IsLive(r.Context.Scope)||!Nullable.Equals(toolPlayer,
            r.Item.Owner.HasLocalPlayer?r.Item.Owner.LocalPlayer:(OwnerRef?)null)||!Allowed(r)))LeaveTool(false);
    }
    private event Action? ToolsChanged;
    internal long Revision {get; private set;}
    internal event Action? Changed;
    internal event Action<string,string>? TemplateChanged;
    private HashSet<(string Provider,string Id)>? dependencies;

    // Remember unsuccessful lookups as well. A late publisher can replace an already visible text fallback.
    internal ViewComponent Render(Func<ViewContext,ViewComponent> render,ViewContext context,
        out HashSet<(string Provider,string Id)>? used)
    {
        var previous=dependencies;
        bool nested=rendering;
        rendering=true;dependencies=null;
        try{return render(context);}
        finally{used=dependencies;dependencies=previous;rendering=nested;}
    }
    private bool rendering;
    internal GuiCatalog(ScopeCatalog scopes,Action<string> log){this.scopes=scopes;this.log=log;}
    internal IGuiApi Bind(SessionAccess owner)=>new Api(this,owner);
    internal void Close(){CollapseFloating();LeaveTool(true);SettingsOwner=null;items.Clear();bound.Clear();Changed=null;TemplateChanged=null;ToolsChanged=null;}
    private void Change(){Revision++;NotifyChange();}
    private void NotifyChange(){Changed?.Invoke();ToolsChanged?.Invoke();}
    internal void LeaveTool(bool end)
    {
        var tool=openedTool;
        if(tool==null)return;
        openedTool=null;
        NotifyLeave(tool.Item,end);
        ToolsChanged?.Invoke();
    }
    internal void NotifyLeave(Item item,bool end)
    {
        try{item.Entry?.LeaveSettings?.Invoke(end);}
        catch(Exception ex){Diag.For(log,"gui.entry.unavailable")?.Write(("provider",item.Owner.Provider),("view",item.Handle.Id),("reason",ex.GetBaseException()));}
    }
    private void Release(SessionAccess owner)
    {
        if(resumeReader?.Reader.Owner==owner)resumeReader=null;
        if(Expanded?.Item.Owner==owner)CollapseFloating();else if(Detail?.Item.Owner==owner)CloseFloatingDetail();
        if(openedTool?.Item.Owner==owner)LeaveTool(true);
        bound.Remove(owner);
        var removed=items.Where(p=>p.Value.Owner==owner).Select(p=>p.Key).ToArray();
        foreach(var key in removed)items.Remove(key);
        if(removed.Length>0)Change();
        foreach(var key in removed)if(key.Template)TemplateChanged?.Invoke(key.Provider,key.Id);
    }
    internal bool Valid(SessionAccess reader,GuiTemplate template)=>reader==template.Consumer &&
        items.TryGetValue((template.Registration.Provider,true,template.Registration.Id),out var i) &&
        i.Handle==template.Registration && i.Owner.IsActive && reader.IsActive;
    internal bool Has(GuiArea area,string? provider=null)=>items.Values.Any(i=>i.Owner.IsActive &&
        i.Entry?.Area==area && (provider==null||i.Handle.Provider==provider));
    internal IReadOnlyList<Route> Routes(GuiArea area,string source="",string selected="")
    {
        var result=new List<Route>();
        foreach(var item in items.Values)
        {
            var e=item.Entry;
            if(e==null || e.Area!=area || area==GuiArea.ArchiveManagement && e.Group!=source)continue;
            bool shared=e is GuiFloatingButtonSpec {IsToolbox:true}||e.Area==GuiArea.Toolbox&&e.Toolbar==GuiEntry.DefaultToolbar;
            var stage=shared?Toolbox:null;
            ScopeRef target;
            if(shared)
            {
                if(stage==null)continue;
                bool runtimeAction=e.Area==GuiArea.Toolbox&&e.Lifetime==ScopeKind.Runtime&&e.DetailView==null;
                if(!runtimeAction&&e is not (GuiFloatingButtonSpec or GuiAdventureReader)&&e.Lifetime!=stage.Scope.Kind)continue;
                target=runtimeAction?scopes.Root:stage.Scope;
            }
            else
            {
                var candidates=scopes.OfKind(e.Lifetime).Where(s=>s.Owner.Equals(OwnerRef.System)).Take(2).ToArray();
                if(candidates.Length!=1)continue;
                target=candidates[0];
            }
            var route=new Route(item,new GuiContext(target,selected,source),stage);
            if(Allowed(route))result.Add(route);
        }
        return result.OrderBy(r=>r.Entry.Order).ThenBy(r=>r.Key,StringComparer.Ordinal).ToArray();
    }
    private bool Allowed(Route route)
    {
        var i=route.Item;
        if(route.Stage!=null&&route.Stage!=Toolbox||!i.Owner.CheckRead(route.Context.Scope).IsSuccess)return false;
        try
        {
            using var guard=ExecutionGuard.Restrict(i.Owner);
            return i.Visible?.Invoke(route.Context)??true;
        }
        catch(Exception ex)
        {
            Diag.For(log,"gui.entry.unavailable")?.Write(("provider",i.Owner.Provider),("view",i.Handle.Id),("reason",ex.GetBaseException()));
            return false;
        }
    }
    internal GuiEntryState State(Route route)
    {
        if(route.Entry.State==null)return DefaultState;
        try
        {
            using var guard=ExecutionGuard.Restrict(route.Item.Owner);
            return route.Entry.State(route.Context)??DefaultState;
        }
        catch(Exception ex)
        {
            Diag.For(log,"gui.entry.unavailable")?.Write(("provider",route.Item.Owner.Provider),("view",route.Entry.Id),("reason",ex.GetBaseException()));
            return new GuiEntryState(disabledReason:"当前入口状态不可用。");
        }
    }
    private static readonly GuiEntryState DefaultState=new();
    private Result<Unit> CheckRoute(Route route)
    {
        var item=route.Item;
        if(!items.TryGetValue((item.Handle.Provider,false,item.Handle.Id),out var current)||current!=item)
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"入口已更新。");
        var check=item.Owner.CheckWrite(route.Context.Scope);
        if(!check.IsSuccess)return check;
        if(route.Stage!=null&&!ToolboxMode()||!Allowed(route))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"当前无法使用此入口。");
        var state=State(route);
        if(!state.Enabled)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,state.DisabledReason);
        return Result<Unit>.Success(Unit.Value);
    }
    internal Result<Unit> Invoke(Route route)
    {
        var check=CheckRoute(route);if(!check.IsSuccess)return check;
        var item=route.Item;
        using var trace=Diag.Owner(log)?.Correlate(Guid.NewGuid().ToString("N"));
        try
        {
            using var guard=item.Entry is GuiAdventureReader?ExecutionGuard.Restrict(item.Owner):null;
            var result=item.Open!(route.Context);
            Diag.For(log,"gui.entry.open")?.Write(("provider",item.Owner.Provider),("view",item.Handle.Id),
                ("scope",route.Context.Scope.InstanceId),("revision",item.Handle.Revision),("result",result.IsSuccess));
            return result;
        }
        catch(Exception ex)
        {
            Diag.For(log,"gui.entry.unavailable")?.Write(("provider",item.Owner.Provider),("view",item.Handle.Id),("reason",ex.GetBaseException()));
            return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"界面暂时无法打开。");
        }
    }
    private static bool Name(string? value)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=128&&
        value.All(c=>c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_' or '-' or '.')&&!value.Contains("..");
    private static bool Path(string? value)=>value!=null&&value.Split('/').All(Name);
    private sealed partial class Api : IGuiApi,IGuiSettingsDirectory,IGuiFloatingApi
    {
        private readonly GuiCatalog host;
        private readonly SessionAccess owner;
        internal Api(GuiCatalog host,SessionAccess owner){this.host=host;this.owner=owner;}
        public IReadOnlyList<GuiSettingsTool> SettingsTools()
        {
            if(host.SettingsOwner?.Owner!=owner||!owner.CheckRead(owner.Runtime).IsSuccess)return Array.Empty<GuiSettingsTool>();
            var allowed=host.Routes(GuiArea.Settings).Concat(host.Routes(GuiArea.SettingsHome)).ToDictionary(r=>r.Key,StringComparer.Ordinal);
            var result=new List<GuiSettingsTool>();
            foreach(var item in host.items.Values.Where(i=>(i.Entry?.Area==GuiArea.Settings||i.Entry?.Area==GuiArea.SettingsHome&&i.Entry.LeaveSettings==null)&&i.Owner.IsActive)
                .OrderBy(i=>i.Entry!.Order).ThenBy(i=>i.Handle.Provider,StringComparer.Ordinal).ThenBy(i=>i.Handle.Id,StringComparer.Ordinal))
            {
                var entry=item.Entry!;
                string key=item.Handle.Provider+"/"+entry.Id;
                if(allowed.TryGetValue(key,out var route))result.Add(new GuiSettingsTool(key,entry,route,""));
                else if(!host.scopes.OfKind(entry.Lifetime).Any(s=>s.Owner.Equals(OwnerRef.System)))
                    result.Add(new GuiSettingsTool(key,entry,null,entry.Lifetime switch{ScopeKind.Battle=>"进入战斗后可用",ScopeKind.Lobby=>"进入备战后可用",_=>"进入冒险后可用"}));
            }
            return result.AsReadOnly();
        }
        public string? CurrentTool=>host.SettingsOwner?.Owner==owner?host.openedTool?.Key:null;
        public Result<Unit> OpenTool(GuiSettingsTool tool)
        {
            if(host.SettingsOwner?.Owner!=owner||tool?.Binding is not Route route)
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"当前设置入口不可用。");
            var check=owner.CheckWrite(route.Context.Scope);if(!check.IsSuccess)return check;
            check=host.CheckRoute(route);if(!check.IsSuccess)return check;
            host.LeaveTool(false);
            var result=host.Invoke(route);
            if(result.IsSuccess&&host.SettingsOwner?.Owner==owner&&host.scopes.IsLive(route.Context.Scope))
            {host.toolPlayer=route.Item.Owner.HasLocalPlayer?route.Item.Owner.LocalPlayer:(OwnerRef?)null;host.openedTool=route;host.ToolsChanged?.Invoke();}
            return result;
        }
        public void ReturnFromTool()
        {
            if(owner.CheckControl().IsSuccess&&(host.SettingsOwner?.Owner==owner||host.openedTool?.Item.Owner==owner))host.LeaveTool(false);
        }
        public IDisposable ObserveTools(Action changed)
        {
            if(changed==null)throw new ArgumentNullException(nameof(changed));
            var permitted=owner.CheckRead(owner.Runtime);if(!permitted.IsSuccess)throw new InvalidOperationException(permitted.Error.Message);
            void Notify()
            {
                if(!owner.CheckRead(owner.Runtime).IsSuccess)return;
                try{using var guard=ExecutionGuard.Restrict(owner);changed();}
                catch(Exception ex){Diag.For(host.log,"gui.entry.unavailable")?.Write(("provider",owner.Provider),("reason",ex.GetBaseException()));}
            }
            var subscription=new ToolSubscription(host,Notify);
            owner.OnClose(subscription.Dispose);
            return subscription;
        }
        private sealed class ToolSubscription : IDisposable
        {
            private readonly GuiCatalog catalog;
            private Action? changed;
            internal ToolSubscription(GuiCatalog catalog,Action changed)
            {this.catalog=catalog;this.changed=changed;catalog.ToolsChanged+=changed;}
            public void Dispose(){if(changed!=null)catalog.ToolsChanged-=changed;changed=null;}
        }
        public Result<GuiRegistration> Register(GuiEntry entry,Func<GuiContext,Result<Unit>> open,Func<GuiContext,bool>? visible=null)
            =>Store(null,entry,null,open,visible);
        public Result<GuiRegistration> Publish(GuiComponentSpec component)=>Store(null,null,component,null,null);
        public Result<GuiRegistration> Update(GuiRegistration current,GuiEntry entry,Func<GuiContext,Result<Unit>> open,Func<GuiContext,bool>? visible=null)
            =>current==null?Bad():Store(current,entry,null,open,visible);
        public Result<GuiRegistration> Update(GuiRegistration current,GuiComponentSpec component)=>current==null?Bad():Store(current,null,component,null,null);
        private static Result<GuiRegistration> Bad()=>Result<GuiRegistration>.Failure(CoreErrorCode.InvalidInput,"无效的 GUI 声明。");
        private Result<GuiRegistration> Store(GuiRegistration? expected,GuiEntry? e,GuiComponentSpec? s,
            Func<GuiContext,Result<Unit>>? open,Func<GuiContext,bool>? visible)
        {
            var check=owner.CheckControl();if(!check.IsSuccess)return Result<GuiRegistration>.Failure(check.Error);
            if(e==null && s==null)return Bad();
            if(e!=null&&!ValidFloating(e))return Bad();
            if(e!=null && (!Name(e.Id)||string.IsNullOrWhiteSpace(e.Title)||open==null||e.Group==null||
                (e.InlineDetail||e.Area==GuiArea.SettingsHome&&e.LeaveSettings!=null)&&!Name(e.SettingsView)||
                !Enum.IsDefined(typeof(GuiArea),e.Area)||e.Lifetime is not (ScopeKind.Runtime or ScopeKind.Lobby or ScopeKind.Adventure or ScopeKind.Battle)||
                e.Area==GuiArea.ArchiveManagement&&!Path(e.Group)))return Bad();
            if(s!=null && (!Name(s.Id)||s.Version==null||!Enum.IsDefined(typeof(ComponentVisibility),s.Visibility)||
                !Name(s.Bundle)||!s.Bundle.EndsWith(".bundle",StringComparison.Ordinal)||!Path(s.Prefab)||
                !s.Prefab.StartsWith("Assets/",StringComparison.Ordinal)||!s.Prefab.EndsWith(".prefab",StringComparison.Ordinal)||
                s.Slots.Count==0||s.Slots.Any(k=>!Path(k))||s.Slots.Distinct(StringComparer.Ordinal).Count()!=s.Slots.Count))return Bad();
            string id=e?.Id??s!.Id;
            var key=(owner.Provider.Value,s!=null,id);
            host.items.TryGetValue(key,out var old);
            if(expected!=null && (old==null||old.Handle!=expected||old.Owner!=owner))
                return Result<GuiRegistration>.Failure(CoreErrorCode.StaleRevision,"GUI 声明已失效或属于其他模块。");
            if(old!=null&&expected==null)
            {
                bool same=s!=null ? old.Spec!.Version==s.Version&&old.Spec.Visibility==s.Visibility&&old.Spec.Bundle==s.Bundle&&
                    old.Spec.Prefab==s.Prefab&&old.Spec.Slots.SequenceEqual(s.Slots):
                    FloatingEqual(old.Entry!,e!)&&
                    (e is not (GuiMapEntry or GuiMapTool or GuiAdventureReader)||old.Open==open&&old.Visible==visible&&old.Entry!.LeaveFloating==e.LeaveFloating)&&old.Entry!.Title==e!.Title&&Equals(old.Entry.LocalizedTitle,e.LocalizedTitle)&&old.Entry.Area==e.Area&&old.Entry.Lifetime==e.Lifetime&&old.Entry.Order==e.Order&&
                    old.Entry.Group==e.Group&&old.Entry.InlineDetail==e.InlineDetail&&old.Entry.SettingsView==e.SettingsView&&(old.Entry.LeaveSettings==null)==(e.LeaveSettings==null)&&old.Entry.Theme?.Accent==e.Theme?.Accent&&old.Entry.Theme?.Foreground==e.Theme?.Foreground&&
                    old.Entry.Theme?.Background==e.Theme?.Background&&old.Entry.Theme?.FontSize==e.Theme?.FontSize;
                return same&&old.Owner==owner?Result<GuiRegistration>.Success(old.Handle):
                    Result<GuiRegistration>.Failure(CoreErrorCode.Conflict,"已存在不同的 GUI 声明。");
            }
            var handle=new GuiRegistration(owner.Provider.Value,id,++host.Revision);
            if(host.bound.Add(owner))owner.OnClose(()=>host.Release(owner));
            host.items[key]=new Item(owner,handle,e,s,open,visible);
            if(old!=null)host.RetireFloating(old);
            if(old!=null&&old==host.openedTool?.Item)host.LeaveTool(false);
            host.NotifyChange();
            if(s!=null)host.TemplateChanged?.Invoke(handle.Provider,id);
            Diag.For(host.log,s==null?"gui.entry.registered":"gui.template.published")?.Write(("provider",owner.Provider),("module",owner.Module),
                ("view",id),("revision",handle.Revision),("surface",e?.Area.ToString()??"Prefab"));
            return Result<GuiRegistration>.Success(handle);
        }
        public Result<GuiTemplate> Resolve(string provider,string id,Version minimum)
        {
            var check=owner.CheckRead(owner.Runtime);if(!check.IsSuccess)return Result<GuiTemplate>.Failure(check.Error);
            if(minimum==null||!Name(id)||string.IsNullOrWhiteSpace(provider))return Result<GuiTemplate>.Failure(CoreErrorCode.InvalidInput,"缺少组件身份或版本。");
            if(host.rendering)(host.dependencies??=new()).Add((provider,id));
            if(!host.items.TryGetValue((provider,true,id),out var item)||!item.Owner.IsActive)
                return Result<GuiTemplate>.Failure(CoreErrorCode.SourceUnavailable,"组件来源不可用。");
            var s=item.Spec!;
            if(s.Visibility==ComponentVisibility.Module&&item.Owner!=owner||
                s.Visibility==ComponentVisibility.Provider&&owner.Provider.Value!=provider)
                return Result<GuiTemplate>.Failure(CoreErrorCode.NotAuthorized,"组件不可跨此范围使用。");
            if(s.Version.Major!=minimum.Major||s.Version<minimum)
                return Result<GuiTemplate>.Failure(CoreErrorCode.CapabilityUnavailable,"组件版本不兼容。");
            return Result<GuiTemplate>.Success(new GuiTemplate(item.Handle,s,owner));
        }
        public Result<Unit> Unregister(GuiRegistration handle)=>Mutate(handle,true);
        public Result<Unit> Invalidate(GuiRegistration handle)=>Mutate(handle,false);
        private Result<Unit> Mutate(GuiRegistration handle,bool remove)
        {
            var check=remove?owner.CheckControl():owner.CheckRead(owner.Runtime);if(!check.IsSuccess)return check;
            foreach(bool prefab in new[]{false,true})
            {
                if(handle==null)break;
                var key=(owner.Provider.Value,prefab,handle.Id);
                if(!host.items.TryGetValue(key,out var i)||i.Handle!=handle||i.Owner!=owner)continue;
                if(remove)
                {
                    host.items.Remove(key);
                    host.RetireFloating(i);
                    if(i==host.openedTool?.Item)host.LeaveTool(false);
                    Diag.For(host.log,"gui.entry.removed")?.Write(("provider",owner.Provider),("view",handle.Id));
                }
                if(!remove)host.ValidateFloating();
                host.Change();
                if(prefab)host.TemplateChanged?.Invoke(handle.Provider,handle.Id);
                return Result<Unit>.Success(Unit.Value);
            }
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"GUI 声明已失效。");
        }
    }
}
