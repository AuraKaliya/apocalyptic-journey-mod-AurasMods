using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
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
            TextCatalog.Text("角色皮肤"));
        var toolbar = CreateHorizontal("Toolbar", window.transform, Settings.AuraToolsUi.ToolbarHeight);
        Settings.AuraToolsUi.AddText(
            toolbar.transform,
            TextCatalog.Text("选择角色，查看和使用皮肤"),
            Settings.AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            Settings.AuraToolsUi.MutedText,
            Settings.AuraToolsUi.TextMinHeight,
            1f);
        Settings.AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("打开共享目录"), () =>
            FileResourceUtil.OpenDirectory(AuraToolsConfigService.SkinDirectory), 128f);
        Settings.AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("扫描新皮肤"), () =>
        {
            AuraToolsSkinRuntime.RegisterBundledPackage();
            AuraToolsSkinRuntime.Reload();
            RefreshCareers();
        }, 112f);

        var behavior = CreateHorizontal(
            "Behavior",
            window.transform,
            Settings.AuraToolsUi.InlineRowHeight);
        var syncToggle=Settings.AuraToolsUi.AddToggle(
            behavior.transform,
            AuraToolsConfigService.Skin.SyncRemote,
            value =>
            {
                AuraToolsConfigService.Skin.SyncRemote = value;
                AuraToolsConfigService.SaveSkin();
            });
        Settings.AuraToolsUi.AddText(
            behavior.transform,
            TextCatalog.Text("联机同步皮肤选择"),
            Settings.AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            Settings.AuraToolsUi.Text,
            Settings.AuraToolsUi.TextMinHeight,
            1f);
        var entryToggle=Settings.AuraToolsUi.AddToggle(
            behavior.transform,
            AuraToolsConfigService.Skin.ShowEntrySkinButton,
            value =>
            {
                AuraToolsConfigService.Skin.ShowEntrySkinButton = value;
                AuraToolsConfigService.SaveSkin();
            });
        Settings.AuraToolsUi.AddText(
            behavior.transform,
            TextCatalog.Text("角色选择页显示皮肤按钮"),
            Settings.AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            Settings.AuraToolsUi.Text,
            Settings.AuraToolsUi.TextMinHeight,
            1f);

        var syncState=CreateHorizontal("SyncState",window.transform,Settings.AuraToolsUi.InlineRowHeight);
        var syncLabel=Settings.AuraToolsUi.AddText(syncState.transform,AuraToolsSkinSync.Status,Settings.AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,Settings.AuraToolsUi.MutedText,Settings.AuraToolsUi.TextMinHeight,1f);
        syncLabel.gameObject.name="SkinSyncStatus";
        var retry=Settings.AuraToolsUi.AddButton(syncState.transform,TextCatalog.Text("重新同步"),AuraToolsSkinSync.RequestRefresh,104f);
        syncState.AddComponent<AuraToolsSkinSyncStatus>().Bind(syncLabel,retry);
        careerContent = Settings.AuraToolsUi.CreateScroll(window.transform, "SkinCareers");
        window.AddComponent<AuraToolsSkinEditorState>().Bind(syncToggle,entryToggle,()=>{RefreshCareers();RefreshSkinCards();});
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
                TextCatalog.Text("未扫描到已注册皮肤。"),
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
            AuraToolsSkinRuntime.IsCandidateEnabled(candidate.QualifiedSkinId));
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
        var selectedLabel = selectedDefinition == null ? TextCatalog.Text("当前：默认皮肤") : TextCatalog.Text("当前：{0}", TextCatalog.Text(selectedDefinition.Name));
        AddSkinPreview(card.transform,selectedDefinition??candidates.FirstOrDefault(),144);
        if(selectedDefinition==null&&candidates.Count>0)
            Settings.ToolboxDetailUi.Paragraph(card.transform,TextCatalog.Text("正在预览：{0}", TextCatalog.Text(candidates[0].Name)));
        Settings.ToolboxDetailUi.Paragraph(card.transform, selectedLabel, Settings.AuraToolsUi.Text);
        var selectionStatus=AuraToolsSkinRuntime.SelectionStatus(careerId);
        if(selectionStatus.Length>0)Settings.ToolboxDetailUi.Paragraph(card.transform,selectionStatus);
        Settings.ToolboxDetailUi.Badge(card.transform, TextCatalog.Text("可用皮肤 {0}/{1}", enabled, candidates.Count));
        Settings.AuraToolsUi.AddButton(card.transform, TextCatalog.Text("选择皮肤"), () =>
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
        if(image.sprite==null){image.color=Settings.AuraToolsUi.Panel;Settings.AuraToolsUi.AddFillText(root.transform,TextCatalog.Text("无预览"),14,TextAnchor.MiddleCenter,Settings.AuraToolsUi.MutedText);}
    }

    private static void ShowCareerSkins(Transform parent, string careerId)
    {
        activeCareerId = careerId;
        var window = Settings.AuraToolsUi.CreateOverlay(
            "AuraTools.SkinCandidateEditor",
            parent,
            TextCatalog.Text("角色皮肤 - {0}", Settings.AuraToolsPlayerDisplay.RoleName(careerId)),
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
        Settings.AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("恢复默认"), () =>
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
        var enabled = AuraToolsSkinRuntime.IsCandidateEnabled(candidate.QualifiedSkinId);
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
        layout.Columns = new float[]{80,32,-1,96,96};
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
            TextCatalog.Text(candidate.Name)
            + " · " + (candidate.NativeAppearance ? (candidate.OwnerModId == "BaseGame" ? TextCatalog.Text("游戏原生") : TextCatalog.Text("{0}原始外观", candidate.Author)) : Settings.AuraToolsPlayerDisplay.OwnerName(candidate.OwnerModId))
            + (selected ? TextCatalog.Text(" · 当前已选") : ""),
            Settings.AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            enabled ? Settings.AuraToolsUi.Text : Settings.AuraToolsUi.MutedText,
            72f,
            1f);
        Settings.AuraToolsUi.AddButton(card.transform, selected ? TextCatalog.Text("已使用") : TextCatalog.Text("使用"), () =>
        {
            AuraToolsSkinRuntime.Select(activeCareerId, candidate.QualifiedSkinId);
            RefreshSkinCards(); RefreshCareers();
        }, 88f).interactable = enabled && AuraToolsConfigService.Skin.Enabled;
        Settings.AuraToolsUi.AddButton(card.transform, TextCatalog.Text("动作预览"), () =>
            AuraToolsSkinActionPreview.Show(card.transform, candidate), 88f);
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

internal sealed class AuraToolsSkinSyncStatus : MonoBehaviour
{
    private Text? label;
    private Button? retry;
    internal void Bind(Text text,Button button){label=text;retry=button;Refresh();}
    private void OnEnable(){AuraToolsSkinSync.StatusChanged+=Refresh;Refresh();}
    private void OnDisable()=>AuraToolsSkinSync.StatusChanged-=Refresh;
    private void Refresh()
    {
        if(label!=null)label.text=AuraToolsSkinSync.Status;
        if(retry!=null)retry.interactable=AuraToolsConfigService.Skin.Enabled&&AuraToolsConfigService.Skin.SyncRemote;
    }
}

internal sealed class AuraToolsSkinEditorState : MonoBehaviour
{
    private Toggle? sync,entry;
    private Action? refreshCards;
    private IDisposable? subscription;
    internal void Bind(Toggle syncToggle,Toggle entryToggle,Action refresh)
    {sync=syncToggle;entry=entryToggle;refreshCards=refresh;Refresh();}
    private void OnEnable()
    {
        subscription=AuraToolsConfigService.SubscribeModule(AuraToolsExp.Dll.Modules.AuraToolModuleIds.Skin,Refresh);
        AuraSkin.Shared.Mechanics.SkinRuntime.PresentationChanged+=Refresh;
    }
    private void OnDisable()
    {
        subscription?.Dispose();subscription=null;
        AuraSkin.Shared.Mechanics.SkinRuntime.PresentationChanged-=Refresh;
    }
    private void Refresh()
    {
        if(sync!=null)sync.GetComponentInParent<Settings.ToolboxCheckboxV2>().SetValueWithoutNotify(AuraToolsConfigService.Skin.SyncRemote);
        if(entry!=null)entry.GetComponentInParent<Settings.ToolboxCheckboxV2>().SetValueWithoutNotify(AuraToolsConfigService.Skin.ShowEntrySkinButton);
        refreshCards?.Invoke();
    }
}
