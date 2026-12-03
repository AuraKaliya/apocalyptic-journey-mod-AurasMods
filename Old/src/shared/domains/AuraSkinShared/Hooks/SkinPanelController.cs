using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraSkin.Shared.Mechanics;
using AuraSkin.Shared.Models;
using AuraUi.Shared;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;

namespace AuraSkin.Shared.Hooks;

public sealed class SkinPanelController : MonoBehaviour
{
    private static readonly Color PanelColor = new(0.025f, 0.035f, 0.10f, 0.97f);
    private static readonly Color BorderColor = new(0.83f, 0.67f, 0.28f, 1f);
    private static readonly Color ButtonColor = new(0.08f, 0.12f, 0.28f, 0.98f);
    private static readonly Color TextColor = new(0.95f, 0.91f, 0.76f, 1f);

    private GameEntryUI? entry;
    private TMP_FontAsset? font;
    private GameObject? drawer;
    private Button? triggerButton;
    private TextMeshProUGUI? triggerText;
    private TextMeshProUGUI? nameText;
    private TextMeshProUGUI? authorText;
    private TextMeshProUGUI? countText;
    private TextMeshProUGUI? hintText;
    private Image? previewImage;
    private Button? previousButton;
    private Button? nextButton;
    private IReadOnlyList<SkinDefinition> skins = Array.Empty<SkinDefinition>();
    private DataConfig? career;
    private bool refreshQueued;

    public void Initialize(GameEntryUI gameEntry)
    {
        entry = gameEntry;
        font = gameEntry.GetComponentInChildren<TMP_Text>(true)?.font;
        BuildUi();
        RefreshState();
    }

    public void RefreshState()
    {
        if (entry == null)
        {
            return;
        }

        career = ResolveCurrentCareer();
        var active = career != null && SkinRuntime.FeatureEnabled && SkinRuntime.EntryPanelEnabled
            && !AuraSkin.Shared.Services.SkinCharacterRegistry.IsExcluded(SkinRuntime.CareerId(career));
        if (triggerButton != null)
        {
            triggerButton.gameObject.SetActive(active);
        }

        if (!active || career == null)
        {
            drawer?.SetActive(false);
            return;
        }

        var careerId = SkinRuntime.CareerId(career);
        skins = SkinRuntime.GetSkins(careerId);
        var selectedId = SkinRuntime.GetSelectedQualifiedSkinId(careerId);
        var selectedIndex = 0;
        for (var i = 0; i < skins.Count; i++)
        {
            if (string.Equals(skins[i].QualifiedSkinId, selectedId, StringComparison.OrdinalIgnoreCase))
            {
                selectedIndex = i + 1;
                break;
            }
        }

        var total = skins.Count + 1;
        var selected = selectedIndex == 0 ? null : skins[selectedIndex - 1];
        if (triggerText != null)
        {
            triggerText.text = "皮肤\n" + (selectedIndex + 1) + "/" + total;
        }

        if (nameText != null)
        {
            nameText.text = selected?.Name ?? "默认皮肤";
        }

        if (authorText != null)
        {
            authorText.text = selected == null
                ? "官方 / 角色 MOD 原始资源"
                : selected.NativeAppearance
                    ? (selected.OwnerModId == "BaseGame" ? "游戏原生外观" : "角色 MOD 原始外观")
                    : (string.IsNullOrWhiteSpace(selected.Author) ? "作者：未注明" : "作者：" + selected.Author);
        }

        if (countText != null)
        {
            countText.text = (selectedIndex + 1) + " / " + total;
        }

        if (hintText != null)
        {
            hintText.text = skins.Count == 0 ? "未发现该角色的额外皮肤包" : "仅保存当前形态的选择 · 同角色共享候选";
        }

        if (previewImage != null)
        {
            previewImage.sprite = SkinRuntime.LoadPreview(career);
            previewImage.enabled = previewImage.sprite != null;
        }

        if (previousButton != null)
        {
            previousButton.interactable = total > 1;
        }

        if (nextButton != null)
        {
            nextButton.interactable = total > 1;
        }
    }

    public void QueueRefresh()
    {
        if (!refreshQueued && gameObject.activeInHierarchy)
        {
            StartCoroutine(RefreshAfterFrame());
        }
    }

    private void BuildUi()
    {
        triggerButton = AddButton(transform, "SkinTrigger", new Vector2(62f, 146f), new Vector2(-42f, 0f),
            new Vector2(1f, 0.5f), ToggleDrawer, out triggerText, "皮肤\n1/1", 19);
        drawer = AddImageObject(transform, "SkinDrawer", new Vector2(440f, 560f), Vector2.zero,
            new Vector2(1f, 0.5f), PanelColor);
        AddOutline(drawer, BorderColor, 2f);
        var layout = drawer.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(16, 16, 16, 16);
        layout.spacing = 8f;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        var header = Row(drawer.transform, "Header", 36f);
        var title = AddText(header, "Title", "角色皮肤", 24, TextAnchor.MiddleLeft, Vector2.zero, Vector2.zero, TextColor);
        title.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1f;
        var close = AddButton(header, "Close", new Vector2(36f, 36f), Vector2.zero,
            new Vector2(.5f,.5f), () => drawer.SetActive(false), out _, "×", 24);
        Fixed(close.gameObject, 36f, 36f);

        nameText = AddText(drawer.transform, "SkinName", "默认皮肤", 22, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.zero, TextColor);
        nameText.enableAutoSizing = true; nameText.fontSizeMin = 18; nameText.fontSizeMax = 22;
        Fixed(nameText.gameObject, 52f);
        authorText = AddText(drawer.transform, "Author", "", 14, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.zero, new Color(.78f,.82f,.92f,1f));
        Fixed(authorText.gameObject, 28f);

        var frame = AddImageObject(drawer.transform, "PreviewFrame", Vector2.zero, Vector2.zero,
            new Vector2(.5f,.5f), new Color(.02f,.025f,.07f,.95f));
        var previewLayout = frame.AddComponent<LayoutElement>();
        previewLayout.minHeight = 0; previewLayout.preferredHeight = 184; previewLayout.flexibleHeight = 1;
        frame.GetComponent<Image>().raycastTarget = false;
        var preview = AuraUiComponents.CreateRect("Preview", frame.transform, Vector2.zero, Vector2.one, new Vector2(.5f,.5f), Vector2.zero);
        var previewRect = (RectTransform)preview.transform;
        previewRect.offsetMin = new Vector2(8,8); previewRect.offsetMax = new Vector2(-8,-8);
        previewImage = preview.AddComponent<Image>();
        previewImage.color = Color.white;
        previewImage.preserveAspect = true;
        previewImage.raycastTarget = false;

        var navigation = Row(drawer.transform, "Navigation", 42f);
        previousButton = AddButton(navigation, "Previous", new Vector2(42f,42f), Vector2.zero,
            new Vector2(.5f,.5f), () => Move(-1), out _, "‹", 28);
        Fixed(previousButton.gameObject, 42f, 42f);
        countText = AddText(navigation, "Count", "1 / 1", 18, TextAnchor.MiddleCenter, Vector2.zero, Vector2.zero, TextColor);
        countText.gameObject.AddComponent<LayoutElement>().flexibleWidth = 1;
        nextButton = AddButton(navigation, "Next", new Vector2(42f,42f), Vector2.zero,
            new Vector2(.5f,.5f), () => Move(1), out _, "›", 28);
        Fixed(nextButton.gameObject, 42f, 42f);
        var reset = AddButton(drawer.transform, "Default", new Vector2(408,38), Vector2.zero,
            new Vector2(.5f,.5f), SelectDefault, out _, "恢复默认", 17);
        Fixed(reset.gameObject, 38f);
        hintText = AddText(drawer.transform, "Hint", "", 14, TextAnchor.MiddleCenter,
            Vector2.zero, Vector2.zero, new Color(.70f,.76f,.88f,1));
        Fixed(hintText.gameObject, 32f);
        FitDrawer();
        drawer.SetActive(false);
    }

    private static Transform Row(Transform parent, string name, float height)
    {
        var row = AuraUiComponents.CreateLayout(name, parent);
        Fixed(row, height);
        var layout = row.AddComponent<HorizontalLayoutGroup>();
        layout.spacing = 12;
        layout.childControlWidth = layout.childControlHeight = true;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        return row.transform;
    }

    private static void Fixed(GameObject node, float height, float width = -1)
    {
        var element = node.GetComponent<LayoutElement>() ?? node.AddComponent<LayoutElement>();
        element.minHeight = element.preferredHeight = height;
        element.flexibleHeight = 0;
        if (width >= 0) { element.minWidth = element.preferredWidth = width; element.flexibleWidth = 0; }
    }

    private void OnRectTransformDimensionsChange() => FitDrawer();

    private void FitDrawer()
    {
        if (drawer == null) return;
        var parent = ((RectTransform)transform).rect;
        var width = Mathf.Min(440, parent.width > 24 ? parent.width - 24 : 440);
        var height = Mathf.Min(560, parent.height > 24 ? parent.height - 24 : 560);
        var rect = (RectTransform)drawer.transform;
        rect.pivot = new Vector2(1,.5f);
        rect.sizeDelta = new Vector2(width,height);
        rect.anchoredPosition = new Vector2(-Mathf.Clamp(88,12,Mathf.Max(12,parent.width-width-12)),0);
    }

    private IEnumerator RefreshAfterFrame()
    {
        refreshQueued = true;
        yield return new WaitForEndOfFrame();
        RefreshState();
        transform.SetAsLastSibling();
        refreshQueued = false;
    }

    private DataConfig? ResolveCurrentCareer()
    {
        if (GameEntryUI.career != null)
        {
            return GameEntryUI.career;
        }

        if (RoleTable.Instance?.Career != null)
        {
            return RoleTable.Instance.Career;
        }

        if (entry?.showCareers != null)
        {
            foreach (var showCareer in entry.showCareers)
            {
                if (showCareer == null)
                {
                    continue;
                }

                var back = showCareer.transform.Find("Back");
                if (back != null && back.gameObject.activeSelf && showCareer.dataConfig != null)
                {
                    return showCareer.dataConfig;
                }
            }

            var first = entry.showCareers.FirstOrDefault(showCareer => showCareer?.dataConfig != null);
            if (first != null)
            {
                return first.dataConfig;
            }
        }

        return null;
    }

    private void ToggleDrawer()
    {
        if (drawer == null)
        {
            return;
        }

        drawer.SetActive(!drawer.activeSelf);
        drawer.transform.SetAsLastSibling();
        if (drawer.activeSelf)
        {
            RefreshState();
        }
    }

    private void Move(int delta)
    {
        if (career == null)
        {
            return;
        }

        var selectedId = SkinRuntime.GetSelectedQualifiedSkinId(SkinRuntime.CareerId(career));
        var index = 0;
        for (var i = 0; i < skins.Count; i++)
        {
            if (string.Equals(skins[i].QualifiedSkinId, selectedId, StringComparison.OrdinalIgnoreCase))
            {
                index = i + 1;
                break;
            }
        }

        var total = skins.Count + 1;
        var next = (index + delta + total) % total;
        ApplySelection(next == 0 ? "" : skins[next - 1].QualifiedSkinId);
    }

    private void SelectDefault()
    {
        ApplySelection("");
    }

    private void ApplySelection(string skinId)
    {
        if (entry == null || career == null)
        {
            return;
        }

        SkinRuntime.Select(career, skinId);
        SkinUiRuntime.RefreshEntryVisuals(entry, career);
        RefreshState();
    }

    private Button AddButton(Transform parent, string name, Vector2 size, Vector2 position, Vector2 anchor,
        Action action, out TextMeshProUGUI label, string text, int fontSize)
    {
        var gameObject = AddImageObject(parent, name, size, position, anchor, ButtonColor);
        AddOutline(gameObject, BorderColor, 1f);
        var button = gameObject.AddComponent<Button>();
        button.targetGraphic = gameObject.GetComponent<Image>();
        button.onClick.AddListener(() => action());
        label = AddText(gameObject.transform, "Text", text, fontSize, TextAnchor.MiddleCenter,
            size - new Vector2(8f, 8f), Vector2.zero, TextColor);
        var textRect = (RectTransform)label.transform;
        textRect.anchorMin = Vector2.zero; textRect.anchorMax = Vector2.one;
        textRect.offsetMin = new Vector2(4,2); textRect.offsetMax = new Vector2(-4,-2);
        return button;
    }

    private TextMeshProUGUI AddText(Transform parent, string name, string value, int fontSize, TextAnchor anchor,
        Vector2 size, Vector2 position, Color color)
    {
        var gameObject = new GameObject(name, typeof(RectTransform));
        gameObject.transform.SetParent(parent, false);
        SetRect((RectTransform)gameObject.transform, size, position, new Vector2(0.5f, 0.5f));
        var text = AuraUiComponents.ConfigureTmpText(gameObject, value, fontSize, 14, anchor, color);
        if (font != null && font.material != null) text.font = font;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.richText = false;
        SetRect((RectTransform)gameObject.transform, size, position, new Vector2(.5f,.5f));
        return text;
    }

    private static GameObject AddImageObject(Transform parent, string name, Vector2 size, Vector2 position,
        Vector2 anchor, Color color)
    {
        var gameObject = new GameObject(name, typeof(RectTransform));
        gameObject.transform.SetParent(parent, false);
        SetRect((RectTransform)gameObject.transform, size, position, anchor);
        var image = gameObject.AddComponent<Image>();
        image.color = color;
        return gameObject;
    }

    private static void AddOutline(GameObject gameObject, Color color, float distance)
    {
        var outline = gameObject.AddComponent<Outline>();
        outline.effectColor = color;
        outline.effectDistance = new Vector2(distance, -distance);
    }

    private static void SetRect(RectTransform rect, Vector2 size, Vector2 position, Vector2 anchor)
    {
        rect.anchorMin = anchor;
        rect.anchorMax = anchor;
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
    }

}
