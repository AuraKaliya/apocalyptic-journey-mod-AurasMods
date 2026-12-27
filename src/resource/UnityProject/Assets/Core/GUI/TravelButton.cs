#nullable enable
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // The game's Navigate action shares both sticks and keyboard movement.
    // Filter just the event at the active journey control, never the host event system.
    public sealed class TravelButton : Button
    {
        public TravelWorldView? Surface;

        // The painted face moves independently. The raycast target and its neighbours stay fixed.
        RectTransform? face;
        Graphic? highlight;
        GameObject? corners;
        bool pointerSelection,inside;
        public override void OnPointerEnter(PointerEventData data)
        {
            inside=true;base.OnPointerEnter(data);
        }
        public override void OnPointerExit(PointerEventData data)
        {
            inside=false;base.OnPointerExit(data);
        }
        internal void Dress(RectTransform art,Graphic glow,GameObject focus)
        {
            face=art;highlight=glow;corners=focus;
            DoStateTransition(currentSelectionState,true);
        }
        public override void OnSelect(BaseEventData data)
        {
            pointerSelection=data is PointerEventData;
            base.OnSelect(data);
        }
        public override void OnDeselect(BaseEventData data)
        {
            pointerSelection=false;
            base.OnDeselect(data);
        }
        protected override void OnDisable()
        {
            pointerSelection=inside=false;
            base.OnDisable();
        }
        protected override void DoStateTransition(SelectionState state,bool instant)
        {
            if(face==null||highlight==null||corners==null){base.DoStateTransition(state,instant);return;}
            bool down=state==SelectionState.Pressed;
            bool focused=state==SelectionState.Selected&&!pointerSelection;
            bool hot=state==SelectionState.Highlighted||focused||
                (state==SelectionState.Selected&&inside);
            corners.SetActive(focused);
            face.anchoredPosition=Vector2.up*(down?-2:hot?2:0);
            face.localScale=Vector3.one*(down?.962f:1);
            highlight.CrossFadeAlpha(hot&&!down?1:0,instant||!Application.isPlaying?0:.1f,true);
        }
        public override void OnSubmit(BaseEventData eventData)
        {
            if(Surface?.SuppressSubmit?.Invoke()==true){eventData.Use();return;}
            base.OnSubmit(eventData);
        }
        public override void OnMove(AxisEventData eventData)
        {
            if(Surface?.MotionOwnsAxis?.Invoke()==true){eventData.Use();return;}
            base.OnMove(eventData);
        }
    }
}
