using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private Mounted? settingsDirectory,settingsDetail;
    private readonly Dictionary<string,Sprite?> settingsIcons=new(StringComparer.Ordinal);
    private Sprite? SettingsIcon(string name)
    {
        if(name.Length==0)return null;
        if(settingsIcons.TryGetValue(name,out var sprite))return sprite;
        using var stream=typeof(UnityViewHost).Assembly.GetManifestResourceStream("Aura.Core.GUI.Icons."+name+".png");
        if(stream==null)return null;
        using var bytes=new MemoryStream();stream.CopyTo(bytes);
        var texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
        if(texture.LoadImage(bytes.ToArray(),true))
            sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),new Vector2(.5f,.5f),100,0,SpriteMeshType.FullRect);
        else Destroy(texture);
        settingsIcons[name]=sprite;return sprite;
    }
    private const string CategoryIconPrefix="settings.category/";
    private void AddSettingsIcon(GameObject parent,string key,Widget? widget=null)
    {
        var icon=Node("Icon",parent.transform);
        Rect(icon,new ViewRect(0,.5f,0,.5f,9,-12,33,12));
        if(key.Contains("/")&&widget!=null)
        {
            var artwork=Node("Artwork",icon.transform);
            Stretch(artwork);
            BindMedia(artwork,widget,key,ComponentKind.Image);
            return;
        }
        var sprite=SettingsIcon(key);
        if(sprite==null)return;
        var graphic=icon.AddComponent<Image>();graphic.sprite=sprite;graphic.preserveAspect=true;graphic.raycastTarget=false;
        graphic.color=new Color(.87f,.78f,.59f);
    }
    private static void SizeSettingsCell(GameObject cell,int index)
    {
        if(!cell.activeSelf)return;
        var size=cell.GetComponent<LayoutElement>()??cell.AddComponent<LayoutElement>();
        size.layoutPriority=3;size.minWidth=index==0?0:68;size.preferredWidth=0;size.flexibleWidth=index==0?3:1;
    }
    private void ReleaseSettingsIcons()
    {
        foreach(var sprite in settingsIcons.Values)if(sprite!=null){var texture=sprite.texture;Destroy(sprite);Destroy(texture);}
        settingsIcons.Clear();
    }
    private void SetSettingsFocus()
    {
        var active=mounted.Values.FirstOrDefault(m=>m.Definition.Mount.Surface==ViewSurface.SettingsPage&&m.Root!=null&&m.Root.activeInHierarchy);
        bool entering=!ReferenceEquals(active,settingsDirectory);
        settingsDirectory=active;
        settingsDetail=mounted.Values.FirstOrDefault(m=>m.Definition.Mount.Surface==ViewSurface.SettingsDetail&&m.Root!=null&&m.Root.activeInHierarchy);
        if(active==null||modal!=null||overlayOwnsInput)return;
        var current=SelectedObject;
        if(!entering&&current!=null&&current.activeInHierarchy&&current.GetComponentInParent<Selectable>() is {} live&&live.IsInteractable())return;
        var nestedFocus=settingsDetail?.Root.GetComponentsInChildren<Selectable>().FirstOrDefault(c=>c.IsInteractable());
        var back=NativeBack();
        if(!entering && nestedFocus!=null){nestedFocus.Select();return;}
        if(!entering && back is {} target&&target.Window.Widgets.TryGetValue(target.Key,out var link))
        {EventSystem.current?.SetSelectedGameObject(link.Object);return;}
        var category=active.Widgets.Values.FirstOrDefault(w=>IsCategory(w.Data)&&w.Data.Fraction>0);
        var first=category?.Object??active.Root.GetComponentInChildren<Selectable>()?.gameObject;
        if(first!=null)EventSystem.current?.SetSelectedGameObject(first);
    }
    private static bool IsCategory(ViewComponent node)=>node.Kind==ComponentKind.Button&&
        (node.Resource=="settings.category"||node.Resource.StartsWith("settings.category/",StringComparison.Ordinal));
    private void BindConfirmedInput(Widget widget,TMP_InputField input,GameObject viewport,ViewTheme theme)
    {
        var apply=Node("确认",input.transform);var cancel=Node("取消",input.transform);
        void SetEditing(bool editing)
        {
            apply.SetActive(editing);cancel.SetActive(editing);
            ((RectTransform)viewport.transform).offsetMax=new Vector2(editing?-70:-9,0);
        }
        void Reset(){input.SetTextWithoutNotify(widget.Data.Text);SetEditing(false);}
        void Submit(string value)
        {
            if(input.wasCanceled||!Live(widget)||!widget.Data.Enabled)return;
            if(value!=widget.Data.Text)
            {
                var result=views.Input(widget.Binding,widget.Data.Key,value);Result(result);
                if(!result.IsSuccess){Reset();return;}
            }
            SetEditing(false);
        }
        void SmallButton(GameObject obj,int right,string caption,UnityEngine.Events.UnityAction click)
        {
            Rect(obj,new ViewRect(1,0,1,1,right-31,2,right,-2));var graphic=obj.AddComponent<Image>();
            graphic.color=ColorOf(theme.Accent,Color.gray);var b=obj.AddComponent<Button>();b.targetGraphic=graphic;
            var label=Node("Label",obj.transform);Stretch(label);Text(label,caption,theme,true);b.onClick.AddListener(click);
        }
        SmallButton(apply,-33,"✓",()=>Submit(input.text));SmallButton(cancel,-1,"×",Reset);
        input.onValueChanged.AddListener(value=>SetEditing(value!=widget.Data.Text));
        input.onSubmit.AddListener(Submit);
        input.onEndEdit.AddListener(_=>{if(input.wasCanceled)Reset();});
        SetEditing(false);
    }
    private bool NativeFieldFocused()=>settingsDirectory?.Root!=null&&nativeSlots.SettingsPage!=null&&
        SelectedObject?.GetComponentInParent<TMP_InputField>() is {isFocused:true} field&&
        field.transform.IsChildOf(nativeSlots.SettingsPage);
    private (Mounted Window,string Key)? NativeBack()
    {
        if(nativeSlots.SettingsPage==null)return null;
        (Mounted,string)? Target(Mounted? window)
        {
            if(window==null||!views.IsCurrent(window.Instance))return null;
            var root=window.Instance.Root;
            string? key=root.Kind==ComponentKind.SettingsColumns&&root.Resource.Length!=0?root.Resource:window.Definition.BackKey;
            return key!=null&&window.Instance.Components.TryGetValue(key,out var button)&&button.Kind==ComponentKind.Button&&button.Enabled?(window,key):null;
        }
        return Target(settingsDetail)??Target(settingsDirectory);
    }
    private void SettingsSearchShortcut()
    {
        if(Keyboard.current?.slashKey.wasPressedThisFrame!=true||modal!=null||overlayOwnsInput||NativeFieldFocused()||
           nativeSlots.SettingsPage==null||settingsDirectory==null)return;
        var field=settingsDirectory.Widgets.Values.FirstOrDefault(w=>w.Data.Kind==ComponentKind.Search)?.Object.GetComponent<TMP_InputField>();
        if(field!=null&&field.isActiveAndEnabled){field.Select();field.ActivateInputField();}
    }
}

/// <summary>Restore only after Unity has laid out the rows. The scroll identity and target are independent of their display text.</summary>
internal sealed class SettingsListPosition : MonoBehaviour
{
    private ScrollRect scroll=null!;
    private NativeSettingsTab session=null!;
    private long generation;
    private string key="",target="";
    private float restore;
    internal Func<bool>? CanFocus;
    internal void Bind(NativeSettingsTab host,ScrollRect list,string identity)
    {
        session=host;scroll=list;key=identity;generation=host.Session;
        restore=host.ScrollPositions.TryGetValue(key,out var saved)?saved:1;
        scroll.onValueChanged.AddListener(_=>{
            if(!enabled&&generation==session.Session&&gameObject.activeInHierarchy)
                session.ScrollPositions[key]=scroll.verticalNormalizedPosition;
        });
    }
    internal void Locate(string value)
    {
        if(!enabled)restore=scroll.verticalNormalizedPosition;
        target=value;enabled=true;
    }
    private void LateUpdate()
    {
        if(session==null||generation!=session.Session||scroll.content==null){enabled=false;return;}
        Canvas.ForceUpdateCanvases();
        scroll.verticalNormalizedPosition=restore;
        if(target.Length!=0)
        {
            RectTransform? row=null;
            foreach(RectTransform child in scroll.content)if(child.name==target&&child.gameObject.activeSelf){row=child;break;}
            if(row!=null)
            {
                var viewport=scroll.viewport;
                float height=scroll.content.rect.height-viewport.rect.height;
                var center=viewport.InverseTransformPoint(row.TransformPoint(row.rect.center));
                if(height>0&&(center.y-row.rect.height*.5f<viewport.rect.yMin||center.y+row.rect.height*.5f>viewport.rect.yMax))
                    scroll.verticalNormalizedPosition=Mathf.Clamp01(restore+(center.y-viewport.rect.center.y)/height);
                var control=row.GetComponentsInChildren<Selectable>().FirstOrDefault(c=>c.IsInteractable());
                if(control!=null&&CanFocus?.Invoke()==true)EventSystem.current?.SetSelectedGameObject(control.gameObject);
            }
        }
        enabled=false;session.ScrollPositions[key]=scroll.verticalNormalizedPosition;
    }
}
