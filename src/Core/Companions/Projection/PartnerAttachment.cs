using System;
using UnityEngine;
using UnityEngine.EventSystems;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Companions;

// One visual binding per admitted native body. It receives the same pointer
// events as StatusManager and KeywordDisplay, so target selection stays native.
[DefaultExecutionOrder(9999)]
internal sealed class PartnerAttachment:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler
{
    internal string OwnerId {get;private set;}="";
    private StatusManager body=null!;
    private BoxCollider box=null!;
    private StatusManager? owner;
    private BoxCollider? ownerBox;
    private SpriteRenderer? ownerSprite;
    private GameObject? reflection,bottom;
    private KeywordDisplay? tooltip;
    private RectTransform? bar,fill,parent;
    private Canvas? canvas;
    private Vector3 basis,origin,actionScale;
    private bool wasBar,wasEffect,wasBottom,wasReflection,hovering,released,reported;
    private string kind="";
    private float started=-1;
    private StatusManager? focusTarget;
    private Action<string,Exception>? issue;

    internal void Bind(StatusManager status,string ownerId,Action<string,Exception> report)
    {
        OwnerId=ownerId;body=status;issue=report;
        basis=transform.localScale;origin=transform.position;
        box=GetComponent<BoxCollider>();tooltip=GetComponent<KeywordDisplay>();
        reflection=transform.Find("Reflection")?.gameObject;bottom=transform.Find("bottom")?.gameObject;
        wasReflection=reflection!=null&&reflection.activeSelf;wasBottom=bottom!=null&&bottom.activeSelf;
        wasBar=body.statusBarObj!=null&&body.statusBarObj.activeSelf;
        wasEffect=body.effectListObj!=null&&body.effectListObj.activeSelf;
        actionScale=body.actionContent!=null?body.actionContent.transform.localScale:Vector3.one;
        LateUpdate();
    }
    internal void Focus(string ability,StatusManager? target)
    {
        kind=ability;started=Time.time;focusTarget=target;
    }
    private static void Visible(GameObject? node,bool visible)
    {
        if(node!=null&&node.activeSelf!=visible)node.SetActive(visible);
    }
    private void LateUpdate()
    {
        if(released||body==null)return;
        try
        {
            if(!Place())Hide();
        }
        catch(Exception error)
        {
            if(!reported){reported=true;issue?.Invoke(body.InstanceId,error);}
            Hide();
        }
    }
    private bool Place()
    {
        var fight=FightManager.Instance;
        if(fight==null||fight.IsFake||FightUI.IsReset||!fight.statuses.TryGetValue(body.InstanceId,out var current)||
            !ReferenceEquals(current,body)||!fight.statuses.TryGetValue(OwnerId,out var actor)||actor==null)return false;
        if(!ReferenceEquals(actor,owner))
        {
            owner=actor;ownerBox=actor.GetComponent<BoxCollider>();
            ownerSprite=actor.transform.Find("body")?.GetComponent<SpriteRenderer>();
        }
        var bounds=ownerBox!=null&&ownerBox.enabled&&ownerBox.gameObject.activeInHierarchy?ownerBox.bounds:
            ownerSprite!=null?ownerSprite.bounds:default;
        var camera=Camera.main;
        if(camera==null||box==null)return false;
        float elapsed=Time.time-started;
        Vector2 direction=Vector2.right;
        if(elapsed<.4f&&focusTarget!=null&&focusTarget!=body)
            direction=camera.WorldToScreenPoint(focusTarget.transform.position)-camera.WorldToScreenPoint(transform.position);
        var travel=PartnerAnchor.Focus(kind,direction,elapsed,out var pulse);
        if(!PartnerAnchor.Place(camera,bounds,box,basis,pulse,travel,out var screen,out _))return false;
        body.initPos=transform.position;
        Visible(reflection,false);Visible(bottom,false);Visible(body.effectListObj,false);
        if(body.statusBarObj==null)return false;
        Visible(body.statusBarObj,hovering);
        if(parent==null||body.statusBarObj.transform.parent!=parent||bar==null)
        {
            if(bar!=null)Destroy(bar.gameObject);
            parent=body.statusBarObj.transform.parent as RectTransform;
            if(parent==null)return false;
            canvas=parent.GetComponentInParent<Canvas>();
            bar=PartnerAnchor.HealthBar(parent,out fill);
        }
        var uiCamera=canvas!=null&&canvas.renderMode!=RenderMode.ScreenSpaceOverlay?canvas.worldCamera:null;
        if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(parent,screen.min,uiCamera,out var low)||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(parent,screen.max,uiCamera,out var high))return false;
        var area=Rect.MinMaxRect(low.x,low.y,high.x,high.y);
        float ratio=area.height/(120*pulse);
        Visible(bar.gameObject,true);
        PartnerAnchor.ShowHealth(bar,fill!,area,ratio,body.MaxHp<=0?0:(float)body.CurHp/body.MaxHp);
        body.statusBarObj.transform.localPosition=new Vector3(area.center.x,area.yMin-5*ratio);
        if(body.selfUI!=null)body.selfUI.transform.localPosition=area.center;
        if(body.actionContent!=null)
        {
            body.actionContent.transform.localScale=actionScale*.6f;
            body.actionContent.transform.localPosition=new Vector3(area.center.x,area.yMax+14*ratio);
        }
        return true;
    }
    public void OnPointerEnter(PointerEventData data)
    {
        if(released||body==null||bar==null||!bar.gameObject.activeInHierarchy)return;
        hovering=true;body.UpdateDisplay();Visible(body.statusBarObj,true);
    }
    public void OnPointerExit(PointerEventData data)
    {
        if(released||body==null)return;
        hovering=false;Visible(body.statusBarObj,false);
    }
    private void Hide()
    {
        if(bar!=null)Visible(bar.gameObject,false);
        if(hovering)
        {
            hovering=false;
            if(body!=null)Visible(body.statusBarObj,false);
            if(tooltip!=null&&tooltip.isHover)tooltip.OnPointerExit(null!);
        }
    }
    private void OnDisable()=>Hide();
    private void OnDestroy(){if(bar!=null)Destroy(bar.gameObject);}
    internal void Release()
    {
        if(released)return;
        released=true;Hide();enabled=false;
        if(bar!=null){Destroy(bar.gameObject);bar=null;}
        if(body!=null&&UIManager.Instance?.GetUI<FightUI>("FightUI") is {} page&&page.chest!=null&&page.chest.activeInHierarchy)
        {
            // The native window still owns this body until reward dismissal.
            // End its display now, including the host's sibling UI objects.
            body.gameObject.SetActive(false);
        }
        else if(body!=null&&body.state!=IStatusManager.State.Dead)
        {
            transform.localScale=basis;transform.position=body.initPos=origin;
            Visible(reflection,wasReflection);Visible(bottom,wasBottom);
            Visible(body.statusBarObj,wasBar);Visible(body.effectListObj,wasEffect);
            if(body.actionContent!=null)body.actionContent.transform.localScale=actionScale;
        }
        Destroy(this);
    }
}
