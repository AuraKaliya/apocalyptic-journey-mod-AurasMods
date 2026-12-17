using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal static class SettingsLayout
{
    internal static bool SameFieldAction(string previous,string next)
    {
        int at=previous.LastIndexOf('@');
        if(at<=0||next.LastIndexOf('@')!=at)return false;
        int end=previous.IndexOf('/',at+1);
        // Match the editor generation too. A change of player or scope must start with a fresh focus.
        return end>at+1&&next.IndexOf('/',at+1)==end&&string.CompareOrdinal(previous,0,next,0,end)==0;
    }

    // A resource row needs room for the current value and both localized action captions.
    internal static bool Stack(float width,int cells,bool resourceSelector=false)=>
        cells>1&&width<(resourceSelector?480+(cells-2)*120:420+(cells-2)*96);

    // Positive y is up in the viewport, and ScrollRect's vertical position is 1 at the top.
    internal static float Reveal(float position,float contentHeight,float bottom,float top,float itemBottom,float itemTop)
    {
        float overflow=contentHeight-(top-bottom);
        if(overflow<=0||top<=bottom||itemTop<=itemBottom)return position;
        float lower=itemBottom-bottom,upper=itemTop-top;
        // An oversized item already covering the viewport is as visible as it can be.
        float delta=lower<0&&upper<0?Math.Max(lower,upper):lower>0&&upper>0?Math.Min(lower,upper):0;
        return Math.Abs(delta)<.01f?position:Math.Clamp(position+delta/overflow,0,1);
    }
}

/// <summary>Choose the axis after the parent allocates width and before captions measure wrapped height.</summary>
internal sealed class AdaptiveSettingsRow : HorizontalOrVerticalLayoutGroup
{
    private bool stacked;
    internal bool ResourceSelector { get; set; }
    internal bool ToolHeader,ToolActions;
    public override void CalculateLayoutInputHorizontal()
    {
        base.CalculateLayoutInputHorizontal();
        // The header can wrap. Its compact actions must first report their combined width.
        CalcAlongAxis(0,!ToolActions);
    }
    public override void SetLayoutHorizontal()
    {
        stacked=ToolHeader
            ?rectChildren.Count>1&&rectTransform.rect.width<padding.horizontal+spacing+240+LayoutUtility.GetPreferredWidth(rectChildren[1])
            :!ToolActions&&SettingsLayout.Stack(rectTransform.rect.width,rectChildren.Count,ResourceSelector);
        if(!ToolHeader&&!ToolActions&&rectChildren.Count>=2&&rectChildren[1].TryGetComponent<LayoutElement>(out var field)
            &&field.minWidth>=216&&field.flexibleWidth==0)
            stacked|=rectTransform.rect.width<padding.horizontal+176+field.minWidth+(rectChildren.Count>2?56:8);
        if(!stacked)CalcAlongAxis(0,false);
        SetChildrenAlongAxis(0,stacked);
    }
    public override void CalculateLayoutInputVertical()=>CalcAlongAxis(1,stacked);
    public override void SetLayoutVertical()=>SetChildrenAlongAxis(1,stacked);

    internal static void TrackFocus(ScrollRect scroller)
    {
        if(!scroller.TryGetComponent<FocusViewport>(out var viewport))
            viewport=scroller.gameObject.AddComponent<FocusViewport>();
        viewport.Scroll=scroller;
    }
}

// Only lists opted in by the host participate. Navigation requests share one post-layout callback per list.
[DisallowMultipleComponent]
internal sealed class FocusViewport : MonoBehaviour,ICanvasElement
{
    internal ScrollRect Scroll=null!;
    private Selectable? pending;
    private readonly Vector3[] corners=new Vector3[4];

    internal void Reveal(Selectable target)
    {
        pending=target;
        CanvasUpdateRegistry.TryRegisterCanvasElementForLayoutRebuild(this);
    }

    private (float Bottom,float Top) Bounds(RectTransform item)
    {
        item.GetWorldCorners(corners);
        float bottom=float.PositiveInfinity,top=float.NegativeInfinity;
        foreach(var corner in corners)
        {
            float y=Scroll.viewport.InverseTransformPoint(corner).y;
            bottom=Math.Min(bottom,y);top=Math.Max(top,y);
        }
        return (bottom,top);
    }

    public void Rebuild(CanvasUpdate stage)
    {
        if(stage!=CanvasUpdate.PostLayout)return;
        var target=pending;pending=null;
        if(target==null||!target.IsActive()||!target.IsInteractable()||EventSystem.current==null||
            EventSystem.current.currentSelectedGameObject!=target.gameObject||Scroll==null||!Scroll.IsActive()||
            !Scroll.vertical||Scroll.content==null||Scroll.viewport==null||!target.transform.IsChildOf(Scroll.content))return;
        var view=Scroll.viewport.rect;
        var item=Bounds((RectTransform)target.transform);
        var row=target.GetComponentInParent<AdaptiveSettingsRow>();
        if(row!=null&&row.transform.IsChildOf(Scroll.content))
        {
            var whole=Bounds((RectTransform)row.transform);
            if(whole.Top-whole.Bottom<=view.height)item=whole;
        }
        var list=Bounds(Scroll.content);
        float position=Scroll.verticalNormalizedPosition;
        float next=SettingsLayout.Reveal(position,list.Top-list.Bottom,view.yMin,view.yMax,item.Bottom,item.Top);
        if(next==position)return;
        Scroll.StopMovement();
        Scroll.verticalNormalizedPosition=next;
    }

    private void OnDisable()=>pending=null;
    public void LayoutComplete(){}
    public void GraphicUpdateComplete(){}
    public bool IsDestroyed()=>this==null;
}
