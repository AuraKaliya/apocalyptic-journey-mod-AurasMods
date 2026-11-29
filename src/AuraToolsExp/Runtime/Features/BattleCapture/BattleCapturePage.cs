using System;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;

namespace AuraToolsExp.Dll.Features.BattleCapture;

public static class BattleCapturePage
{
    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.BattleCapture", parent, TextCatalog.Text("战斗与冒险状态导出"));
        var content = AuraToolsUi.CreateScroll(window.transform, "BattleCapture");
        AuraToolsUi.AddText(content, TextCatalog.Text("在战斗或普通冒险中手动保存当前状态，用于核对卡牌、技能、奖励和地图规则。"),
            AuraToolsUi.BodyFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Text, 64f, 1f);
        var status = AuraToolsUi.AddText(content, TextCatalog.Text("导出包含规则缺口说明；当前阶段不能用于训练或自动战斗。"),
            AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 72f, 1f);
        AuraToolsUi.AddButton(content, TextCatalog.Text("导出当前状态"), () =>
        {
            try
            {
                var capture = BattleCaptureRuntime.CaptureCurrent();
                BattleCaptureExport.Write(capture);
                status.text = TextCatalog.Text("已保存 {0} 个实例，附带 {1} 项规则缺口说明。", capture.Snapshot.Entities.Count, capture.Document.Gaps.Count);
            }
            catch (Exception error)
            {
                status.text = TextCatalog.Text("导出失败：{0}", error.Message);
            }
        }, 220f, AuraToolsUi.StandardButtonHeight).name = "ExportBattleState";
        AuraToolsUi.AddButton(content, TextCatalog.Text("打开战斗状态目录"),
            () => FileResourceUtil.OpenDirectory(BattleCaptureExport.DirectoryPath), 220f, AuraToolsUi.StandardButtonHeight);
        AuraToolsUi.AddButton(content, TextCatalog.Text("导出当前规则清单"), () =>
        {
            try
            {
                var rules = BattleRulesExport.Capture();
                BattleRulesExport.Write(rules);
                status.text = TextCatalog.Text("已保存 {0} 条定义与 {1} 个脚本入口，尚未完成的规则已标明。", rules.DefinitionCount, rules.ScriptBindingCount);
            }
            catch (Exception error) { status.text = TextCatalog.Text("导出失败：{0}", error.Message); }
        }, 220f, AuraToolsUi.StandardButtonHeight).name = "ExportBattleRules";
        AuraToolsUi.AddButton(content, TextCatalog.Text("打开规则清单目录"),
            () => FileResourceUtil.OpenDirectory(BattleRulesExport.DirectoryPath), 220f, AuraToolsUi.StandardButtonHeight);
    }
}
