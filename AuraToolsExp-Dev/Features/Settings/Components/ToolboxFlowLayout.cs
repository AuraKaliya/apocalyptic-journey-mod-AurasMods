using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi
{
    /// <summary>A settings/action row that wraps controls without scaling text or losing hit targets.</summary>
    internal sealed class ToolboxFlowLayout : HorizontalLayoutGroup
    {
        private readonly List<float> widths = new List<float>();
        private readonly List<float> heights = new List<float>();
        private readonly List<int> ends = new List<int>();
        private readonly List<float> lineHeights = new List<float>();
        private float measuredHeight;
        public override int layoutPriority => 2;

        public override void CalculateLayoutInputHorizontal()
        {
            base.CalculateLayoutInputHorizontal();
            var size = GetComponent<LayoutElement>();
            SetLayoutInputForAxis(size != null ? Mathf.Max(0, size.minWidth) : 0,
                size != null && size.preferredWidth > 0 ? size.preferredWidth : 320,
                size != null && size.flexibleWidth >= 0 ? size.flexibleWidth : childForceExpandWidth ? 1 : 0, 0);
        }

        public override void CalculateLayoutInputVertical()
        {
            Measure();
            SetLayoutInputForAxis(measuredHeight, measuredHeight, 0, 1);
        }

        public override void SetLayoutHorizontal() { Measure(); Arrange(false); }
        public override void SetLayoutVertical() { Measure(); Arrange(true); }

        private void Measure()
        {
            widths.Clear(); heights.Clear(); ends.Clear(); lineHeights.Clear();
            var available = Mathf.Max(1, rectTransform.rect.width - padding.horizontal);
            var start = 0;
            float used = 0;
            int pairedLabel = -1;
            float pairedWidth = 0;
            for (var i = 0; i < rectChildren.Count; i++)
            {
                var child = rectChildren[i];
                var flexible = LayoutUtility.GetFlexibleWidth(child) > 0;
                var caption = child.GetComponent<Text>();
                var width = flexible
                    ? Mathf.Max(LayoutUtility.GetMinWidth(child), caption != null && string.IsNullOrEmpty(caption.text) ? 0 : 200)
                    : Mathf.Max(LayoutUtility.GetMinWidth(child), LayoutUtility.GetPreferredWidth(child));
                if (i == pairedLabel) width = pairedWidth;
                width = Mathf.Clamp(width, 1, available);
                float groupWidth = width;
                if (i + 1 < rectChildren.Count && child.GetComponent<LayoutGroup>() == null && child.GetComponentInChildren<Toggle>() != null
                    && rectChildren[i + 1].GetComponent<Text>() != null)
                {
                    var label = rectChildren[i + 1];
                    bool labelFlexible = LayoutUtility.GetFlexibleWidth(label) > 0;
                    float labelWidth = labelFlexible ? Mathf.Max(LayoutUtility.GetMinWidth(label), 200)
                        : Mathf.Max(LayoutUtility.GetMinWidth(label), LayoutUtility.GetPreferredWidth(label));
                    if (labelFlexible) labelWidth = Mathf.Min(labelWidth, Mathf.Max(1, available - width - spacing));
                    if (width + spacing + labelWidth <= available)
                    {
                        groupWidth += spacing + labelWidth;
                        pairedLabel = i + 1; pairedWidth = labelWidth;
                    }
                }
                if (i + 1 < rectChildren.Count && child.GetComponent<Text>() != null)
                {
                    var next = rectChildren[i + 1];
                    var field = next.GetComponent<ToolboxControlStyle>();
                    if (field != null && field.Kind == ToolboxControlKind.Field)
                    {
                        float nextWidth = Mathf.Clamp(Mathf.Max(LayoutUtility.GetMinWidth(next), LayoutUtility.GetPreferredWidth(next)), 1, available);
                        if (width + spacing + nextWidth <= available) groupWidth += spacing + nextWidth;
                    }
                }
                if (i > start && used + spacing + groupWidth > available + .1f)
                {
                    FinishLine(start, i, available, used);
                    start = i; used = 0;
                }
                used += (i > start ? spacing : 0) + width;
                widths.Add(width);
                heights.Add(0);
            }
            if (start < rectChildren.Count) FinishLine(start, rectChildren.Count, available, used);
            measuredHeight = padding.vertical + Mathf.Max(0, ends.Count - 1) * spacing;
            foreach (var height in lineHeights) measuredHeight += height;
            var explicitSize = GetComponent<LayoutElement>();
            if (explicitSize != null) measuredHeight = Mathf.Max(measuredHeight, explicitSize.minHeight);
        }

        private void FinishLine(int start, int end, float available, float used)
        {
            float flexible = 0;
            for (var i = start; i < end; i++) flexible += Weight(rectChildren[i]);
            float lineHeight = 0;
            for (var i = start; i < end; i++)
            {
                if (flexible > 0) widths[i] += Mathf.Max(0, available - used) * Weight(rectChildren[i]) / flexible;
                var child = rectChildren[i];
                var height = Mathf.Max(LayoutUtility.GetMinHeight(child), LayoutUtility.GetPreferredHeight(child));
                var text = child.GetComponent<Text>();
                if (text != null && text.horizontalOverflow == HorizontalWrapMode.Wrap)
                {
                    var settings = text.GetGenerationSettings(new Vector2(widths[i], 0));
                    settings.resizeTextForBestFit = false;
                    settings.verticalOverflow = VerticalWrapMode.Overflow;
                    height = Mathf.Max(height, text.cachedTextGeneratorForLayout.GetPreferredHeight(text.text, settings) / text.pixelsPerUnit);
                }
                heights[i] = Mathf.Max(1, height);
                lineHeight = Mathf.Max(lineHeight, heights[i]);
            }
            ends.Add(end); lineHeights.Add(lineHeight);
        }

        private float Weight(RectTransform child) => childForceExpandWidth ? Mathf.Max(1, LayoutUtility.GetFlexibleWidth(child)) : LayoutUtility.GetFlexibleWidth(child);

        private void Arrange(bool vertical)
        {
            var start = 0;
            float y = padding.top;
            for (var line = 0; line < ends.Count; line++)
            {
                var end = ends[line];
                float total = 0;
                for (var i = start; i < end; i++) total += widths[i];
                total += Mathf.Max(0, end - start - 1) * spacing;
                float x = padding.left + Mathf.Max(0, rectTransform.rect.width - padding.horizontal - total) * GetAlignmentOnAxis(0);
                for (var i = start; i < end; i++)
                {
                    if (vertical) SetChildAlongAxis(rectChildren[i], 1, y + (lineHeights[line] - heights[i]) * .5f, heights[i]);
                    else SetChildAlongAxis(rectChildren[i], 0, x, widths[i]);
                    x += widths[i] + spacing;
                }
                y += lineHeights[line] + spacing; start = end;
            }
        }
    }
}
