using TextCatalog = Terrias.Dll.Infrastructure.TerriasTextCatalog;
using System;
using System.Collections.Generic;
using AuraUi.Shared;
using Terrias.Dll.GameApi;
using Terrias.Dll.Hooks.Ui;
using Terrias.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;
using Witch;
using Witch.Core;

namespace Terrias.Dll.Hooks;

public static class SolarMemorySetupFlowRuntime
{
    private const int OriginSetupPointTotal = 50;
    private const int OriginLargeStep = 10;
    private const string OriginWindowName = "Terrias_SolarMemoryOriginSetup";
    private const string BlessingChromeName = "Terrias_SolarMemoryBlessingSetup";
    private static readonly Color Gold = new(0.82f, 0.72f, 0.42f);
    private static readonly Color PaleGold = new(0.93f, 0.86f, 0.58f);
    private static readonly Color DeepBlue = new(0.02f, 0.02f, 0.16f, 0.98f);
    private static readonly Color HeaderTint = new(0.025f, 0.025f, 0.14f, 0.98f);
    private static readonly Color RowTint = new(0.07f, 0.07f, 0.21f, 0.98f);
    private static readonly Dictionary<string, int> pendingOriginAdds = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Text> originValueTexts = new(StringComparer.Ordinal);
    private static GameObject? activeOriginRoot;
    private static GameObject? activeBlessingChrome;
    private static Text? originSummaryText;
    private static Text? originHintText;
    private static bool blessingStepActive;

    public static bool IsBlessingStepActive => blessingStepActive;

    public static bool IsOriginWindowOpen => activeOriginRoot != null;

    public static void StartAfterStarterDeck()
    {
        SolarMemoryPreparationRuntime.StartOrResume();
    }

    public static void OpenOriginSetupWindow()
    {
        try
        {
            CloseOriginWindow();
            EnsureSetupVars();

            var parent = TerriasModalHost.ModalParent();
            if (parent == null || RoleTable.Instance == null)
            {
                return;
            }

            pendingOriginAdds.Clear();
            originValueTexts.Clear();
            foreach (var spec in OriginSpecs())
            {
                pendingOriginAdds[spec.Key] = 0;
            }

            activeOriginRoot = TerriasModalHost.CreateFullscreenRoot(
                OriginWindowName,
                parent,
                new Color(0f, 0f, 0f, 0.74f));

            var window = CreateRect("Window", activeOriginRoot.transform, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f), new Vector2(760f, 520f));
            ApplyPanelImage(window.gameObject, DeepBlue, true);

            var header = CreateRect("Header", window.transform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
                new Vector2(-44f, 86f));
            header.anchoredPosition = new Vector2(0f, -22f);
            ApplyPanelImage(header.gameObject, HeaderTint, true);
            AddText(header, "Title", TextCatalog.Text("日耀回忆·本源加点"), 28, FontStyle.Bold, TextAnchor.MiddleCenter, PaleGold,
                Vector2.zero, new Vector2(700f, 42f));
            originSummaryText = AddText(header, "Summary", "", 17, FontStyle.Normal, TextAnchor.MiddleCenter, Gold,
                new Vector2(0f, -30f), new Vector2(700f, 28f));

            var y = -132f;
            foreach (var spec in OriginSpecs())
            {
                CreateOriginRow(window, spec.Key, spec.Label, y);
                y -= 68f;
            }

            originHintText = AddText(window, "Hint", "", 15, FontStyle.Normal, TextAnchor.MiddleLeft, PaleGold,
                new Vector2(36f, -448f), new Vector2(330f, 40f));
            CreateButton(window, "Reset", TextCatalog.Text("重置"), new Vector2(380f, -448f), new Vector2(140f, 44f), ResetOriginPending);
            CreateButton(window, "Confirm", TextCatalog.Text("确认"), new Vector2(550f, -448f), new Vector2(140f, 44f), ConfirmOriginSetup);
            RefreshOriginTexts();
        }
        catch (Exception ex)
        {
            TerriasLog.Error("Solar memory origin setup window failed", ex);
        }
    }

    private static void CreateOriginRow(RectTransform window, string key, string label, float y)
    {
        var row = CreateRect("Origin-" + key, window, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0.5f, 1f),
            new Vector2(-70f, 58f));
        row.anchoredPosition = new Vector2(0f, y);
        ApplyPanelImage(row.gameObject, RowTint, true);
        var nameText = AddText(row, "Name", label, 21, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white, Vector2.zero, new Vector2(140f, 52f));
        AnchorTextFromLeft(nameText, 24f);
        var roleText = AddText(row, "Role", OriginRoleLabel(key), 16, FontStyle.Bold, TextAnchor.MiddleCenter, Gold, Vector2.zero, new Vector2(74f, 52f));
        AnchorTextFromLeft(roleText, 182f);

        var controls = CreateRect("Controls-" + key, row, new Vector2(1f, 0.5f), new Vector2(1f, 0.5f), new Vector2(1f, 0.5f),
            new Vector2(340f, 44f));
        controls.anchoredPosition = new Vector2(-32f, 0f);
        var layout = controls.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = true;

        CreateLayoutButton(controls, "-", new Vector2(58f, 42f), () => RemoveOriginPoint(key));
        var valueBox = CreateLayoutBox(controls, "ValueBox-" + key, new Vector2(96f, 42f));
        ApplyPanelImage(valueBox.gameObject, HeaderTint, true);
        originValueTexts[key] = AddText(valueBox, "Value", "", 20, FontStyle.Bold, TextAnchor.MiddleCenter, PaleGold,
            Vector2.zero, new Vector2(96f, 42f));
        CreateLayoutButton(controls, "+", new Vector2(58f, 42f), () => AddOriginPoint(key, 1));
        CreateLayoutButton(controls, "++", new Vector2(70f, 42f), () => AddOriginPoint(key, OriginLargeStep));
    }

    private static void AddOriginPoint(string key, int amount)
    {
        var add = AllowedOriginAdd(key, amount);
        if (add <= 0)
        {
            var cap = OriginCapFor(key);
            SetOriginHint(OriginRemaining() <= 0
                ? TextCatalog.Text("本源点数已分配完成。")
                : TextCatalog.Text("该本源已达到 {0} 点上限。", cap));
            return;
        }

        pendingOriginAdds[key] = pendingOriginAdds.TryGetValue(key, out var current) ? current + add : add;
        RefreshOriginTexts();
        if (add < amount)
        {
            SetOriginHint(TextCatalog.Text("已添加 {0} 点，受剩余点数或本源动态上限限制。", add));
        }
    }

    private static void RemoveOriginPoint(string key)
    {
        if (!pendingOriginAdds.TryGetValue(key, out var current) || current <= 0)
        {
            return;
        }

        pendingOriginAdds[key] = current - 1;
        RefreshOriginTexts();
    }

    private static void ResetOriginPending()
    {
        foreach (var key in OriginSpecKeys())
        {
            pendingOriginAdds[key] = 0;
        }

        RefreshOriginTexts();
    }

    private static void ConfirmOriginSetup()
    {
        NormalizePendingOriginAdds();
        if (OriginRemaining() > 0)
        {
            SetOriginHint(TextCatalog.Text("请先分配完所有本源点数。"));
            RefreshOriginTexts();
            return;
        }

        var role = RoleTable.Instance;
        if (role == null)
        {
            return;
        }

        foreach (var pair in pendingOriginAdds)
        {
            if (pair.Value > 0 && role.VarsMap.ContainsKey(pair.Key))
            {
                role.UseVarsChanges(pair.Key, pair.Value);
            }
        }

        SolarMemoryPlayerSetupState.SetInt(TerriasIds.SolarMemoryOriginPointsKey, 0);
        SolarMemoryPlayerSetupState.SetFlag(TerriasIds.SolarMemoryOriginConfiguredKey, true);
        CloseOriginWindow();
        TerriasLog.Info("[SolarMemorySetup] origin allocation confirmed.");
        SolarMemoryPreparationRuntime.CompleteOriginAllocation();
    }

    public static void OpenBlessingSetupWindow()
    {
        try
        {
            if (!SolarMemoryModeRuntime.IsSolarMemoryRun() || RoleTable.Instance == null)
            {
                return;
            }

            EnsureSetupVars();
            if (SolarMemoryPlayerSetupState.IsSet(TerriasIds.SolarMemoryBlessConfiguredKey))
            {
                SolarMemoryPreparationRuntime.CompleteBlessingSelection();
                return;
            }

            blessingStepActive = true;
            TerriasLog.Info("[SolarMemorySetup] opening blessing picker.");
            SolarMemoryBlessingPickerRuntime.Open(() =>
            {
                blessingStepActive = false;
                SolarMemoryPreparationRuntime.CompleteBlessingSelection();
            });
            if (!SolarMemoryBlessingPickerRuntime.IsOpen
                && !SolarMemoryPlayerSetupState.IsSet(TerriasIds.SolarMemoryBlessConfiguredKey))
            {
                blessingStepActive = false;
            }
        }
        catch (Exception ex)
        {
            blessingStepActive = false;
            CloseBlessingChrome();
            SolarMemoryBlessingPickerRuntime.Close();
            TerriasLog.Error("Solar memory blessing setup failed", ex);
        }
    }

    public static void ClosePreparationWindows()
    {
        CloseOriginWindow();
        CloseBlessingChrome();
        SolarMemoryBlessingPickerRuntime.Close();
        blessingStepActive = false;
    }

    private static void CreateBlessingChrome(Transform parent, int step)
    {
        CloseBlessingChrome();
        activeBlessingChrome = CreateRect(BlessingChromeName, parent, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero).gameObject;
        activeBlessingChrome.transform.SetAsLastSibling();

        var header = CreateRect("Header", activeBlessingChrome.transform, new Vector2(0.5f, 1f), new Vector2(0.5f, 1f),
            new Vector2(0.5f, 1f), new Vector2(720f, 82f));
        header.anchoredPosition = new Vector2(0f, -24f);
        ApplyPanelImage(header.gameObject, HeaderTint, false);
        AddText(header, "Title", TextCatalog.Text("日耀回忆·祝福选取"), 28, FontStyle.Bold, TextAnchor.MiddleCenter,
            PaleGold, new Vector2(0f, -8f), new Vector2(680f, 40f));
        AddText(header, "Progress", TextCatalog.Text("祝福 {0}/5", Math.Min(5, step)), 18, FontStyle.Normal, TextAnchor.MiddleCenter,
            Gold, new Vector2(0f, -46f), new Vector2(680f, 28f));
    }

    private static void EnsureSetupVars()
    {
        if (SolarMemoryPlayerSetupState.GetValue(TerriasIds.SolarMemoryOriginPointsKey, "") == "")
        {
            SolarMemoryPlayerSetupState.SetInt(TerriasIds.SolarMemoryOriginPointsKey, OriginAssignablePointTotal());
        }

        if (!SolarMemoryPlayerSetupState.IsSet(TerriasIds.SolarMemoryOriginConfiguredKey))
        {
            var assignable = OriginAssignablePointTotal();
            if (SolarMemoryPlayerSetupState.GetInt(TerriasIds.SolarMemoryOriginPointsKey, 0) != assignable)
            {
                SolarMemoryPlayerSetupState.SetInt(TerriasIds.SolarMemoryOriginPointsKey, assignable);
            }
        }
    }

    private static bool IsSetupFinished()
    {
        return SolarMemoryPlayerSetupState.IsSet(TerriasIds.SolarMemorySetupFinishedKey);
    }

    private static int BlessingPickCount()
    {
        return SolarMemoryPlayerSetupState.GetInt(TerriasIds.SolarMemoryBlessPickCountKey, 0);
    }

    private static int OriginRemaining()
    {
        var total = Math.Max(0, SolarMemoryPlayerSetupState.GetInt(TerriasIds.SolarMemoryOriginPointsKey, OriginSetupPointTotal));
        var used = 0;
        foreach (var value in pendingOriginAdds.Values)
        {
            used += Math.Max(0, value);
        }

        return Math.Max(0, total - used);
    }

    private static void RefreshOriginTexts()
    {
        var role = RoleTable.Instance;
        if (role == null)
        {
            return;
        }

        foreach (var spec in OriginSpecs())
        {
            if (!originValueTexts.TryGetValue(spec.Key, out var text))
            {
                continue;
            }

            var baseValue = OriginBaseValue(spec.Key);
            var pending = pendingOriginAdds.TryGetValue(spec.Key, out var add) ? add : 0;
            var cap = OriginCapFor(spec.Key);
            text.text = pending > 0 ? baseValue + " +" + pending + "/" + cap : baseValue + "/" + cap;
        }

        if (originSummaryText != null)
        {
            originSummaryText.text = TextCatalog.Text("剩余本源点数：{0}/{1}", OriginRemaining(), OriginAssignablePointTotal());
        }

        SetOriginHint(OriginRemaining() == 0
            ? TextCatalog.Text("可以确认，下一步将进入祝福选取。")
            : TextCatalog.Text("请分配 {0} 点本源点数。", OriginAssignablePointTotal()));
    }

    private static int AllowedOriginAdd(string key, int amount)
    {
        var remaining = OriginRemaining();
        if (remaining <= 0 || amount <= 0)
        {
            return 0;
        }

        var pending = pendingOriginAdds.TryGetValue(key, out var add) ? add : 0;
        var capacity = OriginCapFor(key) - OriginBaseValue(key) - pending;
        return Math.Max(0, Math.Min(amount, Math.Min(remaining, capacity)));
    }

    private static int OriginAssignablePointTotal()
    {
        var capacity = 0;
        foreach (var key in OriginSpecKeys())
        {
            capacity += Math.Max(0, OriginCapFor(key) - OriginBaseValue(key));
        }

        return Math.Min(OriginSetupPointTotal, capacity);
    }

    private static void NormalizePendingOriginAdds()
    {
        var keys = new List<string>();
        foreach (var key in OriginSpecKeys())
        {
            keys.Add(key);
            if (!pendingOriginAdds.TryGetValue(key, out var pending) || pending <= 0)
            {
                continue;
            }

            var cap = OriginCapFor(key);
            var allowed = Math.Max(0, cap - OriginBaseValue(key));
            if (pending > allowed)
            {
                pendingOriginAdds[key] = allowed;
            }
        }

        var overflow = 0;
        foreach (var value in pendingOriginAdds.Values)
        {
            overflow += Math.Max(0, value);
        }

        overflow -= OriginAssignablePointTotal();
        for (var i = keys.Count - 1; i >= 0 && overflow > 0; i--)
        {
            var key = keys[i];
            if (!pendingOriginAdds.TryGetValue(key, out var pending) || pending <= 0)
            {
                continue;
            }

            var remove = Math.Min(pending, overflow);
            pendingOriginAdds[key] = pending - remove;
            overflow -= remove;
        }
    }

    private static int OriginCapFor(string key)
    {
        var role = RoleTable.Instance;
        if (role == null)
        {
            return 20;
        }

        var chosen = role.ChooseVars;
        if (chosen != null && chosen.Count > 0 && string.Equals(chosen[0], key, StringComparison.Ordinal))
        {
            return role.MainVarUpperBound;
        }

        if (chosen != null && chosen.Contains(key))
        {
            return role.SecondaryVarUpperBound;
        }

        return role.OtherVarUpperBound;
    }

    private static string OriginRoleLabel(string key)
    {
        var role = RoleTable.Instance;
        var chosen = role?.ChooseVars;
        if (chosen != null && chosen.Count > 0 && string.Equals(chosen[0], key, StringComparison.Ordinal))
        {
            return TextCatalog.Text("主");
        }

        if (chosen != null && chosen.Contains(key))
        {
            return TextCatalog.Text("次");
        }

        return TextCatalog.Text("未选");
    }

    private static int OriginBaseValue(string key)
    {
        var role = RoleTable.Instance;
        return role != null && role.VarsMap.TryGetValue(key, out var value) ? value : 0;
    }

    private static void SetOriginHint(string value)
    {
        if (originHintText != null)
        {
            originHintText.text = value;
        }
    }

    private static IEnumerable<(string Key, string Label)> OriginSpecs()
    {
        yield return ("Strength", TextCatalog.Text("魔力"));
        yield return ("Lucky", TextCatalog.Text("精神"));
        yield return ("Perceive", TextCatalog.Text("感知"));
        yield return ("Wisdom", TextCatalog.Text("幸运"));
    }

    private static IEnumerable<string> OriginSpecKeys()
    {
        foreach (var spec in OriginSpecs())
        {
            yield return spec.Key;
        }
    }

    private static RectTransform CreateButton(RectTransform parent, string name, string label, Vector2 anchoredPosition, Vector2 size, Action action)
    {
        var rect = CreateRect(name, parent, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(0f, 1f), size);
        rect.anchoredPosition = anchoredPosition;
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = TerriasUiSprites.Button("[SolarMemorySetup]");
        image.type = image.sprite != null ? Image.Type.Sliced : Image.Type.Simple;
        image.color = image.sprite != null ? Color.white : new Color(0.05f, 0.05f, 0.22f, 0.96f);
        var button = rect.gameObject.AddComponent<Button>();
        AuraUiButtonFeedback.Apply(button, image, PaleGold);
        button.onClick.AddListener(new UnityAction(action));
        AddText(rect, "Text", label, 16, FontStyle.Bold, TextAnchor.MiddleCenter, PaleGold, Vector2.zero, size);
        return rect;
    }

    private static void AnchorTextFromLeft(Text text, float x)
    {
        var rect = (RectTransform)text.transform;
        rect.anchorMin = new Vector2(0f, 0.5f);
        rect.anchorMax = new Vector2(0f, 0.5f);
        rect.pivot = new Vector2(0f, 0.5f);
        rect.anchoredPosition = new Vector2(x, 0f);
    }

    private static RectTransform CreateLayoutBox(Transform parent, string name, Vector2 size)
    {
        var rect = CreateRect(name, parent, Vector2.zero, Vector2.one, new Vector2(0.5f, 0.5f), size);
        var element = rect.gameObject.AddComponent<LayoutElement>();
        element.minWidth = size.x;
        element.preferredWidth = size.x;
        element.minHeight = size.y;
        element.preferredHeight = size.y;
        return rect;
    }

    private static Button CreateLayoutButton(Transform parent, string label, Vector2 size, Action action)
    {
        var rect = CreateLayoutBox(parent, "Button-" + label, size);
        var image = rect.gameObject.AddComponent<Image>();
        image.sprite = TerriasUiSprites.Button("[SolarMemorySetup]");
        image.type = image.sprite != null ? Image.Type.Sliced : Image.Type.Simple;
        image.color = image.sprite != null ? Color.white : new Color(0.05f, 0.05f, 0.22f, 0.96f);
        var button = rect.gameObject.AddComponent<Button>();
        AuraUiButtonFeedback.Apply(button, image, PaleGold);
        button.onClick.AddListener(new UnityAction(action));
        AddText(rect, "Text", label, 18, FontStyle.Bold, TextAnchor.MiddleCenter, PaleGold, Vector2.zero, size);
        return button;
    }

    private static Text AddText(RectTransform parent, string name, string value, int fontSize, FontStyle style, TextAnchor alignment,
        Color color, Vector2 anchoredPosition, Vector2 size)
    {
        return TerriasUiBuilder.AddText(parent, name, value, fontSize, style, alignment, color, anchoredPosition, size);
    }

    private static RectTransform CreateRect(string name, Transform parent, Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot, Vector2 sizeDelta)
    {
        return TerriasUiBuilder.CreateRect(name, parent, anchorMin, anchorMax, pivot, sizeDelta);
    }

    private static void ApplyPanelImage(GameObject go, Color fallbackOrTint, bool raycastTarget)
    {
        TerriasUiBuilder.ApplyPanelImage(go, TerriasUiSprites.Panel("[SolarMemorySetup]"), fallbackOrTint, raycastTarget);
    }

    private static void CloseOriginWindow()
    {
        TerriasModalHost.Close(ref activeOriginRoot, "SolarMemorySetup.CloseOriginWindow", "[SolarMemorySetup]");

        originValueTexts.Clear();
        originSummaryText = null;
        originHintText = null;
        pendingOriginAdds.Clear();
    }

    private static void CloseBlessingChrome()
    {
        TerriasModalHost.Close(ref activeBlessingChrome, "SolarMemorySetup.CloseBlessingChrome", "[SolarMemorySetup]");
    }
}
