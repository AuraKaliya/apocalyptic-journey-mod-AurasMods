using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using Aura.Core.Hosting.Modules;
using Aura.Core.Presentation;
using Newtonsoft.Json;
using static Aura.Core.Api.GUI.GuiControls;

namespace Aura.Core.GUI;

/// <summary>One settings tab and one toolbox per host. A page holds routes, never business state.</summary>
internal sealed class GuiNavigation
{
    private readonly GuiCatalog catalog;
    private readonly ScopeCatalog scopes;
    private readonly SessionAccess host;
    private readonly ISettingsApi settings;
    private readonly IResourceApi resources;
    private SettingSnapshot? preview;
    private long previewSession;
    private string previewAddress="";
    private PublishedResourceRef? previewIdentity;
    private IDisposable? fieldSelection;
    private readonly IOperationApi operations;
    private readonly IViewApi views;
    private readonly IChoiceApi choices;
    private readonly ViewRegistration basic;
    internal GuiRegistration LobbyToolbox {get;}
    private GuiCatalog.Item? sessionHome;
    private bool nativeSelected;
    private readonly Dictionary<string,GuiCatalog.Route> routes=new(StringComparer.Ordinal);
    private readonly Dictionary<string,SettingSnapshot> fields=new(StringComparer.Ordinal);
    private readonly Action<string> log;
    private GuiArea? open;
    private string[] providers=Array.Empty<string>();
    private string notice="";
    private bool Managed=>catalog.Routes(GuiArea.SettingsHome).Count!=0;
    private GuiCatalog.Route? DirectoryHome=>catalog.Routes(GuiArea.SettingsHome).FirstOrDefault(r=>r.Entry.LeaveSettings!=null);
    internal string Title=>TitleIn(null);
    internal string TitleIn(string? language)
    {
        var directory=DirectoryHome;
        var home=directory??catalog.Routes(GuiArea.SettingsHome).FirstOrDefault();
        if(language!=null&&home?.Entry.LocalizedTitle is {} title)return title.Resolve(language);
        return directory?.Entry.Title??home?.Item.Handle.Provider??(providers.Length==1?providers[0]:"MOD 设置");
    }
    internal bool Available=>providers.Length!=0||Managed||catalog.Routes(GuiArea.Settings).Count!=0;

    internal GuiNavigation(ViewHost viewHost,ScopeCatalog scopes,SessionAccess host,ISettingsApi settings,IResourceApi resources,IOperationApi operations,
        IChoiceApi choices,Action<string> log)
    {
        catalog=viewHost.Gui;views=viewHost.Bind(host);this.scopes=scopes;this.host=host;
        this.settings=settings;this.resources=resources;this.operations=operations;this.choices=choices;this.log=log;
        basic=views.RegisterView(new ViewDefinition("NativeSettings","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.SettingsPage,ViewRect.Fill),SettingsTheme,GuiWindowKind.Native),
            ctx=>open==GuiArea.Settings?Render(ctx):Hidden(),Click).Value;
        catalog.InputBusy=()=>choices.HasPendingInput;
        var button=((IGuiSource)views).Gui.Register(new GuiFloatingButtonSpec("Toolbox","工具箱","toolbox"),_=>Result<Unit>.Success(Unit.Value));
        if(!button.IsSuccess)throw new InvalidOperationException(button.Error.Message);
        LobbyToolbox=button.Value;
        var map=((IGuiSource)views).Gui.Register(new GuiFloatingButtonSpec("MapToolbox","工具箱","toolbox",
            host:ViewSurface.Map,lifetime:ScopeKind.Adventure),_=>Result<Unit>.Success(Unit.Value));
        if(!map.IsSuccess)throw new InvalidOperationException(map.Error.Message);
        catalog.Changed+=Changed;
        scopes.Changed+=ScopeChanged;
        var subscription=settings.ObserveSettings(host.Runtime,all=>{
            providers=all.Where(s=>s.DeclarationAvailable&&!s.Key.StartsWith("Core/",StringComparison.Ordinal))
                .Select(s=>s.Key.Split('/')[0]).Distinct(StringComparer.Ordinal).ToArray();
            if(open==GuiArea.Settings)views.Refresh(basic);
        });
        host.OnClose(()=>{catalog.Changed-=Changed;scopes.Changed-=ScopeChanged;if(subscription.IsSuccess)subscription.Value.Dispose();});
    }
    private static ViewComponent Hidden()=>new("Hidden",ComponentKind.Hidden);
    private void Changed()
    {
        if(!host.IsActive)return;
        if(open.HasValue)RefreshCurrent();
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
        nativeSelected=true;
        if(route==null)return ShowSettings();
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
        fieldSelection?.Dispose();fieldSelection=null;
        ClearPreview();
        catalog.LeaveTool(end);catalog.SettingsOwner=null;
        if(sessionHome!=null)catalog.NotifyLeave(sessionHome,end);
        if(end)sessionHome=null;
        if(open==GuiArea.Settings)Close();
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
        if(item==null)return surface==ViewSurface.SettingsPage&&view.Id.Equals(basic.Id)&&view.Owners.ContainsKey(host);
        return view.Id.Provider.Equals(item.Owner.Provider)&&view.Id.LocalId==item.Entry!.SettingsView&&
            view.Owners.OrderBy(p=>p.Key.Module.Value,StringComparer.Ordinal).First().Key==item.Owner&&
            (!scope.HasValue||surface!=ViewSurface.SettingsDetail||scope.Equals(catalog.InlineScope));
    }
    private Result<Unit> RefreshCurrent()=>views.Refresh(basic);
    private Result<Unit> ShowSettings()
    {
        if(choices.HasPendingInput)return Result<Unit>.Failure(CoreErrorCode.Conflict,"请先完成当前选择。");
        open=GuiArea.Settings;notice="";
        Diag.For(log,"gui.window.changed")?.Write(("surface",GuiArea.Settings),("result","opened"));
        return RefreshCurrent();
    }
    private Result<Unit> Close()
    {
        open=null;routes.Clear();fields.Clear();notice="";
        return views.Refresh(basic);
    }
    private ViewComponent Render(ViewContext ctx)
    {
        routes.Clear();fields.Clear();
        if(!open.HasValue)return Hidden();
        var rows=new List<ViewComponent>();
        if(!Managed)Basic(rows,ctx);
        var items=catalog.Routes(GuiArea.SettingsHome).Concat(catalog.Routes(GuiArea.Settings));
        foreach(var group in items.GroupBy(x=>x.Entry.Group))
        {
            if(group.Key.Length!=0)rows.Add(Section("Group/"+group.Key,group.Key));
            foreach(var r in group)
            {
                string key="Entry/"+r.Key;
                routes.Add(key,r);
                rows.Add(Action(key,r.Entry.Title));
            }
        }
        if(rows.Count==0)rows.Add(Label("Empty","当前没有可用的操作。"));
        var body=new List<ViewComponent>{Heading("Title",TitleIn(ctx.Language)),List("Items",rows)};
        if(notice.Length!=0)body.Add(Label("Notice",notice));
        return SettingsColumns(new ViewComponent("Categories",ComponentKind.Column,children:new[]{Heading("Category","内容偏好")}),
            new ViewComponent("Content",ComponentKind.Column,children:body));
    }
    private void Basic(List<ViewComponent> rows,ViewContext ctx)
    {
        var actual=settings.ListSettings(host.Runtime);
        if(!actual.IsSuccess){ClearPreview();rows.Add(Label("Error",actual.Error.Message));return;}
        bool previewLive=false;
        foreach(var item in actual.Value.Where(s=>(s.DeclarationAvailable||s.PlayerJson!=null)&&s.Writer==SettingWriter.Personal&&
            !s.Key.StartsWith("Core/",StringComparison.Ordinal)).OrderBy(s=>s.Key,StringComparer.Ordinal))
        {
            string key="Setting/"+item.Key;
            fields[key]=item;fields["Restore/"+item.Key]=item;
            bool enabled=host.HasLocalPlayer&&item.CanWrite&&item.DeclarationAvailable;
            var label=item.Title;
            if(item.Kind==SettingValueKind.Boolean)rows.Add(SettingsRow("Row/"+item.Key,SettingsLabel("Label/"+item.Key,label),SettingsToggle(key,item.EffectiveJson=="true",enabled)));
            else
            {
                string text=item.EffectiveJson??"";
                if(text.StartsWith("\"",StringComparison.Ordinal))text=JsonConvert.DeserializeObject<string>(text)??"";
                if(item.Kind==SettingValueKind.Resource)
                {
                    string show="Preview/"+item.Key;fields[show]=item;
                    var source=ResolvePublished(text,ctx);
                    var title=source!=null?ResourceCaption(source,ctx):GameMedia.TryResolveAddress(text,out _,out _)?"游戏原版":"来源不可用";
                    bool audio=item.EffectiveResourceKind==ResourceKind.Audio;
                    bool playable=audio||item.EffectiveResourceKind is ResourceKind.Image or ResourceKind.Skin;
                    bool active=playable&&item.DeclarationAvailable&&host.HasLocalPlayer&&PreviewMatches(item,text,source);
                    previewLive|=active;
                    rows.Add(ResourceSelector("Row/"+item.Key,SettingsLabel("Label/"+item.Key,label+"\n"+title),
                        Action(show,active?"停止":audio?"试听":"预览",playable&&item.DeclarationAvailable&&host.HasLocalPlayer),
                        Action(key,"更换",enabled)));
                    if(active)rows.Add(audio?ViewComponent.AudioPreview("Media",text,title,previewSession,played=>
                    {
                        ClearPreview();if(!played)notice="试听暂不可用";RefreshCurrent();
                    }):new ViewComponent("Media",ComponentKind.Image,resource:text,accessibleName:title));
                }
                else if(item.Choices.Count>0)rows.Add(SettingsRow("Row/"+item.Key,SettingsLabel("Label/"+item.Key,label),Action(key,text+"  ›",enabled)));
                else
                {
                    string editKey=key+"@"+item.TargetId+"/"+item.Revision.Value;
                    fields[editKey]=item;
                    rows.Add(SettingsRow("Row/"+item.Key,Label("Label/"+item.Key,label),new ViewComponent(editKey,ComponentKind.ConfirmedInput,text,enabled:enabled)));
                }
            }
            if(!item.DeclarationAvailable||!item.SelectedSourceAvailable)rows.Add(Label("Missing/"+item.Key,"所选来源暂不可用"));
            if(item.PlayerJson!=null)rows.Add(Action("Restore/"+item.Key,"恢复默认 · "+label,item.CanWrite));
        }
        if(!previewLive)ClearPreview();
    }
    private void ClearPreview(){preview=null;previewIdentity=null;previewAddress="";}
    private bool PreviewMatches(SettingSnapshot item,string address,PublishedResource? current)=>
        preview?.Key==item.Key&&previewAddress==address&&preview.TargetId==item.TargetId&&
        preview.DeclarationRevision.Equals(item.DeclarationRevision)&&preview.Revision.Equals(item.Revision)&&
        Nullable.Equals(previewIdentity,current?.Identity);
    private PublishedResource? ResolvePublished(string address,ViewContext ctx)
    {
        if(!ResourceId.TryParse(address,out var id))return null;
        var live=resources.ResolveResource(id,ctx.Scope);
        return live.IsSuccess?live.Value:null;
    }
    private static string ResourceCaption(PublishedResource item,ViewContext ctx)=>
        ResourceTitle(item,ctx.Language)+" · "+item.Identity.Id.Provider.Value;
    private Result<Unit> Click(ViewContext ctx,ViewAction action)
    {
        if(action.Key=="Close")return Close();
        if(!open.HasValue||choices.HasPendingInput)
            return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"当前入口已失效。");
        if(routes.TryGetValue(action.Key,out var route))return catalog.Invoke(route);
        if(Managed||!fields.TryGetValue(action.Key,out var field)||!host.HasLocalPlayer)
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"设置已更新。");
        bool reset=action.Key.StartsWith("Restore/",StringComparison.Ordinal);
        if(action.Key.StartsWith("Preview/",StringComparison.Ordinal))
        {
            string address=JsonConvert.DeserializeObject<string>(field.EffectiveJson!)??"";
            bool stop=PreviewMatches(field,address,ResolvePublished(address,ctx));
            ClearPreview();
            if(stop)return RefreshCurrent();
            var next=settings.BeginPreview("Core.GuiPreference",field.Key,address,ctx.Scope,field.Revision);
            if(!next.IsSuccess)return Result<Unit>.Failure(next.Error);
            var completed=settings.CompletePreview(next.Value);
            if(!completed.IsSuccess)return Result<Unit>.Failure(completed.Error);
            previewIdentity=ResolvePublished(completed.Value,ctx)?.Identity;
            previewSession++;preview=field;previewAddress=completed.Value;return RefreshCurrent();
        }
        if(!reset&&(field.Kind==SettingValueKind.Resource||field.Choices.Count>0))
        {
            IEnumerable<string> values=field.Choices;
            var candidates=new Dictionary<string,PublishedResource>(StringComparer.Ordinal);
            if(field.Kind==SettingValueKind.Resource)
            {
                var manifest=field.GetResourceCandidates(resources,ctx.Scope);
                if(!manifest.IsSuccess)return Result<Unit>.Failure(manifest.Error);
                foreach(var entry in manifest.Value)
                    candidates.Add(entry.Identity.Id.ToString(),entry);
                values=candidates.Keys.OrderBy(k=>candidates[k].Descriptor.DisplayName==null).ThenBy(k=>ResourceCaption(candidates[k],ctx),StringComparer.Ordinal);
                foreach(var native in field.NativeChoices)
                {
                    var check=settings.BeginPreview("Core.NativeOption",field.Key,native,ctx.Scope,field.Revision);
                    if(check.IsSuccess&&settings.CompletePreview(check.Value).IsSuccess)values=values.Append(native);
                }
            }
            var counts=new Dictionary<string,int>(StringComparer.Ordinal);
            ChoiceOption Describe(string value)
            {
                if(field.Kind!=SettingValueKind.Resource)return new ChoiceOption(value,value);
                string name=candidates.TryGetValue(value,out var entry)?ResourceCaption(entry,ctx):"游戏原版";
                counts.TryGetValue(name,out int index);counts[name]=index+1;
                return new ChoiceOption(value,index==0?name:name+" · "+(index+1));
            }
            var options=values.Distinct(StringComparer.Ordinal).Select(Describe).ToArray();
            if(options.Length==0)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"没有可用的选项。");
            var request=choices.Request(new ChoiceRequest("Edit/"+field.Key,ctx.Scope,field.Title,options),v=>
            {
                if(candidates.TryGetValue(v,out var entry)&&!entry.Identity.Equals(ResolvePublished(v,ctx)?.Identity))
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"资源已更新，请重新选择。");
                return SaveBasic(ctx,field,field.Kind is SettingValueKind.Text or SettingValueKind.Resource?JsonConvert.SerializeObject(v):v,false);
            });
            if(!request.IsSuccess)return Result<Unit>.Failure(request.Error);
            var lease=((IChoiceViewLifetime)choices).TrackChoice(request.Value);
            if(!lease.IsSuccess){choices.Cancel(request.Value);return Result<Unit>.Failure(lease.Error);}
            fieldSelection?.Dispose();fieldSelection=lease.Value;return Result<Unit>.Success(Unit.Value);
        }
        var value=action.Value;
        if(field.Kind==SettingValueKind.Boolean)value=field.EffectiveJson=="true"?"false":"true";
        else if(field.Kind is SettingValueKind.Text or SettingValueKind.Resource)value=JsonConvert.SerializeObject(value??"");
        return SaveBasic(ctx,field,value??"",reset);
    }
    private Result<Unit> SaveBasic(ViewContext ctx,SettingSnapshot field,string value,bool reset)
    {
        var shown=settings.GetEffectiveSetting(field.Key,ctx.Scope);
        if(!nativeSelected||!shown.IsSuccess||shown.Value.TargetId!=field.TargetId||!shown.Value.DeclarationRevision.Equals(field.DeclarationRevision))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"设置目标已更新。");
        var begin=operations.BeginOperation(new OperationRequest(ctx.Scope,Guid.NewGuid().ToString("N"),host.LocalPlayer,"Core.GuiPreference"));
        if(!begin.IsSuccess)return Result<Unit>.Failure(begin.Error);
        var tx=begin.Value.Transaction!;
        var step=reset
            ?settings.ClearPlayerOverride(tx,field.Key,field.Revision)
            :settings.SetPlayerOverride(tx,field.Key,field.Revision,value??"");
        if(!step.IsSuccess){operations.Cancel(tx,CancelReason.Requested);RefreshCurrent();return Result<Unit>.Failure(step.Error);}
        var committed=operations.Commit(tx);
        if(!committed.IsSuccess)return Result<Unit>.Failure(committed.Error);
        notice=committed.Value.Status==OperationStatus.Committed?"已保存":committed.Value.Reason;
        return RefreshCurrent();
    }
}
