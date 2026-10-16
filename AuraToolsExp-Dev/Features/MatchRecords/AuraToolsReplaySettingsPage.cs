using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System.Globalization;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.MatchRecords;

public static class AuraToolsReplaySettingsPage
{
    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.ReplaySettings", parent, TextCatalog.Text("战斗回放设置"));
        var content = AuraToolsUi.CreateScroll(window.transform, "ReplaySettings");
        var replay = AuraToolsConfigService.MatchExperience.MatchRecords.Replay;
        var sheet = ToolboxDetailUi.FormSheet(content, "Replay");
        var recording = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("录制与资料库"),
            TextCatalog.Text("回放按确认后的决策与结果播放，视频沿用同一节奏；旧记录保留原始节奏。"));
        var limit = ToolboxDetailUi.Field(recording, TextCatalog.Text("自动保存上限"), TextCatalog.Text("最多保留的自动回放数量。收藏不计入此上限。"));
        AuraToolsUi.AddInput(limit, replay.AutoRecordLimit.ToString(CultureInfo.InvariantCulture), value =>
        {
            if (!int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)) return;
            replay.AutoRecordLimit = parsed;
            replay.Normalize();
            AuraToolsConfigService.SaveBattleReplay();
        }, 120);
        var library = ToolboxDetailUi.Field(recording, TextCatalog.Text("对局资料库"), TextCatalog.Text("查看、收藏和管理已录制的对局。"));
        var libraryRow = ToolboxDetailUi.Actions(library, "ReplayLibrary");
        AuraToolsUi.AddText(libraryRow, TextCatalog.Text("自动记录 {0} · 收藏 {1}", AuraToolsMatchRecordsRuntime.AutoRecordCount, AuraToolsMatchRecordsRuntime.FavoriteRecordCount),
            16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 40, 1);
        AuraToolsUi.AddButton(libraryRow, TextCatalog.Text("打开对局资料库"), () => AuraToolsMatchRecordsRuntime.OpenLibrary(window.transform), 144);
        var video = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("视频导出"));
        var quality = ToolboxDetailUi.Field(video, TextCatalog.Text("导出画质"), TextCatalog.Text("统一 MP4 格式 · 30 FPS"));
        AuraToolsUi.AddSelectButton(quality, new[] { TextCatalog.Text("720p · 标准"), TextCatalog.Text("1080p · 高清") }, replay.Video.Quality == "1080p" ? 1 : 0, selected =>
        {
            replay.Video.Quality = selected == 1 ? "1080p" : "720p";
            AuraToolsConfigService.SaveBattleReplay();
        }, 240, 40);
        ToolboxDetailUi.ToggleField(video, TextCatalog.Text("战斗界面"), replay.Video.IncludeUi, value =>
        {
            replay.Video.IncludeUi = value;
            AuraToolsConfigService.SaveBattleReplay();
        }, TextCatalog.Text("保留生命、能量和回合等战斗信息。"), TextCatalog.Text("包含战斗 HUD"));
        ToolboxDetailUi.ToggleField(video, TextCatalog.Text("声音"), replay.Video.IncludeAudio, value =>
        {
            replay.Video.IncludeAudio = value;
            AuraToolsConfigService.SaveBattleReplay();
        }, TextCatalog.Text("在视频中保留本次回放的声音。"), TextCatalog.Text("包含音频"));
        ToolboxDetailUi.Paragraph(content, TextCatalog.Text("较早版本的记录可查看摘要、分析和已有视频；完整回放需要当前版本录制的记录。"));
    }
}
