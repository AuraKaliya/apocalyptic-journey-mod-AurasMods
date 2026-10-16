using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AuraCg.Shared;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Feast;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Features.SkillCg;
using AuraToolsExp.Dll.Infrastructure;
using AuraUi.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.Cg;

public static class AuraToolsRoleCgSettingsPage
{
    private const float CandidateRowHeight = AuraToolsCgSettingsLayoutPolicy.CandidateRowHeight;
    private static Transform? windowRoot;
    private static Transform? contextHost;
    private static Transform? resourceContent;
    private static Text? statusText;
    private static Button? roleButton;
    private static Button? skillTab;
    private static Button? feastTab;
    private static Button? lowHealthTab;
    private static string selectedRoleId = "";
    private static string selectedChannel = AuraToolsRoleCgChannels.Skill;
    private static string selectedSkillId = "";
    private static readonly List<IDisposable> ThumbnailBindings = new();

    public static void Show(Transform parent)
    {
        SelectInitialRole();
        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.RoleCgSettings",
            parent,
            TextCatalog.Text("角色 CG 配置"),
            Cleanup,
            true,
            AuraToolsCgSettingsLayoutPolicy.MaximumRolePageWidth);
        windowRoot = window.transform;
        ToolboxDetailUi.Split(window.transform, "RoleCgWorkspace", out var controls, out var candidates);
        controls = ToolboxDetailUi.FormGroup(ToolboxDetailUi.FormSheet(controls,"RoleCgControls",360), TextCatalog.Text("角色与触发"));

        var roleField=ToolboxDetailUi.Field(controls,TextCatalog.Text("角色"));
        roleButton=AuraToolsUi.AddButton(roleField,RoleName(),()=>ShowRolePicker(window.transform),280,40);
        ToolboxDetailUi.ToggleField(controls,TextCatalog.Text("联机同步"),AuraToolsConfigService.SkillCg.SyncRemote,enabled=>
        {
            AuraToolsConfigService.SkillCg.SyncRemote=enabled;AuraToolsConfigService.SaveSkillCg();
            SetStatus(enabled?TextCatalog.Text("已开启联机同步。"):TextCatalog.Text("已关闭联机同步。"),warning:!enabled);
        });
        var tabs = Horizontal("Types", controls, 44f, 8f);
        skillTab = AuraToolsUi.AddButton(tabs.transform, TextCatalog.Text("技能"), () => SelectChannel(AuraToolsRoleCgChannels.Skill), 72f, 40f);
        feastTab = AuraToolsUi.AddButton(tabs.transform, TextCatalog.Text("美餐"), () => SelectChannel(AuraToolsRoleCgChannels.Feast), 72f, 40f);
        lowHealthTab = AuraToolsUi.AddButton(tabs.transform, TextCatalog.Text("低生命"), () => SelectChannel(AuraToolsRoleCgChannels.LowHealth), 80f, 40f);
        AuraToolsUi.AddText(tabs.transform, "", AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 1f);

        contextHost = AuraToolsUi.CreateLayout("Context", controls).transform;
        var contextLayout = contextHost.gameObject.AddComponent<VerticalLayoutGroup>();
        contextLayout.childControlWidth = contextLayout.childControlHeight = true;
        contextLayout.childForceExpandWidth = true; contextLayout.childForceExpandHeight = false;
        resourceContent = candidates;

        var footer = Horizontal("Footer", controls, AuraToolsUi.FooterHeight, 8f);
        statusText = AuraToolsUi.AddText(footer.transform, "", AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 1f);
        AuraToolsUi.AddButton(footer.transform, TextCatalog.Text("导入图片"), PickImage, 104f, 40f);
        AuraToolsUi.AddButton(footer.transform, TextCatalog.Text("恢复默认"), ResetCurrent, 104f, 40f);
        Refresh();
    }

    private static void Refresh()
    {
        if (contextHost == null || resourceContent == null)
        {
            return;
        }

        AuraToolsUi.SetButtonLabel(roleButton, RoleName());
        ToolboxDetailUi.Selected(skillTab, IsChannel(AuraToolsRoleCgChannels.Skill));
        ToolboxDetailUi.Selected(feastTab, IsChannel(AuraToolsRoleCgChannels.Feast));
        ToolboxDetailUi.Selected(lowHealthTab, IsChannel(AuraToolsRoleCgChannels.LowHealth));
        RefreshContext();
        RefreshCandidates();
    }

    private static void RefreshContext()
    {
        AuraToolsUi.ClearChildren(contextHost!);
        var row = ToolboxDetailUi.FormValueRow(contextHost!,"CgContext");
        if (IsChannel(AuraToolsRoleCgChannels.Skill))
        {
            var skills = AuraToolsRoleCgCatalog.SkillOptions(selectedRoleId).ToList();
            if (skills.Count == 0)
            {
                skills.Add(new RoleSkillInfo { Id = "*", DisplayName = TextCatalog.Text("任意技能"), Slot = 1 });
            }
            if (!skills.Any(skill => string.Equals(skill.Id, selectedSkillId, StringComparison.OrdinalIgnoreCase)))
            {
                selectedSkillId = skills[0].Id;
            }

            ToolboxDetailUi.SetFieldLabel(row.transform,TextCatalog.Text("触发技能"));
            var selected = Math.Max(0, skills.FindIndex(skill =>
                string.Equals(skill.Id, selectedSkillId, StringComparison.OrdinalIgnoreCase)));
            AuraToolsUi.AddSelectButton(
                row.transform,
                skills.Select(SkillName).ToList(),
                selected,
                index =>
                {
                    selectedSkillId = skills[Mathf.Clamp(index, 0, skills.Count - 1)].Id;
                    Refresh();
                },
                360f,
                40f);
            AuraToolsUi.AddText(row.transform, "", AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft, AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 1f);
            return;
        }

        if (IsChannel(AuraToolsRoleCgChannels.LowHealth))
        {
            ToolboxDetailUi.SetFieldLabel(row.transform,TextCatalog.Text("低生命触发"));
            AuraToolsUi.AddText(row.transform,
                TextCatalog.Text("沿用游戏主体的“濒危（Dying）”判定；每场战斗首次进入时播放。"),
                AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.Text,
                AuraToolsUi.TextMinHeight,
                1f);
            return;
        }

        ToolboxDetailUi.SetFieldLabel(row.transform,TextCatalog.Text("美餐触发"));
        var feastEnabled = AuraToolsConfigService.MatchExperience.Feast.Enabled;
        AuraToolsUi.AddText(row.transform,
            feastEnabled ? TextCatalog.Text("一键美餐完成后，按当前角色播放所选资源。") : TextCatalog.Text("一键美餐未开启；资源配置会保留，但不会自动播放。"),
            AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            feastEnabled ? AuraToolsUi.Text : AuraToolsUi.WarningText,
            AuraToolsUi.TextMinHeight,
            1f);
    }

    private static void RefreshCandidates()
    {
        var viewState = AuraUiViewState.CaptureForContent(resourceContent!);
        ReleaseThumbnailBindings();
        AuraToolsUi.ClearChildren(resourceContent!);
        if (IsChannel(AuraToolsRoleCgChannels.Feast))
        {
            RefreshFeastCandidates();
        }
        else
        {
            var candidates = AuraToolsRoleCgCatalog.Query(selectedRoleId, selectedChannel, selectedSkillId);
            foreach (var candidate in candidates)
            {
                CreateRoleCandidateRow(candidate);
            }
            if (candidates.Count == 0)
            {
                AddEmptyState(TextCatalog.Text("当前角色和类型还没有可用 CG。可使用下方“导入图片”创建玩家资源。"));
            }
        }
        AuraUiViewState.RestoreAfterLayout(resourceContent!, viewState, "AuraTools.RoleCg.Candidates");
    }

    private static void RefreshFeastCandidates()
    {
        var role = AuraToolsFeastRuntime.EnsureRoleSettings(selectedRoleId, RoleName());
        var candidates = AuraToolsFeastRuntime.BuildCandidateCgsForRole(selectedRoleId);
        foreach (var candidate in candidates)
        {
            var enabled = role.IsCandidateEnabled(candidate.QualifiedCgId);
            CreateCandidateRow(
                candidate.QualifiedCgId,
                TextCatalog.Text(candidate.DisplayName),
                FeastSource(candidate),
                candidate.OwnerModId,
                candidate.ImageResource,
                enabled,
                candidate.SourceKind == FeastCgSourceKind.Manual,
                () =>
                {
                    foreach (var item in candidates)
                    {
                        role.ResourceOverrides[item.QualifiedCgId] = string.Equals(
                            item.QualifiedCgId,
                            candidate.QualifiedCgId,
                            StringComparison.OrdinalIgnoreCase);
                    }
                    AuraToolsFeastRuntime.SaveRoleSettings(role);
                    Refresh();
                },
                () =>
                {
                    var played = AuraToolsFeastRuntime.PreviewCandidate(selectedRoleId, candidate.QualifiedCgId);
                    SetStatus(played ? TextCatalog.Text("正在预览“{0}”。", TextCatalog.Text(candidate.DisplayName)) : TextCatalog.Text("无法预览该资源。"), !played);
                },
                () => OpenFeastPresentation(role),
                candidate.SourceKind == FeastCgSourceKind.Manual
                    ? () =>
                    {
                        AuraToolsFeastManualResourceStore.RemoveRoleImage(selectedRoleId, out var message);
                        SetStatus(message);
                        Refresh();
                    }
                    : null);
        }

        if (candidates.Count == 0)
        {
            AddEmptyState(AuraToolsResourceBootstrap.LastResult?.Success == false
                ? TextCatalog.Text("默认美餐资源加载失败。请在“MOD 健康检查”中查看资源加载问题。")
                : TextCatalog.Text("当前角色没有可用的美餐 CG。可导入一张图片作为玩家资源。"));
        }
    }

    private static void CreateRoleCandidateRow(AuraToolsRoleCgCandidate candidate)
    {
        CreateCandidateRow(
            candidate.QualifiedCgId,
            TextCatalog.Text(candidate.DisplayName),
            candidate.Manual ? TextCatalog.Text("玩家资源") : TextCatalog.Text("{0} · 默认资源", AuraToolsPlayerDisplay.OwnerName(candidate.OwnerModId)),
            candidate.OwnerModId,
            candidate.Resource,
            candidate.Enabled,
            candidate.Manual,
            () =>
            {
                AuraToolsRoleCgCatalog.Select(
                    selectedRoleId,
                    selectedChannel,
                    selectedSkillId,
                    candidate.QualifiedCgId);
                SetStatus(TextCatalog.Text("已选择“{0}”。", TextCatalog.Text(candidate.DisplayName)));
                Refresh();
            },
            () =>
            {
                var played = AuraToolsRoleCgCatalog.Preview(candidate);
                SetStatus(played ? TextCatalog.Text("正在预览“{0}”。", TextCatalog.Text(candidate.DisplayName)) : TextCatalog.Text("无法预览该资源。"), !played);
            },
            () => OpenRolePresentation(candidate),
            candidate.Manual
                ? () =>
                {
                    AuraToolsRoleCgCatalog.RemoveManual(candidate.QualifiedCgId);
                    SetStatus(TextCatalog.Text("已移除玩家资源配置。"));
                    Refresh();
                }
                : null);
    }

    private static void CreateCandidateRow(
        string stableId,
        string displayName,
        string source,
        string ownerModId,
        string resource,
        bool enabled,
        bool manual,
        Action select,
        Action preview,
        Action settings,
        Action? remove)
    {
        var row = AuraToolsUi.CreateLayout("Candidate-" + stableId, resourceContent!);
        AuraUiStableId.Assign(row, "role-cg.candidate." + stableId);
        AuraToolsUi.SetFixedHeight(row, CandidateRowHeight);
        AuraToolsUi.AddListRowImage(row, enabled ? AuraToolsUi.ActiveRow : AuraToolsUi.Row);
        var layout = row.AddComponent<AuraTools.DetailUi.ToolboxDataRowLayout>();
        layout.Columns = new float[]{80,-1,328};
        layout.padding = new RectOffset(12,12,8,8);

        AddThumbnail(row.transform, ownerModId, resource);
        AuraToolsUi.AddText(
            row.transform,
            displayName + "\n" + source,
            AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            enabled ? AuraToolsUi.Text : AuraToolsUi.MutedText,
            66f,
            1f);
        var actions=ToolboxDetailUi.Actions(row.transform,"CandidateActions");
        AuraToolsUi.AddButton(actions,TextCatalog.Text("预览"),preview,68,36);
        var selectButton = AuraToolsUi.AddButton(actions, enabled ? TextCatalog.Text("已选择") : TextCatalog.Text("选择"), select, 72f, 36f);
        ToolboxDetailUi.Selected(selectButton, enabled);
        AuraToolsUi.AddButton(actions, TextCatalog.Text("调整"), settings, 68f, 36f);
        if (manual && remove != null)
        {
            AuraToolsUi.AddDestructiveButton(actions, TextCatalog.Text("移除"), remove, 68f, 36f);
        }
    }

    private static void AddThumbnail(Transform parent, string ownerModId, string resource)
    {
        var root = AuraToolsUi.CreateLayout("Thumbnail", parent);
        AuraToolsUi.SetFixedSize(root, 64f, 64f);
        var background = root.AddComponent<Image>();
        background.color = new Color(0.08f, 0.075f, 0.13f, 1f);
        background.raycastTarget = false;
        root.AddComponent<RectMask2D>();
        AuraToolsUi.AddFillText(
            root.transform,
            TextCatalog.Text("无图"),
            AuraToolsUi.HintFontSize,
            TextAnchor.MiddleCenter,
            AuraToolsUi.MutedText);
        var imageObject = new GameObject("CenteredCrop", typeof(RectTransform), typeof(Image));
        imageObject.transform.SetParent(root.transform, false);
        var image = imageObject.GetComponent<Image>();
        image.color = Color.white;
        image.raycastTarget = false;
        image.preserveAspect = true;
        var rect = image.rectTransform;
        rect.anchorMin = new Vector2(0.5f, 0.5f);
        rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.anchoredPosition = Vector2.zero;
        rect.sizeDelta = new Vector2(64f, 64f);
        ThumbnailBindings.Add(SkillCgArbiterRuntime.LoadPreviewSprite(
            AuraToolsIds.ModId,
            ownerModId,
            resource,
            sprite =>
            {
                if (image == null || sprite == null)
                {
                    return;
                }

                image.sprite = sprite;
                var width = Math.Max(1f, sprite.rect.width);
                var height = Math.Max(1f, sprite.rect.height);
                rect.sizeDelta = width >= height
                    ? new Vector2(64f * width / height, 64f)
                    : new Vector2(64f, 64f * height / width);
            }));
    }

    private static void ReleaseThumbnailBindings()
    {
        for (var index = ThumbnailBindings.Count - 1; index >= 0; index--)
        {
            ThumbnailBindings[index].Dispose();
        }
        ThumbnailBindings.Clear();
    }

    private static void ShowRolePicker(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.RoleCg.RolePicker",
            parent,
            TextCatalog.Text("选择角色"),
            null,
            true,
            720f);
        var filterRow = Horizontal("Filter", window.transform, AuraToolsUi.ToolbarHeight, 8f);
        AuraToolsUi.AddText(filterRow.transform, TextCatalog.Text("搜索"), AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 0f, 52f);
        var list = AuraToolsUi.CreateScroll(window.transform, "RoleCgRolePicker");
        void Rebuild(string filter)
        {
            AuraToolsUi.ClearChildren(list);
            var query = (filter ?? "").Trim();
            foreach (var role in RoleCatalog.GetRoles()
                         .Where(role => string.IsNullOrWhiteSpace(query)
                                        || role.DisplayName.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0
                                        || role.Id.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0)
                         .OrderBy(role => role.DisplayName)
                         .ThenBy(role => role.Id))
            {
                var captured = role;
                var row = Horizontal("Role-" + role.Id, list, 48f, 8f);
                AuraToolsUi.AddText(row.transform, role.DisplayName, AuraToolsUi.BodyFontSize,
                    TextAnchor.MiddleLeft, AuraToolsUi.Text, AuraToolsUi.TextMinHeight, 1f);
                AuraToolsUi.AddButton(row.transform,
                    string.Equals(role.Id, selectedRoleId, StringComparison.OrdinalIgnoreCase) ? TextCatalog.Text("当前") : TextCatalog.Text("选择"),
                    () =>
                    {
                        selectedRoleId = captured.Id;
                        selectedSkillId = "";
                        AuraToolsUi.CloseOverlay(parent, "AuraTools.RoleCg.RolePicker");
                        Refresh();
                    },
                    76f,
                    36f);
            }
        }
        AuraToolsUi.AddTmpInput(filterRow.transform, "", TextCatalog.Text("输入角色名称"), Rebuild, 420f, 40f);
        Rebuild("");
    }

    private static void PickImage()
    {
        var directory = IsChannel(AuraToolsRoleCgChannels.Feast)
            ? AuraToolsFeastManualResourceStore.RoleDirectory(selectedRoleId)
            : FileResourceUtil.RoleSkillCgDirectory(selectedRoleId);
        SetStatus(TextCatalog.Text("正在打开图片选择器……"));
        OptionalFileDialog.PickImageFileAsync(directory, result =>
        {
            if (!result.Selected)
            {
                SetStatus(result.Status == OptionalFileDialogStatus.Cancelled
                    ? TextCatalog.Text("已取消选择。")
                    : TextCatalog.Text("无法打开图片选择器：{0}", result.Message), result.Status != OptionalFileDialogStatus.Cancelled);
                return;
            }

            bool imported;
            string message;
            if (IsChannel(AuraToolsRoleCgChannels.Feast))
            {
                imported = AuraToolsFeastManualResourceStore.ImportRoleImage(selectedRoleId, result.Path, out message);
                if (imported)
                {
                    var role = AuraToolsFeastRuntime.EnsureRoleSettings(selectedRoleId, RoleName());
                    var candidates = AuraToolsFeastRuntime.BuildCandidateCgsForRole(selectedRoleId);
                    var manual = candidates.FirstOrDefault(candidate => candidate.SourceKind == FeastCgSourceKind.Manual);
                    if (manual != null)
                    {
                        foreach (var candidate in candidates)
                        {
                            role.ResourceOverrides[candidate.QualifiedCgId] = string.Equals(
                                candidate.QualifiedCgId,
                                manual.QualifiedCgId,
                                StringComparison.OrdinalIgnoreCase);
                        }
                        AuraToolsFeastRuntime.SaveRoleSettings(role);
                    }
                }
            }
            else
            {
                imported = AuraToolsRoleCgCatalog.Import(
                    selectedRoleId,
                    selectedChannel,
                    selectedSkillId,
                    result.Path,
                    out message);
            }

            SetStatus(message, !imported);
            Refresh();
        });
    }

    private static void ResetCurrent()
    {
        if (IsChannel(AuraToolsRoleCgChannels.Feast))
        {
            var role = AuraToolsFeastRuntime.EnsureRoleSettings(selectedRoleId, RoleName());
            role.ResourceOverrides.Clear();
            role.Presentation = SkillCgPresentationSettings.CreateInherited();
            AuraToolsFeastManualResourceStore.RemoveRoleImage(selectedRoleId, out _);
            AuraToolsFeastRuntime.SaveRoleSettings(role);
        }
        else
        {
            AuraToolsRoleCgCatalog.ResetContext(selectedRoleId, selectedChannel, selectedSkillId);
        }
        SetStatus(TextCatalog.Text("已恢复当前角色与类型的默认方案。"));
        Refresh();
    }

    private static void OpenRolePresentation(AuraToolsRoleCgCandidate candidate)
    {
        var local = AuraToolsRoleCgCatalog.GetOrCreateOverride(candidate.QualifiedCgId);
        OpenPresentationEditor(
            TextCatalog.Text(candidate.DisplayName),
            local.Presentation,
            () =>
            {
                local.Normalize();
                AuraToolsConfigService.SaveSkillCg();
                AuraToolsSkillCgRuntime.ApplyRoleCgConfiguration();
            },
            null);
    }

    private static void OpenFeastPresentation(FeastRoleSettings role)
    {
        var bridge = new CardUseCgPresentationOverrideSettings
        {
            PresentationMode = role.EffectivePresentation.Mode,
            FitMode = role.EffectivePresentation.Fit,
            FadeIn = role.EffectivePresentation.FadeIn,
            Hold = role.EffectivePresentation.Hold,
            FadeOut = role.EffectivePresentation.FadeOut,
            FocusX = role.EffectivePresentation.FocusX,
            FocusY = role.EffectivePresentation.FocusY,
            SafeScale = role.EffectivePresentation.SafeScale
        };
        OpenPresentationEditor(
            TextCatalog.Text("美餐 CG 表现"),
            bridge,
            () =>
            {
                bridge.Normalize();
                role.Presentation = new SkillCgPresentationSettings
                {
                    Mode = bridge.PresentationMode,
                    Fit = bridge.FitMode,
                    FadeIn = bridge.FadeIn ?? 0.35f,
                    Hold = bridge.Hold ?? 1.5f,
                    FadeOut = bridge.FadeOut ?? 0.5f,
                    FocusX = bridge.FocusX ?? 0.5f,
                    FocusY = bridge.FocusY ?? 0.5f,
                    SafeScale = bridge.SafeScale ?? 1f
                };
                AuraToolsFeastRuntime.SaveRoleSettings(role);
            },
            () =>
            {
                role.Presentation = SkillCgPresentationSettings.CreateInherited();
                AuraToolsFeastRuntime.SaveRoleSettings(role);
            });
    }

    private static void OpenPresentationEditor(
        string title,
        CardUseCgPresentationOverrideSettings presentation,
        Action save,
        Action? reset)
    {
        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.RoleCg.Presentation",
            windowRoot!,
            title,
            save,
            true,
            780f);
        var scrollContent = AuraToolsUi.CreateScroll(window.transform, "RoleCgPresentation");
        var content=ToolboxDetailUi.FormSheet(scrollContent,"RoleCgPresentation");
        AddChoiceRow(content, presentation, save);
        AddNumberRow(content, TextCatalog.Text("时长"), new[]
        {
            Field(TextCatalog.Text("淡入"), presentation.FadeIn, value => presentation.FadeIn = value),
            Field(TextCatalog.Text("停留"), presentation.Hold, value => presentation.Hold = value),
            Field(TextCatalog.Text("淡出"), presentation.FadeOut, value => presentation.FadeOut = value)
        }, save);
        AddNumberRow(content, TextCatalog.Text("画面"), new[]
        {
            Field(TextCatalog.Text("横向焦点"), presentation.FocusX, value => presentation.FocusX = value),
            Field(TextCatalog.Text("纵向焦点"), presentation.FocusY, value => presentation.FocusY = value),
            Field(TextCatalog.Text("缩放"), presentation.SafeScale, value => presentation.SafeScale = value)
        }, save);
        var resetRow = Horizontal("Reset", content, 48f, 8f);
        AuraToolsUi.AddText(resetRow.transform, TextCatalog.Text("清空表现覆盖后，将重新使用资源提供方的默认参数。"),
            AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.MutedText,
            AuraToolsUi.TextMinHeight, 1f);
        AuraToolsUi.AddButton(resetRow.transform, TextCatalog.Text("沿用默认"), () =>
        {
            if (reset != null)
            {
                reset();
                AuraToolsUi.CloseOverlay(windowRoot!, "AuraTools.RoleCg.Presentation");
                SetStatus(TextCatalog.Text("已恢复资源默认表现。"));
                return;
            }
            presentation.PresentationMode = "";
            presentation.FitMode = "";
            presentation.FadeIn = null;
            presentation.Hold = null;
            presentation.FadeOut = null;
            presentation.FocusX = null;
            presentation.FocusY = null;
            presentation.SafeScale = null;
            save();
            AuraToolsUi.CloseOverlay(windowRoot!, "AuraTools.RoleCg.Presentation");
            SetStatus(TextCatalog.Text("已恢复资源默认表现。"));
        }, 104f, 40f);
    }

    private static void AddChoiceRow(
        Transform parent,
        CardUseCgPresentationOverrideSettings presentation,
        Action save)
    {
        var group=ToolboxDetailUi.FormGroup(parent,TextCatalog.Text("演出方式"));
        var modes=new[]{"",SkillCgPresentationModes.Slide,SkillCgPresentationModes.FullscreenFade,SkillCgPresentationModes.CenterFade};
        var labels=new[]{TextCatalog.Text("沿用默认"),TextCatalog.Text("从右到左"),TextCatalog.Text("全屏淡入淡出"),TextCatalog.Text("居中淡入淡出")};
        AuraToolsUi.AddSelectButton(ToolboxDetailUi.Field(group,TextCatalog.Text("演出")),labels,
            Math.Max(0,Array.FindIndex(modes,value=>string.Equals(value,presentation.PresentationMode,StringComparison.OrdinalIgnoreCase))),
            index=>{presentation.PresentationMode=modes[Mathf.Clamp(index,0,modes.Length-1)];save();},240,40);
        var fits=new[]{"",SkillCgFitModes.Contain,SkillCgFitModes.Cover,SkillCgFitModes.Stretch};
        var fitLabels=new[]{TextCatalog.Text("沿用默认"),TextCatalog.Text("完整显示"),TextCatalog.Text("裁切填满"),TextCatalog.Text("拉伸填充")};
        AuraToolsUi.AddSelectButton(ToolboxDetailUi.Field(group,TextCatalog.Text("适配")),fitLabels,
            Math.Max(0,Array.FindIndex(fits,value=>string.Equals(value,presentation.FitMode,StringComparison.OrdinalIgnoreCase))),
            index=>{presentation.FitMode=fits[Mathf.Clamp(index,0,fits.Length-1)];save();},240,40);
    }

    private static void AddNumberRow(
        Transform parent,
        string title,
        IEnumerable<NumberField> fields,
        Action save)
    {
        var group=ToolboxDetailUi.FormGroup(parent,title);
        foreach(var field in fields)
            AuraToolsUi.AddInput(ToolboxDetailUi.Field(group,field.Label),Format(field.Value),raw=>{field.Apply(ParseNullable(raw));save();},120,40);
    }

    private static GameObject Horizontal(string name, Transform parent, float height, float spacing)
    {
        var row = AuraToolsUi.CreateLayout(name, parent);
        AuraToolsUi.SetFixedHeight(row, height);
        var layout = row.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        layout.spacing = spacing;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return row;
    }

    private static void AddEmptyState(string message)
    {
        AuraToolsUi.AddText(resourceContent!, message, AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 72f, 1f);
    }

    private static void SelectInitialRole()
    {
        var roles = RoleCatalog.GetRoles();
        var current = RoleCatalog.NormalizeRoleId(AuraToolsSkillCgRuntime.ReadCurrentCareerId());
        selectedRoleId = roles.FirstOrDefault(role => RoleCatalog.MatchesRole(current, role.Id))?.Id
                         ?? roles.FirstOrDefault()?.Id
                         ?? current;
    }

    private static void SelectChannel(string channel)
    {
        selectedChannel = channel;
        Refresh();
    }

    private static bool IsChannel(string channel)
    {
        return string.Equals(selectedChannel, channel, StringComparison.OrdinalIgnoreCase);
    }

    private static string RoleName()
    {
        var role = RoleCatalog.GetRoles().FirstOrDefault(value =>
            string.Equals(value.Id, selectedRoleId, StringComparison.OrdinalIgnoreCase));
        return role == null || string.IsNullOrWhiteSpace(role.DisplayName) ? selectedRoleId : role.DisplayName;
    }

    private static string SkillName(RoleSkillInfo skill)
    {
        return string.IsNullOrWhiteSpace(skill.DisplayName) ? skill.Id : skill.DisplayName;
    }

    private static string FeastSource(FeastCgCandidate candidate)
    {
        if (candidate.SourceKind == FeastCgSourceKind.Manual) return TextCatalog.Text("玩家资源");
        if (candidate.SourceKind == FeastCgSourceKind.Default) return TextCatalog.Text("AuraToolsExp 默认资源");
        return TextCatalog.Text("{0} · 注册资源", AuraToolsPlayerDisplay.OwnerName(candidate.OwnerModId));
    }

    private static string Format(float? value)
    {
        return value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
    }

    private static float? ParseNullable(string value)
    {
        var normalized = (value ?? "").Trim().Replace(',', '.');
        return float.TryParse(normalized, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : null;
    }

    private static NumberField Field(string label, float? value, Action<float?> apply)
    {
        return new NumberField(label, value, apply);
    }

    private static void SetStatus(string message, bool warning = false)
    {
        if (statusText == null) return;
        statusText.text = message;
        statusText.color = warning ? AuraToolsUi.WarningText : AuraToolsUi.MutedText;
    }

    private static void Cleanup()
    {
        ReleaseThumbnailBindings();
        windowRoot = null;
        contextHost = null;
        resourceContent = null;
        statusText = null;
        roleButton = null;
        skillTab = null;
        feastTab = null;
        lowHealthTab = null;
    }

    private readonly struct NumberField
    {
        public NumberField(string label, float? value, Action<float?> apply)
        {
            Label = label;
            Value = value;
            Apply = apply;
        }

        public string Label { get; }
        public float? Value { get; }
        public Action<float?> Apply { get; }
    }
}
