using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AuraCombatAi.Shared;
using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using AuraUi.Shared;
using UnityEngine;
using UnityEngine.UI;
using AuraToolsUi = AuraToolsExp.Dll.Features.Settings.AuraToolsUi;

namespace AuraToolsExp.Dll.Features.AutoBattle;

public static partial class AuraToolsAutoBattleSettingsPage
{
    private static readonly Dictionary<string, bool> FoldoutStates = new(StringComparer.Ordinal);

    private static void BuildPlayerSettings(
        Transform content,
        AutoBattleSettings autoBattle)
    {
        var columns = ToolboxDetailUi.FormSheet(content,"AutoBattle");
        content = ToolboxDetailUi.FormGroup(columns, TextCatalog.Text("自动接管"), TextCatalog.Text("选择战斗模型和策略，调整接管与提示方式。"));
        CreateDecisionBudget(content, autoBattle);
        CreateAutoBattleModelApplicationRows(content);
        CreateAutoBattleToggleRow(
            content,
            TextCatalog.Text("正式接管时进入战斗自动运行"),
            autoBattle.StartActive,
            value =>
            {
                autoBattle.StartActive = value;
                AuraToolsConfigService.SaveAutoBattle();
            });
        CreateAutoBattleToggleRow(
            content,
            TextCatalog.Text("显示 AI 预测标记"),
            autoBattle.ShowPredictionMarkers,
            value =>
            {
                autoBattle.ShowPredictionMarkers = value;
                AuraToolsConfigService.SaveAutoBattle();
            });

        var profileRow = ToolboxDetailUi.FormValueRow(content, "AutoBattlePlayerProfile");
        ToolboxDetailUi.SetFieldLabel(profileRow.transform,TextCatalog.Text("策略风格"));
        var profileValues = new[] { "balanced", "aggressive", "defensive" };
        var profileLabels = new[] { TextCatalog.Text("均衡"), TextCatalog.Text("进攻"), TextCatalog.Text("稳健") };
        AuraToolsUi.AddSelectButton(profileRow.transform, profileLabels,
            Math.Max(0, Array.FindIndex(profileValues, value => string.Equals(value, autoBattle.Profile, StringComparison.OrdinalIgnoreCase))),
            index =>
            {
                if (index < 0 || index >= profileValues.Length) return;
                autoBattle.Profile = profileValues[index];
                autoBattle.Normalize();
                AuraToolsConfigService.SaveAutoBattle();
                AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(autoBattle.Profile, autoBattle.SelectedModelId, force: true);
            }, 180f, AuraToolsUi.StandardButtonHeight);

        CreateGameParametersSection(ToolboxDetailUi.FormGroup(columns, TextCatalog.Text("适用范围")));
    }


    private static void CreateGameParametersSection(Transform parent)
    {
        var host = CreateVerticalStack(
            parent,
            "AutoBattleGameParametersSection");
        RebuildGameParametersSection(host.transform);
    }

    private static void RebuildGameParametersSection(Transform host)
    {
        var viewState = AuraUiViewState.CaptureForContent(host);
        AuraToolsUi.ClearChildren(host);
        BuildGameParametersSection(host);
        AuraUiViewState.RestoreAfterLayout(
            host,
            viewState,
            "AuraTools.AutoBattle.GameParameters");
    }

    private static void BuildGameParametersSection(Transform parent)
    {
        CreateSectionLabel(parent, TextCatalog.Text("适用游戏主体"));
        var autoBattle = AuraToolsConfigService.MatchExperience.AutoBattle;
        autoBattle.Normalize();
        var parameters = autoBattle.GameParameters;
        var preset = parameters.ActivePreset;

        var presetRow = ToolboxDetailUi.FormValueRow(parent, "AutoBattleGamePresetRow");
        ToolboxDetailUi.SetFieldLabel(presetRow.transform,TextCatalog.Text("角色 + 使魔预设"));
        var presetButton = AuraToolsUi.AddSelectButton(
            presetRow.transform,
            parameters.Presets.Select(item => item.DisplayName == "标准预设" ? TextCatalog.Text(item.DisplayName) : item.DisplayName).ToArray(),
            Math.Max(
                0,
                parameters.Presets.FindIndex(item => string.Equals(
                    item.Id,
                    parameters.SelectedPresetId,
                    StringComparison.OrdinalIgnoreCase))),
            index =>
            {
                if (index < 0 || index >= parameters.Presets.Count)
                {
                    return;
                }
                parameters.SelectedPresetId = parameters.Presets[index].Id;
                autoBattle.Normalize();
                AuraToolsConfigService.SaveAutoBattle();
                RebuildGameParametersSection(parent);
            },
            172f);
        var addPresetButton = AuraToolsUi.AddButton(
            presetRow.transform,
            TextCatalog.Text("新增预设"),
            () =>
            {
                var number = parameters.Presets.Count + 1;
                var id = "preset-" + number;
                while (parameters.Presets.Any(item => string.Equals(
                           item.Id,
                           id,
                           StringComparison.OrdinalIgnoreCase)))
                {
                    id = "preset-" + ++number;
                }
                var clone = preset.CloneAs(id, TextCatalog.Text("游戏预设 {0}", number));
                parameters.Presets.Add(clone);
                parameters.SelectedPresetId = clone.Id;
                autoBattle.Normalize();
                AuraToolsConfigService.SaveAutoBattle();
                RebuildGameParametersSection(parent);
            },
            88f);
        var deletePresetButton = AuraToolsUi.AddDestructiveButton(
            presetRow.transform,
            TextCatalog.Text("删除"),
            () =>
            {
                if (parameters.Presets.Count <= 1)
                {
                    return;
                }
                parameters.Presets.Remove(preset);
                parameters.SelectedPresetId = parameters.Presets[0].Id;
                autoBattle.Normalize();
                AuraToolsConfigService.SaveAutoBattle();
                RebuildGameParametersSection(parent);
            },
            66f);
        deletePresetButton.interactable = parameters.Presets.Count > 1;
        AttachAutoBattleWorkLock(
            presetRow,
            presetButton,
            addPresetButton,
            deletePresetButton);

        var roles = RoleCatalog.GetRoles();
        var partners = PartnerCatalog.GetPartners();
        var identityRow = ToolboxDetailUi.FormValueRow(parent, "AutoBattleGameIdentityRow");
        ToolboxDetailUi.SetFieldLabel(identityRow.transform,TextCatalog.Text("角色"));
        var roleItems = roles.Count > 0
            ? roles.ToList()
            : new List<RoleInfo>
            {
                new() { Id = preset.RoleId, DisplayName = TextCatalog.Text("未知角色") }
            };
        var roleButton = AuraToolsUi.AddSelectButton(
            identityRow.transform,
            roleItems.Select(item => item.DisplayName).ToArray(),
            Math.Max(
                0,
                roleItems.FindIndex(item => string.Equals(
                    item.Id,
                    preset.RoleId,
                    StringComparison.OrdinalIgnoreCase))),
            index =>
            {
                if (index < 0 || index >= roleItems.Count)
                {
                    return;
                }
                preset.RoleId = roleItems[index].Id;
                preset.ResolvedRoleSkillIds = roleItems[index].Skills
                    .Select(item => item.Id)
                    .ToList();
                preset.ResolvedRoleInitialStatuses =
                    new Dictionary<string, int>(
                        roleItems[index].InitialStatuses,
                        StringComparer.OrdinalIgnoreCase);
                preset.ResolvedRoleSkillCooldownTurns = roleItems[index].Skills
                    .GroupBy(item => item.Id, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(
                        group => group.Key,
                        group => Math.Max(
                            1,
                            group.First().CooldownTurns),
                        StringComparer.OrdinalIgnoreCase);
                AuraToolsAutoBattleGameParameterRuntime
                    .ResolvePresetReferences(autoBattle);
                autoBattle.Normalize();
                AuraToolsConfigService.SaveAutoBattle();
            },
            164f);
        AuraToolsUi.AddText(
            identityRow.transform,
            TextCatalog.Text("使魔"),
            AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.Text,
            AuraToolsUi.TextMinHeight,
            0f,
            56f);
        var partnerItems = partners.Count > 0
            ? partners.ToList()
            : new List<PartnerInfo>
            {
                new() { Id = preset.PartnerId, DisplayName = TextCatalog.Text("未知使魔") }
            };
        var partnerButton = AuraToolsUi.AddSelectButton(
            identityRow.transform,
            partnerItems.Select(item => item.DisplayName).ToArray(),
            Math.Max(
                0,
                partnerItems.FindIndex(item => string.Equals(
                    item.Id,
                    preset.PartnerId,
                    StringComparison.OrdinalIgnoreCase))),
            index =>
            {
                if (index < 0 || index >= partnerItems.Count)
                {
                    return;
                }
                preset.PartnerId = partnerItems[index].Id;
                preset.ResolvedFamiliarBlessingIds =
                    partnerItems[index].BlessingIds.ToList();
                autoBattle.Normalize();
                AuraToolsConfigService.SaveAutoBattle();
            },
            164f);
        AttachAutoBattleWorkLock(identityRow, roleButton, partnerButton);

        var deckRow = CreateVerticalStack(parent, "AutoBattlePreferredDeckSizeRow");
        var deckMinimum = AddAutoBattleSimulationInt(
            deckRow.transform,
            TextCatalog.Text("卡组倾向下限"),
            preset.PreferredDeckSizeMinimum,
            1,
            80,
            value => preset.PreferredDeckSizeMinimum = value,
            autoBattle);
        var deckMaximum = AddAutoBattleSimulationInt(
            deckRow.transform,
            TextCatalog.Text("卡组倾向上限"),
            preset.PreferredDeckSizeMaximum,
            1,
            80,
            value => preset.PreferredDeckSizeMaximum = value,
            autoBattle);
        AttachAutoBattleWorkLock(deckRow, deckMinimum, deckMaximum);

        const string packFoldoutKey = "AutoBattle.GameParameters.CardPacks";
        var packExpanded = FoldoutStates.TryGetValue(
            packFoldoutKey,
            out var storedExpanded)
            && storedExpanded;
        var packHeader = CreateInlineRow(parent, "AutoBattleRewardCardPackHeader");
        var packSummaryText = AuraToolsUi.AddText(
            packHeader.transform,
            TextCatalog.Text("奖励卡包范围：{0} 个", preset.EnabledRewardCardPackIds.Count),
            AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.Text,
            AuraToolsUi.TextMinHeight,
            1f);
        var packFoldoutButton = AuraToolsUi.AddButton(
            packHeader.transform,
            packExpanded ? TextCatalog.Text("收起") : TextCatalog.Text("展开"),
            () =>
            {
                FoldoutStates[packFoldoutKey] = !packExpanded;
                RebuildGameParametersSection(parent);
            },
            72f);
        AttachAutoBattleWorkLock(packHeader, packFoldoutButton);
        if (!packExpanded)
        {
            return;
        }

        foreach (var pack in AuraToolsAutoBattleGameParameterRuntime
                     .GetRewardCardPacks())
        {
            var packRow = CreateInlineRow(
                parent,
                "AutoBattleRewardCardPack-" + pack.Id);
            var enabled = preset.EnabledRewardCardPackIds.Contains(
                pack.Id,
                StringComparer.OrdinalIgnoreCase);
            var packToggle = AuraToolsUi.AddToggle(
                packRow.transform,
                enabled,
                value =>
                {
                    preset.EnabledRewardCardPackIds.RemoveAll(item =>
                        string.Equals(
                            item,
                            pack.Id,
                            StringComparison.OrdinalIgnoreCase));
                    if (value || pack.Required)
                    {
                        preset.EnabledRewardCardPackIds.Add(pack.Id);
                    }
                    autoBattle.Normalize();
                    AuraToolsConfigService.SaveAutoBattle();
                    packSummaryText.text =
                        TextCatalog.Text("奖励卡包范围：{0} 个", preset.EnabledRewardCardPackIds.Count);
                });
            packToggle.interactable = !pack.Required;
            AuraToolsUi.AddText(
                packRow.transform,
                pack.DisplayName + (pack.Required ? TextCatalog.Text("（基础包，固定开启）") : ""),
                AuraToolsUi.BodyFontSize,
                TextAnchor.MiddleLeft,
                pack.Required ? AuraToolsUi.MutedText : AuraToolsUi.Text,
                AuraToolsUi.TextMinHeight,
                1f);
            AttachAutoBattleWorkLock(packRow, packToggle);
        }
    }

    private static void CreateSectionLabel(Transform parent, string title)
    {
        var label = AuraToolsUi.CreateLayout("Section-" + title, parent);
        AuraToolsUi.SetFixedHeight(label, AuraToolsUi.SectionHeight);
        AuraToolsUi.AddImage(label, AuraToolsUi.Header);
        AuraToolsUi.ConfigureHorizontalLayout(
            label,
            spacing: 0f,
            padding: new RectOffset(12, 12, 3, 3));
        AuraToolsUi.AddText(label.transform, title, AuraToolsUi.SectionFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Accent, AuraToolsUi.TextMinHeight, 1f);
    }

    private static GameObject CreateInlineRow(Transform parent, string name)
    {
        return AuraToolsUi.CreateSettingsRow(
            parent,
            name,
            "row." + name);
    }

    private static GameObject CreateVerticalStack(
        Transform parent,
        string name,
        float spacing = 6f)
    {
        var host = AuraToolsUi.CreateLayout(name, parent);
        AuraUiStableId.Assign(host, "stack." + name);
        var layout = host.AddComponent<VerticalLayoutGroup>();
        layout.spacing = spacing;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        return host;
    }



    private static void AttachAutoBattleWorkLock(
        GameObject host,
        params Selectable[] controls)
    {
        host.AddComponent<AuraToolsAutoBattleWorkLockView>().Configure(controls);
    }

    private static Toggle CreateAutoBattleToggleRow(
        Transform parent,
        string label,
        bool value,
        Action<bool> changed)
    {
        return ToolboxDetailUi.ToggleField(parent,label,value,changed);
    }

    private static void CreateAutoBattleModelManagementSection(
        Transform parent,
        AutoBattleSettings autoBattle)
    {
        var host = CreateVerticalStack(
            parent,
            "AutoBattleModelManagementSection");
        void Build()
        {
            AuraToolsUi.ClearChildren(host.transform);
            BuildModelLibrary(host.transform, autoBattle);
        }
        Build();
        host.AddComponent<AuraToolsLocalSectionRefreshView>().Configure(
            () =>
            {
                var snapshot = AuraToolsAutoBattleUiSnapshotRuntime.Snapshot(
                    autoBattle.Profile,
                    autoBattle.SelectedModelId);
                var external =
                    AuraToolsAutoBattleModelRuntime
                        .SnapshotExternalValidationModel();
                return snapshot.Revision
                       + "|"
                       + autoBattle.Profile
                       + "|"
                       + autoBattle.SelectedModelId
                       + "|"
                       + string.Join(",", autoBattle.ModelRiskAcknowledgements)
                       + "|"
                       + (external?.PackageSha256 ?? "none");
            },
            Build);
    }

    private static void CreateAutoBattleModelApplicationRows(Transform parent)
    {
        var statusText = AuraToolsUi.AddText(
            parent,
            "",
            AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.Text,
            AuraToolsUi.TextMinHeight,
            1f);
        var row = ToolboxDetailUi.FormValueRow(
            parent,
            "AutoBattleModelApplicationModeRow");
        ToolboxDetailUi.SetFieldLabel(row.transform,TextCatalog.Text("运行方式"));
        AuraToolsAutoBattleModelApplicationStatusView? view = null;
        Button AddModeButton(string mode, string label)
        {
            return AuraToolsUi.AddButton(
                row.transform,
                label,
                () =>
                {
                    void ApplyMode()
                    {
                        if (!AuraToolsAutoBattleRuntime
                                .TrySetModelApplicationMode(
                                    mode,
                                    out _,
                                    out var message))
                        {
                            AuraToolsLog.Warn(
                                "[AutoBattle][ModelActivation] " + message);
                        }
                        else
                        {
                            AuraToolsLog.Info(
                                "[AutoBattle][ModelActivation] " + message);
                        }
                        view?.RefreshNow();
                    }

                    var settings = AuraToolsConfigService.MatchExperience
                        .AutoBattle;
                    var requiresConfirmation = (string.Equals(
                                                    mode,
                                                    "trial",
                                                    StringComparison.Ordinal)
                                                || string.Equals(
                                                    mode,
                                                    "full",
                                                    StringComparison.Ordinal))
                                               && AuraToolsAutoBattleModelRuntime
                                                   .FoundationRequiresRiskAcknowledgement(
                                                       settings.SelectedModelId)
                                               && !AuraToolsAutoBattleModelRuntime
                                                   .IsFoundationRiskAcknowledged(
                                                       settings.SelectedModelId);
                    if (!requiresConfirmation)
                    {
                        ApplyMode();
                        return;
                    }

                    var snapshot = AuraToolsAutoBattleUiSnapshotRuntime.Snapshot(
                        settings.Profile,
                        settings.SelectedModelId);
                    var entry = snapshot.Models.FirstOrDefault(item =>
                        string.Equals(
                            item.ModelId,
                            settings.SelectedModelId,
                            StringComparison.Ordinal));
                    var regression = string.Equals(
                        entry?.CapabilityStatus,
                        CombatFoundationModelPackageProtocol.CapabilityStatusFail,
                        StringComparison.Ordinal);
                    AuraToolsUi.ShowConfirmation(
                        parent,
                        "AuraTools.FoundationRiskConfirmation",
                        TextCatalog.Text("确认模型使用风险"),
                        TextCatalog.Text("“{0}”{1}尚未取得正式质量认证。{2}\n\n模型文件与当前运行时兼容；确认只表示你接受效果差异，不会修改模型数据。该源包内容不变时只询问一次。", (entry?.DisplayName ?? "当前模型"), ModelQualityBadge(entry), (regression
                            ? TextCatalog.Text("现有能力证据还检测到相对基线回退。")
                            : TextCatalog.Text("训练胜率或实机效果可能低于正式模型。"))),
                        TextCatalog.Text("确认并进入{0}", (mode == "full" ? TextCatalog.Text("正式接管") : TextCatalog.Text("试用"))),
                        () =>
                        {
                            if (AuraToolsAutoBattleModelRuntime
                                .TryAcknowledgeFoundationRisk(
                                    settings.SelectedModelId,
                                    out var acknowledgementMessage))
                            {
                                AuraToolsLog.Warn(
                                    "[AutoBattle][ModelRisk] "
                                    + acknowledgementMessage);
                                ApplyMode();
                            }
                            else
                            {
                                AuraToolsLog.Warn(
                                    "[AutoBattle][ModelRisk] "
                                    + acknowledgementMessage);
                            }
                        });
                },
                104f);
        }
        var shadowButton = AddModeButton("shadow", TextCatalog.Text("观察模式"));
        var trialButton = AddModeButton("trial", TextCatalog.Text("试用"));
        var fullButton = AddModeButton("full", TextCatalog.Text("正式接管"));
        view = row.AddComponent<
            AuraToolsAutoBattleModelApplicationStatusView>();
        view.Configure(
            statusText,
            shadowButton,
            trialButton,
            fullButton);
    }

    internal static string ModelQualityBadge(
        AutoBattleModelLibraryEntry? entry)
    {
        if (entry == null)
        {
            return "";
        }
        var regression = string.Equals(
            entry.CapabilityStatus,
            CombatFoundationModelPackageProtocol.CapabilityStatusFail,
            StringComparison.Ordinal);
        var label = ModelQualityName(entry.DeploymentTier);
        return "【" + label + (regression ? TextCatalog.Text("·能力回退") : "") + "】";
    }

    internal static string ModelDisplayName(AutoBattleModelLibraryEntry? entry)
    {
        if (entry == null) return "";
        // Translate generated labels at display time; preserve player-assigned names and the saved model identity.
        if (!string.Equals(entry.DisplayNameMode, "generated", StringComparison.OrdinalIgnoreCase)) return entry.DisplayName;
        return TextCatalog.Text("{0}-{1}-{2}卡包-{3}",
            AuraToolsPlayerDisplay.RoleName(entry.RoleId),
            AuraToolsPlayerDisplay.PartnerName(entry.PartnerId),
            entry.EnabledRewardCardPackIds.Distinct(StringComparer.OrdinalIgnoreCase).Count(),
            string.IsNullOrWhiteSpace(entry.ModelVersion) ? TextCatalog.Text("底模") : "v" + entry.ModelVersion.TrimStart('v', 'V'));
    }

    internal static string ModelQualityName(string tier)
    {
        if (string.Equals(
                tier,
                CombatFoundationModelEvidenceTiers.Formal,
                StringComparison.OrdinalIgnoreCase))
        {
            return TextCatalog.Text("正式");
        }
        return string.Equals(
            tier,
            CombatFoundationModelEvidenceTiers.Experimental,
            StringComparison.OrdinalIgnoreCase)
            ? TextCatalog.Text("实验")
            : TextCatalog.Text("未验证");
    }

    private static void BuildModelLibrary(Transform parent, AutoBattleSettings autoBattle)
    {
        var evaluationModelId = string.IsNullOrWhiteSpace(autoBattle.EvaluationModelId)
            ? autoBattle.SelectedModelId : autoBattle.EvaluationModelId;
        var uiSnapshot = AuraToolsAutoBattleUiSnapshotRuntime.Snapshot(autoBattle.Profile, evaluationModelId);
        if (!uiSnapshot.Ready) AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(autoBattle.Profile, evaluationModelId);
        var lockedControls = new List<Selectable>();
        var library = uiSnapshot.Models
            .Where(item => string.Equals(
                item.ModelPurpose,
                "foundation",
                StringComparison.Ordinal))
            .ToList();
        var modelRow = ToolboxDetailUi.FormValueRow(parent, "AutoBattleModelLibraryRow");
        ToolboxDetailUi.SetFieldLabel(modelRow.transform,TextCatalog.Text("模型"));
        var modelLabels = new List<string> { TextCatalog.Text("未选择底模") };
        modelLabels.AddRange(library.Select(item =>
            ModelQualityBadge(item) + ModelDisplayName(item)));
        var selectedModelIndex = library.FindIndex(item => string.Equals(
            item.ModelId,
            autoBattle.SelectedModelId,
            StringComparison.Ordinal));
        var modelButton = AuraToolsUi.AddSelectButton(
            modelRow.transform,
            modelLabels,
            selectedModelIndex < 0 ? 0 : selectedModelIndex + 1,
            index =>
            {
                autoBattle.SelectedModelId = index <= 0 || index > library.Count
                    ? ""
                    : library[index - 1].ModelId;
                autoBattle.EvaluationModelId = "";
                if (AuraToolsAutoBattleModelRuntime
                    .FoundationRequiresRiskAcknowledgement(
                        autoBattle.SelectedModelId)
                    && !AuraToolsAutoBattleModelRuntime
                        .IsFoundationRiskAcknowledged(
                            autoBattle.SelectedModelId))
                {
                    autoBattle.TrainedModelMode = "shadow";
                }
                autoBattle.Normalize();
                AuraToolsConfigService.SaveAutoBattle();
                AuraToolsAutoBattleRuntime.ReloadModels();
                AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(
                    autoBattle.Profile,
                    autoBattle.SelectedModelId,
                    force: true);
            },
            320f);
        lockedControls.Add(modelButton);
        var renameValue = selectedModelIndex >= 0
            ? ModelDisplayName(library[selectedModelIndex])
            : "";
        var renameRow = ToolboxDetailUi.FormValueRow(
            parent,
            "AutoBattleModelRenameRow");
        ToolboxDetailUi.SetFieldLabel(renameRow.transform,TextCatalog.Text("名称"));
        var renameInput = AuraToolsUi.AddInput(
            renameRow.transform,
            renameValue,
            value => renameValue = value,
            260f);
        renameInput.interactable = selectedModelIndex >= 0;
        var renameButton = AuraToolsUi.AddButton(
            renameRow.transform,
            TextCatalog.Text("改名"),
            () =>
            {
                if (AuraToolsAutoBattleModelRuntime.TryRenameLibraryModel(
                        autoBattle.SelectedModelId,
                        renameValue,
                        out var renameMessage))
                {
                    AuraToolsLog.Info("[AutoBattle][ModelLibrary] " + renameMessage);
                }
                else
                {
                    AuraToolsLog.Warn("[AutoBattle][ModelLibrary] " + renameMessage);
                }
                AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(
                    autoBattle.Profile,
                    autoBattle.SelectedModelId,
                    force: true);
            },
            66f);
        renameButton.interactable = selectedModelIndex >= 0;
        var restoreNameButton = AuraToolsUi.AddButton(
            renameRow.transform,
            TextCatalog.Text("自动命名"),
            () =>
            {
                if (AuraToolsAutoBattleModelRuntime
                    .TryRestoreGeneratedLibraryModelName(
                        autoBattle.SelectedModelId,
                        out var restoreMessage))
                {
                    AuraToolsLog.Info(
                        "[AutoBattle][ModelLibrary] " + restoreMessage);
                }
                else
                {
                    AuraToolsLog.Warn(
                        "[AutoBattle][ModelLibrary] " + restoreMessage);
                }
                AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(
                    autoBattle.Profile,
                    autoBattle.SelectedModelId,
                    force: true);
            },
            88f);
        restoreNameButton.interactable = selectedModelIndex >= 0
                                         && string.Equals(
                                             library[selectedModelIndex]
                                                 .ModelPurpose,
                                             "foundation",
                                             StringComparison.Ordinal);
        renameRow.SetActive(selectedModelIndex >= 0);
        var selectedEntry = selectedModelIndex >= 0
            ? library[selectedModelIndex]
            : null;
        var requiresRiskConfirmation = selectedEntry != null
                                       && AuraToolsAutoBattleModelRuntime
                                           .FoundationRequiresRiskAcknowledgement(
                                               selectedEntry.ModelId);
        if (requiresRiskConfirmation)
        {
            var acknowledged = AuraToolsAutoBattleModelRuntime
                .IsFoundationRiskAcknowledged(
                    autoBattle.SelectedModelId);
            var selectedCapabilityRegression = string.Equals(
                selectedEntry!.CapabilityStatus,
                CombatFoundationModelPackageProtocol.CapabilityStatusFail,
                StringComparison.Ordinal);
            AuraToolsUi.AddText(
                parent,
                selectedCapabilityRegression
                    ? acknowledged
                        ? TextCatalog.Text("⚠ 该模型的能力证据检测到相对基线回退；你已确认效果差异风险。")
                        : TextCatalog.Text("⚠ 该模型的能力证据检测到相对基线回退；第一次试用或正式接管时会请求确认。")
                    : acknowledged
                        ? TextCatalog.Text("⚠ 该模型尚未取得正式质量认证；你已确认效果差异风险。")
                        : TextCatalog.Text("⚠ 该模型兼容可加载，但尚未取得正式质量认证；第一次试用或正式接管时会请求确认。"),
                AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.WarningText,
                AuraToolsUi.TextMinHeight,
                1f);
        }

        var bundledStatus =
            AuraToolsBundledFoundationModelRuntime.SnapshotStatus();
        var bundledStatusText = AuraToolsUi.AddText(
            parent,
            TextCatalog.Text("模型目录：{0}", bundledStatus.Message),
            AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.MutedText,
            AuraToolsUi.TextMinHeight,
            1f);
        AuraToolsUi.AddText(
            parent,
            TextCatalog.Text("来源为 AuraToolsExp/ModResource/Model；共享内容发现完成后会自动复扫。仅有一个兼容底模时会自动选中，但不会开启自动战斗。"),
            AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.MutedText,
            AuraToolsUi.TextMinHeight,
            1f);
        var bundledRow = CreateInlineRow(
            parent,
            "AutoBattleBundledFoundationActions");
        var bundledImportButton = AuraToolsUi.AddButton(
            bundledRow.transform,
            TextCatalog.Text("扫描模型目录"),
            () =>
            {
                if (AuraToolsBundledFoundationModelRuntime.TryQueueRescan(
                        out var scanMessage))
                {
                    bundledStatusText.text = TextCatalog.Text("模型目录：{0}", scanMessage);
                    AuraToolsLog.Info(
                        "[AutoBattle][BundledModels] " + scanMessage);
                }
                else
                {
                    bundledStatusText.text = TextCatalog.Text("模型目录：{0}", scanMessage);
                    AuraToolsLog.Warn(
                        "[AutoBattle][BundledModels] " + scanMessage);
                }
            },
            104f);
        bundledStatusText.gameObject
            .AddComponent<AuraToolsBundledFoundationImportStatusView>()
            .Configure(bundledStatusText, bundledImportButton);

        var externalEntry =
            AuraToolsAutoBattleModelRuntime.SnapshotExternalValidationModel();
        var externalStatusText = AuraToolsUi.AddText(
            parent,
            externalEntry == null
                ? TextCatalog.Text("本地模型文件：尚未选择")
                : TextCatalog.Text("本地模型文件：{0}", externalEntry.DisplayName),
            AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.MutedText,
            AuraToolsUi.TextMinHeight,
            1f);
        var externalRow = CreateInlineRow(
            parent,
            "AutoBattleExternalFoundationValidationActions");
        var selectExternalButton = AuraToolsUi.AddButton(
            externalRow.transform,
            TextCatalog.Text("选择模型文件"),
            () =>
            {
                OptionalFileDialog.PickFileAsync(
                    TextCatalog.Text("选择底模文件"),
                    new[]
                    {
                        new OptionalFileDialogFilter(
                            TextCatalog.Text("Aura 底模包"),
                            "foundation-model-package-v5.json;foundation-model-package-v4.json;foundation-model-package-v3.json;*.aura-model.json"),
                        new OptionalFileDialogFilter(TextCatalog.Text("JSON 文件"), "*.json")
                    },
                    "json",
                    AuraToolsAutoBattleSimulationRuntime.ResultsRootDirectory,
                    result =>
                    {
                        if (!result.Selected)
                        {
                            if (result.Status
                                != OptionalFileDialogStatus.Cancelled)
                            {
                                AuraToolsLog.Warn(
                                    "[AutoBattle][ExternalValidation] "
                                    + result.Message);
                            }
                            return;
                        }
                        if (AuraToolsAutoBattleModelRuntime
                            .TryStageExternalFoundationPackage(
                                result.Path,
                                out var externalModelId,
                                out var stageMessage))
                        {
                            autoBattle.EvaluationModelId = externalModelId;
                            autoBattle.Normalize();
                            AuraToolsConfigService.SaveAutoBattle();
                            AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(
                                autoBattle.Profile,
                                externalModelId,
                                force: true);
                            AuraToolsLog.Info(
                                "[AutoBattle][ExternalValidation] "
                                + stageMessage);
                        }
                        else
                        {
                            AuraToolsLog.Warn(
                                "[AutoBattle][ExternalValidation] "
                                + stageMessage);
                        }
                    });
            },
            142f);
        var promoteExternalButton = AuraToolsUi.AddButton(
            externalRow.transform,
            TextCatalog.Text("添加并选择"),
            () =>
            {
                var targetId = autoBattle.EvaluationModelId;
                if (!AuraToolsAutoBattleModelRuntime
                    .ExternalPackageIsLoadable(
                        autoBattle.Profile,
                        targetId,
                        out var gateMessage))
                {
                    AuraToolsLog.Warn(
                        "[AutoBattle][ExternalValidation] 无法添加："
                        + gateMessage);
                    return;
                }
                if (AuraToolsAutoBattleModelRuntime
                    .TryPromoteExternalValidationModel(
                        autoBattle.Profile,
                        targetId,
                        out var promotedModelId,
                        out var promoteMessage))
                {
                    autoBattle.SelectedModelId = promotedModelId;
                    autoBattle.EvaluationModelId = "";
                    autoBattle.TrainedModelMode = "off";
                    AuraToolsAutoBattleModelRuntime
                        .ClearExternalValidationModel();
                    AuraToolsConfigService.SaveAutoBattle();
                    AuraToolsAutoBattleRuntime.ReloadModels();
                    AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(
                        autoBattle.Profile,
                        promotedModelId,
                        force: true);
                    AuraToolsLog.Info(
                        "[AutoBattle][ExternalValidation] "
                        + promoteMessage);
                }
                else
                {
                    AuraToolsLog.Warn(
                        "[AutoBattle][ExternalValidation] "
                        + promoteMessage);
                }
            },
            96f);
        var clearExternalButton = AuraToolsUi.AddButton(
            externalRow.transform,
            TextCatalog.Text("清除选择"),
            () =>
            {
                AuraToolsAutoBattleModelRuntime.ClearExternalValidationModel();
                autoBattle.EvaluationModelId = "";
                AuraToolsConfigService.SaveAutoBattle();
            },
            80f);
        externalRow
            .AddComponent<AuraToolsAutoBattleExternalValidationStatusView>()
            .Configure(
                autoBattle.Profile,
                externalStatusText,
                selectExternalButton,
                promoteExternalButton,
                clearExternalButton);
        AttachAutoBattleWorkLock(parent.gameObject, lockedControls.ToArray());
    }
}

internal sealed class AuraToolsAutoBattleWorkLockView : MonoBehaviour
{
    private IReadOnlyList<Selectable> controls = Array.Empty<Selectable>();
    private float nextRefreshAt;

    public void Configure(IReadOnlyList<Selectable> values)
    {
        controls = values ?? Array.Empty<Selectable>();
        Refresh();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextRefreshAt)
        {
            return;
        }
        nextRefreshAt = Time.unscaledTime + 0.2f;
        Refresh();
    }

    private void Refresh()
    {
        var busy = AutoBattleSettingsStatus.Training
                   || AutoBattleSettingsStatus.Simulation.Busy;
        foreach (var control in controls)
        {
            if (control != null)
            {
                control.interactable = !busy;
            }
        }
    }
}

internal sealed class AuraToolsBundledFoundationImportStatusView : MonoBehaviour
{
    private Text? statusText;
    private Button? importButton;
    private float nextRefreshAt;

    public void Configure(Text text, Button button)
    {
        statusText = text;
        importButton = button;
        Refresh();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextRefreshAt)
        {
            return;
        }
        nextRefreshAt = Time.unscaledTime + 0.2f;
        Refresh();
    }

    private void Refresh()
    {
        var current = AuraToolsBundledFoundationModelRuntime.SnapshotStatus();
        if (statusText != null)
        {
            statusText.text = TextCatalog.Text("模型目录：{0}", current.Message);
            statusText.color = current.Stage == BundledFoundationImportStage.Failed
                ? AuraToolsUi.WarningText
                : current.Stage == BundledFoundationImportStage.Completed
                    ? AuraToolsUi.SuccessText
                    : AuraToolsUi.MutedText;
        }
        if (importButton != null)
        {
            AuraToolsUi.SetButtonState(
                importButton,
                current.Busy
                    ? ToolboxTextButtonV2.ActionState.Busy
                    : ToolboxTextButtonV2.ActionState.Ready,
                current.Busy ? current.Message : "");
        }
    }
}

internal sealed class AuraToolsLocalSectionRefreshView : MonoBehaviour
{
    private Func<string>? signatureProvider;
    private Action? rebuild;
    private string signature = "";
    private float nextRefreshAt;
    private bool rebuilding;

    public void Configure(
        Func<string> currentSignature,
        Action rebuildAction)
    {
        signatureProvider = currentSignature;
        rebuild = rebuildAction;
        signature = signatureProvider?.Invoke() ?? "";
    }

    private void Update()
    {
        if (rebuilding
            || Time.unscaledTime < nextRefreshAt
            || signatureProvider == null
            || rebuild == null)
        {
            return;
        }
        nextRefreshAt = Time.unscaledTime + 0.25f;
        var current = signatureProvider();
        if (string.Equals(current, signature, StringComparison.Ordinal))
        {
            return;
        }
        rebuilding = true;
        try
        {
            var viewState = AuraUiViewState.CaptureForContent(transform);
            signature = current;
            rebuild();
            Canvas.ForceUpdateCanvases();
            if (transform is RectTransform sectionRect)
            {
                LayoutRebuilder.ForceRebuildLayoutImmediate(sectionRect);
            }
            if (transform.parent is RectTransform parentRect)
            {
                LayoutRebuilder.MarkLayoutForRebuild(parentRect);
            }
            AuraUiViewState.RestoreAfterLayout(
                transform,
                viewState,
                "AuraTools.Settings.LocalSection");
            signature = signatureProvider?.Invoke() ?? current;
        }
        finally
        {
            rebuilding = false;
        }
    }
}

internal sealed class AuraToolsAutoBattleModelApplicationStatusView :
    MonoBehaviour
{
    private Text? statusText;
    private Button? shadowButton;
    private Button? trialButton;
    private Button? fullButton;
    private float nextRefreshAt;

    public void Configure(
        Text text,
        Button? shadow,
        Button? trial,
        Button? full)
    {
        statusText = text;
        shadowButton = shadow;
        trialButton = trial;
        fullButton = full;
        RefreshNow();
    }

    public void RefreshNow()
    {
        nextRefreshAt = 0f;
        Refresh();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextRefreshAt)
        {
            return;
        }
        nextRefreshAt = Time.unscaledTime + 0.2f;
        Refresh();
    }

    private void Refresh()
    {
        var status =
            AuraToolsAutoBattleRuntime.SnapshotModelApplicationStatus();
        var busy = AutoBattleSettingsStatus.Training
                   || AutoBattleSettingsStatus.Simulation.Busy
                   || AutoBattleSettingsStatus.Validation.Busy;
        if (statusText != null)
        {
            var mismatch = !string.Equals(
                status.ConfiguredMode,
                status.EffectiveMode,
                StringComparison.Ordinal);
            var settings = AuraToolsConfigService.MatchExperience.AutoBattle;
            var snapshot = AuraToolsAutoBattleUiSnapshotRuntime.Snapshot(
                settings.Profile,
                status.SelectedModelId);
            var entry = snapshot.Models.FirstOrDefault(item => string.Equals(
                item.ModelId,
                status.SelectedModelId,
                StringComparison.Ordinal));
            var modelName = AuraToolsAutoBattleSettingsPage.ModelDisplayName(entry);
            if (string.IsNullOrWhiteSpace(modelName))
            {
                modelName = status.ModelLoading || snapshot.Loading
                    ? TextCatalog.Text("正在读取模型")
                    : string.IsNullOrWhiteSpace(status.SelectedModelId)
                        ? TextCatalog.Text("尚未选择")
                        : TextCatalog.Text("已选择模型");
            }
            var tier = entry == null
                ? ""
                : TextCatalog.Text("（{0}底模）", AuraToolsAutoBattleSettingsPage.ModelQualityName(
                      entry.DeploymentTier));
            var details = status.ModelLoading
                ? TextCatalog.Text("模型正在加载，接管前会等待加载完成")
                : status.EmergencyFallbackCount > 0
                    ? TextCatalog.Text("技术兜底 {0} 次 · {1}", status.EmergencyFallbackCount, CompactDiagnostic(status.LastFallbackReason))
                    : mismatch
                        ? CompactDiagnostic(status.Diagnostic)
                        : TextCatalog.Text("模型正常时，决策完全由模型输出");
            statusText.text = TextCatalog.Text("当前：{0} · {1}\n模型：{2}{3} · {4}", Label(status.EffectiveMode), DecisionOwnerLabel(status.DecisionOwner), modelName, tier, details);
            statusText.color = mismatch || status.ModelIsolatedForBattle
                ? AuraToolsUi.WarningText
                : string.Equals(
                    status.EffectiveMode,
                    "off",
                    StringComparison.Ordinal)
                    ? AuraToolsUi.MutedText
                    : AuraToolsUi.SuccessText;
        }
        if (shadowButton != null)
        {
            shadowButton.interactable = !busy
                                        && !string.IsNullOrWhiteSpace(
                                            status.SelectedModelId)
                                        && !string.Equals(
                                            status.ConfiguredMode,
                                            "shadow",
                                            StringComparison.Ordinal);
        }
        if (trialButton != null)
        {
            trialButton.interactable = !busy
                                       && !string.IsNullOrWhiteSpace(
                                           status.SelectedModelId)
                                       && !string.Equals(
                                           status.ConfiguredMode,
                                           "trial",
                                           StringComparison.Ordinal);
        }
        if (fullButton != null)
        {
            fullButton.interactable = !busy
                                      && !string.IsNullOrWhiteSpace(
                                          status.SelectedModelId)
                                      && !string.Equals(
                                          status.ConfiguredMode,
                                          "full",
                                          StringComparison.Ordinal);
        }
    }

    private static string Label(string mode)
    {
        return mode switch
        {
            "shadow" => TextCatalog.Text("观察模式"),
            "trial" => TextCatalog.Text("试用"),
            "full" => TextCatalog.Text("正式接管"),
            _ => TextCatalog.Text("已关闭")
        };
    }

    private static string DecisionOwnerLabel(string owner)
    {
        return owner switch
        {
            "model" => TextCatalog.Text("模型决策"),
            "model-shadow" => TextCatalog.Text("影子模型"),
            "emergency-baseline" => TextCatalog.Text("技术兜底"),
            _ => TextCatalog.Text("观察/基础策略")
        };
    }

    private static string CompactDiagnostic(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return TextCatalog.Text("等待重新加载");
        }
        return value.Length <= 30
            ? value
            : value.Substring(0, 27) + "...";
    }
}

internal sealed class AuraToolsAutoBattleExternalValidationStatusView :
    MonoBehaviour
{
    private string profile = "balanced";
    private Text? statusText;
    private Button? selectButton;
    private Button? promoteButton;
    private Button? clearButton;
    private float nextRefreshAt;

    public void Configure(
        string decisionProfile,
        Text text,
        Button select,
        Button promote,
        Button clear)
    {
        profile = string.IsNullOrWhiteSpace(decisionProfile)
            ? "balanced"
            : decisionProfile;
        statusText = text;
        selectButton = select;
        promoteButton = promote;
        clearButton = clear;
        Refresh();
    }

    private void Update()
    {
        if (Time.unscaledTime < nextRefreshAt)
        {
            return;
        }
        nextRefreshAt = Time.unscaledTime + 0.25f;
        Refresh();
    }

    private void Refresh()
    {
        var entry =
            AuraToolsAutoBattleModelRuntime.SnapshotExternalValidationModel();
        var settings = AuraToolsConfigService.MatchExperience.AutoBattle;
        var busy = AutoBattleSettingsStatus.Simulation.Busy
                   || AutoBattleSettingsStatus.Validation.Busy
                   || AutoBattleSettingsStatus.Training;
        var selected = entry != null
                       && string.Equals(
                           settings.EvaluationModelId,
                           entry.ModelId,
                           StringComparison.Ordinal);
        var gateReason = "";
        var ready = selected
                    && AuraToolsAutoBattleModelRuntime
                    .ExternalPackageIsLoadable(
                         profile,
                         entry!.ModelId,
                         out gateReason);
        if (!selected)
        {
            gateReason = entry == null
                ? TextCatalog.Text("尚未选择外部底模包")
                : TextCatalog.Text("尚未选择这份模型用于导入");
        }
        if (statusText != null)
        {
            statusText.text = entry == null
                ? TextCatalog.Text("本地模型文件：尚未选择")
                : TextCatalog.Text("{0} · {1} · 质量：{2}{3} · {4}", entry.DisplayName, DescribeTrainingSubject(entry.TrainingSubject), AuraToolsAutoBattleSettingsPage.ModelQualityName(
                      entry.DeploymentTier), (string.IsNullOrWhiteSpace(entry.QualitySummary)
                      ? ""
                      : "（" + entry.QualitySummary + "）"), (ready
                      ? TextCatalog.Text("兼容，可添加到模型库")
                      : CompactGateReason(gateReason)));
            statusText.color = ready
                ? AuraToolsUi.SuccessText
                : entry == null
                    ? AuraToolsUi.MutedText
                    : AuraToolsUi.WarningText;
        }
        if (selectButton != null)
        {
            selectButton.interactable = !busy;
        }
        if (promoteButton != null)
        {
            promoteButton.interactable = !busy && ready;
        }
        if (clearButton != null)
        {
            clearButton.interactable = !busy && entry != null;
        }
    }

    private static string DescribeTrainingSubject(
        CombatFoundationTrainingSubject? subject)
    {
        if (subject == null)
        {
            return TextCatalog.Text("旧模型主体");
        }
        return TextCatalog.Text("角色：{0} · 使魔：{1} · 奖励卡包 {2} 个", AuraToolsPlayerDisplay.RoleName(subject.RoleId), AuraToolsPlayerDisplay.PartnerName(subject.PartnerId), subject.EnabledRewardCardPackIds.Count);
    }

    private static string CompactGateReason(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return TextCatalog.Text("等待校验");
        }
        return value.Length <= 24
            ? value
            : value.Substring(0, 21) + "...";
    }
}
