using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace AuraTools.DetailUi;

/// <summary>Measures declared slots; no label guessing or child-driven column widths.</summary>
internal sealed class ToolboxFormRow : LayoutGroup
{
    internal float LabelWidth = 160;
    internal float ValueWidth = 480;
    internal float MinimumRowHeight = 68;
    internal RectTransform? WidthReference;
    private const float Gap = 24;
    public override int layoutPriority => 3;
    private float PageWidth => WidthReference != null ? WidthReference.rect.width : rectTransform.rect.width;
    private bool Stacked => PageWidth < 960;
    private bool HelpBelow => PageWidth < 1200;

    public override void CalculateLayoutInputHorizontal()
    {
        base.CalculateLayoutInputHorizontal();
        SetLayoutInputForAxis(0, 640, 1, 0);
    }
    public override void CalculateLayoutInputVertical()
    {
        float height = Arrange(true, false);
        SetLayoutInputForAxis(height, height, 0, 1);
    }
    public override void SetLayoutHorizontal() => Arrange(false, true);
    public override void SetLayoutVertical() => Arrange(true, true);

    private float Arrange(bool vertical, bool apply)
    {
        if (rectChildren.Count < 2) return MinimumRowHeight;
        float available = Mathf.Max(1, rectTransform.rect.width - padding.horizontal);
        float labelWidth = Stacked ? available : Mathf.Min(LabelWidth, available * .35f);
        float valueX = Stacked ? 0 : labelWidth + Gap;
        float valueWidth = Mathf.Min(ValueWidth, Mathf.Max(1, available - valueX));
        bool helpBelow = HelpBelow || available - valueX - valueWidth - Gap < 120;
        float labelHeight = Height(rectChildren[0]);
        float valueHeight = Height(rectChildren[1]);
        float helpHeight = rectChildren.Count > 2 ? Height(rectChildren[2]) : 0;
        float valueY = Stacked ? labelHeight + 8 : 0;
        float mainHeight = Stacked ? valueY + valueHeight : Mathf.Max(labelHeight, valueHeight);
        float helpY = helpBelow ? mainHeight + (helpHeight > 0 ? 6 : 0) : 0;
        float height = Mathf.Max(MinimumRowHeight, padding.vertical + (helpBelow ? helpY + helpHeight : Mathf.Max(mainHeight, helpHeight)));
        if (!apply) return height;
        if (vertical)
        {
            SetChildAlongAxis(rectChildren[0], 1, padding.top + (Stacked ? 0 : Mathf.Max(0, (Mathf.Min(40,valueHeight) - labelHeight) * .5f)), labelHeight);
            SetChildAlongAxis(rectChildren[1], 1, padding.top + valueY, valueHeight);
            if (rectChildren.Count > 2) SetChildAlongAxis(rectChildren[2], 1, padding.top + helpY, helpHeight);
        }
        else
        {
            SetChildAlongAxis(rectChildren[0], 0, padding.left, labelWidth);
            SetChildAlongAxis(rectChildren[1], 0, padding.left + valueX, valueWidth);
            if (rectChildren.Count > 2)
                SetChildAlongAxis(rectChildren[2], 0, padding.left + valueX + (helpBelow ? 0 : valueWidth + Gap),
                    helpBelow ? valueWidth : Mathf.Min(280, Mathf.Max(1, available - valueX - valueWidth - Gap)));
        }
        return height;
    }
    private static float Height(RectTransform rect) => Mathf.Max(0, LayoutUtility.GetMinHeight(rect), LayoutUtility.GetPreferredHeight(rect));
}

/// <summary>A real maximum width, independent of descendants' flexibleWidth.</summary>
internal sealed class ToolboxFieldSlot : LayoutGroup
{
    internal float Maximum = 480;
    internal float Spacing = 8;
    internal bool StretchChildren;
    public override int layoutPriority => 3;
    public override void CalculateLayoutInputHorizontal()
    {
        base.CalculateLayoutInputHorizontal();
        SetLayoutInputForAxis(0, Maximum, 1, 0);
    }
    public override void CalculateLayoutInputVertical()
    {
        float height = padding.vertical;
        foreach (var child in rectChildren) height += Mathf.Max(0, LayoutUtility.GetPreferredHeight(child), LayoutUtility.GetMinHeight(child)) + Spacing;
        if (rectChildren.Count > 0) height -= Spacing;
        SetLayoutInputForAxis(height, height, 0, 1);
    }
    public override void SetLayoutHorizontal()
    {
        float available = Mathf.Min(Maximum, Mathf.Max(1, rectTransform.rect.width - padding.horizontal));
        foreach (var child in rectChildren)
        {
            float preferred = Mathf.Max(LayoutUtility.GetPreferredWidth(child), LayoutUtility.GetMinWidth(child));
            float width = StretchChildren || LayoutUtility.GetFlexibleWidth(child) > 0 || preferred <= 0 ? available : Mathf.Min(available, preferred);
            SetChildAlongAxis(child, 0, padding.left, width);
        }
    }
    public override void SetLayoutVertical()
    {
        float y = padding.top;
        foreach (var child in rectChildren)
        {
            float height = Mathf.Max(0, LayoutUtility.GetPreferredHeight(child), LayoutUtility.GetMinHeight(child));
            SetChildAlongAxis(child, 1, y, height);
            y += height + Spacing;
        }
    }
}

internal sealed class ToolboxFieldPairLayout : LayoutGroup
{
    internal float FirstWidth = 200;
    internal float SecondWidth = 240;
    private const float Gap = 24;
    private bool Stacked => rectTransform.rect.width < FirstWidth + SecondWidth + Gap;
    public override int layoutPriority => 3;
    public override void CalculateLayoutInputHorizontal()
    {
        base.CalculateLayoutInputHorizontal();
        SetLayoutInputForAxis(0, FirstWidth + SecondWidth + Gap, 1, 0);
    }
    public override void CalculateLayoutInputVertical()
    {
        float h = 0;
        foreach (var child in rectChildren)
        {
            float next = Mathf.Max(LayoutUtility.GetMinHeight(child), LayoutUtility.GetPreferredHeight(child));
            h = Stacked ? h + next + 16 : Mathf.Max(h, next);
        }
        if (Stacked && rectChildren.Count > 0) h -= 16;
        SetLayoutInputForAxis(h, h, 0, 1);
    }
    public override void SetLayoutHorizontal()
    {
        for (int i = 0; i < rectChildren.Count; i++)
            SetChildAlongAxis(rectChildren[i], 0, Stacked || i == 0 ? 0 : FirstWidth + Gap,
                Mathf.Min(rectTransform.rect.width, i == 0 ? FirstWidth : SecondWidth));
    }
    public override void SetLayoutVertical()
    {
        float y = 0;
        foreach (var child in rectChildren)
        {
            float h = Mathf.Max(LayoutUtility.GetMinHeight(child), LayoutUtility.GetPreferredHeight(child));
            SetChildAlongAxis(child, 1, Stacked ? y : 0, h);
            y += h + 16;
        }
    }
}

/// <summary>Centers one declared workspace band; preview and actions can share its edges.</summary>
internal sealed class ToolboxWorkspaceLayout : LayoutGroup
{
    internal float Maximum = 1144;
    internal float PreviewWidth = 320;
    internal float Gap = 24;
    public override int layoutPriority => 3;
    public override void CalculateLayoutInputHorizontal()
    {
        base.CalculateLayoutInputHorizontal();
        SetLayoutInputForAxis(0, Maximum, 1, 0);
    }
    public override void CalculateLayoutInputVertical() => SetLayoutInputForAxis(0, 0, 1, 1);
    public override void SetLayoutHorizontal()
    {
        float available = Mathf.Max(1, rectTransform.rect.width - padding.horizontal);
        float band = Mathf.Min(Maximum, available);
        float left = padding.left + (available - band) * .5f;
        bool two = rectChildren.Count > 1;
        float preview = Mathf.Min(PreviewWidth, band * .4f);
        for (int i = 0; i < rectChildren.Count; i++)
            SetChildAlongAxis(rectChildren[i], 0, i == 0 ? left : left + band - preview,
                i == 0 ? band - (two ? preview + Gap : 0) : preview);
    }
    public override void SetLayoutVertical()
    {
        foreach (var child in rectChildren) SetChildAlongAxis(child, 1, padding.top, Mathf.Max(1, rectTransform.rect.height - padding.vertical));
    }
}

/// <summary>Each record and its header use the same column declaration (negative values are weights).</summary>
internal sealed class ToolboxDataRowLayout : LayoutGroup
{
    internal float[] Columns = { -1, 120 };
    internal float Gap = 16;
    internal float MinimumHeight = 56;
    public override int layoutPriority => 3;
    public override void CalculateLayoutInputHorizontal()
    {
        base.CalculateLayoutInputHorizontal();
        SetLayoutInputForAxis(0, 640, 1, 0);
    }
    public override void CalculateLayoutInputVertical()
    {
        float h = MinimumHeight;
        foreach (var child in rectChildren) h = Mathf.Max(h, padding.vertical + LayoutUtility.GetPreferredHeight(child));
        SetLayoutInputForAxis(h, h, 0, 1);
    }
    public override void SetLayoutHorizontal()
    {
        float width = Mathf.Max(1, rectTransform.rect.width - padding.horizontal - Gap * Mathf.Max(0, Mathf.Max(Columns.Length, rectChildren.Count) - 1));
        float fixedWidth = 0, weight = 0;
        for (int i = 0; i < Mathf.Max(Columns.Length, rectChildren.Count); i++) { float c = Column(i); if (c > 0) fixedWidth += c; else weight -= c; }
        float fixedBudget = weight > 0 ? width * .75f : width;
        float scale = fixedWidth > fixedBudget ? fixedBudget / fixedWidth : 1;
        float flexible = Mathf.Max(1, width - fixedWidth * scale);
        float x = padding.left;
        for (int i = 0; i < rectChildren.Count; i++)
        {
            float c = Column(i), w = c > 0 ? c * scale : flexible * -c / Mathf.Max(1, weight);
            SetChildAlongAxis(rectChildren[i], 0, x, w); x += w + Gap;
        }
    }
    public override void SetLayoutVertical()
    {
        foreach (var child in rectChildren)
        {
            float height = Mathf.Min(rectTransform.rect.height - padding.vertical, Mathf.Max(LayoutUtility.GetMinHeight(child), LayoutUtility.GetPreferredHeight(child)));
            SetChildAlongAxis(child, 1, padding.top + Mathf.Max(0, (rectTransform.rect.height - padding.vertical - height) * .5f), height);
        }
    }
    private float Column(int index) => index < Columns.Length ? Columns[index] : 96;
}
