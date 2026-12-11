using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private readonly Dictionary<string,FloatingToolbar> floating=new(StringComparer.Ordinal);
    private Transform? floatingDetail;
    private bool lobbyToolboxVisible,battleToolbarMounted;
    private GuiCatalog.Item? focusedTool;
    private readonly Dictionary<string,Sprite?> customIcons=new(StringComparer.Ordinal);
    private Func<ScopeRef,string,string?> guiEntryArtwork=null!;
    private Func<long> guiIconRevision=null!;
    private long iconCatalog=-1,lastIconStyle=-1,iconGeneration;
    private void ReleaseFloatingIcons()
    {foreach(var sprite in customIcons.Values)if(sprite!=null){Destroy(sprite.texture);Destroy(sprite);}customIcons.Clear();}
    private void ClearFloating()
    {
        views.Gui.CollapseFloating();
        foreach(var b in floating.Values)if(b!=null){b.gameObject.SetActive(false);Destroy(b.gameObject);}
        floating.Clear();floatingDetail=null;focusedTool=null;battleToolbarMounted=false;ReleaseFloatingIcons();
    }
    private Sprite? FloatingIcon(GuiCatalog.Route entry)=>FloatingIcon(entry,views.Gui.State(entry).Icon);
    private Sprite? FloatingIcon(GuiCatalog.Route entry,string dynamicIcon)
    {
        var overridePath=guiEntryArtwork(entry.Context.Scope,entry.Key);
        if(overridePath!=null&&LoadFloatingIcon(overridePath) is {} selected)return selected;
        string key=dynamicIcon.Length!=0?dynamicIcon:entry.Entry.Icon;
        if(!key.Contains("/"))return SettingsIcon(key);
        var found=resource(entry.Item.Owner,key,entry.Context.Scope);
        return found.IsSuccess?LoadFloatingIcon(found.Value):null;
    }
    private Sprite? LoadFloatingIcon(string path)
    {
        if(GameMedia.TryResolveAddress(path,out var kind,out var key))
            return kind==ResourceKind.Image?ResourceLoader.Load<Sprite>(key):null;
        if(customIcons.TryGetValue(path,out var sprite))return sprite;
        Texture2D? texture=null;
        try
        {
            if(!File.Exists(path)||new FileInfo(path).Length>4194304)return null;
            var bytes=File.ReadAllBytes(path);
            texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
            if(texture.LoadImage(bytes,true))
                sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
        }
        catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or UnityException)
        {Diag.For(log,"view.media-unavailable")?.Write(("reason",e.GetBaseException()));}
        finally{if(sprite==null&&texture!=null)Destroy(texture);}
        customIcons[path]=sprite;return sprite;
    }
    private bool MapInteractive(ViewHost.Instance source)
    {
        if(!mounted.TryGetValue((source.View.Id,source.Context.Scope),out var live)||!ReferenceEquals(live.Instance,source)||
            live.Map==null||live.Bar==null||!source.Owner.HasLocalPlayer||source.Owner.LocalPlayer.Id!=live.Member||
            modal!=null||views.Gui.InputBusy?.Invoke()==true||overlayOwnsInput&&overlayFocus!=live.Root)return false;
        var ui=Witch.UI.UIManager.Instance;
        return ui!=null&&RoleTable.Instance?.Id==live.Member&&NativeMapTopBar.Visible(ui)?.transform==live.Bar&&
               ui.GetUI<Witch.UI.Window.MapSelectUI>("MapSelectUI")?.transform==live.Map;
    }
    private bool MapInputBlocked()=>modal!=null||overlayOwnsInput||views.Gui.InputBusy?.Invoke()==true;
    private void RefreshEntryIcons()
    {
        long revision=resourceRevision(),style=guiIconRevision();
        if(iconCatalog!=revision||lastIconStyle!=style)
        {
            ReleaseFloatingIcons();iconCatalog=revision;lastIconStyle=style;iconGeneration++;
        }
    }
    private void SyncFloating()
    {
        floatingDetail=null;battleToolbarMounted=false;
        if(floating.Count==0&&!views.Gui.Has(GuiArea.FloatingButton))return;
        var buttons=views.Gui.Routes(GuiArea.FloatingButton);
        var entries=views.Gui.Routes(GuiArea.Toolbox);
        var keep=new HashSet<string>(StringComparer.Ordinal);
        foreach(var route in buttons)
        {
            var spec=(GuiFloatingButtonSpec)route.Entry;
            if(spec.Host==ViewSurface.Map&&(containers[ViewSurface.MapTopBar]==null||MapInputBlocked()))continue;
            if(route.Item.Handle==views.Navigation?.LobbyToolbox&&!lobbyToolboxVisible)continue;
            if(!containers.TryGetValue(spec.Host,out var parent)||parent is not RectTransform host||host==null)continue;
            var tools=entries.Where(e=>e.Entry.Toolbar==route.Key&&(e.Entry.DetailView==null&&e.Entry is not GuiMapTool||e.Context.Scope.Equals(route.Context.Scope))).ToArray();
            if(tools.Length==0)continue;
            if(floating.TryGetValue(route.Key,out var b)&&(b==null||b.transform.parent!=host||!b.Matches(route)))
            {if(b!=null){b.gameObject.SetActive(false);Destroy(b.gameObject);}b=null;}
            if(b==null)b=floating[route.Key]=FloatingToolbar.Create(host,views.Gui,route,FloatingIcon,Result,keep.Count);
            keep.Add(route.Key);b.Sync(tools,iconGeneration);
            if(spec.Host==ViewSurface.BattleHud)battleToolbarMounted=true;
            if(b.Detail!=null)floatingDetail=b.Detail;
        }
        if(views.Gui.Expanded is {} open&&(!keep.Contains(open.Key)||!buttons.Any(b=>b.Item==open.Item&&b.Context.Scope.Equals(open.Context.Scope))))
            views.Gui.CollapseFloating();
        foreach(string key in floating.Keys.Where(k=>!keep.Contains(k)).ToArray())
        {var b=floating[key];if(b!=null){b.gameObject.SetActive(false);Destroy(b.gameObject);}floating.Remove(key);}
        if(floating.Count==0&&containers[ViewSurface.MapTopBar]==null&&customIcons.Count!=0){ReleaseFloatingIcons();iconGeneration++;}
    }
    private void SetFloatingFocus()
    {
        var item=views.Gui.Detail?.Item;
        if(item==null){focusedTool=null;return;}
        var bar=floating.Values.FirstOrDefault(b=>b!=null&&b.Detail!=null);
        var button=bar?.ActiveTool;
        if(button==null||bar==null||modal!=null||overlayOwnsInput)return;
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
