using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    /// <summary>Navigation/supporting pane with a flexible primary pane, stacked on narrow windows.</summary>
    internal sealed class ToolboxSplitLayout : LayoutGroup
    {
        internal const float Breakpoint = 880;
        internal const float Gap = 24;
        public override int layoutPriority => 2;
        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            SetLayoutInputForAxis(0, 880, 1, 0);
        }
        public override void CalculateLayoutInputVertical() { SetLayoutInputForAxis(0, 0, 1, 1); }
        public override void SetLayoutHorizontal() { Arrange(false); }
        public override void SetLayoutVertical() { Arrange(true); }
        private void Arrange(bool vertical)
        {
            if (rectChildren.Count != 2) return;
            float width = Mathf.Max(1, rectTransform.rect.width - padding.horizontal);
            float height = Mathf.Max(1, rectTransform.rect.height - padding.vertical);
            bool wide = width >= Breakpoint;
            var scroll = rectChildren[0].GetComponent<ScrollRect>();
            float contentHeight = scroll != null && scroll.content != null ? LayoutUtility.GetPreferredHeight(scroll.content) : 240;
            float first = wide ? Mathf.Clamp(width * .28f, 280, 360)
                : Mathf.Clamp(contentHeight, Mathf.Min(160, (height - Gap) * .5f), Mathf.Max(1, (height - Gap) * .5f));
            if (vertical)
            {
                SetChildAlongAxis(rectChildren[0], 1, padding.top, wide ? height : first);
                SetChildAlongAxis(rectChildren[1], 1, padding.top + (wide ? 0 : first + Gap), wide ? height : Mathf.Max(1, height - first - Gap));
            }
            else
            {
                SetChildAlongAxis(rectChildren[0], 0, padding.left, wide ? first : width);
                SetChildAlongAxis(rectChildren[1], 0, padding.left + (wide ? first + Gap : 0), wide ? Mathf.Max(1, width - first - Gap) : width);
            }
        }
    }
}
