#if UNITY_EDITOR
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    // Replays only visual input on the disposable page. The editor never submits to Core.
    public sealed class ShowcaseFeedback : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,
        IPointerDownHandler,IPointerUpHandler,ISelectHandler,IDeselectHandler
    {
        CommonSkin skin;
        Selectable target;
        bool over,pressed,focused;
        public void Link(CommonSkin view,Selectable source){skin=view;target=source;}
        void Draw()
        {
            if(skin&&target)skin.Paint(skin.Selected,over,pressed,focused,!target.IsInteractable());
        }
        void OnDisable(){pressed=over=focused=false;}
        void OnEnable(){if(skin&&target)Draw();}
        public void OnPointerEnter(PointerEventData e){over=true;Draw();}
        public void OnPointerExit(PointerEventData e){over=false;Draw();}
        public void OnPointerDown(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left)return;
            pressed=target&&target.IsInteractable()&&target is not InputField;
            Draw();
        }
        public void OnPointerUp(PointerEventData e){pressed=false;Draw();}
        public void OnSelect(BaseEventData e){focused=target is InputField||e is not PointerEventData;Draw();}
        public void OnDeselect(BaseEventData e){focused=pressed=false;Draw();}
    }
}
#endif
