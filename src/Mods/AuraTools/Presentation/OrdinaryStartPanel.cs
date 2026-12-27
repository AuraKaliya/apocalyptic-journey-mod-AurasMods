using Aura.Core.Api.Content;
using Aura.Core.Api.State;
using AuraTools.Opening;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Settings;
using AuraTools.Storage;

namespace AuraTools.Presentation;

internal sealed partial class OrdinaryStartPanel : IDisposable
{
    private readonly IConfiguredStartApi setup;
    private readonly IViewApi views;
    private readonly IScopeLifecycle scopes;
    private readonly ISettingsApi settings;
    private readonly ToolPreferences tools;
    private readonly ConfiguredStartFile active;
    private readonly ScopeRef runtime;
    private readonly IGuiSettingsDirectory directory;
    private readonly Dictionary<string,Action<string>> actions=new(StringComparer.Ordinal);
    private ViewRegistration panel=null!;
    private IDisposable? registered;
    private OwnerRef? owner;
    private long searchSession;
    private readonly GuiPicker filterPicker=new();
    private OpeningSession session=null!;
    private OpeningEditor editor=null!;
    private IConfiguredStartSupport support=null!;
    private StartWorkspace workspace=new();
    private StartInterruption? interruption;
    private ViewRegistration fallback=null!;
    private IDisposable? alerts,scopeEvents,preferenceEvents,picker;
    private bool fixing;
    private string problem="";
    private readonly Dictionary<string,StartProfile> interruptedDrafts=new(StringComparer.Ordinal);
    private readonly Dictionary<Plan,SystemFileEntry> files=new();
    private bool Visible=>owner.HasValue&&scopes.HasLocalPlayer&&owner.Value.Equals(scopes.LocalPlayer);
    internal OrdinaryStartPanel(ICoreSession session,ToolPreferences tools)
    {
        this.tools=tools;setup=(IConfiguredStartApi)session.GetService<IOrdinaryStartApi>().Value;
        scopes=session.GetService<IScopeLifecycle>().Value;views=session.GetService<IViewApi>().Value;
        settings=session.GetService<ISettingsApi>().Value;runtime=session.GetScope(ScopeKind.Runtime,null,OwnerRef.System).Value;
        directory=(IGuiSettingsDirectory)((IGuiSource)views).Gui;
        active=new ConfiguredStartFile(session);
    }
    internal Result<Unit> Register()
    {
        var source=setup.RegisterProfile("CustomStart",ReadOwnProfile);
        if(!source.IsSuccess)return Result<Unit>.Failure(source.Error);registered=source.Value;
        support=(IConfiguredStartSupport)setup;
        var overlay=views.RegisterView(new ViewDefinition("StartBlocked","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.Overlay,GuiControls.DetailBounds),GuiControls.SettingsTheme,GuiWindowKind.Modal,"Back"),RenderFallback,Click);
        if(!overlay.IsSuccess)return Result<Unit>.Failure(overlay.Error);fallback=overlay.Value;
        var watch=support.RegisterPreparation("CustomStart",PrepareProfile,Blocked);
        if(!watch.IsSuccess)return Result<Unit>.Failure(watch.Error);alerts=watch.Value;
        var observer=scopes.Observe(OnScope);
        if(!observer.IsSuccess)return Result<Unit>.Failure(observer.Error);scopeEvents=observer.Value;
        var detail=views.RegisterView(new ViewDefinition("CustomStart","1",ScopeKind.Runtime,
            new MountSpec(ViewSurface.SettingsDetail,ViewRect.Fill),GuiControls.SettingsTheme,GuiWindowKind.Native,"Back"),Render,Click);
        if(!detail.IsSuccess)return Result<Unit>.Failure(detail.Error);panel=detail.Value;
        var route=((IGuiSource)views).Gui.Register(new GuiEntry("OrdinaryStart","自定义开局",GuiArea.Settings,_=>LeaveTool(),true,order:10,group:"妙妙工具",settingsView:"CustomStart"),
            _=>Open(),_=>scopes.HasLocalPlayer);
        return route.IsSuccess?Ok():Result<Unit>.Failure(route.Error);
    }
    private static Result<Unit> Ok()=>Result<Unit>.Success(Unit.Value);
    private Result<Unit> Open()
    {
        var data=LoadWorkspace();if(!data.IsSuccess)return Result<Unit>.Failure(data.Error);
        workspace=data.Value;owner=scopes.LocalPlayer;filterPicker.Close();searchSession++;
        session=new OpeningSession{Command=Execute,ReadPreview=ReadPreview,InLobby=interruption!=null};
        var next=interruptedDrafts.TryGetValue(owner.Value.Id,out var restored)?restored:workspace.Draft;
        Refresh(next);editor=new OpeningEditor(session);
        if(interruptedDrafts.Remove(owner.Value.Id))
        {
            session.Dirty=true;
            session.Notice="已恢复上次窗口关闭前的修改。";
        }
        return interruption==null?views.Refresh(panel):Ok();
    }
    private void Close()
    {
        picker?.Dispose();picker=null;
        owner=null;actions.Clear();files.Clear();session=null!;editor=null!;
        if(panel!=null)views.Refresh(panel);
    }
    internal Result<Unit> GuardExit(Func<Result<Unit>> next)
    {
        if(interruption!=null||!Visible||session?.Dirty!=true)return next();
        editor.Protect(()=>{var result=next();if(!result.IsSuccess&&session!=null)session.Notice=SafeText(result.Error.Message,"无法离开当前页面。");});
        return views.Refresh(panel);
    }
    private void Remember()
    {
        if(session?.Dirty==true&&owner is {} player)interruptedDrafts[player.Id]=ToProfile(session.Draft);
    }
    private void LeaveTool()
    {
        if(interruption!=null)return;
        Remember();Close();
    }
    public void Dispose()
    {preferenceEvents?.Dispose();scopeEvents?.Dispose();alerts?.Dispose();registered?.Dispose();interruption=null;Close();}
    private ViewComponent ActionBtn(string key,string title,Action work)
    {actions[key]=_=>work();return GuiControls.Action(key,title);}
    private Result<Unit> Click(ViewContext ctx,ViewAction action)
    {
        if(Visible&&filterPicker.Handle(action.Key,action.Value))return views.Refresh(interruption==null?panel:fallback);
        if(!Visible||!actions.TryGetValue(action.Key,out var work))
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人开局页面已经改变。");
        var view=interruption==null?panel:fallback;
        work(action.Value??"");
        return Visible&&action.Key!="PresetName"?views.Refresh(view):Ok();
    }
    private ViewComponent Render(ViewContext ctx)=>interruption!=null||session==null||!Visible?
        new ViewComponent("Hidden",ComponentKind.Hidden):RenderEditor(ctx);
    private ViewComponent RenderEditor(ViewContext ctx)
    {
        filterPicker.BeginFrame();actions.Clear();session.Language=ctx.Language;
        session.CompactCards=ctx.CompactCards;
        session.Enabled=tools.On(runtime,"StarterDeck");
        var page=editor.Render();
        ViewComponent Command(string key,string title,bool primary=false)
        {
            actions.Add(key,_=>editor.Invoke(key));
            return primary?GuiControls.Primary(key,title):GuiControls.Action(key,title);
        }
        var heading=GuiControls.Heading("Title",page.Title);
        if(page.Context!="")heading=GuiControls.DetailLine("Context","detail.inventory-title",heading,
            GuiControls.Label("ModeName",page.Context),GuiControls.Label("Feature",page.Feature));
        var header=GuiControls.DetailHeader("Header",heading,
            Command("Close",page.Close),page.Back!=""?Command("Back",page.Back):null);
        if(page.Back=="")actions.Add("Back",_=>editor.Invoke("Back"));
        var body=GuiControls.DetailBlock("Inventory","gui.inventory",page.Cells.Select(Cell).ToArray());
        if(page.AdjacentCards.Count!=0)
            body=body.WithAdjacentArtwork(page.AdjacentCards.Select(id=>new SelectionArtwork(ContentKind.Card,id)));
        var footer=new List<ViewComponent>{GuiControls.DetailNote("Status","detail.status",page.Status)};
        if(page.Save!="")footer.Add(Command("Save",page.Save));
        if(page.Apply!="")footer.Add(Command("Apply",page.Apply,true));
        var back=filterPicker.EndFrame()??(page.Escape!=""?page.Escape:page.Back==""?"Close":"Back");
        return GuiControls.Detail("Window",GuiDetailLayout.Editor,header,body,
            GuiControls.DetailLine("Footer","detail.inventory-actions",footer.ToArray()),back,page.Hint);
    }
    private ViewComponent Cell(InventoryCell cell)
    {
        string key=cell.Key;
        if(cell.Kind=="Button"&&(key is "Pack" or "Provider"||key.StartsWith("Option.",StringComparison.Ordinal)))
        {
            var dimension=key.StartsWith("Option.",StringComparison.Ordinal)?key.Substring(7):key.ToLowerInvariant();
            var field=filterPicker.Field(key,cell.Text.TrimEnd('﹀','›',' '),()=>editor.FilterValues(dimension).Select((option,index)=>{
                string id="FilterValue/"+dimension+"/"+index;
                actions.Add(id,_=>option.Apply());
                return GuiControls.Choice(id,option.Name,option.Selected);
            }),cell.Enabled,session.Language);
            return field.OnSheet(new InventoryCell{Key=field.Key,Kind="Column",X=cell.X,Y=cell.Y,W=cell.W,H=cell.H});
        }
        var kind=Enum.Parse<ComponentKind>(cell.Kind);
        var item=kind switch
        {
            ComponentKind.Search=>GuiControls.Search(key,cell.Text,cell.Prompt,searchSession),
            ComponentKind.Button=>new ViewComponent(key,kind,cell.Text,enabled:cell.Enabled,
                resource:cell.Style is "Card" or "Relic" or "Entry" or "Row" or "Line" or "Link" or "Bench" or "Slot" or "Preset" or "Preview"?"detail.link":"")
                    .WithAction(Enum.Parse<GuiActionRole>(cell.Role),cell.Selected),
            ComponentKind.Text when cell.Style=="Section"=>GuiControls.Section(key,cell.Text),
            _=>new ViewComponent(key,kind,cell.Text,accessibleName:cell.Prompt==""?cell.Text:cell.Prompt)
        };
        item=item.OnSheet(cell);
        if(cell.Art!="")item=item.WithArtwork(new SelectionArtwork(Enum.Parse<ContentKind>(cell.ArtKind),cell.Art));
        if(kind!=ComponentKind.Text&&item.Enabled)actions.Add(key,value=>editor.Invoke(key,value));
        return item;
    }
    private string? featureState;
    private void WatchFeatures()
    {
        preferenceEvents?.Dispose();featureState=null;
        var watch=settings.ObserveSettings(runtime,rows=>{
            string current=string.Join("|",rows.Where(r=>r.Key=="AuraTools/Tools.StarterDeck")
                .OrderBy(r=>r.Key,StringComparer.Ordinal).Select(r=>r.Key+"="+r.EffectiveJson));
            if(featureState!=null&&featureState!=current)support.InvalidateProfile("CustomStart");
            featureState=current;
        });
        preferenceEvents=watch.IsSuccess?watch.Value:null;
    }
    private void OnScope(ScopeChange change)
    {
        if(change.Scope.Kind!=ScopeKind.Lobby)return;
        if(change.Kind==ScopeChangeKind.Opened){WatchFeatures();return;}
        preferenceEvents?.Dispose();preferenceEvents=null;
        if(interruption?.Lobby.Equals(change.Scope)==true)HideFallback();
    }
    private void Blocked(StartInterruption why)
    {
        if(!scopes.HasLocalPlayer)return;
        interruption=why;owner=scopes.LocalPlayer;fixing=false;problem=SafeProblemText(why.Reason);
        views.Refresh(fallback);
    }
    private void HideFallback()
    {
        Remember();interruption=null;fixing=false;Close();views.Refresh(fallback);
    }
    private void EditProblem()
    {
        var loaded=Open();
        if(!loaded.IsSuccess){problem=SafeText(loaded.Error.Message,"未能读取开局记录。");return;}
        fixing=true;
        session.Notice="正在编辑已保存草稿。可载入生效方案检查原问题。处理后返回并重新准备。";
    }
    private void Once()
    {
        var done=interruption!.UseNativeOnce();
        if(done.IsSuccess)HideFallback();else problem=SafeText(done.Error.Message,"沿用备战切换失败，请重试。");
    }
    private string SafeProblemText(string? raw)=>SafeText(raw,"本人开局方案存在需要处理的项目，请编辑修正或暂时沿用备战。");
    private string SafeText(string? raw,string fallback)
    {
        if(string.IsNullOrWhiteSpace(raw))return fallback;
        string text=raw!.Trim();
        if(text.Contains("Exception",StringComparison.OrdinalIgnoreCase)||text.Contains("System.",StringComparison.Ordinal)||
            !text.Any(ch=>ch>='\u4E00'&&ch<='\u9FFF'))return fallback;
        return text;
    }
    private ViewComponent RenderFallback(ViewContext context)
    {
        if(interruption==null||!scopes.HasLocalPlayer||!owner.Equals(scopes.LocalPlayer))
            return new ViewComponent("Hidden",ComponentKind.Hidden);
        if(fixing)return RenderEditor(context);
        actions.Clear();
        var header=new ViewComponent("BlockedHeader",ComponentKind.Column,children:new[]{
            GuiControls.Heading("Heading","本人开局方案需要处理")});
        var body=GuiControls.List("BlockedBody",new[]{
            GuiControls.Label("Problem",problem),
            GuiControls.Label("Hint","本次沿用备战只对本人这次启程生效。处理后请重新准备。")});
        var footer=new ViewComponent("BlockedFooter",ComponentKind.Column,children:new[]{
            GuiControls.Row("Actions",ActionBtn("Back","返回备战",HideFallback),ActionBtn("Edit","编辑方案",EditProblem)),
            GuiControls.Row("Choices",ActionBtn("Once","仅本次沿用备战",Once))});
        return GuiControls.Workspace("Blocked",header,body,footer);
    }
}
