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
        internal string TipHint="",TipCaption="",TipReason="";
        internal bool TipReady,TipInitialized;
    }
    private readonly Dictionary<string,MapSlot> mapSlots=new(StringComparer.Ordinal);
    private readonly GuiResourceSet<string,Sprite> mapIcons=new();
    private readonly HashSet<string> mapKeep=new(StringComparer.Ordinal);
    private readonly List<string> staleMapKeys=new();
    private void RemoveMap(string key)
    {
        mapIcons.Remove(key);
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
        var button=NativeSlotButton.Create(action?null:original,original.parent,"Map."+route.Key,route.Entry.Title,action?route.Entry.Theme:null);
        // Position relative to the measured native strip. Do not move its children or copy listeners.
        button.gameObject.AddComponent<LayoutElement>().ignoreLayout=true;
        var native=original.GetComponent<ButtonManager>();
        // CardBack's normal frame is a sibling of Normal and Highlight. The
        // state-layer copy alone would leave a floating icon until hover.
        if(!action&&original.Find("Background")?.GetComponent<Image>() is {} frame&&frame.sprite!=null)
        {
            var plate=Decor(button.transform,"Background");
            plate.SetAsFirstSibling();plate.anchorMin=Vector2.zero;plate.anchorMax=Vector2.one;
            plate.offsetMin=plate.offsetMax=Vector2.zero;
            var image=plate.gameObject.AddComponent<Image>();image.raycastTarget=false;
            image.sprite=frame.sprite;image.type=frame.type;image.color=frame.color;
            image.preserveAspect=frame.preserveAspect;
        }
        if(native!=null&&native.buttonIcon!=null)
            foreach(var i in button.GetComponentsInChildren<Image>(true))
                if(i.sprite==native.buttonIcon)i.enabled=false;
        var art=Decor(button.transform,"ProviderIcon");
        art.anchorMin=new Vector2(.24f,.24f);art.anchorMax=new Vector2(.76f,.76f);art.offsetMin=art.offsetMax=Vector2.zero;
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
    private void SyncMap(Transform? host,Func<GuiCatalog.Route,string,ResourceLease<Sprite>?> load,long generation,Func<bool> blocked)
    {
        mapKeep.Clear();
        if(host!=null&&host.Find("Content/Buttons/CardBack") is RectTransform original&&original.parent is RectTransform strip&&strip.gameObject.activeInHierarchy)
        {
            // Measure only visible native same-row buttons. Never include Aura slots, ornaments, or the offset EndSlot.
            var originalCenter=(Vector2)strip.InverseTransformPoint(original.TransformPoint(original.rect.center));
            float width=Mathf.Max(36,original.rect.width*Mathf.Abs(original.localScale.x)),height=Mathf.Max(36,original.rect.height*Mathf.Abs(original.localScale.y));
            float spacing=strip.TryGetComponent<HorizontalLayoutGroup>(out var layout)?layout.spacing:0f;
            float pitch=Mathf.Max(width*.75f,width+spacing);
            bool hasRefRow=original.gameObject.activeInHierarchy;
            float left=float.PositiveInfinity,right=float.NegativeInfinity,bottom=float.PositiveInfinity;
            float leftY=originalCenter.y,leftWidth=width;
            for(int i=0,count=strip.childCount;i<count;i++)
            {
                if(strip.GetChild(i) is not RectTransform native||!native.gameObject.activeInHierarchy||
                    native.name=="EndSlot"||native.name.StartsWith("Aura.",StringComparison.Ordinal)||
                    native.TryGetComponent<NativeSlotButton>(out _)||!native.TryGetComponent<ButtonManager>(out _))continue;
                var center=(Vector2)strip.InverseTransformPoint(native.TransformPoint(native.rect.center));
                if(hasRefRow&&Mathf.Abs(center.y-originalCenter.y)>height*.5f)continue;
                float nativeWidth=Mathf.Max(36,native.rect.width*Mathf.Abs(native.localScale.x));
                if(center.x<left){left=center.x;leftY=center.y;leftWidth=nativeWidth;}
                if(center.x>right)right=center.x;
                if(center.y<bottom)bottom=center.y;
            }
            if(float.IsInfinity(left))
            {
                left=right=originalCenter.x;leftY=bottom=originalCenter.y;leftWidth=width;
            }
            float firstStep=Mathf.Max((leftWidth+width)*.5f*.75f,(leftWidth+width)*.5f+spacing);
            float firstX=left-firstStep;
            int slotCount=0;
            float actionY=bottom-height*.5f-6;
            SyncMapArea(GuiArea.MapTopBar,false,original,strip,load,generation,blocked,width,height,pitch,firstX,leftY,right,ref slotCount,ref actionY);
            SyncMapArea(GuiArea.MapAction,true,original,strip,load,generation,blocked,width,height,pitch,firstX,leftY,right,ref slotCount,ref actionY);
        }
        if(mapSlots.Count>mapKeep.Count)
        {
            staleMapKeys.Clear();
            foreach(string key in mapSlots.Keys)
                if(!mapKeep.Contains(key))staleMapKeys.Add(key);
            for(int i=0,count=staleMapKeys.Count;i<count;i++)RemoveMap(staleMapKeys[i]);
            staleMapKeys.Clear();
        }
    }
    private void SyncMapArea(GuiArea area,bool action,RectTransform original,RectTransform strip,
        Func<GuiCatalog.Route,string,ResourceLease<Sprite>?> load,long generation,Func<bool> blocked,
        float width,float height,float pitch,float firstX,float leftY,float right,ref int slotCount,ref float actionY)
    {
        var routes=catalog.Routes(area);
        if(routes is IReadOnlyList<GuiCatalog.Route> list)
        {
            for(int i=0,count=list.Count;i<count;i++)
                PlaceMapSlot(list[i],action,original,strip,load,generation,blocked,width,height,pitch,firstX,leftY,right,ref slotCount,ref actionY);
            return;
        }
        foreach(var route in routes)
            PlaceMapSlot(route,action,original,strip,load,generation,blocked,width,height,pitch,firstX,leftY,right,ref slotCount,ref actionY);
    }
    private void PlaceMapSlot(GuiCatalog.Route route,bool action,RectTransform original,RectTransform strip,
        Func<GuiCatalog.Route,string,ResourceLease<Sprite>?> load,long generation,Func<bool> blocked,
        float width,float height,float pitch,float firstX,float leftY,float right,ref int slotCount,ref float actionY)
    {
        if(!mapSlots.TryGetValue(route.Key,out var slot)||slot.Button==null||slot.Template!=original||
           slot.Route.Item!=route.Item||!slot.Route.Context.Scope.Equals(route.Context.Scope))
        {RemoveMap(route.Key);slot=mapSlots[route.Key]=MakeMap(original,route,blocked);}
        mapKeep.Add(route.Key);
        var state=catalog.State(route);
        if(slot.Generation!=generation||slot.IconKey!=state.Icon)
        {
            slot.Icon.sprite=mapIcons.Replace(route.Key,action?null:load(route,state.Icon));
            slot.IconKey=state.Icon;
            slot.Icon.enabled=slot.Icon.sprite!=null;slot.Generation=generation;
        }
        slot.Button.Caption(slot.Icon.enabled?"":state.Caption.Length==0?route.Entry.Title:state.Caption);
        slot.Button.interactable=state.Enabled&&!blocked();
        if(blocked())slot.Tip.transform.parent.gameObject.SetActive(false);
        if(!slot.TipInitialized||slot.TipHint!=state.Hint||slot.TipCaption!=state.Caption||
            slot.TipReason!=state.DisabledReason||slot.TipReady!=state.Enabled)
        {
            slot.TipHint=state.Hint;slot.TipCaption=state.Caption;
            slot.TipReason=state.DisabledReason;slot.TipReady=state.Enabled;slot.TipInitialized=true;
            slot.Tip.text=EntryBadge.Hint(route,state);
        }
        EntryBadge.Set(slot.Button.transform,state.Count);
        var rect=(RectTransform)slot.Button.transform;
        rect.anchorMin=rect.anchorMax=strip.pivot;rect.localScale=Vector3.one;
        rect.sizeDelta=action?new Vector2(238,44):new Vector2(width,height);
        if(action)
        {
            rect.pivot=Vector2.one;rect.anchoredPosition=new Vector2(right+pitch*.5f,actionY);actionY-=49;
        }
        else
        {
            rect.pivot=new Vector2(.5f,.5f);rect.anchoredPosition=new Vector2(firstX-slotCount*pitch,leftY);
            float inset=Mathf.Max(0,(width-pitch)*.5f);
            slot.Button.targetGraphic.raycastPadding=new Vector4(inset,inset,inset,inset);
            slotCount++;
        }
    }
}
