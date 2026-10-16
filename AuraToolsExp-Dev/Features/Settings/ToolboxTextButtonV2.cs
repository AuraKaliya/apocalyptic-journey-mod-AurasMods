using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using AuraUi.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.Settings;

internal sealed class ToolboxTextButtonV2 : MonoBehaviour, ILayoutElement
{
    internal enum ActionState { Ready, Busy, Unavailable }
    private Button? button;
    private TextMeshProUGUI? labelText;
    private float requestedWidth;
    private float measuredWidth;
    public float minWidth => -1;
    public float preferredWidth => measuredWidth;
    public float flexibleWidth => -1;
    public float minHeight => -1;
    public float preferredHeight => -1;
    public float flexibleHeight => -1;
    public int layoutPriority => 2;
    public void CalculateLayoutInputHorizontal()
    {
        measuredWidth = requestedWidth;
        if (labelText == null || !labelText.isActiveAndEnabled || labelText.font == null || labelText.fontSharedMaterial == null) return;
        measuredWidth = Mathf.Max(requestedWidth, Mathf.Min(320, labelText.GetPreferredValues(labelText.text).x + 32));
    }
    public void CalculateLayoutInputVertical() { }
    private AuraTools.DetailUi.ToolboxControlStyle? style;
    internal static Button Create(Transform parent, string label, Action action, float width, float height)
    {
        var root = AuraToolsUi.CreateLayout("ToolboxTextButton-" + label, parent);
        var text = AuraToolsUi.AddTmpFillText(root.transform, label, 16, TextAnchor.MiddleCenter, ToolboxVisualSpec.Text);
        var element = AuraToolsUi.EnsureLayoutElement(root);
        element.minWidth = Mathf.Min(112, Mathf.Max(64, width));
        element.preferredWidth = width;
        element.minHeight = element.preferredHeight = Mathf.Max(32, height);
        element.flexibleWidth = element.flexibleHeight = 0;
        text.margin = new Vector4(12, 2, 12, 2);
        var image = ToolboxSurfaceV2.ApplyControl(root);
        var button = root.AddComponent<Button>(); button.targetGraphic = image;
        button.onClick.AddListener(() => AuraToolsUi.RunConfigAction(action));
        root.AddComponent<AuraUiButtonSoundRelay>().Configure(button, AuraUiButtonSoundStyle.Pure);
        var view = root.AddComponent<ToolboxTextButtonV2>(); view.button = button;
        view.labelText = text; view.requestedWidth = view.measuredWidth = width;
        view.style = AuraTools.DetailUi.ToolboxControlStyle.Attach(button);
        return button;
    }
    internal void SetPrimary() => SetKind(AuraTools.DetailUi.ToolboxControlKind.Primary);
    internal void SetKind(AuraTools.DetailUi.ToolboxControlKind kind)
    {
        if (button != null) style = AuraTools.DetailUi.ToolboxControlStyle.Attach(button, kind);
    }
    internal void SetSelected(bool selected) { style?.SetSelected(selected); }
    internal void SetActionState(ActionState state, string reason = "")
    {
        if (button == null) return;
        button.interactable = state == ActionState.Ready;
        style?.SetBusy(state == ActionState.Busy);
        ToolboxTooltipTrigger.Attach(gameObject, state == ActionState.Ready ? "" :
            !string.IsNullOrWhiteSpace(reason) ? reason : state == ActionState.Busy ? TextCatalog.Text("正在处理") : TextCatalog.Text("当前不可用"));
    }
}

