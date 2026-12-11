using System;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private void DrawPickup(Widget widget)
    {
        var owner=widget.Object;
        var layout=owner.AddComponent<LayoutElement>();layout.minWidth=72;layout.preferredWidth=96;layout.preferredHeight=108;
        var tile=Node("Pickup",owner.transform);var anchor=owner.AddComponent<PickupAnchor>();
        anchor.Tile=tile;anchor.Modal=()=>modal;anchor.Overlay=Overlay;
        var image=tile.AddComponent<Image>();image.color=new Color(.1f,.075f,.19f,.28f);
        var icon=Node("Icon",tile.transform);Rect(icon,new ViewRect(0,.24f,1,1));
        var error=BindMedia(icon,widget,widget.Data.Resource,ComponentKind.Image);
        if(error!=null)Caption(icon.transform,"Label",widget.Data.Text,ViewRect.Fill,16);
        anchor.Timer=Caption(tile.transform,"Remaining","",new ViewRect(0,0,1,.27f),21);
        anchor.Due=widget.Data.PickupDeadline!.Value;
        string key=widget.Binding.View.Id.Provider+"/"+widget.Binding.View.Id.LocalId+"/"+widget.Data.Key;
        var scope=widget.Binding.Context.Scope;
        anchor.Record=due=>choices.RecordPickup?.Invoke(scope,key,widget.Data.Text,widget.Data.Resource,due);
        var tip=tile.AddComponent<Witch.UI.KeywordDisplay>();tip.SetText(widget.Data.Text,"点击领取",new System.Collections.Generic.List<string>());
        var button=tile.AddComponent<PickupButton>();button.targetGraphic=image;
        button.Current=()=>widget.Binding.Context.Generation;
        button.onClick.AddListener(()=>
        {
            if(widget.Retired||!owner.activeInHierarchy||!views.IsCurrent(widget.Binding)||overlayOwnsInput)return;
            Result(views.Input(widget.Binding,widget.Data.Key));
        });
    }
}

// Pointer activation is independent. A pending chooser retains keyboard and controller ownership.
internal sealed class PickupButton:Button
{
    internal Func<long> Current=null!;
    private long pressed=-1;
    public override void OnPointerDown(PointerEventData e)
    {
        pressed=Current();
        // A pointer pickup never becomes the controller submit target.
    }
    public override void OnPointerClick(PointerEventData e){if(pressed==Current())base.OnPointerClick(e);pressed=-1;}
    public override void OnSubmit(BaseEventData e){e.Use();}
}

internal sealed class PickupAnchor:MonoBehaviour
{
    internal GameObject Tile=null!;
    internal TMP_Text Timer=null!;
    internal long Due;
    internal Func<GameObject?> Modal=null!;
    internal Func<Transform> Overlay=null!;
    internal Action<long>? Record;
    private bool recorded;
    private long last=-1;
    private GameObject? previous;
    private int slot=-1,count=-1;
    private void LateUpdate()
    {
        if(Tile==null)return;
        if(!recorded){recorded=true;Record?.Invoke(Due);}
        long remaining=Math.Max(0,Due-DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        // Local clock estimates are display-only. The authority publishes retirement.
        long tenths=(remaining+99)/100;
        if(last!=tenths){last=tenths;Timer.text=(tenths/10)+"."+(tenths%10)+" 秒";}
        var modal=Modal();int i=transform.GetSiblingIndex(),n=transform.parent.childCount;
        if(ReferenceEquals(previous,modal)&&slot==i&&count==n&&Tile.activeSelf)
        {
            if(modal!=null&&Tile.transform.GetSiblingIndex()<modal.transform.GetSiblingIndex())Tile.transform.SetAsLastSibling();
            return;
        }
        previous=modal;slot=i;count=n;
        var rect=(RectTransform)Tile.transform;
        if(modal!=null)
        {
            rect.SetParent(Overlay(),false);rect.SetAsLastSibling();
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,1);
            rect.sizeDelta=new Vector2(74,78);rect.anchoredPosition=new Vector2((i-(n-1)*.5f)*80,-3);
        }
        else
        {
            rect.SetParent(transform,false);
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,.5f);
            rect.sizeDelta=new Vector2(72,96);rect.anchoredPosition=Vector2.zero;
        }
        Tile.GetComponent<PickupButton>().navigation=new Navigation{mode=Navigation.Mode.None};
        Tile.SetActive(true);
    }
    private void OnDisable(){if(recorded){Record?.Invoke(0);recorded=false;}if(Tile!=null)Tile.SetActive(false);slot=-1;}
    private void OnDestroy(){if(Tile!=null&&Tile.transform.parent!=transform)Destroy(Tile);}
}
