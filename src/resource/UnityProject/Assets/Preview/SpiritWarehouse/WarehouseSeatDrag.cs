#if UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Aura.Gui.Preview
{
    // Only attach to the transient preview. A drag selects a destination, never commits it.
    public sealed class WarehouseSeatDrag:MonoBehaviour,IDragHandler,IDropHandler
    {
        [NonSerialized] public int index;
        [NonSerialized] public Action<int,int> swap;
        public void OnDrag(PointerEventData e){e.eligibleForClick=false;}
        public void OnDrop(PointerEventData e)
        {
            if(e.pointerDrag&&e.pointerDrag.TryGetComponent<WarehouseSeatDrag>(out var origin))
                swap?.Invoke(origin.index,index);
        }
    }
}
#endif
