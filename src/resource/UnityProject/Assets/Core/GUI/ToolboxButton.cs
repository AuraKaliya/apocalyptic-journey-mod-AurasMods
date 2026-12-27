#nullable enable
using System;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.GUI
{
    // A retained button may outlive its native page. A bind or hide cancels even a
    // press that has not crossed the drag threshold yet. Keyboard submit stays native.
    public class ToolboxButton : Button
    {
        private int? pressed,released;
        public bool Pressed=>IsPressed();
        protected bool Dragging {get;set;}
        public Func<bool>? CanPress;
        protected bool Owns(PointerEventData e)=>pressed==e.pointerId&&e.button==PointerEventData.InputButton.Left;

        public virtual void CancelGesture()
        {
            // InputSystemUIInputModule reuses its event for right and middle button processing.
            if(pressed.HasValue)base.OnPointerUp(new PointerEventData(EventSystem.current)
                {pointerId=pressed.Value,button=PointerEventData.InputButton.Left});
            pressed=released=null;
            Dragging=false;
        }

        protected override void OnDisable(){CancelGesture();base.OnDisable();}
        protected override void InstantClearState(){CancelGesture();base.InstantClearState();}
        public override void OnPointerDown(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left||!IsActive()||!IsInteractable()||
                pressed.HasValue&&pressed!=e.pointerId||CanPress?.Invoke()==false)return;
            CancelGesture();
            pressed=e.pointerId;
            base.OnPointerDown(e);
        }
        public override void OnPointerUp(PointerEventData e)
        {
            if(!Owns(e))return;
            if(!Dragging){pressed=null;released=e.pointerId;}
            base.OnPointerUp(e);
        }
        public override void OnPointerClick(PointerEventData e)
        {
            if(released!=e.pointerId||e.button!=PointerEventData.InputButton.Left)return;
            released=null;
            base.OnPointerClick(e);
        }
    }

    // Only the movable launcher handles dragging. Rail buttons leave scrolling to ScrollRect.
    public sealed class MovableToolboxButton : ToolboxButton,IBeginDragHandler,IDragHandler,IEndDragHandler
    {
        public Func<PointerEventData,bool,bool>? Move;
        public Action? RestoreDock;
        public override void CancelGesture()
        {
            bool restore=Dragging;
            base.CancelGesture();
            if(restore)RestoreDock?.Invoke();
        }
        public void OnBeginDrag(PointerEventData e)
        {
            if(!Owns(e)||Dragging)return;
            e.eligibleForClick=false;
            Dragging=true;
            OnDrag(e);
        }
        public void OnDrag(PointerEventData e)
        {
            if(Dragging&&Owns(e)&&Move?.Invoke(e,false)!=true)CancelGesture();
        }
        public void OnEndDrag(PointerEventData e)
        {
            if(!Dragging||!Owns(e))return;
            if(Move?.Invoke(e,true)==true)Dragging=false;
            CancelGesture();
        }
    }
}
