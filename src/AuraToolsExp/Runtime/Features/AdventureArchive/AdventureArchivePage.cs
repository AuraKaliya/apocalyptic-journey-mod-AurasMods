using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.MatchRecords;
using AuraToolsExp.Dll.Features.MatchRecords.Analysis;
using AuraToolsExp.Dll.Features.MatchRecords.Model;
using AuraToolsExp.Dll.Features.MatchRecords.Playback;
using AuraToolsExp.Dll.Features.MatchRecords.Storage;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.AdventureArchive;

internal static class AdventureArchivePage
{
    private static Transform? content;
    private static Transform? overlayRoot;
    private static Text? status;
    private static InputField? maximumInput;

    internal static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.AdventureArchive", parent, TextCatalog.Text("冒险历程"), Refresh);
        overlayRoot = window.transform;
        var toolbar = Row(window.transform, "Toolbar", AuraToolsUi.ToolbarHeight, section: true);
        AuraToolsUi.AddText(toolbar.transform, TextCatalog.Text("保留记录"), AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 0f, 76f);
        maximumInput = AuraToolsUi.AddInput(toolbar.transform,
            AuraToolsConfigService.AdventureArchive.MaximumAdventures.ToString(CultureInfo.InvariantCulture),
            _ => { }, 72f, AuraToolsUi.StandardButtonHeight);
        AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("应用"), ApplyMaximum, 64f, AuraToolsUi.CompactButtonHeight);
        status = AuraToolsUi.AddText(toolbar.transform, "", AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, AuraToolsUi.TextMinHeight, 1f);
        ToolboxIconButtonV2.Create(toolbar.transform, "action.refresh", TextCatalog.Text("刷新冒险历程"), Refresh, 40f, TextCatalog.Text("刷"));
        ToolboxIconButtonV2.Create(toolbar.transform, "action.folder", TextCatalog.Text("打开冒险数据目录"), OpenDirectory, 40f, TextCatalog.Text("夹"));
        content = AuraToolsUi.CreateScroll(window.transform, "AdventureArchiveList");
        Refresh();
    }

    private static void Refresh()
    {
        if (content == null) return;
        AuraToolsUi.ClearChildren(content);
        try
        {
            var rows = AdventureArchiveStorage.Database.List(AuraToolsConfigService.AdventureArchive.MaximumAdventures);
            AdventureArchiveRuntime.RefreshCount();
            foreach (var record in rows)
            {
                var captured = record.AdventureId;
                var row = ToolboxDetailUi.DataRow(content,"Adventure-"+captured,new float[]{-1,80,80},84);
                var title = RoleLabel(record) + " · " + ModeLabel(record) + " · " + StatusLabel(record);
                var detail = TextCatalog.Text("{0} · {1} · {2} · 战斗 {3}", FormatDate(record.StartedUtc), DurationLabel(record), StageLabel(record.LatestStage), record.BattleCount);
                if (record.DataCompleteness == AdventureArchiveSchema.SummaryOnly)
                {
                    detail += TextCatalog.Text(" · 旧版简要记录");
                }
                else if (record.DataCompleteness == AdventureArchiveSchema.Partial)
                {
                    detail += TextCatalog.Text(" · 旧版续接记录");
                }
                ToolboxDetailUi.Identity(row.transform, title, detail,
                    record.Status == "in-progress" ? AuraToolsUi.SuccessText : AuraToolsUi.Text);
                AuraToolsUi.AddButton(row.transform, TextCatalog.Text("查看"), () => ShowDetails(captured), 64f, AuraToolsUi.CompactButtonHeight);
                AuraToolsUi.AddDestructiveButton(row.transform, TextCatalog.Text("删除"), () => Delete(captured), 64f, AuraToolsUi.CompactButtonHeight);
            }
            if (rows.Count == 0)
            {
                ToolboxDetailUi.Empty(content, TextCatalog.Text("还没有冒险历程"), TextCatalog.Text("完成一次冒险后，这里会显示完整历程。"));
            }
            SetStatus(TextCatalog.Text("共 {0} 轮冒险", rows.Count));
        }
        catch (Exception ex)
        {
            SetStatus(TextCatalog.Text("读取失败：{0}", ex.Message));
        }
    }

    private static void ShowDetails(string adventureId)
    {
        if (overlayRoot == null) return;
        var details = AdventureArchiveStorage.Database.Load(adventureId);
        if (details == null)
        {
            SetStatus(TextCatalog.Text("记录已不存在。"));
            return;
        }

        var record = details.Record;
        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.AdventureArchive.Details",
            overlayRoot,
            TextCatalog.Text("冒险历程 · {0}", FormatDate(record.StartedUtc)),
            maxWidth: 1120f);
        var list = AuraToolsUi.CreateScroll(window.transform, "AdventureTimeline");
        if (record.AssociationState == "Pending")
            AddEmptyRow(list, TextCatalog.Text("这份记录尚未取得权威冒险身份，暂未关联战斗回放。"), 54f);
        else if (record.AssociationState == "Legacy" && record.BattleCount == 0)
            AddEmptyRow(list, TextCatalog.Text("旧记录没有可证明的回放关联；原始时间线仍完整保留。"), 54f);

        var summary = Row(list, "Summary", 96f, section: true);
        AuraToolsUi.AddText(summary.transform,
            TextCatalog.Text("{0} · {1} · {2}\n{3} · {4} · {5} · 战斗 {6}", RoleLabel(record), ModeLabel(record), StatusLabel(record), FormatDate(record.StartedUtc), DurationLabel(record), StageLabel(record.LatestStage), record.BattleCount),
            AuraToolsUi.BodyFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Text, 80f, 1f);
        if (record.DataCompleteness == AdventureArchiveSchema.SummaryOnly)
        {
            AuraToolsUi.AddText(summary.transform, TextCatalog.Text("旧版简要记录"), AuraToolsUi.HintFontSize,
                TextAnchor.MiddleCenter, AuraToolsUi.WarningText, 48f, 0f, 120f);
        }
        else if (record.DataCompleteness == AdventureArchiveSchema.Partial)
        {
            AuraToolsUi.AddText(summary.transform, TextCatalog.Text("旧版续接记录"), AuraToolsUi.HintFontSize,
                TextAnchor.MiddleCenter, AuraToolsUi.WarningText, 48f, 0f, 120f);
        }

        var tabs=ToolboxDetailUi.Actions(list,"AdventureDetailTabs");
        var timeline=ToolboxDetailUi.Section(list,TextCatalog.Text("时间线"));
        var current=ToolboxDetailUi.Section(list,TextCatalog.Text("当前状态"));
        var battles=ToolboxDetailUi.Section(list,TextCatalog.Text("关联战斗"));
        var pages=new[]{timeline,current,battles};
        var buttons=new List<Button>();
        void SelectPage(int selected)
        {
            for(int i=0;i<pages.Length;i++){pages[i].gameObject.SetActive(i==selected);ToolboxDetailUi.Selected(buttons[i],i==selected);}
        }
        foreach(var item in new[]{(0,TextCatalog.Text("时间线")),(1,TextCatalog.Text("当前状态")),(2,TextCatalog.Text("关联战斗"))})
        {int index=item.Item1;buttons.Add(AuraToolsUi.AddButton(tabs,item.Item2,()=>SelectPage(index),112,40));}
        SelectPage(0);
        foreach (var item in details.Events.OrderBy(item => item.Sequence))
        {
            var hasDetail = !string.IsNullOrWhiteSpace(item.Detail);
            var row = ToolboxDetailUi.DataRow(timeline,"Event-"+item.Sequence,new float[]{-1,104},hasDetail?70:52);
            ToolboxDetailUi.Identity(row.transform, item.Title,
                FormatTime(item.OccurredUtc) + (hasDetail ? " · " + item.Detail : ""));
            AuraToolsUi.AddText(row.transform, AuraToolsPlayerDisplay.TimelineKind(item.Kind),
                AuraToolsUi.HintFontSize, TextAnchor.MiddleRight, AuraToolsUi.MutedText,
                hasDetail ? 58f : 40f, 0f, 100f);
        }
        if (details.Events.Count == 0)
        {
            AddEmptyRow(timeline, TextCatalog.Text("这轮冒险没有可读取的时间线。"), 54f);
        }

        var latest = details.Snapshots.LastOrDefault();
        if (latest == null)
        {
            AddEmptyRow(current, TextCatalog.Text("这条旧记录没有可读取的状态快照。"), 54f);
        }
        else
        {
            AddStateRow(current, latest);
            AddContentGroup(current, TextCatalog.Text("卡牌"), AdventureArchiveProjection.ReadEntries(latest.CardsJson, TextCatalog.Text("牌组")),
                entry => string.IsNullOrWhiteSpace(entry.DisplayName) ? AuraToolsPlayerDisplay.CardName(entry.Id) : entry.DisplayName);
            AddContentGroup(current, TextCatalog.Text("遗物"), AdventureArchiveProjection.ReadEntries(latest.RelicsJson, TextCatalog.Text("遗物")),
                entry => string.IsNullOrWhiteSpace(entry.DisplayName) ? AuraToolsPlayerDisplay.RelicName(entry.Id) : entry.DisplayName);
            AddContentGroup(current, TextCatalog.Text("祝福"), AdventureArchiveProjection.ReadEntries(latest.BlessingsJson, TextCatalog.Text("祝福")),
                entry => string.IsNullOrWhiteSpace(entry.DisplayName) ? AuraToolsPlayerDisplay.BlessingName(entry.Id) : entry.DisplayName);
        }

        AddBattleRows(battles, window.transform, details.BattleRecordIds);
    }

    private static void AddStateRow(Transform parent, AdventureArchiveSnapshot snapshot)
    {
        var state = ParseObject(snapshot.StateJson);
        var money = state.Value<int?>("money") ?? 0;
        var sanity = state.Value<int?>("sanity") ?? 0;
        var maximumSanity = state.Value<int?>("maximumSanity") ?? 0;
        var level = state.Value<int?>("level") ?? 0;
        var node = state.Value<string>("nodeName") ?? "";
        var row = Row(parent, "CurrentState", 54f);
        AuraToolsUi.AddText(row.transform,
            TextCatalog.Text("{0}{1}金币 {2} · 理智 {3}/{4}", (level > 0 ? TextCatalog.Text("第 {0} 层 · ", level) : ""), (node.Length > 0 ? node + " · " : ""), money, sanity, maximumSanity),
            AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.SuccessText, 42f, 1f);
    }

    private static void AddContentGroup(
        Transform parent,
        string title,
        IReadOnlyList<AdventureArchiveContentEntry> entries,
        Func<AdventureArchiveContentEntry, string> displayName)
    {
        var count = entries.Sum(entry => entry.Count);
        var header = Row(parent, "Content-" + title, 46f, section: true);
        AuraToolsUi.AddText(header.transform, title + " · " + count,
            AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Accent, 36f, 1f);
        if (entries.Count == 0)
        {
            AuraToolsUi.AddText(header.transform, TextCatalog.Text("暂无"), AuraToolsUi.HintFontSize,
                TextAnchor.MiddleRight, AuraToolsUi.MutedText, 36f, 0f, 80f);
            return;
        }
        foreach (var entry in entries)
        {
            var row = ToolboxDetailUi.DataRow(parent,"ContentItem-"+title+"-"+entry.Id+"-"+entry.Zone,new float[]{-1,112},44);
            AuraToolsUi.AddText(row.transform,
                displayName(entry) + (entry.Count > 1 ? " ×" + entry.Count : ""),
                AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Text, 34f, 1f);
            AuraToolsUi.AddText(row.transform, entry.Zone,
                AuraToolsUi.HintFontSize, TextAnchor.MiddleRight, AuraToolsUi.MutedText, 34f, 0f, 110f);
        }
    }

    private static void AddBattleRows(Transform parent, Transform window, IReadOnlyList<string> recordIds)
    {
        if (recordIds.Count == 0)
        {
            AddEmptyRow(parent, TextCatalog.Text("这轮冒险尚未关联可读取的战斗记录。"), 54f);
            return;
        }
        foreach (var recordId in recordIds)
        {
            var record = MatchRecordStorage.Database.Get(recordId);
            if (record == null) continue;
            var row = ToolboxDetailUi.DataRow(parent,"Battle-"+recordId,new float[]{-1,80,80},64);
            AuraToolsUi.AddText(row.transform,
                TextCatalog.Text("{0} · {1}\n{2} 回合 · {3}", AuraToolsPlayerDisplay.LevelName(record.LevelId), AuraToolsPlayerDisplay.BattleResult(record.Result), record.TurnCount, FormatTime(record.StartedUtc)),
                AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.Text, 52f, 1f);
            AuraToolsUi.AddButton(row.transform, TextCatalog.Text("分析"), () => MatchAnalysisPresenter.Show(window, record),
                64f, AuraToolsUi.CompactButtonHeight);
            var replay = AuraToolsUi.AddButton(row.transform, TextCatalog.Text("回放"), () =>
            {
                MatchReplayLaunchCoordinator.Start(
                    record.RecordId,
                    0,
                    MatchRecordLibraryPresenter.CaptureReturnState(record.RecordId),
                    result => SetStatus(TextCatalog.Text("无法播放：{0}", result)));
            }, 64f, AuraToolsUi.CompactButtonHeight);
            AuraToolsUi.SetButtonAvailable(
                replay,
                record.ReplayProtocol == MatchReplayProtocol.Version
                && string.Equals(record.ReplayState, MatchReplayStates.Ready, StringComparison.Ordinal),
                TextCatalog.Text("该战斗只保留了摘要，没有完整回放"));
        }
        var open = Row(parent, "OpenBattleLibrary", 48f);
        AuraToolsUi.AddText(open.transform, TextCatalog.Text("需要管理、导出或删除战斗记录时，可打开对局资料库。"),
            AuraToolsUi.HintFontSize, TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 36f, 1f);
        AuraToolsUi.AddButton(open.transform, TextCatalog.Text("打开资料库"), () => AuraToolsMatchRecordsRuntime.OpenLibrary(window),
            104f, AuraToolsUi.CompactButtonHeight);
    }

    private static void AddEmptyRow(Transform parent, string message, float height)
    {
        var row = Row(parent, "Empty", height);
        AuraToolsUi.AddText(row.transform, message, AuraToolsUi.HintFontSize,
            TextAnchor.MiddleLeft, AuraToolsUi.MutedText, height - 12f, 1f);
    }

    private static void ApplyMaximum()
    {
        if (!int.TryParse(maximumInput?.text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var maximum))
        {
            SetStatus(TextCatalog.Text("请输入 10 到 2000 的整数。"));
            return;
        }
        maximum = Math.Max(10, Math.Min(2000, maximum));
        AuraToolsConfigService.AdventureArchive.MaximumAdventures = maximum;
        AuraToolsConfigService.SaveAdventureArchive();
        AdventureArchiveStorage.Database.Prune(maximum);
        AdventureArchiveRuntime.RefreshCount();
        if (maximumInput != null) maximumInput.text = maximum.ToString(CultureInfo.InvariantCulture);
        Refresh();
    }

    private static void Delete(string adventureId)
    {
        try
        {
            AdventureArchiveStorage.Database.Delete(adventureId);
            AdventureArchiveRuntime.RefreshCount();
            SetStatus(TextCatalog.Text("冒险历程已删除；关联战斗记录保持不变。"));
            Refresh();
        }
        catch (Exception ex) { SetStatus(TextCatalog.Text("删除失败：{0}", ex.Message)); }
    }

    private static void OpenDirectory()
    {
        var directory = Path.GetDirectoryName(AdventureArchiveStorage.Database.DatabasePath) ?? ".";
        FileResourceUtil.OpenDirectory(directory);
    }

    private static string RoleLabel(AdventureArchiveRecord record)
    {
        return string.IsNullOrWhiteSpace(record.RoleName)
            ? AuraToolsPlayerDisplay.RoleName(record.RoleId)
            : record.RoleName;
    }

    private static string ModeLabel(AdventureArchiveRecord record)
    {
        return string.IsNullOrWhiteSpace(record.ModeName)
            ? AuraToolsPlayerDisplay.ModeName(record.ModeId)
            : record.ModeName;
    }

    private static string StatusLabel(AdventureArchiveRecord record)
    {
        return AdventureArchiveDisplay.Status(record);
    }

    private static string StageLabel(string value)
    {
        return AuraToolsPlayerDisplay.AdventureStage(value);
    }

    private static string DurationLabel(AdventureArchiveRecord record)
    {
        return AdventureArchiveDisplay.Duration(record, AdventureArchiveRuntime.LiveElapsedMilliseconds(record.AdventureId));
    }

    private static string FormatDate(string value)
    {
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
            ? date.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
            : value;
    }

    private static string FormatTime(string value)
    {
        return DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date)
            ? date.ToLocalTime().ToString("HH:mm:ss")
            : "";
    }

    private static JObject ParseObject(string value)
    {
        try { return JObject.Parse(string.IsNullOrWhiteSpace(value) ? "{}" : value); }
        catch { return new JObject(); }
    }

    private static GameObject Row(Transform parent, string name, float height, bool section = false)
    {
        var row = AuraToolsUi.CreateLayout(name, parent);
        AuraToolsUi.SetFixedHeight(row, height);
        if (section) AuraToolsUi.AddSectionImage(row);
        else AuraToolsUi.AddListRowImage(row, AuraToolsUi.Row);
        var layout = row.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        layout.padding = new RectOffset(10, 10, 4, 4);
        layout.spacing = 8f;
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        layout.childAlignment = TextAnchor.MiddleLeft;
        return row;
    }

    private static void SetStatus(string message)
    {
        if (status != null) status.text = message ?? "";
    }
}
