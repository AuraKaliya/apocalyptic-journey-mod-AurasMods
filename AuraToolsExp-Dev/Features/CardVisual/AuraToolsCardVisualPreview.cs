using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AuraGameData.Shared.GameApi;
using AuraToolsExp.Dll.Features.CustomCards;
using AuraToolsExp.Dll.Features.Settings;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.CardVisual;

internal sealed class AuraToolsCardVisualPreview : MonoBehaviour
{
    private CustomCardPreviewHost.IDefinitionPreview? view;
    private Text? message;
    private string currentId = "";
    private Vector2 lastSize;
    internal void Bind(string qualifiedId, bool frame, string themeId, string skinId, string effectId,
        IReadOnlyDictionary<string,float>? parameters)
    {
        if (!isActiveAndEnabled) return;
        try
        {
            var identity = AuraToolsContentIdentity.Parse(qualifiedId);
            var card = AuraGameDataHostApi.Table(DataType.Card).FirstOrDefault(c => string.Equals(c.Id,identity.ContentId,StringComparison.OrdinalIgnoreCase)
                && (!identity.IsQualified || string.Equals(c.OwnerModId,identity.OwnerModId,StringComparison.OrdinalIgnoreCase)));
            if (card == null) { Clear(); ShowMessage(TextCatalog.Text("选择目标后查看卡牌预览。")); return; }
            view ??= CustomCardPreviewHost.CreateDefinition((RectTransform)transform);
            if (currentId != qualifiedId) { view.BindFields(card.Fields); currentId = qualifiedId; }
            AuraToolsCardVisualRuntime.ApplyEditorPreview(view.Root, frame, themeId, skinId, effectId, parameters);
            view.Fit(((RectTransform)transform).rect.size);
            if (message != null) message.gameObject.SetActive(false);
        }
        catch (Exception ex) { Clear(); ShowMessage(TextCatalog.Text("卡牌预览暂不可用\n{0}", ex.Message)); }
    }
    private void ShowMessage(string value)
    {
        message ??= AuraToolsUi.AddText(transform, "", 14, TextAnchor.MiddleCenter, AuraToolsUi.MutedText, 120, 1);
        message.text = value; message.gameObject.SetActive(true);
        var rect = message.rectTransform; rect.anchorMin = Vector2.zero; rect.anchorMax = Vector2.one;
        rect.offsetMin = new(8, 8); rect.offsetMax = new(-8, -8);
    }
    private void LateUpdate()
    {
        var next = ((RectTransform)transform).rect.size;
        if (next == lastSize) return;
        lastSize = next; view?.Fit(next);
    }
    private void Clear() { view?.Dispose(); view = null; currentId = ""; }
    private void OnDisable() => Clear();
    private void OnDestroy() => Clear();
}

internal sealed class CardVisualDockLayout : MonoBehaviour
{
    internal Transform Owner = null!;
    internal GameObject Dock = null!;
    internal Button Open = null!;
    internal Action Refresh = null!;
    private float width = -1;
    private void LateUpdate()
    {
        if (Owner == null || Dock == null) return;
        var next = ((RectTransform)Owner).rect.width;
        if (Mathf.Abs(next - width) < .5f) return;
        width = next;
        bool visible = width >= 960;
        Dock.SetActive(visible); Open.gameObject.SetActive(!visible);
        var layout = GetComponent<AuraTools.DetailUi.ToolboxWorkspaceLayout>();
        layout.PreviewWidth = width >= 1200 ? 320 : 280;
        if (visible) Refresh();
    }
}
