using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using AuraUi.Shared;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.Logging;

public static class AuraToolsLoggingSettingsPage
{
    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.LoggingSettings",
            parent,
            TextCatalog.Text("文件日志设置"));
        var content = AuraToolsUi.CreateScroll(
            window.transform,
            "LoggingSettings");
        var status = TextCatalog.Text("更改选项后会立即保存");

        void Rebuild()
        {
            var viewState = AuraUiViewState.CaptureForContent(content);
            AuraToolsUi.ClearChildren(content);
            BuildDetails(content, Commit, status);
            AuraUiViewState.RestoreAfterLayout(
                content,
                viewState,
                "AuraTools.LoggingSettings.Rows");
        }

        void Commit(Action<AuraToolsLoggingSettings> update)
        {
            var success = AuraToolsConfigService.TryUpdateLogging(
                update,
                out var message);
            status = success
                ? TextCatalog.Text("已保存，重新打开页面或重启游戏后仍会保留")
                : TextCatalog.Text("保存失败：{0}", message);
            if (!success)
            {
                AuraToolsLog.Warn("[LoggingSettings] " + message);
            }
            Rebuild();
        }

        Rebuild();
    }

    private static void BuildDetails(
        Transform content,
        Action<Action<AuraToolsLoggingSettings>> commit,
        string status)
    {
        var settings = AuraToolsConfigService.Logging;
        var columns = ToolboxDetailUi.FormSheet(content, "Logging");
        var general = ToolboxDetailUi.FormGroup(columns, TextCatalog.Text("记录内容"), TextCatalog.Text("决定要保存哪些日志。"));
        var engine = ToolboxDetailUi.FormGroup(columns, TextCatalog.Text("游戏引擎"), TextCatalog.Text("按日志类型筛选引擎输出。"));
        var storage = ToolboxDetailUi.FormGroup(columns, TextCatalog.Text("写入与存储"), TextCatalog.Text("控制缓存和写入频率，或打开日志目录。"));
        AuraToolsUi.AddText(
            general,
            status,
            AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            status.StartsWith(TextCatalog.Text("保存失败"), StringComparison.Ordinal)
                ? AuraToolsUi.ErrorText
                : status.StartsWith(TextCatalog.Text("已保存"), StringComparison.Ordinal)
                    ? AuraToolsUi.SuccessText
                    : AuraToolsUi.MutedText,
            AuraToolsUi.TextMinHeight,
            1f);

        CreateToggleRow(
            general,
            "Enabled",
            TextCatalog.Text("写入妙妙工具文件日志"),
            settings.Enabled,
            value => commit(candidate => candidate.Enabled = value));
        CreateToggleRow(
            general,
            "PerformanceDiagnostics",
            TextCatalog.Text("性能诊断（重启后完整生效）"),
            settings.PerformanceDiagnostics,
            value => commit(candidate => candidate.PerformanceDiagnostics = value));

        var levelRow = CreateRow(general, "Level");
        var levelLabels = new[] { TextCatalog.Text("调试"), TextCatalog.Text("一般"), TextCatalog.Text("警告"), TextCatalog.Text("错误") };
        var levelValues = new[]
        {
            LoggingLevelNames.Debug,
            LoggingLevelNames.Info,
            LoggingLevelNames.Warning,
            LoggingLevelNames.Error
        };
        AddFieldLabel(levelRow.transform, TextCatalog.Text("最低记录等级"));
        AuraToolsUi.AddSelectButton(
            levelRow.transform,
            levelLabels,
            SelectedLevelIndex(settings.MinimumLevel),
            index =>
            {
                if (index >= 0 && index < levelValues.Length)
                {
                    commit(candidate => candidate.MinimumLevel = levelValues[index]);
                }
            },
            180f,
            AuraToolsUi.StandardButtonHeight);

        CreateToggleRow(
            engine,
            "MirrorUnity",
            TextCatalog.Text("同时记录游戏引擎日志"),
            settings.MirrorUnityLog,
            value => commit(candidate => candidate.MirrorUnityLog = value));

        var unityRow = CreateRow(engine, "UnityTypes");
        AddFieldLabel(unityRow.transform, TextCatalog.Text("游戏引擎日志类型"), 132f);
        foreach (var type in new[]
                 {
                     (Value: "Log", Label: TextCatalog.Text("一般")),
                     (Value: "Warning", Label: TextCatalog.Text("警告")),
                     (Value: "Error", Label: TextCatalog.Text("错误")),
                     (Value: "Exception", Label: TextCatalog.Text("异常")),
                     (Value: "Assert", Label: TextCatalog.Text("断言"))
                 })
        {
            CreateMembershipToggle(
                unityRow.transform,
                settings.UnityLogTypes,
                type.Value,
                type.Label,
                selected => commit(candidate =>
                    SetMembership(candidate.UnityLogTypes, type.Value, selected)));
        }
        if (settings.MirrorUnityLog && settings.UnityLogTypes.Count == 0)
        {
            AuraToolsUi.AddText(
                engine,
                TextCatalog.Text("尚未选择游戏引擎日志类型，因此当前不会写入引擎日志。"),
                AuraToolsUi.HintFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.WarningText,
                AuraToolsUi.TextMinHeight,
                1f);
        }

        CreateToggleRow(
            general,
            "MirrorCommands",
            TextCatalog.Text("同时记录控制台命令"),
            settings.MirrorCommandsLog,
            value => commit(candidate => candidate.MirrorCommandsLog = value));

        var stackRow = CreateRow(engine, "Stack");
        var stackLabels = new[] { TextCatalog.Text("不记录"), TextCatalog.Text("仅错误"), TextCatalog.Text("全部") };
        var stackValues = new[]
        {
            LoggingStackTraceModes.Off,
            LoggingStackTraceModes.ErrorsOnly,
            LoggingStackTraceModes.All
        };
        AddFieldLabel(stackRow.transform, TextCatalog.Text("堆栈信息"));
        AuraToolsUi.AddSelectButton(
            stackRow.transform,
            stackLabels,
            SelectedStackIndex(settings.StackTraceMode),
            index =>
            {
                if (index >= 0 && index < stackValues.Length)
                {
                    commit(candidate => candidate.StackTraceMode = stackValues[index]);
                }
            },
            180f,
            AuraToolsUi.StandardButtonHeight);

        var queueRow = CreateRow(storage, "Writer");
        AddFieldLabel(queueRow.transform, TextCatalog.Text("缓存记录数"));
        AuraToolsUi.AddInput(
            queueRow.transform,
            settings.MaxQueueLength.ToString(CultureInfo.InvariantCulture),
            value =>
            {
                if (int.TryParse(
                        value,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var parsed))
                {
                    commit(candidate => candidate.MaxQueueLength = parsed);
                }
            },
            110f,
            AuraToolsUi.StandardButtonHeight);
        AddFieldLabel(queueRow.transform, TextCatalog.Text("写入间隔（毫秒）"), 136f);
        AuraToolsUi.AddInput(
            queueRow.transform,
            settings.FlushIntervalMs.ToString(CultureInfo.InvariantCulture),
            value =>
            {
                if (int.TryParse(
                        value,
                        NumberStyles.Integer,
                        CultureInfo.InvariantCulture,
                        out var parsed))
                {
                    commit(candidate => candidate.FlushIntervalMs = parsed);
                }
            },
            110f,
            AuraToolsUi.StandardButtonHeight);

        var directoryRow = CreateRow(storage, "Directory");
        AuraToolsUi.AddText(
            directoryRow.transform,
            TextCatalog.Text("日志保存在妙妙工具的数据目录中"),
            AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.MutedText,
            AuraToolsUi.TextMinHeight,
            1f);
        AuraToolsUi.AddButton(
            directoryRow.transform,
            TextCatalog.Text("打开日志目录"),
            () => FileResourceUtil.OpenDirectory(
                AuraToolsConfigService.LogsDirectory),
            116f,
            AuraToolsUi.StandardButtonHeight);
    }

    private static void CreateToggleRow(
        Transform parent,
        string name,
        string label,
        bool value,
        Action<bool> changed)
    {
        ToolboxDetailUi.ToggleField(parent, label, value, changed);
    }

    private static void CreateMembershipToggle(
        Transform parent,
        IReadOnlyCollection<string> values,
        string value,
        string label,
        Action<bool> changed)
    {
        var enabled = values.Any(item => string.Equals(
            item,
            value,
            StringComparison.OrdinalIgnoreCase));
        var pair = AuraToolsUi.CreateSettingsRow(parent, "Type-" + value);
        AuraToolsUi.SetFixedSize(pair, 100, 48);
        AuraToolsUi.AddToggle(pair.transform, enabled, changed);
        AuraToolsUi.AddText(
            pair.transform,
            label,
            AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.Text,
            AuraToolsUi.TextMinHeight,
            0f,
            58f);
    }

    private static void SetMembership(
        List<string> values,
        string value,
        bool selected)
    {
        values.RemoveAll(item => string.Equals(
            item,
            value,
            StringComparison.OrdinalIgnoreCase));
        if (selected)
        {
            values.Add(value);
        }
    }

    private static void AddFieldLabel(
        Transform parent,
        string label,
        float width = 112f)
    {
        ToolboxDetailUi.SetFieldLabel(parent, label);
    }

    private static GameObject CreateRow(Transform parent, string name)
    {
        return ToolboxDetailUi.FormValueRow(parent, "Logging-" + name);
    }

    private static int SelectedLevelIndex(string level)
    {
        return LoggingLevelNames.Normalize(level) switch
        {
            LoggingLevelNames.Debug => 0,
            LoggingLevelNames.Warning => 2,
            LoggingLevelNames.Error => 3,
            _ => 1
        };
    }

    private static int SelectedStackIndex(string mode)
    {
        return LoggingStackTraceModes.Normalize(mode) switch
        {
            LoggingStackTraceModes.Off => 0,
            LoggingStackTraceModes.All => 2,
            _ => 1
        };
    }
}
