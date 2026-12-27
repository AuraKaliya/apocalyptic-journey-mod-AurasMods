using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using Aura.Core.Presentation.Media;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private readonly Dictionary<string,FloatingToolbar> floating=new(StringComparer.Ordinal);
    private Transform? floatingDetail;
    private bool lobbyToolboxVisible;
    private readonly List<FloatingToolbar> battleBars=new();
    private bool battleToolbarMounted=>battleBars.Count!=0;
    private FloatingToolbar? toolbox;
    private bool FloatingActive=>views.Gui.Expanded is {} open&&floating.TryGetValue(open.Key,out var bar)&&
        bar!=null&&bar.Current&&bar.isActiveAndEnabled;
    private bool MarketTools(Transform t)=>ActiveMarket is {CanBrowse:true} market&&
        t.GetComponentInParent<FloatingToolbar>() is {} bar&&bar.Source==market.ToolHost&&bar.Current;
    private bool CanUseToolbar(FloatingToolbar bar)=>CanUseToolbar(bar,false);
    private bool ToolbarInteractive(GuiCatalog.Route route,GuiCatalog.Route? tool)=>
        floating.TryGetValue(route.Key,out var bar)&&bar!=null&&bar.isActiveAndEnabled&&bar.Matches(route)&&
        bar.Host==route.Host&&CanUseToolbar(bar)&&(!bar.Browsing||tool==null||tool.Browsing);
    private bool CanUseToolbar(FloatingToolbar bar,bool ownsWindow)
    {
        var ui=Witch.UI.UIManager.Instance;
        if(ui==null||modal!=null||ui.WindowObj!=null||ui.InputObj!=null||!bar.Current||bar==toolbox&&!views.Gui.ToolboxMode()||
            bar.Source==null||!bar.Source.gameObject.activeInHierarchy||views.Gui.InputBusy?.Invoke()==true)return false;
        if(overlayOwnsInput&&!ownsWindow)return MarketTools(bar.transform);
        if(bar.Host==ViewSurface.Map)
            return NativeMapTopBar.Visible(ui)!=null
                ?ui.GetUI<Witch.UI.Window.MapSelectUI>("MapSelectUI")?.transform==bar.Source
                :NativeMapTopBar.BrowsePage(ui,rest)?.transform==bar.Source;
        if(bar.Host==ViewSurface.Lobby)return ui.GetUI<Witch.UI.Window.GameEntryUI>("GameEntryUI")?.transform==bar.Source&&
            ui.GetUI<Witch.UI.Window.SettingUI>("SettingUI")?.isActiveAndEnabled!=true&&
            (bar!=toolbox||LobbyMain(bar.Source));
        return ui.GetUI<Witch.UI.Window.FightUI>("FightUI")?.transform==bar.Source&&!BattleBlocked(ui);
    }
    private static bool LobbyMain(Transform lobby)=>lobby.Find("ForeBack/Button")?.gameObject.activeInHierarchy==true&&
        lobby.Find("ExitGame")?.gameObject.activeInHierarchy==true;
    private bool BattleBlocked(Witch.UI.UIManager ui,bool selecting=false,Witch.UI.Window.DeckUI? menu=null)=>ui.WindowObj!=null||ui.InputObj!=null||(!selecting&&Witch.UI.Window.FightUI.InIEn)||
        ui.GetUI<Witch.UI.Window.SettingUI>("SettingUI")?.isActiveAndEnabled==true||
        ui.GetUI<Witch.UI.Window.DeckUI>("DeckUI") is {} deck&&deck!=null&&deck.isActiveAndEnabled&&deck!=menu||
        modal!=null||views.Gui.InputBusy?.Invoke()==true||
        containers.TryGetValue(ViewSurface.Settings,out var settings)&&settings!=null||
        containers.TryGetValue(ViewSurface.RewardChoice,out var rewards)&&rewards!=null||
        containers.TryGetValue(ViewSurface.BattleRewards,out var results)&&results!=null;
    // A tool's own full-size detail takes focus but still depends on the underlying mount.
    private bool CoveredByWindow(FloatingToolbar bar)=>overlayOwnsInput&&
        !(bar.Detail!=null&&mounted.Values.Any(m=>m.Root==overlayFocus&&m.Tool==views.Gui.Detail&&
            m.Container==bar.Detail&&m.ToolSource==bar.Source));
    private bool PinnedSummary=>views.Gui.Expanded is {} open&&floating.TryGetValue(open.Key,out var bar)&&bar!=null&&bar.Pinned;
    private void SyncForcedVisibility()
    {
        if(toolbox!=null&&toolbox.isActiveAndEnabled&&(!toolbox.Current||toolbox.Source==null||
            !toolbox.Source.gameObject.activeInHierarchy))
        {toolbox.gameObject.SetActive(false);nativeChanged=true;}
        if(!battleToolbarMounted)return;
        var ui=Witch.UI.UIManager.Instance;
        bool blocked=ui==null||BattleBlocked(ui);
        foreach(var bar in battleBars)
        {
            if(bar==null)continue;
            bool visible=!blocked&&bar.Current&&bar.Source!=null&&bar.Source.gameObject.activeInHierarchy&&!CoveredByWindow(bar);
            if(bar.gameObject.activeSelf==visible)continue;
            bar.gameObject.SetActive(visible);
            if(visible){nativeChanged=true;SetFloatingFocus();}
        }
    }
    private GuiCatalog.Item? focusedTool;
    private Func<ScopeRef,string,string?> guiEntryArtwork=null!;
    private Func<long> guiIconRevision=null!;
    private long iconCatalog=-1,lastIconStyle=-1,iconGeneration;
    private void ClearFloating()
    {
        views.Gui.CollapseFloating();
        foreach(var b in floating.Values)if(b!=null)b.Retire();
        floating.Clear();battleBars.Clear();toolbox=null;floatingDetail=null;focusedTool=null;
    }
    private ResourceLease<Sprite>? FloatingIcon(GuiCatalog.Route entry,string dynamicIcon)
    {
        var overridePath=guiEntryArtwork(entry.Context.Scope,entry.Key);
        if(overridePath!=null&&LoadFloatingIcon(overridePath) is {} selected)return selected;
        string key=dynamicIcon.Length!=0?dynamicIcon:entry.Entry.Icon;
        if(SceneGlyphs.Rows.ContainsKey(key))return null;
        if(!key.Contains("/"))return OpenSettingsIcon(key);
        var found=resource(entry.Item.Owner,key,entry.Context.Scope);
        return found.IsSuccess?LoadFloatingIcon(found.Value):null;
    }
    private ResourceLease<Sprite>? LoadFloatingIcon(string path)
    {
        try
        {
            if(!GameMedia.TryResolveAddress(path,out _,out _)&&new FileInfo(path).Length>4*1024*1024)return null;
            return appearances.Resources.Sprite(path);
        }
        catch(Exception e)
        {Diag.For(log,"view.media-unavailable")?.Write(("reason",e.GetBaseException()));}
        return null;
    }
    private bool FloatingInteractive(ViewHost.Instance source)
    {
        if(!mounted.TryGetValue((source.View.Id,source.Context.Scope),out var live)||!ReferenceEquals(live.Instance,source)||
            live.Container==null||live.Container.GetComponentInParent<FloatingToolbar>() is not {} bar||!bar.isActiveAndEnabled)return false;
        if(live.Tool!=views.Gui.Detail||live.ToolSource!=bar.Source||bar.Detail!=live.Container)return false;
        return CanUseToolbar(bar,overlayOwnsInput&&live.Root==overlayFocus);
    }
    private bool MapInteractive(ViewHost.Instance source)
    {
        if(!mounted.TryGetValue((source.View.Id,source.Context.Scope),out var live)||!ReferenceEquals(live.Instance,source)||
            !source.Owner.HasLocalPlayer||source.Owner.LocalPlayer.Id!=live.Member||
            modal!=null||views.Gui.InputBusy?.Invoke()==true)return false;
        if(overlayOwnsInput&&overlayFocus!=live.Root)
            return source.View.Definition.Mount.Surface==ViewSurface.FloatingDetail&&live.Container!=null&&
                RoleTable.Instance?.Id==live.Member&&MarketReader(live.Container);
        var ui=Witch.UI.UIManager.Instance;
        if(ui==null||RoleTable.Instance?.Id!=live.Member)return false;
        if(live.Bar==null)return source.View.Definition.Mount.Surface==ViewSurface.FloatingDetail&&
            views.Gui.Detail?.Browsing==true&&live.Container.GetComponentInParent<FloatingToolbar>() is {} bar&&
            NativeMapTopBar.BrowsePage(ui,rest)?.transform==bar.Source;
        return live.Map!=null&&NativeMapTopBar.Visible(ui)?.transform==live.Bar&&
               ui.GetUI<Witch.UI.Window.MapSelectUI>("MapSelectUI")?.transform==live.Map;
    }
    private bool MapInputBlocked()=>modal!=null||overlayOwnsInput||views.Gui.InputBusy?.Invoke()==true;
    private void RefreshEntryIcons()
    {
        long revision=resourceRevision(),style=guiIconRevision();
        if(iconCatalog!=revision||lastIconStyle!=style)
        {
            iconCatalog=revision;lastIconStyle=style;iconGeneration++;
        }
    }
    private void SyncFloating()
    {
        floatingDetail=null;battleBars.Clear();toolbox=null;
        if(floating.Count==0&&!views.Gui.Has(GuiArea.FloatingButton))return;
        var buttons=views.Gui.Routes(GuiArea.FloatingButton);
        var entries=views.Gui.Routes(GuiArea.Toolbox);
        var keep=new HashSet<string>(StringComparer.Ordinal);
        var ui=Witch.UI.UIManager.Instance;
        bool blocked=ui==null||buttons.Any(b=>b.Host==ViewSurface.BattleHud)&&BattleBlocked(ui);
        foreach(var route in buttons.OrderByDescending(b=>b.Stage!=null))
        {
            bool persistent=route.Stage!=null;
            Transform? source=FloatingSource(route,out bool browsing);
            var tools=entries.Where(e=>(!browsing||e.Browsing)&&views.Gui.Offers(route,e)).ToArray();
            // Native surfaces govern visibility and input only. They may be destroyed
            // while the adventure, dock and the actual control tree are still live.
            if(!persistent&&(source==null||tools.Length==0))continue;
            var host=(RectTransform)(persistent?Overlay():source!);
            if(floating.TryGetValue(route.Key,out var b)&&(b==null||b.transform.parent!=host||!b.Matches(route)))
            {if(b!=null)b.Retire();b=null;}
            if(b==null)
            {
                b=floating[route.Key]=FloatingToolbar.Create(host,views.Gui,route,FloatingIcon,Result,keep.Count);
                b.DetailLayoutChanged=SetFloatingFocus;b.Interactive=CanUseToolbar;
                navigationRoot=null;
            }
            keep.Add(route.Key);
            if(persistent)toolbox=b;
            if(source==null||tools.Length==0)
            {
                if(source!=null&&tools.Length==0&&views.Gui.Expanded?.Item==route.Item)views.Gui.CollapseFloating();
                if(b.gameObject.activeSelf)navigationRoot=null;
                b.HideUnavailable(tools);
                continue;
            }
            bool changedSource=b.Source!=source||!b.Current;
            b.BindSource(route,source,browsing);
            if(changedSource||!b.gameObject.activeSelf)
            {
                navigationRoot=null;
                if(views.Gui.Expanded?.Item==route.Item)focusedTool=null;
            }
            if(route.Host==ViewSurface.BattleHud)
            {
                battleBars.Add(b);
                bool visible=!blocked&&!CoveredByWindow(b);
                if(b.gameObject.activeSelf!=visible)b.gameObject.SetActive(visible);
            }
            else if(!b.gameObject.activeSelf)b.gameObject.SetActive(true);
            if(b.isActiveAndEnabled)views.Gui.ResumeReader(route,tools);
            b.Sync(tools,iconGeneration);
            if(b.Detail!=null)floatingDetail=b.Detail;
            if(persistent&&ActiveMarket==null)
            {
                if(b.transform.GetSiblingIndex()!=0)b.transform.SetAsFirstSibling();
            }
            else if(b.transform.GetSiblingIndex()!=host.childCount-1)b.transform.SetAsLastSibling();
        }
        if(views.Gui.Expanded is {} open&&(!keep.Contains(open.Key)||!buttons.Any(b=>b.Item==open.Item&&b.Context.Scope.Equals(open.Context.Scope))))
            views.Gui.CollapseFloating();
        foreach(string key in floating.Keys.Where(k=>!keep.Contains(k)).ToArray())
        {var b=floating[key];if(b!=null)b.Retire();floating.Remove(key);if(ActiveMarket!=null)navigationRoot=null;}
    }
    private Transform? FloatingSource(GuiCatalog.Route route,out bool browsing)
    {
        browsing=false;
        var ui=Witch.UI.UIManager.Instance;
        if(ui==null)return null;
        containers.TryGetValue(route.Host,out var source);
        if(route.Host==ViewSurface.BattleHud)return source;
        if(route.Host==ViewSurface.Lobby)
            return route.Stage!=null&&!lobbyToolboxVisible?null:source;
        if(ActiveMarket is {} market)
        {
            browsing=true;
            return market.Browsing&&views.Gui.InputBusy?.Invoke()!=true&&modal==null?market.ToolHost:null;
        }
        if(containers[ViewSurface.MapTopBar]==null)
        {
            browsing=true;
            source=NativeMapTopBar.BrowsePage(ui,rest)?.transform;
        }
        bool ownWindow=overlayOwnsInput&&views.Gui.Expanded?.Item==route.Item&&
            mounted.Values.Any(m=>m.Root==overlayFocus&&m.Definition.Mount.Surface==ViewSurface.FloatingDetail&&
                m.Map==containers[ViewSurface.Map]&&m.Bar==containers[ViewSurface.MapTopBar]&&m.Member==RoleTable.Instance?.Id);
        return MapInputBlocked()&&!ownWindow?null:source;
    }
    private void SetFloatingFocus()
    {
        var item=views.Gui.Detail?.Item;
        if(item==null){focusedTool=null;return;}
        var bar=floating.Values.FirstOrDefault(b=>b!=null&&b.isActiveAndEnabled&&b.Detail!=null);
        var button=bar?.ActiveTool;
        if(button==null||bar==null||modal!=null||overlayOwnsInput&&!MarketReader(bar.transform)||!bar.gameObject.activeInHierarchy)return;
        if(bar.Pinned)
        {
            if(SelectedObject!=null&&SelectedObject.transform.IsChildOf(bar.transform))
                UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
            return;
        }
        LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)bar.Detail!);
        var controls=bar.Detail!.GetComponentsInChildren<Selectable>().Where(s=>s.IsActive()&&s.IsInteractable()).ToArray();
        if(controls.Length==0)return;
        var first=controls.FirstOrDefault(s=>s.name!="Close"&&s.name!="Back")??controls[0];
        bar.NavigateTo(first);
        foreach(var control in controls)
        {
            var nav=new Navigation{mode=Navigation.Mode.Explicit};
            Selectable Next(Vector3 axis)
            {
                Vector3 origin=control.transform.TransformPoint(((RectTransform)control.transform).rect.center);
                Selectable best=axis==(bar.DetailAbove?Vector3.down:Vector3.up)?button:control;float score=0;
                foreach(var option in controls)
                {
                    Vector3 offset=option.transform.TransformPoint(((RectTransform)option.transform).rect.center)-origin;
                    float direction=Vector3.Dot(offset,axis);
                    if(direction<=.01f)continue;float weight=direction/offset.sqrMagnitude;
                    if(weight>score){best=option;score=weight;}
                }
                return best;
            }
            nav.selectOnLeft=Next(Vector3.left);nav.selectOnRight=Next(Vector3.right);
            nav.selectOnUp=Next(Vector3.up);nav.selectOnDown=Next(Vector3.down);control.navigation=nav;
        }
        var selected=SelectedObject;
        if(focusedTool!=item||selected==null||!selected.activeInHierarchy||selected.transform.IsChildOf(bar.Detail)&&
            !controls.Any(c=>c.gameObject==selected||selected.transform.IsChildOf(c.transform)))first.Select();
        focusedTool=item;
    }
    private void FloatingBack()
    {
        if(views.Gui.Detail==null)
        {
            if(views.Gui.Expanded is {} open&&floating.TryGetValue(open.Key,out var bar)&&bar!=null&&CanUseToolbar(bar))
                views.Gui.CollapseFloating();
            return;
        }
        var window=mounted.Values.FirstOrDefault(m=>m.Definition.Mount.Surface==ViewSurface.FloatingDetail&&views.Gui.CanMountDetail(m.Instance.View,m.Instance.Context.Scope));
        if(window!=null&&(!FloatingInteractive(window.Instance)||views.Gui.Expanded?.Host==ViewSurface.Map&&!MapInteractive(window.Instance)))return;
        if(window!=null&&views.IsCurrent(window.Instance)&&window.Instance.Components.TryGetValue("Back",out var back)&&back.Enabled)
        {Result(views.Input(window.Instance,"Back"));return;}
        views.Gui.CloseFloatingDetail();
    }
}
