using System;
using System.Collections.Generic;
using System.Linq;
using AuraGameData.Shared;
using AuraGameData.Shared.GameApi;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.GameApi;
using AuraToolsExp.Dll.Infrastructure;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI.Window;
using Object = UnityEngine.Object;
using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;

namespace AuraToolsExp.Dll.Features.RandomRole;

internal sealed class RandomRolePreparationView : IDisposable
{
    private readonly GameEntryUI entry;
    private readonly Sprite ameliaIdle;
    private readonly Sprite ameliaPortrait;
    private readonly Sprite ameliaAvatar;
    private readonly float ameliaBottomPadding;
    private static readonly Color QuestionColor = new Color32(214, 197, 151, 255);
    private GameObject? tile, portrait, smallPortrait, description;
    private readonly Dictionary<GameObject, bool> hidden = new();
    private readonly Dictionary<GameObject, GameObject> lobbyMasks = new();
    internal RandomRolePreparationView(GameEntryUI entry)
    {
        this.entry = entry;
        var amelia = AuraGameDataHostApi.Query(DataType.Career, includeAllCandidates: true).Items
            .FirstOrDefault(role => role.Id == "career_1" && role.Enabled && !role.Retired
                && role.SourceKind == AuraGameDataSourceKinds.Native);
        if (amelia == null || !amelia.Fields.TryGetValue("Animation", out var animation)
            || string.IsNullOrWhiteSpace(animation))
            throw new InvalidOperationException("Native Amelia animation is unavailable.");
        // Match AnimatorRole's first idle frame without modifying the cached frame order,
        // native sprite, texture or any player-selected skin.
        ameliaIdle = AuraToolsResourceCache.LoadAll<Sprite>(animation + "/Idle")
            .Where(frame => frame != null)
            .OrderBy(frame => frame.name, new NaturalStringComparer())
            .FirstOrDefault()
            ?? throw new InvalidOperationException("Native Amelia idle sprite is unavailable.");
        ameliaPortrait = LoadNativeSprite(amelia.Fields, "CareerImage");
        ameliaAvatar = LoadNativeSprite(amelia.Fields, "ChoiceIcon");
        ameliaBottomPadding = TextureTransparencyAnalyzer.AnalyzeAllEdges(ameliaIdle.texture).bottomTransparentHeight;
    }

    internal void Attach()
    {
        if (tile != null || entry == null) return;
        tile = CreateChoiceTile(entry, "职业选择", "AuraTools.RandomRole", ameliaAvatar, false);
        SetPending(AuraToolsRandomRoleRuntime.Pending);
        if (tile != null) AuraToolsLog.Info("[RandomRole] native selection tile attached.");
    }

    internal static GameObject? CreateChoiceTile(GameEntryUI entry, string page, string name, Sprite avatar, bool partner)
    {
        var prefab = entry.transform.Find("Window Manager/Windows/" + page + "/Content/Middle/View/Content/Prefab");
        if (prefab == null) return null;
        // Copy presentation only. Instantiating and immediately destroying ShowCareer
        // invokes native Item lifecycle callbacks while the real selector is opening.
        var tile = new GameObject(name, typeof(RectTransform));
        tile.SetActive(false);
        tile.layer = prefab.gameObject.layer;
        tile.transform.SetParent(prefab.parent, false);
        CopyRect(prefab as RectTransform, tile.GetComponent<RectTransform>());
        foreach (var childName in new[] { "Back", "Image" })
        {
            var source = prefab.Find(childName);
            if (source != null) Object.Instantiate(source.gameObject, tile.transform).name = childName;
        }
        var icon = tile.transform.Find("Image");
        if (icon != null)
        {
            var image = icon.GetComponent<Image>();
            if (image != null) image.enabled = false;
        }
        // ChoiceIcon already has the game's filled hexagonal alpha outline.
        // Tinting it black fills the original avatar frame exactly, without a miniature character.
        var symbol = CreateSilhouette(tile.transform, "RandomSymbol", avatar);
        if (icon is RectTransform iconRect) CopyRect(iconRect, symbol.GetComponent<RectTransform>());
        AddQuestion(symbol.transform, 88f);
        tile.AddComponent<RandomRoleChoiceButton>().Partner = partner;
        tile.transform.SetSiblingIndex(prefab.GetSiblingIndex() + 1);
        tile.SetActive(true);
        prefab.parent.GetComponent<AnimatedLayout>()?.LayoutChildren(0f);
        var snap = prefab.GetComponentInParent<HorizontalScrollSnapController>();
        snap?.RefreshLayout();
        tile.transform.Find("Back")?.gameObject.SetActive(false);
        return tile;
    }

    internal void SetPending(bool value)
    {
        if (tile == null || entry == null) return;
        tile.transform.Find("Back")?.gameObject.SetActive(value);
        if (!value) { RestoreDetails(); return; }
        RandomRoleNativeApi.CancelPreview(entry);
        var panel = entry.transform.Find("Window Manager/Windows/职业选择");
        if (panel == null) return;
        if (tile.transform.parent != null)
            foreach (Transform sibling in tile.transform.parent)
                if (sibling != tile.transform) sibling.Find("Back")?.gameObject.SetActive(false);
        Hide(panel.Find("RoleBack"));
        Hide(panel.Find("AuraSkinRoot"));
        var roleParent = panel.Find("Content/RoleParent");
        Hide(roleParent?.Find("Role"));
        if (roleParent != null && portrait == null)
        {
            portrait = CreateSilhouette(panel, "AuraTools.RandomRole.Portrait", ameliaPortrait);
            portrait.GetComponent<Image>().raycastTarget = false;
            var rect = portrait.GetComponent<RectTransform>();
            // The native illustration is composed as a cropped 16:9 background.
            // Its top crop belongs at the viewport edge and its bottom behind the avatar rail.
            rect.anchorMin = new Vector2(0f, .28f); rect.anchorMax = new Vector2(.72f, 1f);
            var content = panel.Find("Content");
            if (content != null) portrait.transform.SetSiblingIndex(content.GetSiblingIndex());
            AddQuestion(portrait.transform, 126f);
        }
        if (roleParent != null && smallPortrait == null)
        {
            smallPortrait = CreateSilhouette(panel, "AuraTools.RandomRole.SmallPortrait", ameliaIdle);
            smallPortrait.GetComponent<Image>().raycastTarget = false;
            var rect = smallPortrait.GetComponent<RectTransform>();
            rect.anchorMin = new Vector2(.045f, .015f); rect.anchorMax = new Vector2(.23f, .31f);
        }
        var skills = panel.Find("Content/Top/SkillList");
        Hide(skills);
        if (skills != null && description == null)
        {
            description = AuraToolsUi.CreateRect("AuraTools.RandomRole.Description", panel,
                new Vector2(.56f, .38f), new Vector2(.86f, .70f), new Vector2(.5f, .5f), Vector2.zero);
            var text = AuraToolsUi.AddTmpFillText(description.transform,
                TextCatalog.Text("随机角色\n准备时保持问号，房主开始冒险后揭晓。"),
                24f, TextAnchor.MiddleCenter, Color.white);
            text.raycastTarget = false;
        }
        var name = panel.Find("Content/Top/Name")?.GetComponent<TMP_Text>();
        if (name != null) name.text = TextCatalog.Text("随机角色");
    }

    internal void MaskLobby(ISet<string> playerIds)
    {
        if (entry == null) return;
        for (var index = 1; index <= 4; index++)
        {
            var role = entry.transform.Find("Content/" + index + "P/RoleParent/role");
            var animator = role?.GetComponent<AnimatorRole>();
            if (role == null || animator == null) continue;
            if (playerIds.Contains(animator.InstanceId))
            {
                if (!lobbyMasks.ContainsKey(role.gameObject))
                    lobbyMasks[role.gameObject] = CreateSilhouette(role.parent, "AuraTools.RandomRole.Lobby", ameliaIdle);
                var mask = lobbyMasks[role.gameObject].GetComponent<RectTransform>();
                CopyRect(role as RectTransform, mask);
                mask.sizeDelta = ameliaIdle.rect.size;
                mask.anchoredPosition = RandomRoleNativeApi.LobbyPosition(animator, ameliaIdle.rect.height, ameliaBottomPadding);
                mask.GetComponent<Image>().raycastTarget = false;
                Hide(role);
            }
            else if (lobbyMasks.TryGetValue(role.gameObject, out var mask))
            {
                Object.Destroy(mask); lobbyMasks.Remove(role.gameObject); Restore(role.gameObject);
            }
        }
    }

    private static Sprite LoadNativeSprite(IReadOnlyDictionary<string, string> fields, string field)
    {
        if (!fields.TryGetValue(field, out var path) || string.IsNullOrWhiteSpace(path))
            throw new InvalidOperationException("Native Amelia " + field + " is unavailable.");
        // These native illustrations are Addressables; the loader's default enables that path.
        return AuraToolsResourceCache.Load<Sprite>(path)
            ?? throw new InvalidOperationException("Native Amelia sprite could not be loaded: " + field);
    }

    internal static GameObject CreateSilhouette(Transform parent, string name, Sprite sprite)
    {
        var root = AuraToolsUi.CreateLayout(name, parent);
        var silhouette = root.AddComponent<Image>();
        silhouette.sprite = sprite;
        silhouette.color = Color.black;
        silhouette.preserveAspect = true;
        return root;
    }

    internal static void AddQuestion(Transform parent, float size)
    {
        var question = AuraToolsUi.AddTmpFillText(parent, "?", size, TextAnchor.MiddleCenter, QuestionColor);
        question.fontStyle = FontStyles.Bold;
        question.raycastTarget = false;
    }

    private void Hide(Transform? transform)
    {
        if (transform == null) return;
        var go = transform.gameObject;
        if (!hidden.ContainsKey(go)) hidden[go] = go.activeSelf;
        go.SetActive(false);
    }
    private void Restore(GameObject go)
    {
        if (ReferenceEquals(go, null)) return;
        if (go != null && hidden.TryGetValue(go, out var active)) go.SetActive(active);
        hidden.Remove(go!);
    }
    private void RestoreDetails()
    {
        foreach (var pair in new Dictionary<GameObject, bool>(hidden))
            if (!lobbyMasks.ContainsKey(pair.Key)) Restore(pair.Key);
        if (portrait != null) Object.Destroy(portrait);
        if (smallPortrait != null) Object.Destroy(smallPortrait);
        if (description != null) Object.Destroy(description);
        portrait = null; smallPortrait = null; description = null;
    }
    internal static void CopyRect(RectTransform? source, RectTransform target)
    {
        if (source == null) return;
        target.anchorMin = source.anchorMin; target.anchorMax = source.anchorMax; target.pivot = source.pivot;
        target.anchoredPosition = source.anchoredPosition; target.sizeDelta = source.sizeDelta;
        target.localScale = source.localScale;
        target.localRotation = source.localRotation;
    }
    public void Dispose()
    {
        foreach (var mask in lobbyMasks.Values) if (mask != null) Object.Destroy(mask);
        lobbyMasks.Clear(); RestoreDetails();
        var snap = tile != null ? tile.GetComponentInParent<HorizontalScrollSnapController>() : null;
        if (tile != null) { tile.SetActive(false); Object.Destroy(tile); }
        tile = null; snap?.RefreshLayout();
    }
}

internal sealed class RandomRoleChoiceButton : MonoBehaviour, IPointerClickHandler
{
    internal bool Partner;
    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left) return;
        if (Partner) AuraToolsRandomRoleRuntime.SelectRandomPartner();
        else AuraToolsRandomRoleRuntime.SelectRandom();
    }
}

