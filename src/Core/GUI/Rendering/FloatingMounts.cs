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
    private bool lobbyToolboxVisible,battleToolbarMounted,battleSuspended;
    private FloatingToolbar? battleBar;
    private bool PinnedSummary=>battleBar!=null&&battleBar.Pinned;
    private void SyncForcedVisibility()
    {
        if(battleBar==null){battleSuspended=false;return;}
        var ui=Witch.UI.UIManager.Instance;
        bool suspend=ui==null||ui.WindowObj!=null||ui.InputObj!=null||Witch.UI.Window.FightUI.InIEn||
            ui.GetUI<Witch.UI.Window.DeckUI>("DeckUI") is {} deck&&deck!=null&&deck.isActiveAndEnabled||
            modal!=null||overlayOwnsInput||views.Gui.InputBusy?.Invoke()==true||
            containers[ViewSurface.Settings]!=null||containers[ViewSurface.RewardChoice]!=null||
            containers[ViewSurface.BattleRewards]!=null;
        if(battleSuspended==suspend&&battleBar.gameObject.activeSelf!=suspend)return;
        battleSuspended=suspend;battleBar.gameObject.SetActive(!suspend);
        if(!suspend){nativeChanged=true;SetFloatingFocus();}
    }
    private GuiCatalog.Item? focusedTool;
    private Func<ScopeRef,string,string?> guiEntryArtwork=null!;
    private Func<long> guiIconRevision=null!;
    private long iconCatalog=-1,lastIconStyle=-1,iconGeneration;
    private void ClearFloating()
    {
        views.Gui.CollapseFloating();
        foreach(var b in floating.Values)if(b!=null)b.Retire();
        floating.Clear();floatingDetail=null;focusedTool=null;battleToolbarMounted=false;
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
            views.Gui.Detail?.Entry is GuiMapTool {Browsing:true}&&live.Container.GetComponentInParent<FloatingToolbar>() is {} bar&&
            NativeMapTopBar.BrowsePage(ui,rest)?.transform==bar.transform.parent;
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
        floatingDetail=null;battleToolbarMounted=false;battleBar=null;
        if(floating.Count==0&&!views.Gui.Has(GuiArea.FloatingButton))return;
        var buttons=views.Gui.Routes(GuiArea.FloatingButton);
        var entries=views.Gui.Routes(GuiArea.Toolbox);
        var keep=new HashSet<string>(StringComparer.Ordinal);
        foreach(var route in buttons)
        {
            var spec=(GuiFloatingButtonSpec)route.Entry;
            // Sync precedes window reconciliation. The detail can have closed this frame while
            // its old root still owns the shield. Do not collapse the launcher on the way back.
            Transform? reader=null;
            if(spec.Host==ViewSurface.Map)
            {
                if(ActiveMarket is {} market)
                {
                    if(!market.Browsing||views.Gui.InputBusy?.Invoke()==true||modal!=null)continue;
                    reader=market.ToolHost;
                }
                else if(containers[ViewSurface.MapTopBar]==null)
                {
                    if(Witch.UI.UIManager.Instance is not {} ui||NativeMapTopBar.BrowsePage(ui,rest) is not {} page)continue;
                    reader=page.transform;
                }
                bool ownWindow=overlayOwnsInput&&views.Gui.Expanded?.Item==route.Item&&
                    mounted.Values.Any(m=>m.Root==overlayFocus&&m.Definition.Mount.Surface==ViewSurface.FloatingDetail&&
                        m.Map==containers[ViewSurface.Map]&&m.Bar==containers[ViewSurface.MapTopBar]&&m.Member==RoleTable.Instance?.Id);
                if(MapInputBlocked()&&!ownWindow&&(reader==null||reader!=ActiveMarket?.ToolHost))continue;
            }
            if(route.Item.Handle==views.Navigation?.LobbyToolbox&&!lobbyToolboxVisible)continue;
            if(!containers.TryGetValue(spec.Host,out var parent)||(reader??parent) is not RectTransform host||host==null)continue;
            var tools=entries.Where(e=>e.Entry.Toolbar==route.Key&&(e.Entry.DetailView==null&&e.Entry is not GuiMapTool||e.Context.Scope.Equals(route.Context.Scope))).ToArray();
            if(reader!=null)tools=tools.Where(e=>e.Entry is GuiMapTool {Browsing:true}).ToArray();
            if(tools.Length==0)continue;
            if(floating.TryGetValue(route.Key,out var b)&&(b==null||b.transform.parent!=host||!b.Matches(route)))
            {if(b!=null)b.Retire();b=null;}
            if(b==null)
            {
                b=floating[route.Key]=FloatingToolbar.Create(host,views.Gui,route,FloatingIcon,Result,keep.Count);
                if(ActiveMarket!=null)navigationRoot=null;
            }
            b.DetailLayoutChanged=SetFloatingFocus;
            keep.Add(route.Key);b.Sync(tools,iconGeneration);
            if(spec.Host==ViewSurface.BattleHud){battleToolbarMounted=true;battleBar=b;SyncForcedVisibility();}
            if(b.Detail!=null){floatingDetail=b.Detail;if(b.transform.GetSiblingIndex()!=host.childCount-1)b.transform.SetAsLastSibling();}
        }
        if(views.Gui.Expanded is {} open&&(!keep.Contains(open.Key)||!buttons.Any(b=>b.Item==open.Item&&b.Context.Scope.Equals(open.Context.Scope))))
            views.Gui.CollapseFloating();
        foreach(string key in floating.Keys.Where(k=>!keep.Contains(k)).ToArray())
        {var b=floating[key];if(b!=null)b.Retire();floating.Remove(key);if(ActiveMarket!=null)navigationRoot=null;}
    }
    private void SetFloatingFocus()
    {
        var item=views.Gui.Detail?.Item;
        if(item==null){focusedTool=null;return;}
        var bar=floating.Values.FirstOrDefault(b=>b!=null&&b.Detail!=null);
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
        if(views.Gui.Detail==null){views.Gui.CollapseFloating();return;}
        var window=mounted.Values.FirstOrDefault(m=>m.Definition.Mount.Surface==ViewSurface.FloatingDetail&&views.Gui.CanMountDetail(m.Instance.View,m.Instance.Context.Scope));
        if(window!=null&&views.Gui.Expanded?.Entry is GuiFloatingButtonSpec {Host:ViewSurface.Map}&&!MapInteractive(window.Instance))return;
        if(window!=null&&views.IsCurrent(window.Instance)&&window.Instance.Components.TryGetValue("Back",out var back)&&back.Enabled)
        {Result(views.Input(window.Instance,"Back"));return;}
        views.Gui.CloseFloatingDetail();
    }
}
