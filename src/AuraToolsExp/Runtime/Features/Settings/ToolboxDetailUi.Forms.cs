using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using AuraTools.DetailUi;
using AuraUi.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.Settings;

internal static partial class ToolboxDetailUi
{
    internal static Transform FormSheet(Transform parent, string name, float maximum = 1144, bool surface = true)
    {
        Constrain(parent, maximum);
        var root = AuraToolsUi.CreateLayout("FormSheet-" + name, parent);
        if (surface) AuraToolsUi.AddSectionImage(root);
        var stack = root.AddComponent<VerticalLayoutGroup>();
        stack.padding = new RectOffset(24, 24, 8, 16);
        stack.spacing = 0;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        return root.transform;
    }

    internal static Transform FormGroup(Transform sheet, string title, string description = "")
    {
        foreach (Transform child in sheet)
            if (child.GetComponent<LayoutElement>()?.ignoreLayout != true) { Rule(sheet); break; }
        var root = AuraToolsUi.CreateLayout("FormGroup-" + title, sheet);
        AuraUiStableId.Assign(root, "form-group." + title);
        var stack = root.AddComponent<VerticalLayoutGroup>();
        stack.spacing = 0;
        stack.childControlWidth = stack.childControlHeight = true;
        stack.childForceExpandWidth = true;
        stack.childForceExpandHeight = false;
        var titleText = AuraToolsUi.AddText(root.transform, title, 20, TextAnchor.MiddleLeft, AuraToolsUi.Text, 56, 1);
        titleText.fontStyle = FontStyle.Bold;
        if (!string.IsNullOrWhiteSpace(description)) Paragraph(root.transform, description);
        return root.transform;
    }

    internal static Transform Field(Transform parent, string label, string help = "", float valueWidth = 480, float labelWidth = 160)
    {
        var root = AuraToolsUi.CreateLayout("FormRow-" + label, parent);
        AuraUiStableId.Assign(root, "form-row." + label);
        var layout = root.AddComponent<ToolboxFormRow>();
        layout.LabelWidth = labelWidth;
        layout.ValueWidth = valueWidth;
        layout.padding = new RectOffset(0, 0, 12, 12);
        var context = parent.GetComponentInParent<ToolboxContentWidth>();
        var workspace = parent.GetComponentInParent<ToolboxWorkspaceLayout>();
        layout.WidthReference = workspace != null ? workspace.transform.parent as RectTransform : context != null ? context.transform as RectTransform : parent.GetComponentInParent<ScrollRect>()?.viewport;
        var text = AuraToolsUi.AddText(root.transform, label, 16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 24);
        text.horizontalOverflow = HorizontalWrapMode.Wrap;
        text.verticalOverflow = VerticalWrapMode.Overflow;
        var textSize = text.GetComponent<LayoutElement>();
        textSize.minHeight = 24; textSize.preferredHeight = -1;
        var slot = Bound(root.transform, valueWidth, "Value");
        if (!string.IsNullOrWhiteSpace(help))
        {
            var helper = AuraToolsUi.AddText(root.transform, help, 14, TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 24);
            helper.horizontalOverflow = HorizontalWrapMode.Wrap;
            helper.verticalOverflow = VerticalWrapMode.Overflow;
            var helperSize = helper.GetComponent<LayoutElement>();
            helperSize.minHeight = 24; helperSize.preferredHeight = -1;
        }
        return slot;
    }

    internal static Transform Bound(Transform parent, float maximum, string name = "FieldSlot", bool stretch = false)
    {
        var root = AuraToolsUi.CreateLayout(name, parent);
        var layout = root.AddComponent<ToolboxFieldSlot>();
        layout.Maximum = maximum; layout.StretchChildren = stretch;
        return root.transform;
    }

    internal static Transform Actions(Transform parent, string name = "Actions")
    {
        var row = AuraToolsUi.CreateSettingsRow(parent, name, height: 40, padding: new RectOffset());
        AuraToolsUi.EnsureLayoutElement(row).flexibleWidth = 1;
        return row.transform;
    }

    internal static GameObject FormValueRow(Transform parent, string name, string label = "", string help = "")
    {
        var value = Field(parent, label, help);
        var row = value.parent.gameObject;
        row.name = "FormRow-" + name;
        AuraUiStableId.Assign(row, "form-row." + name);
        return Actions(value, name).gameObject;
    }

    internal static Text SetFieldLabel(Transform value, string label)
    {
        var row = value.GetComponentInParent<ToolboxFormRow>();
        if (row == null) throw new InvalidOperationException("A field label requires a declared form row.");
        var text = row.transform.GetChild(0).GetComponent<Text>();
        text.text = label;
        return text;
    }

    internal static Toggle ToggleField(Transform parent, string label, bool value, Action<bool> changed, string help = "", string caption = "启用")
    {
        var field = Field(parent, label, help);
        var line = Actions(field, "ToggleValue");
        var toggle = AuraToolsUi.AddToggle(line, value, changed);
        AuraToolsUi.AddText(line, TextCatalog.Text(caption), 16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 40);
        return toggle;
    }

    internal static void Range(Transform parent, float value, float minimum, float maximum, float step, int decimals, Action<float> changed)
    {
        var row = AuraToolsUi.CreateLayout("RangeValue", parent);
        var layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 16; layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        var size = AuraToolsUi.SetFixedSize(row, 360, 40);
        var root = AuraToolsUi.CreateLayout("Slider", row.transform);
        var sliderSize = AuraToolsUi.SetFixedSize(root, 240, 40); sliderSize.minWidth = 32; sliderSize.flexibleWidth = 1;
        var background = AuraToolsUi.AddImage(root, Color.clear);
        var track = AuraToolsUi.CreateRect("Track", root.transform, new Vector2(0,.5f), new Vector2(1,.5f), new Vector2(.5f,.5f), new Vector2(-14,4));
        var trackImage = AuraToolsUi.AddImage(track, ToolboxDesignTokens.BorderSubtle); trackImage.raycastTarget = false;
        var area = AuraToolsUi.CreateRect("HandleArea", root.transform, new Vector2(0,.5f), new Vector2(1,.5f), new Vector2(.5f,.5f), new Vector2(-14,14));
        var handle = AuraToolsUi.CreateRect("Handle", area.transform, new Vector2(0,0), new Vector2(0,1), new Vector2(.5f,.5f), new Vector2(14,0));
        var thumb = AuraToolsUi.AddImage(handle, ToolboxDesignTokens.Accent); ToolboxSurfaceShape.Apply(thumb,7);
        var slider = root.AddComponent<Slider>(); slider.targetGraphic = thumb; slider.handleRect = (RectTransform)handle.transform;
        slider.minValue = minimum; slider.maxValue = maximum; slider.SetValueWithoutNotify(value);
        InputField? input = null;
        float Normalize(float next) => Mathf.Clamp(minimum + Mathf.Round((next-minimum)/Mathf.Max(.0001f,step))*step,minimum,maximum);
        string Format(float next) => next.ToString("F"+Mathf.Clamp(decimals,0,4),System.Globalization.CultureInfo.InvariantCulture);
        void Apply(float next)
        {
            next = Normalize(next); slider.SetValueWithoutNotify(next);
            if (input != null) input.SetTextWithoutNotify(Format(next));
            changed(next);
        }
        input = AuraToolsUi.AddInput(row.transform, Format(value), text =>
        {
            if (float.TryParse(text,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var next)
                && !float.IsNaN(next) && !float.IsInfinity(next)) Apply(next);
        }, 88, 40);
        slider.onValueChanged.AddListener(Apply);
    }

    internal static void Rule(Transform parent)
    {
        var rule = AuraToolsUi.CreateLayout("SectionRule", parent);
        AuraToolsUi.SetFixedHeight(rule, 1);
        AuraToolsUi.AddImage(rule, ToolboxDesignTokens.BorderSubtle).raycastTarget = false;
    }

    internal static GameObject DataRow(Transform parent, string name, float[] columns, float height = 56, bool surface = true)
    {
        var root = AuraToolsUi.CreateLayout(name, parent);
        AuraUiStableId.Assign(root, "data-row." + name);
        var layout = root.AddComponent<ToolboxDataRowLayout>();
        layout.Columns = columns;
        layout.MinimumHeight = height;
        layout.padding = new RectOffset(16, 16, 8, 8);
        if (surface) AuraToolsUi.AddListRowImage(root, AuraToolsUi.Row);
        return root;
    }
}
