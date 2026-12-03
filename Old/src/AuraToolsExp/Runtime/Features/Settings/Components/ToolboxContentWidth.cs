using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    /// <summary>Bounds a reading/form column; the fullscreen owner and its scroll identity stay intact.</summary>
    internal sealed class ToolboxContentWidth : MonoBehaviour
    {
        internal float Maximum = 980;
        private float previous = -1;
        private void LateUpdate()
        {
            var rect = transform as RectTransform;
            var stack = GetComponent<VerticalLayoutGroup>();
            if (rect == null || stack == null || Mathf.Abs(rect.rect.width - previous) < .1f) return;
            previous = rect.rect.width;
            int inset = Mathf.Max(0, Mathf.FloorToInt((rect.rect.width - Maximum) * .5f));
            stack.padding = new RectOffset(inset, inset, stack.padding.top, stack.padding.bottom);
            LayoutRebuilder.MarkLayoutForRebuild(rect);
        }
    }
}
