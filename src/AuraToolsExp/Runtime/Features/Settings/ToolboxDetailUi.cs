using AuraTools.DetailUi;
using AuraUi.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.Settings;

/// <summary>Product-owned workspace components. These never read or persist module state.</summary>
internal static partial class ToolboxDetailUi
{
    internal static void Constrain(Transform content, float maximum = 980)
    {
        var sizing = content.GetComponent<ToolboxContentWidth>() ?? content.gameObject.AddComponent<ToolboxContentWidth>();
        sizing.Maximum = maximum;
    }

    internal static void Selected(Button? button, bool selected)
    {
        if (button != null) button.GetComponent<ToolboxTextButtonV2>()?.SetSelected(selected);
    }

    internal static TMPro.TextMeshProUGUI Badge(Transform parent, string value, Color? tint = null)
    {
        var root = AuraToolsUi.CreateSettingsRow(parent, "StatusBadge", height: 28, padding: new RectOffset(8, 8, 0, 0));
        AuraToolsUi.SetFixedSize(root, Mathf.Max(56, value.Length * 14 + 16), 28);
        AuraToolsUi.AddImage(root, ToolboxDesignTokens.SurfaceRaised);
        ToolboxOutline.Attach(root, tint ?? ToolboxDesignTokens.BorderControl);
        return AuraToolsUi.AddTmpText(parent: root.transform, value: value, fontSize: 14, anchor: TextAnchor.MiddleCenter,
            color: tint ?? AuraToolsUi.MutedText, preferredHeight: 28);
    }
    internal static Button Primary(Button button)
    {
        button.GetComponent<ToolboxTextButtonV2>()?.SetPrimary();
        return button;
    }

    internal static void Split(Transform parent, string name, out Transform sidebar, out Transform primary)
    {
        var root = AuraToolsUi.CreateLayout(name, parent);
        root.AddComponent<ToolboxSplitLayout>();
        sidebar = AuraToolsUi.CreateScroll(root.transform, name + "Navigation");
        primary = AuraToolsUi.CreateScroll(root.transform, name + "Content");
    }

    internal static Transform Columns(Transform parent, string name, float minimumWidth = 480)
    {
        var root = AuraToolsUi.CreateLayout(name, parent);
        var grid = root.AddComponent<ToolboxSectionLayout>();
        grid.MinimumColumnWidth = minimumWidth;
        return root.transform;
    }

    internal static Transform Section(Transform parent, string title, string description = "")
    {
        var root = AuraToolsUi.CreateLayout("Section-" + title, parent);
        AuraUiStableId.Assign(root, "section." + title);
        AuraToolsUi.AddSectionImage(root);
        var stack = root.AddComponent<VerticalLayoutGroup>();
        stack.padding = new RectOffset(24, 24, 16, 24);
        stack.spacing = 12;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        var heading = AuraToolsUi.AddText(root.transform, title, 20, TextAnchor.MiddleLeft, AuraToolsUi.Text, 40);
        heading.fontStyle = FontStyle.Bold;
        if (!string.IsNullOrWhiteSpace(description)) Paragraph(root.transform, description);
        return root.transform;
    }

    internal static Text Paragraph(Transform parent, string value, Color? color = null)
    {
        var label = AuraToolsUi.AddText(parent, value, 16, TextAnchor.UpperLeft, color ?? AuraToolsUi.MutedText, 40, 1);
        label.resizeTextForBestFit = false;
        label.horizontalOverflow = HorizontalWrapMode.Wrap;
        label.verticalOverflow = VerticalWrapMode.Overflow;
        // Text owns its content height; the parent LayoutGroup supplies its readable width.
        var size = label.GetComponent<LayoutElement>();
        size.minHeight = 24; size.preferredHeight = -1;
        return label;
    }

    internal static Transform Identity(Transform parent, string title, string description, Color? titleColor = null)
    {
        var root = AuraToolsUi.CreateLayout("Identity", parent);
        var size = AuraToolsUi.EnsureLayoutElement(root);
        size.minWidth = 200; size.flexibleWidth = 1;
        var stack = root.AddComponent<VerticalLayoutGroup>();
        stack.spacing = 4;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true; stack.childForceExpandHeight = false;
        var heading = Paragraph(root.transform, title, titleColor ?? AuraToolsUi.Text);
        heading.fontSize = 18; heading.fontStyle = FontStyle.Bold;
        if (!string.IsNullOrWhiteSpace(description)) Paragraph(root.transform, description);
        return root.transform;
    }

    internal static void Empty(Transform parent, string title, string description)
    {
        var panel = Section(parent, title);
        Paragraph(panel, description);
    }

    internal static GameObject Row(Transform parent, string name, float minimumHeight = 56)
    {
        var row = AuraToolsUi.CreateSettingsRow(parent, name, "detail." + name, minimumHeight,
            12, new RectOffset(16, 16, 8, 8));
        AuraToolsUi.AddListRowImage(row, AuraToolsUi.Row);
        return row;
    }

    internal static void FluidHeight(GameObject root)
    {
        var size = AuraToolsUi.EnsureLayoutElement(root);
        size.minHeight = 0; size.preferredHeight = -1; size.flexibleHeight = 0;
    }
}
