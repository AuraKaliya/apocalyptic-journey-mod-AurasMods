using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Aura.Core.Presentation.Media;
using Michsky.MUIP;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.GUI;

/// <summary>Keep template artwork and local geometry, never the native root script or its serialized listeners.</summary>
internal sealed class NativeSlotButton : Button
{
    private CanvasGroup? normal,highlight,active;
    private bool currentTab;
    internal void SetTab(bool current)
    {currentTab=current;DoStateTransition(currentSelectionState,true);}
    private TMP_Text[] labels=Array.Empty<TMP_Text>();
    private string caption="";
    private LayoutElement? tabSize;
    internal void Caption(string title)
    {
        if(title==caption)return;
        caption=title;
        foreach(var text in labels)text.text=title;
        if(tabSize!=null)
        {
            float width=Mathf.Clamp(Mathf.Ceil(labels.Max(label=>label.GetPreferredValues(title).x))+32,150,202);
            tabSize.minWidth=tabSize.preferredWidth=width;
            ((RectTransform)transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,width);
        }
    }
    internal static NativeSlotButton Create(RectTransform? template,Transform parent,string id,string title,ViewTheme? theme,bool tab=false)
    {
        var root=new GameObject("Aura.Gui."+id,typeof(RectTransform));
        root.SetActive(false);
        try
        {
            root.layer=parent.gameObject.layer;
            var rect=(RectTransform)root.transform;
            rect.SetParent(parent,false);
            if(template!=null)CopyRect(template,rect);
            var hit=root.AddComponent<Image>();
            var slot=root.AddComponent<NativeSlotButton>();
            slot.targetGraphic=hit;
            var native=template?.GetComponent<ButtonManager>();
            if(native!=null&&native.normalCG!=null&&native.highlightCG!=null&&theme==null)
            {
                hit.color=Color.clear;
                slot.normal=Layer(native.normalCG,rect);
                slot.highlight=Layer(native.highlightCG,rect);
                if(tab&&native.disabledCG!=null)slot.active=Layer(native.disabledCG,rect);
                slot.transition=Transition.None;
            }
            else
            {
                var graphic=template?.GetComponent<Image>();
                var reference=template?.GetComponentInChildren<TMP_Text>(true);
                if(graphic!=null){hit.sprite=graphic.sprite;hit.type=graphic.type;}
                hit.color=theme!=null&&ColorUtility.TryParseHtmlString(theme.Accent,out var tint)?tint:
                    graphic!=null&&graphic.color.a>.15f?graphic.color:new Color(.26f,.18f,.14f,.94f);
                AddLabel(rect,reference,theme);
            }
            slot.labels=root.GetComponentsInChildren<TMP_Text>(true);
            if(slot.labels.Length==0)slot.labels=new[]{AddLabel(rect,native?.normalText,theme)};
            if(tab)
            {
                slot.tabSize=root.AddComponent<LayoutElement>();slot.tabSize.layoutPriority=4;
                foreach(var label in slot.labels)
                {
                    label.fontSize=label.fontSizeMax;label.margin=new Vector4(10,3,10,4);
                    label.overflowMode=TextOverflowModes.Ellipsis;
                }
                // The four built-in tabs have fixed-width 114px artwork inside each state.
                // Resize those frames along with the hit target and leave the icon geometry alone.
                foreach(var layer in new[]{slot.normal,slot.highlight,slot.active})
                    if(layer!=null&&layer.transform.Find("Background") is RectTransform frame)
                    {
                        frame.anchorMin=new Vector2(0,frame.anchorMin.y);frame.anchorMax=new Vector2(1,frame.anchorMax.y);
                        frame.offsetMin=new Vector2(0,frame.offsetMin.y);frame.offsetMax=new Vector2(0,frame.offsetMax.y);
                        if(frame.GetComponent<Image>() is {} image&&image.sprite!=null&&image.sprite.border!=Vector4.zero)
                            image.type=Image.Type.Sliced;
                    }
            }
            slot.Caption(title);
            root.SetActive(true);
            slot.DoStateTransition(SelectionState.Normal,true);
            return slot;
        }
        catch{root.SetActive(false);Object.Destroy(root);throw;}
    }
    private static void CopyRect(RectTransform source,RectTransform result)
    {
        result.anchorMin=source.anchorMin;result.anchorMax=source.anchorMax;result.pivot=source.pivot;
        result.sizeDelta=source.sizeDelta;result.anchoredPosition=source.anchoredPosition;result.localScale=source.localScale;
        result.localRotation=source.localRotation;
    }
    private static RectTransform Child(Transform root,string name)
    {
        var rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
        rect.gameObject.layer=root.gameObject.layer;rect.SetParent(root,false);
        rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
        return rect;
    }
    private static TMP_Text AddLabel(Transform parent,TMP_Text? source,ViewTheme? theme)
    {
        var text=Child(parent,"Label").gameObject.AddComponent<TextMeshProUGUI>();
        if(source!=null && source.font!=null){text.font=source.font;text.fontSharedMaterial=source.fontSharedMaterial;}
        text.alignment=TextAlignmentOptions.Center;text.richText=false;text.raycastTarget=false;
        text.color=theme!=null&&ColorUtility.TryParseHtmlString(theme.Foreground,out var tint)?tint:source!=null?source.color:Color.white;
        text.enableAutoSizing=true;text.fontSizeMin=14;text.fontSizeMax=theme?.FontSize??Mathf.Max(20,source!=null?source.fontSize:23);
        text.textWrappingMode=TextWrappingModes.NoWrap;
        return text;
    }
    private static CanvasGroup Layer(CanvasGroup native,RectTransform root)
    {
        var display=Child(root,native.name);
        var layer=display.gameObject.AddComponent<CanvasGroup>();layer.blocksRaycasts=false;
        void Copy(Transform src,RectTransform dst)
        {
            if(src.TryGetComponent<Image>(out var image)&&image.enabled&&image.sprite!=null)
            {
                var result=dst.gameObject.AddComponent<Image>();result.sprite=image.sprite;result.type=image.type;
                result.color=image.color;result.preserveAspect=image.preserveAspect;result.raycastTarget=false;
            }
            foreach(Transform part in src)
            {
                if(!part.gameObject.activeSelf||part is not RectTransform original||part.GetComponent<TMP_Text>()!=null)continue;
                var added=Child(dst,part.name);CopyRect(original,added);Copy(original,added);
            }
        }
        Copy(native.transform,display);
        AddLabel(display,native.GetComponentInChildren<TMP_Text>(true),null);
        return layer;
    }
    protected override void DoStateTransition(SelectionState state,bool instant)
    {
        if(normal==null||highlight==null){base.DoStateTransition(state,instant);return;}
        bool lit=state is SelectionState.Highlighted or SelectionState.Pressed or SelectionState.Selected;
        bool pressed=currentTab&&active!=null;
        if(active!=null)active.alpha=pressed?1:0;
        normal.alpha=pressed||lit?0:1;highlight.alpha=!pressed&&(lit||currentTab)?1:0;
    }
}

internal sealed partial class NativeSlots : IDisposable
{
    private readonly GuiCatalog catalog;
    private readonly Action<Result<Unit>> submit;
    private readonly Dictionary<string,(NativeSlotButton Button,GuiCatalog.Route Route)> slots=new(StringComparer.Ordinal);
    private readonly NativeSettingsTab tab;
    internal Transform? SettingsPage=>tab.Page;
    internal Transform? SettingsDetail=>tab.Detail;
    internal NativeSettingsTab SettingsSession=>tab;
    internal NativeSlots(GuiCatalog catalog,GuiNavigation navigation,Action<Result<Unit>> submit,Action<string> log)
    {this.catalog=catalog;this.submit=submit;tab=new NativeSettingsTab(navigation,submit,log);}

    private void Remove(string key)
    {
        if(!slots.Remove(key,out var pair)||pair.Button==null)return;
        pair.Button.gameObject.SetActive(false);Object.Destroy(pair.Button.gameObject);
    }
    internal void Sync(IReadOnlyDictionary<ViewSurface,Transform?> hosts,Func<GuiCatalog.Route,string,ResourceLease<Sprite>?> load,long generation,Func<bool> blocked)
    {
        catalog.CheckOpenTool();
        var keep=new HashSet<string>(StringComparer.Ordinal);
        hosts.TryGetValue(ViewSurface.Settings,out var settings);
        var page=settings!=null?settings.GetComponent<SettingUI>():null;
        tab.Sync(page);
        void SyncList(GuiArea area,ViewSurface surface,string path)
        {
            if(!catalog.Has(area)||!hosts.TryGetValue(surface,out var container)||container==null)return;
            var original=container.Find(path) as RectTransform;
            if(original==null||!original.parent.gameObject.activeInHierarchy)return;
            int order=0;
            foreach(var r in catalog.Routes(area))
            {
                var button=Attach(area+"/"+r.Key,original.parent,original,r.Entry.Title,r,keep);
                if(original.parent.GetComponent<LayoutGroup>()==null)
                    ((RectTransform)button.transform).anchoredPosition=original.anchoredPosition-Vector2.up*((order+1)*(original.rect.height+6));
                order++;
            }
        }
        hosts.TryGetValue(ViewSurface.MapTopBar,out var map);SyncMap(map,load,generation,blocked);
        SyncList(GuiArea.MainMenu,ViewSurface.Menu,"background/TextList/SettingTable");
        foreach(string key in slots.Keys.Where(k=>!keep.Contains(k)).ToArray())Remove(key);
    }
    private NativeSlotButton Attach(string key,Transform parent,RectTransform? template,string label,GuiCatalog.Route route,HashSet<string> keep)
    {
        keep.Add(key);
        if(slots.TryGetValue(key,out var old)&&old.Button!=null&&old.Button.transform.parent==parent&&
            old.Route.Item==route.Item&&old.Route.Context.Scope.Equals(route.Context.Scope))
        {old.Button.Caption(label);return old.Button;}
        Remove(key);
        var button=NativeSlotButton.Create(template,parent,key,label,route.Entry.Theme);
        if(route.Entry.Area!=GuiArea.MapTopBar)
        {
            var rect=(RectTransform)button.transform;
            var layout=button.gameObject.AddComponent<LayoutElement>();
            layout.preferredWidth=Mathf.Max(118,rect.rect.width);layout.minWidth=112;
            layout.preferredHeight=Mathf.Max(46,rect.rect.height);layout.minHeight=42;layout.flexibleHeight=0;
            if(parent.GetComponent<LayoutGroup>()==null)rect.sizeDelta=new Vector2(layout.preferredWidth,layout.preferredHeight);
        }
        button.onClick.AddListener(()=>{
            if(button==null||!button.isActiveAndEnabled||!slots.TryGetValue(key,out var live)||live.Button!=button)return;
            submit(catalog.Invoke(route));
        });
        slots[key]=(button,route);
        return button;
    }
    public void Dispose(){foreach(string k in mapSlots.Keys.ToArray())RemoveMap(k);mapIcons.Dispose();tab.Dispose();foreach(var key in slots.Keys.ToArray())Remove(key);}
}
