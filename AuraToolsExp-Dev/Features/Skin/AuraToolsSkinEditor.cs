using System;
using System.IO;
using System.Linq;
using AuraSkin.Shared.Models;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.UI;
using Settings = AuraToolsExp.Dll.Features.Settings;

namespace AuraToolsExp.Dll.Features.Skin;

public static class AuraToolsSkinEditor
{
    private static Transform? careerContent;
    private static Transform? skinContent;
    private static string activeCareerId = "";

    public static void Show(Transform parent)
    {
        var window = Settings.AuraToolsUi.CreateOverlay(
            "AuraTools.SkinEditor",
            parent,
            "角色皮肤 - 待选资源");
        var toolbar = CreateHorizontal("Toolbar", window.transform, Settings.AuraToolsUi.ToolbarHeight);
        Settings.AuraToolsUi.AddText(
            toolbar.transform,
            "按角色管理已注册皮肤",
            Settings.AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            Settings.AuraToolsUi.MutedText,
            Settings.AuraToolsUi.TextMinHeight,
            1f);
        Settings.AuraToolsUi.AddButton(toolbar.transform, "打开共享目录", () =>
            FileResourceUtil.OpenDirectory(AuraToolsConfigService.SkinDirectory), 128f);
        Settings.AuraToolsUi.AddButton(toolbar.transform, "扫描新皮肤", () =>
        {
            AuraToolsSkinRuntime.RegisterBundledPackage();
            AuraToolsSkinRuntime.Reload();
            RefreshCareers();
        }, 112f);

        var behavior = CreateHorizontal(
            "Behavior",
            window.transform,
            Settings.AuraToolsUi.InlineRowHeight);
        Settings.AuraToolsUi.AddToggle(
            behavior.transform,
            AuraToolsConfigService.Skin.SyncRemote,
            value =>
            {
                AuraToolsConfigService.Skin.SyncRemote = value;
                AuraToolsConfigService.SaveSkin();
            });
        Settings.AuraToolsUi.AddText(
            behavior.transform,
            "联机同步皮肤选择",
            Settings.AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            Settings.AuraToolsUi.Text,
            Settings.AuraToolsUi.TextMinHeight,
            1f);
        Settings.AuraToolsUi.AddToggle(
            behavior.transform,
            AuraToolsConfigService.Skin.ShowEntrySkinButton,
            value =>
            {
                AuraToolsConfigService.Skin.ShowEntrySkinButton = value;
                AuraToolsConfigService.SaveSkin();
            });
        Settings.AuraToolsUi.AddText(
            behavior.transform,
            "角色选择页显示皮肤按钮",
            Settings.AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            Settings.AuraToolsUi.Text,
            Settings.AuraToolsUi.TextMinHeight,
            1f);

        careerContent = Settings.AuraToolsUi.CreateScroll(window.transform, "SkinCareers");
        RefreshCareers();
    }

    private static void RefreshCareers()
    {
        if (careerContent == null)
        {
            return;
        }

        var viewState = AuraUi.Shared.AuraUiViewState.CaptureForContent(careerContent);
        Settings.AuraToolsUi.ClearChildren(careerContent);
        var careerIds = AuraToolsSkinRuntime.CandidateCareerIds();
        if (careerIds.Count == 0)
        {
            Settings.AuraToolsUi.AddText(
                careerContent,
                "未扫描到已注册皮肤。",
                Settings.AuraToolsUi.BodyFontSize,
                TextAnchor.MiddleLeft,
                Settings.AuraToolsUi.MutedText,
                Settings.AuraToolsUi.TextMinHeight,
                1f);
            return;
        }

        Settings.ToolboxDetailUi.Constrain(careerContent, 1240);
        var cards = Settings.ToolboxDetailUi.Columns(careerContent, "SkinRoleCards", 340);
        cards.GetComponent<AuraTools.DetailUi.ToolboxSectionLayout>().MaximumColumns = 3;
        cards.GetComponent<AuraTools.DetailUi.ToolboxSectionLayout>().EqualHeight = true;
        foreach (var careerId in careerIds)
        {
            CreateCareerCard(cards, careerId);
        }
        AuraUi.Shared.AuraUiViewState.RestoreAfterLayout(
            careerContent,
            viewState,
            "AuraTools.Skin.Careers");
    }

    private static void CreateCareerCard(Transform parent, string careerId)
    {
        var candidates = AuraToolsSkinRuntime.CandidateDefinitions(careerId);
        var enabled = candidates.Count(candidate =>
            AuraToolsConfigService.Skin.IsCandidateEnabled(candidate.QualifiedSkinId));
        var selected = AuraToolsSkinRuntime.SelectedQualifiedSkinId(careerId);
        var card = Settings.ToolboxDetailUi.Section(parent, Settings.AuraToolsPlayerDisplay.RoleName(careerId)).gameObject;
        var layout = card.GetComponent<VerticalLayoutGroup>();
        layout.spacing = 16f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;

        var selectedDefinition = candidates.FirstOrDefault(candidate =>
            string.Equals(candidate.QualifiedSkinId, selected, StringComparison.OrdinalIgnoreCase));
        var selectedLabel = selectedDefinition == null ? "当前：默认皮肤" : "当前：" + selectedDefinition.Name;
        AddSkinPreview(card.transform,selectedDefinition??candidates.FirstOrDefault(),144);
        if(selectedDefinition==null&&candidates.Count>0)
            Settings.ToolboxDetailUi.Paragraph(card.transform,"候选预览："+candidates[0].Name);
        Settings.ToolboxDetailUi.Paragraph(card.transform, selectedLabel, Settings.AuraToolsUi.Text);
        Settings.ToolboxDetailUi.Badge(card.transform, "待选 " + enabled + "/" + candidates.Count);
        Settings.AuraToolsUi.AddButton(card.transform, "管理待选", () =>
            ShowCareerSkins(card.transform, careerId), 104f);
    }

    private static void AddSkinPreview(Transform parent,SkinDefinition? definition,float height)
    {
        var root=Settings.AuraToolsUi.CreateLayout("SkinPreview",parent);
        Settings.AuraToolsUi.SetFixedSize(root,height,height);
        var image=Settings.AuraToolsUi.AddImage(root,Color.white);image.preserveAspect=true;image.raycastTarget=false;
        var path=definition==null?"":AuraSkin.Shared.Services.SkinAppearanceResources.PreviewPath(definition);
        try { if(!string.IsNullOrWhiteSpace(path))image.sprite=AuraToolsResourceCache.Load<Sprite>(path,true); }
        catch(Exception ex){AuraToolsLog.Warn("[SkinPreview] "+ex.Message);}
        if(image.sprite==null){image.color=Settings.AuraToolsUi.Panel;Settings.AuraToolsUi.AddFillText(root.transform,"无预览",14,TextAnchor.MiddleCenter,Settings.AuraToolsUi.MutedText);}
    }

    private static void ShowCareerSkins(Transform parent, string careerId)
    {
        activeCareerId = careerId;
        var window = Settings.AuraToolsUi.CreateOverlay(
            "AuraTools.SkinCandidateEditor",
            parent,
            "角色皮肤 - " + Settings.AuraToolsPlayerDisplay.RoleName(careerId),
            () => activeCareerId = "",
            true,
            1040f);
        var toolbar = CreateHorizontal("Toolbar", window.transform, Settings.AuraToolsUi.ToolbarHeight);
        Settings.AuraToolsUi.AddText(
            toolbar.transform,
            Settings.AuraToolsPlayerDisplay.RoleName(careerId),
            Settings.AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            Settings.AuraToolsUi.MutedText,
            Settings.AuraToolsUi.TextMinHeight,
            1f);
        Settings.AuraToolsUi.AddButton(toolbar.transform, "恢复默认", () =>
        {
            AuraToolsSkinRuntime.Select(careerId, "");
            RefreshSkinCards(); RefreshCareers();
        }, 104f);
        skinContent = Settings.AuraToolsUi.CreateScroll(window.transform, "SkinCandidates");
        Settings.ToolboxDetailUi.Constrain(skinContent, 1120);
        RefreshSkinCards();
    }

    private static void RefreshSkinCards()
    {
        if (skinContent == null || string.IsNullOrWhiteSpace(activeCareerId))
        {
            return;
        }

        var viewState = AuraUi.Shared.AuraUiViewState.CaptureForContent(skinContent);
        Settings.AuraToolsUi.ClearChildren(skinContent);
        var candidates = AuraToolsSkinRuntime.CandidateDefinitions(activeCareerId);
        foreach (var candidate in candidates)
        {
            CreateSkinCard(candidate);
        }
        AuraUi.Shared.AuraUiViewState.RestoreAfterLayout(
            skinContent,
            viewState,
            "AuraTools.Skin.Candidates");
    }

    private static void CreateSkinCard(SkinDefinition candidate)
    {
        var enabled = AuraToolsConfigService.Skin.IsCandidateEnabled(candidate.QualifiedSkinId);
        var selected = string.Equals(
            AuraToolsSkinRuntime.SelectedQualifiedSkinId(activeCareerId),
            candidate.QualifiedSkinId,
            StringComparison.OrdinalIgnoreCase);
        var card = Settings.AuraToolsUi.CreateLayout(
            "SkinCandidate-" + candidate.QualifiedSkinId,
            skinContent!);
        AuraUi.Shared.AuraUiStableId.Assign(
            card,
            "skin.candidate." + candidate.QualifiedSkinId);
        Settings.AuraToolsUi.SetFixedHeight(card, 92f);
        Settings.AuraToolsUi.AddListRowImage(
            card,
            enabled ? Settings.AuraToolsUi.ActiveRow : Settings.AuraToolsUi.Row);
        var layout = card.AddComponent<AuraTools.DetailUi.ToolboxDataRowLayout>();
        layout.Columns = new float[]{80,32,-1,96,112};
        layout.padding = new RectOffset(12,12,8,8);

        AddSkinPreview(card.transform,candidate,72);
        var toggle = Settings.AuraToolsUi.AddToggle(card.transform, enabled, value =>
        {
            AuraToolsSkinRuntime.SetCandidateEnabled(candidate.QualifiedSkinId, value);
            RefreshSkinCards();
            RefreshCareers();
        });
        AuraUi.Shared.AuraUiStableId.Assign(
            toggle.gameObject,
            "skin.candidate." + candidate.QualifiedSkinId + ".toggle");
        Settings.AuraToolsUi.AddText(
            card.transform,
            candidate.Name
            + " · " + (candidate.NativeAppearance ? (candidate.OwnerModId == "BaseGame" ? "游戏原生" : candidate.Author + "原始外观") : Settings.AuraToolsPlayerDisplay.OwnerName(candidate.OwnerModId))
            + (selected ? " · 当前已选" : ""),
            Settings.AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            enabled ? Settings.AuraToolsUi.Text : Settings.AuraToolsUi.MutedText,
            72f,
            1f);
        Settings.AuraToolsUi.AddButton(card.transform, selected ? "已使用" : "使用", () =>
        {
            AuraToolsSkinRuntime.Select(activeCareerId, candidate.QualifiedSkinId);
            RefreshSkinCards(); RefreshCareers();
        }, 88f).interactable = enabled;
        Settings.AuraToolsUi.AddButton(card.transform, candidate.NativeAppearance ? "原生资源" : "打开目录", () =>
        {
            var directory = string.IsNullOrWhiteSpace(candidate.ManifestPath) ? "" : Path.GetDirectoryName(candidate.ManifestPath);
            if (!string.IsNullOrWhiteSpace(directory)) FileResourceUtil.OpenDirectory(directory);
        }, 96f).interactable = !candidate.NativeAppearance;
    }

    private static GameObject CreateHorizontal(string name, Transform parent, float height)
    {
        var row = Settings.AuraToolsUi.CreateLayout(name, parent);
        Settings.AuraToolsUi.SetFixedHeight(row, height);
        var layout = row.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return row;
    }
}
