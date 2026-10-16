using System;
using System.Collections.Generic;
using System.Globalization;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.UI;
using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;

namespace AuraToolsExp.Dll.Features.AutoBattle;

public static partial class AuraToolsAutoBattleSettingsPage
{
    private static InputField AddAutoBattleSimulationInt(Transform parent, string label, int value,
        int minimum, int maximum, Action<int> changed, AutoBattleSettings settings)
    {
        InputField? input = null;
        input = AuraToolsUi.AddInput(ToolboxDetailUi.Field(parent, label), value.ToString(CultureInfo.InvariantCulture), text =>
        {
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
            { input?.SetTextWithoutNotify(value.ToString(CultureInfo.InvariantCulture)); return; }
            value = Math.Max(minimum, Math.Min(maximum, parsed));
            changed(value);
            settings.Normalize();
            AuraToolsConfigService.SaveAutoBattle();
            input?.SetTextWithoutNotify(value.ToString(CultureInfo.InvariantCulture));
        }, 120, 40);
        return input;
    }

    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.AutoBattleSettings", parent,
            TextCatalog.Text("自动战斗配置"), maxWidth: 1240);
        var settings = AuraToolsConfigService.MatchExperience.AutoBattle;
        AuraToolsAutoBattleUiSnapshotRuntime.RequestRefresh(settings.Profile, settings.SelectedModelId);
        var navigation = ToolboxDetailUi.Actions(window.transform, "AutoBattleNavigation");
        var pages = new List<GameObject>();
        var buttons = new List<Button>();
        void Select(int index)
        {
            for (var i = 0; i < pages.Count; i++)
            {
                pages[i].SetActive(i == index);
                ToolboxDetailUi.Selected(buttons[i], i == index);
            }
        }
        void Page(string label, Action<Transform> build)
        {
            var index = pages.Count;
            buttons.Add(AuraToolsUi.AddButton(navigation, label, () => Select(index), 144, 40));
            var content = AuraToolsUi.CreateScroll(window.transform, "AutoBattlePage" + index);
            pages.Add(content.GetComponentInParent<ScrollRect>().gameObject);
            build(content);
        }
        Page(TextCatalog.Text("模型选择"), content =>
        {
            var sheet = ToolboxDetailUi.FormSheet(content, "ModelSelection");
            CreateAutoBattleModelManagementSection(
                ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("选择与管理模型"),
                    TextCatalog.Text("添加兼容模型后，在运行配置中选择接管方式。")), settings);
        });
        Page(TextCatalog.Text("运行配置"), content => BuildPlayerSettings(content, settings));
        Page(TextCatalog.Text("状态与数据"), content => BuildStatusAndData(content, settings));
        Select(0);
    }

    private static void CreateDecisionBudget(Transform parent, AutoBattleSettings settings)
    {
        var qualityValues = new[] { "fast", "balanced", "deep" };
        var quality = ToolboxDetailUi.Field(parent, TextCatalog.Text("思考档位"),
            TextCatalog.Text("控制基础搜索的投入；模型接管仍遵循当前运行方式。"));
        AuraToolsUi.AddSelectButton(quality,
            new[] { TextCatalog.Text("快速"), TextCatalog.Text("均衡"), TextCatalog.Text("深入") },
            Math.Max(0, Array.IndexOf(qualityValues, settings.SearchQuality)), index =>
            {
                settings.SearchQuality = qualityValues[index];
                AuraToolsConfigService.SaveAutoBattle();
            }, 200, 40);
        Number(TextCatalog.Text("决策时间预算（毫秒）"),
            TextCatalog.Text("降低预算可缩短等待；这是计算预算，不包括游戏动作动画。"),
            () => settings.DecisionTimeBudgetMs, value => settings.DecisionTimeBudgetMs = value);
        Number(TextCatalog.Text("动作间隔（毫秒）"),
            TextCatalog.Text("调整连续自动操作之间的节奏。"),
            () => settings.DecisionIntervalMs, value => settings.DecisionIntervalMs = value);

        void Number(string title, string help, Func<int> read, Action<int> write)
        {
            InputField? input = null;
            input = AuraToolsUi.AddInput(ToolboxDetailUi.Field(parent, title, help),
                read().ToString(CultureInfo.InvariantCulture), value =>
                {
                    if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed))
                    {
                        write(parsed);
                        settings.Normalize();
                        AuraToolsConfigService.SaveAutoBattle();
                    }
                    input?.SetTextWithoutNotify(read().ToString(CultureInfo.InvariantCulture));
                }, 120, 40);
        }
    }

    private static void BuildStatusAndData(Transform content, AutoBattleSettings settings)
    {
        var sheet = ToolboxDetailUi.FormSheet(content, "AutoBattleStatus");
        var state = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("当前运行状态"));
        var text = AuraToolsUi.AddText(state, "", 16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 96, 1);
        text.gameObject.AddComponent<AuraToolsAutoBattleModelApplicationStatusView>()
            .Configure(text, null, null, null);
        var export = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("游戏基础数据"),
            TextCatalog.Text("导出当前已加载的游戏数据，供独立训练器解析角色、使魔与卡包。导出不会启动训练。"));
        var result = AuraToolsUi.AddText(export, "", 14, TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 48, 1);
        var actions = ToolboxDetailUi.Actions(export, "ExportDataActions");
        AuraToolsUi.AddButton(actions, TextCatalog.Text("导出基础数据"), () =>
        {
            var success = AuraToolsCombatKnowledgeRuntime.TryExportBaseGameTables(out var path, out var message);
            result.text = message;
            result.color = success ? AuraToolsUi.SuccessText : AuraToolsUi.WarningText;
            if (success) GUIUtility.systemCopyBuffer = path;
        }, 144, 40);
        AuraToolsUi.AddButton(actions, TextCatalog.Text("打开导出目录"),
            AuraToolsCombatKnowledgeRuntime.OpenBaseGameTableExportDirectory, 144, 40);
        ToolboxDetailUi.ToggleField(export, TextCatalog.Text("记录实战样本"), settings.CaptureTrainingSamples, value =>
        {
            settings.CaptureTrainingSamples = value;
            AuraToolsConfigService.SaveAutoBattle();
        }, TextCatalog.Text("仅采集本机实战数据，训练任务在独立训练器中管理。"));
    }
}
