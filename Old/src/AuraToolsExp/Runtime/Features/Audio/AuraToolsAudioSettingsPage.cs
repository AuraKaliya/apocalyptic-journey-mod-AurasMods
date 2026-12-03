using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.IO;
using AuraShared.Core;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.Audio;

public static class AuraToolsAudioSettingsPage
{
    public static void ShowBattleBgm(Transform parent) => Show(parent, true);
    public static void ShowCardUse(Transform parent) => Show(parent, false);

    private static void Show(Transform parent, bool battleBgm)
    {
        var window = AuraToolsUi.CreateOverlay("AuraTools.AudioSettings." + (battleBgm ? "BattleBgm" : "CardUse"),
            parent, battleBgm ? TextCatalog.Text("战斗背景音乐设置") : TextCatalog.Text("出牌音效设置"));
        var content = AuraToolsUi.CreateScroll(window.transform, "AudioSettings");
        var settings = battleBgm ? AuraToolsConfigService.Audio.BattleBgm : AuraToolsConfigService.Audio.CardUse;
        var sheet = ToolboxDetailUi.FormSheet(content, "Audio");
        var scope = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("播放范围"));
        var mode = ToolboxDetailUi.Actions(ToolboxDetailUi.Field(scope, TextCatalog.Text("配置模式"), TextCatalog.Text("选择通用音频，或为不同角色分别配置。")), "AudioMode");
        Button? common = null, role = null;
        void SelectMode(string next)
        {
            settings.Mode = next;
            AuraToolsConfigService.SaveAudioFeature(battleBgm);
            RefreshMode();
        }
        void RefreshMode()
        {
            ToolboxDetailUi.Selected(common, settings.Mode != AudioModes.Advanced);
            ToolboxDetailUi.Selected(role, settings.Mode == AudioModes.Advanced);
        }
        common = AuraToolsUi.AddButton(mode, TextCatalog.Text("通用"), () => SelectMode(AudioModes.Common), 144, 40);
        role = AuraToolsUi.AddButton(mode, TextCatalog.Text("按角色"), () => SelectMode(AudioModes.Advanced), 144, 40);
        RefreshMode();
        AuraToolsUi.AddButton(ToolboxDetailUi.Field(scope, TextCatalog.Text("角色配置"), TextCatalog.Text("已有角色配置会继续保留。")),
            TextCatalog.Text("管理角色配置"), () => AuraToolsAudioRoleEditor.Show(window.transform, battleBgm), 144, 40);

        var group = ToolboxDetailUi.FormGroup(sheet, TextCatalog.Text("通用音频"));
        var file = ToolboxDetailUi.Field(group, TextCatalog.Text("音频文件"), TextCatalog.Text("选择文件后自动保存。留空恢复默认播放。路径可编辑或完整复制。"));
        string FileName()
        {
            if (string.IsNullOrWhiteSpace(settings.Common.RelativePath)) return TextCatalog.Text("使用默认音频");
            var name = Path.GetFileNameWithoutExtension(settings.Common.RelativePath);
            return string.Equals(name,"content",StringComparison.OrdinalIgnoreCase)
                ? Path.GetFileName(Path.GetDirectoryName(settings.Common.RelativePath)) : name;
        }
        var fileTitle = AuraToolsUi.AddText(file, FileName(),16,TextAnchor.MiddleLeft,AuraToolsUi.Text,32,1);
        InputField? input = null;
        Text? pathStatus = null;
        void RefreshPath()
        {
            if (window == null) return;
            fileTitle.text = FileName();
            if (input != null) input.SetTextWithoutNotify(settings.Common.RelativePath);
            if (pathStatus != null) pathStatus.text = DescribeAudioPathStatus(settings.Common.RelativePath);
        }
        input = AuraToolsUi.AddInput(file, settings.Common.RelativePath,
            value => ApplyCommonAudioPath(settings, battleBgm, value, RefreshPath), 480, 40);
        var actions = ToolboxDetailUi.Actions(file, "AudioFileActions");
        AuraToolsUi.AddButton(actions, TextCatalog.Text("选择音频"), () => OptionalFileDialog.PickAudioFileAsync(
            FileResourceUtil.CommonAudioDirectory(), result =>
            {
                if (window == null) return;
                if (result.Selected) ApplyCommonAudioPath(settings, battleBgm, result.Path, RefreshPath);
                else if (result.Status != OptionalFileDialogStatus.Cancelled)
                    AuraToolsLog.Warn("[AudioSettings] audio picker unavailable: " + result.Message);
            }), 104, 40);
        AuraToolsUi.AddButton(actions, TextCatalog.Text("打开目录"), () => FileResourceUtil.OpenDirectory(FileResourceUtil.CommonAudioDirectory()), 104, 40);
        pathStatus = AuraToolsUi.AddText(ToolboxDetailUi.Field(group, TextCatalog.Text("文件状态")),
            DescribeAudioPathStatus(settings.Common.RelativePath), 16, TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 40, 1);
        AuraToolsUi.AddText(ToolboxDetailUi.Field(group, TextCatalog.Text("播放优先级"), TextCatalog.Text("当前资源的优先级信息。")),
            settings.Common.Priority.ToString(), 16, TextAnchor.MiddleLeft, AuraToolsUi.Text, 40, 1);
    }

    private static void ApplyCommonAudioPath(
        AudioFeatureSettings settings,
        bool battleBgm,
        string path,
        Action refreshed)
    {
        var trimmed = path?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            settings.Common.RelativePath = "";
            AuraToolsConfigService.SaveAudioFeature(battleBgm);
            refreshed();
            return;
        }

        var baseName = battleBgm ? "battle_bgm" : "card_use";
        var imported = FileResourceUtil.ImportAudioPath(
            trimmed,
            FileResourceUtil.CommonAudioDirectory(),
            baseName,
            out var message);
        if (string.IsNullOrWhiteSpace(imported))
        {
            AuraToolsLog.Warn(
                "[AudioSettings] common audio import rejected; current configuration preserved: "
                + message);
            refreshed();
            return;
        }

        settings.Common.RelativePath = imported;
        FileResourceUtil.RegisterManualDirectory(
            AuraSharedSystems.Audio,
            "LocalAudio",
            "Global",
            "all",
            AuraToolsIds.ModId,
            "user-imports",
            FileResourceUtil.CommonAudioDirectory(),
            out _);
        AuraToolsConfigService.SaveAudioFeature(battleBgm);
        refreshed();
    }

    private static string DescribeAudioPathStatus(string relativeOrAbsolute)
    {
        if (string.IsNullOrWhiteSpace(relativeOrAbsolute))
        {
            return TextCatalog.Text("未设置音频");
        }

        return File.Exists(
            AuraToolsConfiguredResourceResolver.ResolveAudioPath(relativeOrAbsolute))
            ? TextCatalog.Text("文件存在")
            : TextCatalog.Text("文件缺失");
    }

}
