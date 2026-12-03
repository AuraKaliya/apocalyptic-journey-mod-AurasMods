using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Features.Settings;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;
using Object = UnityEngine.Object;
using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;

namespace AuraToolsExp.Dll.Features.RandomRole;

internal sealed class RandomPartnerPreparationView : IDisposable
{
    private readonly GameEntryUI entry;
    private GameObject? tile, portrait, title;
    private readonly Dictionary<GameObject, bool> hidden = new();
    private Sprite? illustration;
    private CanvasGroup? skillGroup;
    private bool addedSkillGroup, skillInteractable, skillRaycasts, skillHidden;
    private float skillAlpha;

    internal RandomPartnerPreparationView(GameEntryUI entry) => this.entry = entry;

    internal void Attach()
    {
        if (tile != null || entry == null) return;
        // Reuse native companion art without introducing a synthetic Partner or modifying its data.
        var reference = entry.showPartners.FirstOrDefault(item => item != null && item.dataConfig != null
            && item.dataConfig.data.TryGetValue("ChoiceIcon", out var path)
            && !path.StartsWith("Mods/", StringComparison.OrdinalIgnoreCase));
        if (reference == null) return;
        illustration = AuraToolsResourceCache.Load<Sprite>(reference.dataConfig.data["CareerImage"]);
        var avatar = AuraToolsResourceCache.Load<Sprite>(reference.dataConfig.data["ChoiceIcon"]);
        if (illustration == null || avatar == null) throw new InvalidOperationException("Native partner illustration is unavailable.");
        tile = RandomRolePreparationView.CreateChoiceTile(entry, "战备", "AuraTools.RandomPartner", avatar, true);
    }

    internal void SetPending(bool pending)
    {
        if (tile == null || entry == null) return;
        tile.transform.Find("Back")?.gameObject.SetActive(pending);
        if (!pending) { Restore(); return; }
        foreach (Transform sibling in tile.transform.parent)
            if (sibling != tile.transform) sibling.Find("Back")?.gameObject.SetActive(false);
        var panel = entry.partnerChoiceParent;
        var backdrop = panel.Find("RoleBack");
        var name = panel.Find("Content/Top/Name");
        Hide(backdrop); Hide(name);
        var skills = panel.Find("Content/Top/SkillList");
        for (var index = 2; index <= 3; index++) Hide(skills?.Find("Prefab" + index));
        var caption = skills?.Find("Prefab1");
        if (caption != null)
        {
            if (!hidden.ContainsKey(caption.gameObject)) hidden[caption.gameObject] = caption.gameObject.activeSelf;
            caption.gameObject.SetActive(true);
            if (skillGroup == null)
            {
                skillGroup = caption.GetComponent<CanvasGroup>();
                addedSkillGroup = skillGroup == null;
                if (addedSkillGroup) skillGroup = caption.gameObject.AddComponent<CanvasGroup>();
            }
            if (!skillHidden)
            {
                skillAlpha = skillGroup!.alpha;
                skillInteractable = skillGroup.interactable; skillRaycasts = skillGroup.blocksRaycasts;
                skillHidden = true;
            }
            // Reserve the native passive-skill row so origins retain their positions and hit targets.
            skillGroup!.alpha = 0f; skillGroup.interactable = false; skillGroup.blocksRaycasts = false;
        }
        if (portrait == null && backdrop != null)
        {
            portrait = RandomRolePreparationView.CreateSilhouette(backdrop.parent, "AuraTools.RandomPartner.Portrait", illustration!);
            RandomRolePreparationView.CopyRect(backdrop as RectTransform, portrait.GetComponent<RectTransform>());
            // Use this illustration's dimensions instead of the previously selected companion's art.
            portrait.GetComponent<Image>().SetNativeSize();
            portrait.GetComponent<Image>().raycastTarget = false;
            portrait.transform.SetSiblingIndex(backdrop.GetSiblingIndex() + 1);
            RandomRolePreparationView.AddQuestion(portrait.transform, 126f);
        }
        if (title == null && caption != null)
        {
            title = new GameObject("AuraTools.RandomPartner.Title", typeof(RectTransform));
            title.transform.SetParent(caption.parent, false);
            title.layer = caption.gameObject.layer;
            title.AddComponent<LayoutElement>().ignoreLayout = true;
            RandomRolePreparationView.CopyRect(caption as RectTransform, title.GetComponent<RectTransform>());
            var text = AuraToolsUi.AddTmpFillText(title.transform, TextCatalog.Text("随机使魔\n房主开始冒险时揭晓。"), 30f,
                TextAnchor.MiddleCenter, new Color32(214, 197, 151, 255));
            text.raycastTarget = false;
        }
        // Main/secondary origins belong to the player, not to this companion selection.
    }

    private void Hide(Transform? node)
    {
        if (node == null) return;
        if (!hidden.ContainsKey(node.gameObject)) hidden[node.gameObject] = node.gameObject.activeSelf;
        node.gameObject.SetActive(false);
    }

    private void Restore()
    {
        if (skillHidden && skillGroup != null)
        {
            skillGroup.alpha = skillAlpha; skillGroup.interactable = skillInteractable; skillGroup.blocksRaycasts = skillRaycasts;
        }
        skillHidden = false;
        foreach (var pair in hidden) if (pair.Key != null) pair.Key.SetActive(pair.Value);
        hidden.Clear();
        if (portrait != null) Object.Destroy(portrait);
        if (title != null) Object.Destroy(title);
        portrait = null; title = null;
    }

    public void Dispose()
    {
        Restore();
        if (addedSkillGroup && skillGroup != null) Object.Destroy(skillGroup);
        skillGroup = null;
        var snap = tile != null ? tile.GetComponentInParent<HorizontalScrollSnapController>() : null;
        if (tile != null) { tile.SetActive(false); Object.Destroy(tile); }
        tile = null; snap?.RefreshLayout();
    }
}
