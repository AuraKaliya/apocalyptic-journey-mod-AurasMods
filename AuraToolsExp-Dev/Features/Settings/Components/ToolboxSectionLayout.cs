using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    /// <summary>Content-sized sections; one readable column below the two-column budget.</summary>
    internal sealed class ToolboxSectionLayout : LayoutGroup
    {
        internal float MinimumColumnWidth = 480;
        internal int MaximumColumns = 2;
        internal float Gap = 24;
        internal bool EqualHeight;
        private int Columns => Mathf.Clamp(Mathf.FloorToInt((rectTransform.rect.width - padding.horizontal + Gap) / (MinimumColumnWidth + Gap)), 1, MaximumColumns);
        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            SetLayoutInputForAxis(0, MinimumColumnWidth, 1, 0);
        }
        public override void CalculateLayoutInputVertical()
        {
            var height = Arrange(true, false);
            SetLayoutInputForAxis(height, height, 0, 1);
        }
        public override void SetLayoutHorizontal() { Arrange(false, true); }
        public override void SetLayoutVertical() { Arrange(true, true); }

        private float Arrange(bool vertical, bool apply)
        {
            int columns = Columns;
            float width = Mathf.Max(1, (rectTransform.rect.width - padding.horizontal - Gap * (columns - 1)) / columns);
            float y = padding.top;
            for (int start = 0; start < rectChildren.Count; start += columns)
            {
                float height = 0;
                int end = Mathf.Min(start + columns, rectChildren.Count);
                for (int i = start; i < end; i++) height = Mathf.Max(height, LayoutUtility.GetPreferredHeight(rectChildren[i]));
                for (int i = start; i < end && apply; i++)
                {
                    if (vertical) SetChildAlongAxis(rectChildren[i], 1, y, EqualHeight ? height : LayoutUtility.GetPreferredHeight(rectChildren[i]));
                    else SetChildAlongAxis(rectChildren[i], 0, padding.left + (i - start) * (width + Gap), width);
                }
                y += height + Gap;
            }
            return y + padding.bottom - (rectChildren.Count > 0 ? Gap : 0);
        }
    }
}
