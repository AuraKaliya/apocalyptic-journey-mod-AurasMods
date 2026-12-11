using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Michsky.MUIP;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UIManager=Witch.UI.UIManager;

namespace Aura.Core.GUI;

internal static class EntryBadge
{
    internal static void Set(Transform parent,int count,bool dot=false)
    {
        var mark=parent.Find("AuraCount");
        if(mark==null&&count<=0)return;
        if(mark==null)
        {
            var rect=(RectTransform)new GameObject("AuraCount",typeof(RectTransform)).transform;
            rect.gameObject.layer=parent.gameObject.layer;rect.SetParent(parent,false);
            rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.one;
            rect.anchoredPosition=new Vector2(2,2);rect.sizeDelta=dot?new Vector2(15,15):new Vector2(28,23);
            var back=rect.gameObject.AddComponent<Image>();back.raycastTarget=false;back.color=new Color(.75f,.09f,.14f);
            var label=(RectTransform)new GameObject("Count",typeof(RectTransform)).transform;
            label.SetParent(rect,false);label.gameObject.layer=rect.gameObject.layer;
            label.anchorMin=Vector2.zero;label.anchorMax=Vector2.one;label.offsetMin=label.offsetMax=Vector2.zero;
            var text=label.gameObject.AddComponent<TextMeshProUGUI>();text.fontSize=16;text.alignment=TextAlignmentOptions.Center;text.raycastTarget=false;
            mark=rect;
        }
        mark.gameObject.SetActive(count>0);
        if(count>0)mark.GetComponentInChildren<TMP_Text>(true).text=dot?"":count>99?"99+":count.ToString();
    }
    internal static string Hint(GuiCatalog.Route route,GuiEntryState state)
        =>(state.Hint.Length==0?(state.Caption.Length==0?route.Entry.Title:state.Caption):state.Hint)+(state.Enabled?"":"　"+state.DisabledReason);
}

internal sealed partial class NativeSlots
{
    private sealed class MapSlot
    {
        internal NativeSlotButton Button=null!;
        internal GuiCatalog.Route Route=null!;
        internal RectTransform Template=null!;
        internal Image Icon=null!;
        internal TMP_Text Tip=null!;
        internal long Generation=-1;
        internal string IconKey="";
    }
    private readonly Dictionary<string,MapSlot> mapSlots=new(StringComparer.Ordinal);
    private void RemoveMap(string key)
    {
        if(!mapSlots.Remove(key,out var slot)||slot.Button==null)return;
        slot.Button.gameObject.SetActive(false);UnityEngine.Object.Destroy(slot.Button.gameObject);
    }
    private static RectTransform Decor(Transform parent,string name)
    {
        var rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
        rect.gameObject.layer=parent.gameObject.layer;rect.SetParent(parent,false);return rect;
    }
    private MapSlot MakeMap(RectTransform original,GuiCatalog.Route route,Func<bool> blocked)
    {
        bool action=route.Entry.Area==GuiArea.MapAction;
        var button=NativeSlotButton.Create(action?null:original,original.parent,"Map."+route.Key,route.Entry.Title,route.Entry.Theme);
        // Position relative to the measured native strip. Do not move its children or copy listeners.
        button.gameObject.AddComponent<LayoutElement>().ignoreLayout=true;
        var native=original.GetComponent<ButtonManager>();
        if(native!=null&&native.buttonIcon!=null)
            foreach(var i in button.GetComponentsInChildren<Image>(true))
                if(i.sprite==native.buttonIcon)i.enabled=false;
        var art=Decor(button.transform,"ProviderIcon");
        art.anchorMin=new Vector2(.14f,.14f);art.anchorMax=new Vector2(.86f,.86f);art.offsetMin=art.offsetMax=Vector2.zero;
        var icon=art.gameObject.AddComponent<Image>();icon.raycastTarget=false;icon.preserveAspect=true;
        var tip=Decor(button.transform,"Hint");tip.anchorMin=tip.anchorMax=new Vector2(1,0);tip.pivot=Vector2.one;
        tip.anchoredPosition=new Vector2(0,-6);tip.sizeDelta=new Vector2(260,54);
        var bg=tip.gameObject.AddComponent<Image>();bg.color=new Color(.09f,.065f,.14f,.98f);bg.raycastTarget=false;
        var label=Decor(tip,"Label");label.anchorMin=Vector2.zero;label.anchorMax=Vector2.one;
        label.offsetMin=new Vector2(7,3);label.offsetMax=-label.offsetMin;
        var text=label.gameObject.AddComponent<TextMeshProUGUI>();text.alignment=TextAlignmentOptions.Center;
        text.enableAutoSizing=true;text.fontSizeMin=14;text.fontSizeMax=21;text.richText=false;text.raycastTarget=false;
        tip.gameObject.SetActive(false);
        var hint=button.gameObject.AddComponent<FloatingHint>();
        hint.Show=()=>{if(tip!=null){button.transform.SetAsLastSibling();tip.gameObject.SetActive(true);}};
        hint.Hide=()=>{if(tip!=null)tip.gameObject.SetActive(false);};
        var slot=new MapSlot{Button=button,Route=route,Template=original,Icon=icon,Tip=text};
        button.onClick.AddListener(()=>{
            if(blocked()||!mapSlots.TryGetValue(route.Key,out var live)||live!=slot||button==null||!button.isActiveAndEnabled)return;
            var ui=UIManager.Instance;
            if(ui==null||NativeMapTopBar.Visible(ui)?.transform.Find("Content/Buttons/CardBack")!=original)return;
            submit(catalog.Invoke(route));
        });
        return slot;
    }
    private void SyncMap(Transform? host,Func<GuiCatalog.Route,string,Sprite?> load,long generation,Func<bool> blocked)
    {
        var keep=new HashSet<string>(StringComparer.Ordinal);
        if(host!=null&&host.Find("Content/Buttons/CardBack") is RectTransform original&&original.parent is RectTransform strip&&strip.gameObject.activeInHierarchy)
        {
            float left=float.PositiveInfinity,right=float.NegativeInfinity,top=float.NegativeInfinity,bottom=float.PositiveInfinity;
            var corners=new Vector3[4];
            foreach(Transform child in strip)
            {
                if(child is not RectTransform native||!child.gameObject.activeInHierarchy||child.GetComponent<NativeSlotButton>()!=null)continue;
                native.GetWorldCorners(corners);
                foreach(var c in corners)
                {
                    var p=strip.InverseTransformPoint(c);
                    left=Mathf.Min(left,p.x);right=Mathf.Max(right,p.x);top=Mathf.Max(top,p.y);bottom=Mathf.Min(bottom,p.y);
                }
            }
            if(float.IsInfinity(left)){left=original.localPosition.x;right=strip.rect.xMax;top=strip.rect.yMax;bottom=top-original.rect.height;}
            float width=Mathf.Max(36,original.rect.width*Mathf.Abs(original.localScale.x)),height=Mathf.Max(36,original.rect.height*Mathf.Abs(original.localScale.y));
            float x=left-5,y=bottom-7;
            foreach(var route in catalog.Routes(GuiArea.MapTopBar).Concat(catalog.Routes(GuiArea.MapAction)))
            {
                if(!mapSlots.TryGetValue(route.Key,out var slot)||slot.Button==null||slot.Template!=original||
                   slot.Route.Item!=route.Item||!slot.Route.Context.Scope.Equals(route.Context.Scope))
                {RemoveMap(route.Key);slot=mapSlots[route.Key]=MakeMap(original,route,blocked);}
                keep.Add(route.Key);
                var state=catalog.State(route);
                bool action=route.Entry.Area==GuiArea.MapAction;
                if(slot.Generation!=generation||slot.IconKey!=state.Icon)
                {
                    slot.IconKey=state.Icon;
                    slot.Icon.sprite=action?null:load(route,state.Icon);
                    slot.Icon.enabled=slot.Icon.sprite!=null;slot.Generation=generation;
                }
                slot.Button.Caption(slot.Icon.enabled?"":state.Caption.Length==0?route.Entry.Title:state.Caption);
                slot.Button.interactable=state.Enabled&&!blocked();
                if(blocked())slot.Tip.transform.parent.gameObject.SetActive(false);
                slot.Tip.text=EntryBadge.Hint(route,state);
                EntryBadge.Set(slot.Button.transform,state.Count);
                var rect=(RectTransform)slot.Button.transform;
                rect.anchorMin=rect.anchorMax=strip.pivot;rect.pivot=Vector2.one;rect.localScale=Vector3.one;
                rect.sizeDelta=action?new Vector2(238,44):new Vector2(width,height);
                rect.anchoredPosition=action?new Vector2(right,y):new Vector2(x,(top+bottom+height)*.5f);
                if(action)y-=49;else x-=width+5;
            }
        }
        foreach(string key in mapSlots.Keys.Where(k=>!keep.Contains(k)).ToArray())RemoveMap(key);
    }
}
