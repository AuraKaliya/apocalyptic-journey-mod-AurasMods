#nullable enable
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    public sealed class MarketButton : Button
    {
        public Action? Alternate;
        public Action<bool>? Point;
        public Func<MoveDirection,bool>? Move;
        public string Key="";
        public bool InViewport=true;
        internal MarketSurface Surface=null!;
        internal bool HasEntryTrim;
        long pressed=-1;
        string original="";
        MarketTrim? focus;
        internal void FocusRing(bool show)
        {
            if(show&&!focus)
            {
                var slot=SceneSurface.Child(transform,"Focus");
                slot.anchorMin=Vector2.zero;slot.anchorMax=Vector2.one;
                slot.offsetMin=slot.offsetMax=Vector2.zero;
                focus=slot.gameObject.AddComponent<MarketTrim>();
                focus.Outline=true;focus.raycastTarget=false;
            }
            if(focus)focus!.enabled=show;
        }
        internal bool Ready=>InViewport&&IsActive()&&IsInteractable()&&Surface&&Surface.Ready;
        protected override void OnDisable(){pressed=-1;FocusRing(false);base.OnDisable();}
        public override void OnPointerDown(PointerEventData e)
        {
            pressed=Surface.Generation;original=Key;
            base.OnPointerDown(e);
        }
        public override void OnPointerClick(PointerEventData e)
        {
            bool match=pressed==Surface.Generation&&original==Key;
            pressed=-1;
            if(!match||!Ready)return;
            if(e.button==PointerEventData.InputButton.Right)Alternate?.Invoke();
            else base.OnPointerClick(e);
        }
        public override void OnPointerEnter(PointerEventData e)
        {
            base.OnPointerEnter(e);
            if(Ready)Point?.Invoke(true);
        }
        public override void OnPointerExit(PointerEventData e)
        {
            base.OnPointerExit(e);
            if(Ready)Point?.Invoke(false);
        }
        public override void OnSelect(BaseEventData e)
        {
            base.OnSelect(e);
            // Inspect and Buy preview the same offer but only one of them spends truth.
            FocusRing(!(e is PointerEventData)&&!HasEntryTrim);
            if(Ready&&!(e is PointerEventData))Point?.Invoke(true);
        }
        public override void OnDeselect(BaseEventData e)
        {
            base.OnDeselect(e);FocusRing(false);
            if(Ready)Point?.Invoke(false);
        }
        public override void OnMove(AxisEventData e)
        {
            if(Ready&&Move?.Invoke(e.moveDir)==true){e.Use();return;}
            base.OnMove(e);
        }
    }
}
