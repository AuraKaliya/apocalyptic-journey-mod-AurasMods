#nullable enable
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    // The drag handler is an ancestor of the landmark buttons. A drag cancels their pointer click.
    public sealed class TravelMapDrag:MonoBehaviour,IBeginDragHandler,IDragHandler,IScrollHandler
    {
        public Action<Vector2>? Move;
        public Action<float,Vector2>? Zoom;
        public RectTransform Plane=null!;
        Vector2 last;
        int pointer;
        Vector2 Local(Vector2 position,Camera camera)
        {
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Plane,position,camera,out var p);
            return p;
        }
        public void OnBeginDrag(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left)return;
            e.eligibleForClick=false;pointer=e.pointerId;
            last=Local(e.pressPosition,e.pressEventCamera);
        }
        public void OnDrag(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left||e.pointerId!=pointer)return;
            var point=Local(e.position,e.pressEventCamera);
            Move?.Invoke(point-last);last=point;
        }
        public void OnScroll(PointerEventData e)
        {
            if(e.scrollDelta.y!=0)Zoom?.Invoke(Mathf.Sign(e.scrollDelta.y)*.16f,Local(e.position,e.enterEventCamera));
        }
    }

    public sealed partial class TravelWorldView
    {
        readonly List<RectTransform> landmarks=new List<RectTransform>();
        public TravelMapDrag Map(Texture atlas)
        {
            var layer=Backdrop(atlas);
            layer.GetChild(0).GetComponent<RawImage>().raycastTarget=true;
            var drag=layer.gameObject.AddComponent<TravelMapDrag>();
            drag.Plane=Root;
            return drag;
        }
        public Button Camp(string caption,Action action)=>Choice(Root,caption,473,-325,275,70,action);
        public Button Landmark(string title,int x,int y,bool selected,bool locked,Action select)
        {
            var root=Box(Landscape!,"Landmark",x-960,540-y,220,168);
            landmarks.Add(root);
            var target=root.gameObject.AddComponent<Image>();
            target.color=Color.clear;
            var landmark=Box(root,"Building",0,142,223,150).gameObject.AddComponent<Image>();
            landmark.color=Color.clear;
            var b=Control(root);
            b.targetGraphic=target;b.transition=Selectable.Transition.None;
            b.onClick.AddListener(()=>select());Buttons.Add(b);
            int tone=locked?0xc7c5d4:selected?0xffdf88:0x84eadc;
            var r=Decor(root,Style.Word,0,-51,210,58,tone);
            Glow(r.transform,"Ink",0,0,336,111,new Color(.022f,.014f,.034f,.95f));
            r.Primary=selected&&!locked;
            var label=Text(r.transform,title,0,0,182,47,28,locked?0xd4d2e1:selected?0xffdd84:0xe3fefa);
            var pin=Decor(root,locked?Style.Lock:selected?Style.Seal:Style.Pin,0,10,selected?74:56,selected?74:56,tone);
            if(selected)Decor(root,Style.Down,0,66,29,19,0xffedb8);
            var hint=root.gameObject.AddComponent<TravelMapHighlight>();
            hint.Label=r;hint.Pin=pin;
            label.fontStyle=selected?FontStyles.Bold:FontStyles.Normal;
            return b;
        }
        public Vector2 PlaceMap(float zoom,Vector2 offset)
        {
            var panel=Landscape!;
            offset.x=Mathf.Clamp(offset.x,-960*(zoom-1),960*(zoom-1));
            offset.y=Mathf.Clamp(offset.y,-540*(zoom-1),540*(zoom-1));
            panel.localScale=Vector3.one*zoom;panel.anchoredPosition=offset;
            foreach(var pin in landmarks)
            {
                pin.localScale=Vector3.one/zoom;
                var visible=pin.anchoredPosition*zoom+offset;
                bool active=Mathf.Abs(visible.x)<=844&&Mathf.Abs(visible.y)<=452;
                if(pin.gameObject.activeSelf!=active)pin.gameObject.SetActive(active);
            }
            return offset;
        }
    }

    public sealed class TravelMapHighlight:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,ISelectHandler,IDeselectHandler
    {
        public TravelDecor Label=null!,Pin=null!;
        bool hover,focus;
        public void OnPointerEnter(PointerEventData e){hover=true;Sync();}
        public void OnPointerExit(PointerEventData e){hover=false;Sync();}
        public void OnSelect(BaseEventData e){focus=e is not PointerEventData;Sync();}
        public void OnDeselect(BaseEventData e){focus=false;Sync();}
        void OnDisable(){hover=focus=false;if(Pin!=null)Sync();}
        void Sync()
        {
            Pin.transform.localScale=Vector3.one*(hover||focus?1.15f:1f);
            Label.transform.localScale=Vector3.one*(hover||focus?1.045f:1f);
        }
    }
}
