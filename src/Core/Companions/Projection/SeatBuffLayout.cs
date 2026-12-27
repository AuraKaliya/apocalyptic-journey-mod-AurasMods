using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Companions
{
    internal static class SeatBuffLayout
    {
        // A ContentSizeFitter is a controller, but not an ILayoutElement. Without
        // an element here a rebuild rooted at StatusBarUI can visit the grid in
        // SetLayoutHorizontal without refreshing its cached children first.
        internal static bool Bind(RectTransform bar,RectTransform content)
        {
            if(!bar||!content||content.parent!=bar||!content.GetComponent<GridLayoutGroup>()||
                !bar.GetComponent<ContentSizeFitter>())return false;
            if(bar.GetComponent<ILayoutElement>()==null&&bar.GetComponent<ILayoutGroup>()==null)
                bar.gameObject.AddComponent<LayoutElement>();
            return true;
        }

        internal static void Refresh(RectTransform content)
        {
            if(content&&content.gameObject.activeInHierarchy&&!CanvasUpdateRegistry.IsRebuildingLayout())
                LayoutRebuilder.MarkLayoutForRebuild(content);
        }
    }
}
