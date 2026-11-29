using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.IO;
using System.Linq;
using AuraToolsExp.Dll.Features.MatchRecords.Media;
using AuraToolsExp.Dll.Features.MatchRecords.Model;
using AuraToolsExp.Dll.Features.MatchRecords.Portability;
using AuraToolsExp.Dll.Features.MatchRecords.Playback;
using AuraToolsExp.Dll.Features.MatchRecords.ReplayV17.Core;
using AuraToolsExp.Dll.Features.MatchRecords.Storage;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.MatchRecords.Analysis;

internal static class MatchAnalysisPresenter
{
    private const string OverlayName = "AuraToolsMatchAnalysis";
    private static Transform? host;
    private static Transform? body;
    private static MatchRecord? record;
    private static MatchAnalysisReport? report;
    private static string tab = "Overview";
    private static string message = "";

    internal static void Show(Transform parent, MatchRecord selected)
    {
        host = parent;
        record = selected;
        tab = "Overview";
        message = "";
        try
        {
            report = MatchRecordStorage.Database.GetAnalysis(selected.RecordId);
            if (report == null || report.Protocol != MatchAnalysisProtocol.Version)
            {
                var envelope = selected.ReplayProtocol == ReplayProtocolV17.DocumentVersion
                    ? MatchRecordStorage.Database.LoadV17(selected.RecordId)
                    : null;
                report = envelope != null
                    ? MatchAnalysisBuilder.BuildV17(selected, envelope.Document)
                    : MatchAnalysisBuilder.BuildSummary(selected);
                MatchRecordStorage.Database.SaveAnalysis(report);
            }
        }
        catch (Exception ex)
        {
            report = null;
            message = TextCatalog.Text("分析数据读取失败：{0}", ex.Message);
        }

        var window = AuraToolsUi.CreateOverlay(OverlayName, parent, TextCatalog.Text("牌局分析"), Reset, maxWidth: 1240f);
        body = AuraToolsUi.CreateLayout("MatchAnalysisBody", window.transform).transform;
        var layout = body.gameObject.AddComponent<VerticalLayoutGroup>();
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;
        AuraToolsUi.EnsureLayoutElement(body.gameObject).flexibleHeight = 1f;
        Build();
    }

    private static void Build()
    {
        if (body == null || record == null)
        {
            return;
        }

        AuraToolsUi.ClearChildren(body);
        var tabs = Row("AnalysisTabs", body, AuraToolsUi.ToolbarHeight);
        AddTab(tabs, TextCatalog.Text("总览"), "Overview");
        AddTab(tabs, TextCatalog.Text("回合"), "Turns");
        AddTab(tabs, TextCatalog.Text("卡牌"), "Cards");
        AddTab(tabs, TextCatalog.Text("关键节点"), "Moments");
        AddTab(tabs, TextCatalog.Text("媒体"), "Media");
        AuraToolsUi.AddText(tabs, TextCatalog.Text("事实统计，不生成未观测到的反事实建议"), AuraToolsUi.HintFontSize,
            TextAnchor.MiddleRight, AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 1f);

        var actions = Row("AnalysisActions", body, AuraToolsUi.ToolbarHeight);
        AddReplayButton(actions, TextCatalog.Text("完整回放"), 0, 96f);
        var packageButton = AuraToolsUi.AddButton(actions, TextCatalog.Text("导出回放包"), ExportPackage, 108f);
        AuraToolsUi.SetButtonAvailable(
            packageButton,
            CanReplay,
            TextCatalog.Text("当前记录仅保留摘要，不能导出结构化回放包"));
        var videoButton = AuraToolsUi.AddButton(actions, TextCatalog.Text("导出视频"), () => StartVideoExport(record.RecordId), 96f);
        AuraToolsUi.SetButtonAvailable(
            videoButton,
            CanReplay,
            TextCatalog.Text("当前记录没有可用于视频导出的完整回放"));
        AuraToolsUi.AddButton(actions, TextCatalog.Text("打开导出目录"), () => FileResourceUtil.OpenDirectory(MatchRecordStorage.ExportsDirectory), 120f);
        if (!string.IsNullOrWhiteSpace(message))
        {
            AuraToolsUi.AddText(body, message, AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft,
                AuraToolsUi.WarningText, 44f, 1f);
        }

        var scroll = AuraToolsUi.CreateScroll(body, "AnalysisContent");
        if (report == null)
        {
            AuraToolsUi.AddText(scroll, TextCatalog.Text("本对局没有可用的分析数据。"), AuraToolsUi.BodyFontSize,
                TextAnchor.MiddleCenter, AuraToolsUi.MutedText, 72f, 1f);
            return;
        }

        switch (tab)
        {
            case "Turns":
                BuildTurns(scroll);
                break;
            case "Cards":
                BuildCards(scroll);
                break;
            case "Moments":
                BuildMoments(scroll);
                break;
            case "Media":
                MatchReplayMediaSection.Build(host!, scroll, record, SetMessageAndBuild);
                break;
            default:
                BuildOverview(scroll);
                break;
        }
    }

    private static void BuildOverview(Transform parent)
    {
        if (record == null || report == null)
        {
            return;
        }

        AuraToolsUi.AddText(parent,
            TextCatalog.Text("{0}   {1}   {2} 回合\n我方造成 {3}   敌方造成 {4}   我方承受 {5}\n生命伤害 {6}   护盾伤害 {7}   最高回合 {8}{9}   使用卡牌 {10}", (string.IsNullOrWhiteSpace(record.BattleTitle)
                ? AuraToolsPlayerDisplay.LevelName(record.LevelId)
                : record.BattleTitle), AuraToolsPlayerDisplay.BattleResult(record.Result), report.TurnCount, report.FriendlyDamageDealt, report.EnemyDamageDealt, report.FriendlyDamageTaken, report.HpDamage, report.ShieldDamage, report.BestTurnDamage, (report.BestTurnIndex > 0 ? TextCatalog.Text("（第 {0} 回合）", report.BestTurnIndex) : ""), report.CardUseCount),
            AuraToolsUi.BodyFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Text, 72f, 1f);

        foreach (var item in report.Combatants)
        {
            var row = Row("Combatant-" + item.InstanceId, parent, 58f, withBackground: true);
            AuraToolsUi.AddText(row, item.DisplayName + "   " + TeamLabel(item.Team), AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft, AuraToolsUi.Text, 44f, 1f);
            AuraToolsUi.AddText(row, TextCatalog.Text("伤害 {0}   平均/回合 {1}   最高回合 {2}", item.Damage, item.AverageDamagePerTurn.ToString("0.0"), item.BestTurnDamage),
                AuraToolsUi.HintFontSize, TextAnchor.MiddleRight, AuraToolsUi.MutedText, 44f, 0f, 360f);
        }
    }

    private static void BuildTurns(Transform parent)
    {
        foreach (var item in report!.Turns)
        {
            var row = Row("Turn-" + item.TurnIndex, parent, 54f, withBackground: true);
            AuraToolsUi.AddText(row, TextCatalog.Text("第 {0} 回合", item.TurnIndex), AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft, AuraToolsUi.Text, 42f, 0f, 110f);
            AuraToolsUi.AddText(row, TextCatalog.Text("伤害 {0}   卡牌 {1}   事件 {2}", item.Damage, item.CardUses, item.ActionCount),
                AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 42f, 1f);
            if (item.FirstEventSequence > 0)
            {
                var sequence = item.FirstEventSequence;
                AddReplayButton(row, TextCatalog.Text("跳转"), sequence, 76f);
            }
        }
    }

    private static void BuildCards(Transform parent)
    {
        foreach (var item in report!.Cards)
        {
            var row = Row("Card-" + item.CardId, parent, 54f, withBackground: true);
            AuraToolsUi.AddText(row, item.DisplayName, AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft,
                AuraToolsUi.Text, 42f, 1f);
            AuraToolsUi.AddText(row, TextCatalog.Text("使用 {0}   归因伤害 {1}{2}", item.Uses, item.AttributedDamage, (item.ObservedFollowUpDamage > 0 ? TextCatalog.Text("   推断 {0}", item.ObservedFollowUpDamage) : "")),
                AuraToolsUi.HintFontSize, TextAnchor.MiddleRight, AuraToolsUi.MutedText, 42f, 0f, 280f);
            var sequence = item.FirstEventSequence;
            AddReplayButton(row, TextCatalog.Text("首次"), sequence, 72f);
        }
    }

    private static void BuildMoments(Transform parent)
    {
        foreach (var item in report!.KeyMoments)
        {
            var row = Row("Moment-" + item.EventSequence, parent, 58f, withBackground: true);
            AuraToolsUi.AddText(row, TextCatalog.Text("第 {0} 回合   {1}", item.TurnIndex, item.Label),
                AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Text, 46f, 1f);
            if (item.EventSequence > 0)
            {
                var sequence = item.EventSequence;
                AddReplayButton(row, TextCatalog.Text("回看"), sequence, 76f);
            }
        }
    }

    private static void ExportPackage()
    {
        try
        {
            var path = MatchReplayPackageService.Export(record!.RecordId);
            message = TextCatalog.Text("回放包已导出：{0}", Path.GetFileName(path));
        }
        catch (Exception ex)
        {
            message = TextCatalog.Text("导出失败：{0}", ex.Message);
        }

        Build();
    }

    private static void StartVideoExport(string recordId)
    {
        if (!MatchReplayVideoExporter.TryStart(
                recordId,
                MatchRecordLibraryPresenter.CaptureReturnState(recordId),
                out var result))
        {
            message = result;
            Build();
        }
    }

    private static void StartReplay(long sequence)
    {
        MatchReplayLaunchCoordinator.Start(
            record!.RecordId,
            sequence,
            MatchRecordLibraryPresenter.CaptureReturnState(record.RecordId),
            detail =>
            {
                message = detail;
                Build();
            });
    }

    private static bool CanReplay => record != null
                                     && record.ReplayProtocol == ReplayProtocolV17.DocumentVersion
                                     && string.Equals(record.ReplayState, MatchReplayStates.Ready, StringComparison.Ordinal);

    private static Button AddReplayButton(Transform parent, string label, long sequence, float width)
    {
        var button = AuraToolsUi.AddButton(parent, label, () => StartReplay(sequence), width);
        AuraToolsUi.SetButtonAvailable(
            button,
            CanReplay,
            TextCatalog.Text("当前记录仅保留摘要，不能进行结构化回放"));
        return button;
    }

    private static void AddTab(Transform parent, string label, string value)
    {
        var button = AuraToolsUi.AddButton(parent, label, () =>
        {
            tab = value;
            message = "";
            Build();
        }, 96f);
        button.GetComponent<ToolboxTextButtonV2>()?.SetKind(AuraTools.DetailUi.ToolboxControlKind.Tab);
        ToolboxDetailUi.Selected(button, tab == value);
    }

    private static Transform Row(string name, Transform parent, float height, bool withBackground = false)
    {
        var row = AuraToolsUi.CreateLayout(name, parent);
        AuraToolsUi.SetFixedHeight(row, height);
        if (withBackground)
        {
            AuraToolsUi.AddImage(row, AuraToolsUi.Row);
        }

        var layout = row.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        layout.padding = withBackground ? new RectOffset(10, 10, 6, 6) : new RectOffset();
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return row.transform;
    }

    private static string TeamLabel(string value)
    {
        return string.Equals(value, "Friendly", StringComparison.OrdinalIgnoreCase) ? TextCatalog.Text("友方")
            : string.Equals(value, "Enemy", StringComparison.OrdinalIgnoreCase) ? TextCatalog.Text("敌方")
            : TextCatalog.Text("未知阵营");
    }

    private static void SetMessageAndBuild(string value)
    {
        message = value;
        Build();
    }

    private static void Reset()
    {
        host = null;
        body = null;
        record = null;
        report = null;
        message = "";
    }
}
