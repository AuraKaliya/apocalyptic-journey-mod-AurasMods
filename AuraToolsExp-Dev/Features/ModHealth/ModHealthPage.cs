using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Linq;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.UI;
using Witch;

namespace AuraToolsExp.Dll.Features.ModHealth;

internal static class ModHealthPage
{
    private static Transform? content;
    private static Text? summary;
    private static Transform? details;

    internal static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.ModHealth", parent, TextCatalog.Text("MOD 健康检查"));
        var toolbar = Row(window.transform, "Toolbar", AuraToolsUi.ToolbarHeight);
        AuraToolsUi.AddToggle(toolbar.transform, AuraToolsExp.Dll.Config.AuraToolsConfigService.ModHealth.ScanOnOpen, value =>
        {
            AuraToolsExp.Dll.Config.AuraToolsConfigService.ModHealth.ScanOnOpen = value;
            AuraToolsExp.Dll.Config.AuraToolsConfigService.SaveModHealth();
        });
        AuraToolsUi.AddText(toolbar.transform, TextCatalog.Text("打开时扫描"), AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft,
            AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 0f, 82f);
        summary = AuraToolsUi.AddText(toolbar.transform, "", AuraToolsUi.BodyFontSize, TextAnchor.MiddleLeft,
            AuraToolsUi.Text, AuraToolsUi.TextMinHeight, 1f);
        ToolboxDetailUi.Primary(AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("重新扫描"), Scan, 96f));
        AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("导出报告"), Export, 96f);
        AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("打开 MOD 目录"), () => FileResourceUtil.OpenDirectory(Globals.ModsPath), 116f);
        ToolboxDetailUi.Split(window.transform, "HealthWorkspace", out var issues, out var inspection);
        content = issues;
        details = inspection;
        if (AuraToolsExp.Dll.Config.AuraToolsConfigService.ModHealth.ScanOnOpen || ModHealthRuntime.Current.ScannedUtc.Length == 0) Scan();
        else Refresh(ModHealthRuntime.Current);
    }

    private static void Scan()
    {
        try { Refresh(ModHealthRuntime.Scan()); }
        catch (Exception ex) { if (summary != null) summary.text = TextCatalog.Text("扫描失败：{0}", ex.Message); }
    }

    private static void Refresh(ModHealthReport report)
    {
        if (summary != null)
        {
            summary.text = report.Issues.Count == 0
                ? TextCatalog.Text("未发现需要处理的问题")
                : TextCatalog.Text("需要处理 {0} 项", report.Issues.Count);
            summary.color = report.CriticalCount + report.ErrorCount > 0
                ? AuraToolsUi.WarningText
                : report.WarningCount > 0 ? AuraToolsUi.Accent : AuraToolsUi.SuccessText;
        }
        if (content == null) return;
        AuraToolsUi.ClearChildren(content);
        if (details != null) AuraToolsUi.ClearChildren(details);
        var first = true;
        foreach (var issue in report.Issues
                     .OrderBy(issue => SeverityOrder(issue.Severity))
                     .ThenBy(issue => issue.ModId)
                     .ThenBy(issue => issue.Code))
        {
            var row = ToolboxDetailUi.DataRow(content,"Issue-"+issue.Code,new float[]{-1,104},64);
            var modName = report.Mods.FirstOrDefault(mod => string.Equals(
                mod.ModId,
                issue.ModId,
                StringComparison.OrdinalIgnoreCase))?.ModName ?? "";
            ToolboxDetailUi.Identity(row.transform,
                SeverityLabel(issue.Severity)
                + (string.IsNullOrWhiteSpace(modName) ? "" : " · " + modName),
                Compact(issue.Message, 60),
                issue.Severity == ModHealthSeverities.Info ? AuraToolsUi.Text : AuraToolsUi.WarningText);
            AuraToolsUi.AddButton(row.transform, TextCatalog.Text("查看详情"), () => Inspect(issue, modName), 96, 40);
            if (first) { Inspect(issue, modName); first = false; }
        }
        if (report.Issues.Count == 0)
        {
            ToolboxDetailUi.Empty(content, TextCatalog.Text("检查完成"), TextCatalog.Text("未发现需要处理的问题。"));
            if (details != null) ToolboxDetailUi.Empty(details, TextCatalog.Text("当前状态正常"), TextCatalog.Text("游戏 MOD 加载检查通过。可随时重新扫描或导出报告。"));
        }
    }

    private static void Inspect(ModHealthIssue issue, string modName)
    {
        if (details == null) return;
        AuraToolsUi.ClearChildren(details);
        var section = ToolboxDetailUi.Section(details, string.IsNullOrWhiteSpace(modName) ? TextCatalog.Text("检查详情") : modName);
        ToolboxDetailUi.Paragraph(section, SeverityLabel(issue.Severity),
            issue.Severity == ModHealthSeverities.Info ? AuraToolsUi.MutedText : AuraToolsUi.WarningText);
        ToolboxDetailUi.Paragraph(section, issue.Message, AuraToolsUi.Text);
        if (!string.IsNullOrWhiteSpace(issue.RelativePath)) ToolboxDetailUi.Paragraph(section, TextCatalog.Text("相关文件：{0}", issue.RelativePath));
    }

    private static void Export()
    {
        try
        {
            _ = ModHealthRuntime.ExportReport();
            if (summary != null) summary.text = TextCatalog.Text("报告已导出");
        }
        catch (Exception ex)
        {
            if (summary != null) summary.text = TextCatalog.Text("导出失败：{0}", ex.Message);
        }
    }

    private static int SeverityOrder(string severity)
    {
        return severity == ModHealthSeverities.Critical ? 0
            : severity == ModHealthSeverities.Error ? 1
            : severity == ModHealthSeverities.Warning ? 2 : 3;
    }

    private static string SeverityLabel(string severity)
    {
        return severity == ModHealthSeverities.Critical ? TextCatalog.Text("严重")
            : severity == ModHealthSeverities.Error ? TextCatalog.Text("错误")
            : severity == ModHealthSeverities.Warning ? TextCatalog.Text("警告") : TextCatalog.Text("信息");
    }

    private static GameObject Row(Transform parent, string name, float height)
    {
        var row = AuraToolsUi.CreateLayout(name, parent);
        AuraToolsUi.SetFixedHeight(row, height);
        AuraToolsUi.AddListRowImage(row, AuraToolsUi.Row);
        var layout = row.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        layout.padding = new RectOffset(8, 8, 4, 4);
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        return row;
    }

    private static string Compact(string value, int maximum)
    {
        var text = (value ?? "").Trim();
        return text.Length <= maximum ? text : text.Substring(0, maximum - 3) + "...";
    }
}
