using System;
using System.Globalization;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    internal sealed class ViewSlider : Slider
    {
        internal Func<IDisposable>? Begin;
        internal Action<string>? Changed;
        private IDisposable? gesture;
        private float original;
        public override void OnPointerDown(PointerEventData e)
        {
            if(e.button!=PointerEventData.InputButton.Left||!IsInteractable())return;
            gesture?.Dispose();gesture=Begin?.Invoke();original=value;base.OnPointerDown(e);
        }
        public override void OnPointerUp(PointerEventData e)
        {
            base.OnPointerUp(e);
            if(gesture==null||e.button!=PointerEventData.InputButton.Left)return;
            try{if(original!=value)Changed?.Invoke(value.ToString("R",CultureInfo.InvariantCulture));}
            finally{gesture.Dispose();gesture=null;}
        }
        public override void OnMove(AxisEventData e)
        {float before=value;base.OnMove(e);if(before!=value)Changed?.Invoke(value.ToString("R",CultureInfo.InvariantCulture));}
        protected override void OnDisable(){gesture?.Dispose();gesture=null;base.OnDisable();}
    }
}
