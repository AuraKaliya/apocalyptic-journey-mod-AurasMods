using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.IO;
using System.Linq;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using AuraUi.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.Audio;

public static class AuraToolsAudioRoleEditor
{
    private static Transform? roleContent;
    private static bool editingBattleBgm;
    private static Text? hintText;

    public static void Show(Transform parent, bool battleBgm)
    {
        editingBattleBgm = battleBgm;
        var title = battleBgm ? TextCatalog.Text("高级战斗BGM：角色配置") : TextCatalog.Text("高级出牌音效：角色配置");
        var window = AuraToolsUi.CreateOverlay("AuraTools.AudioRoleEditor", parent, title, Save);

        var toolbar = AuraToolsUi.CreateLayout("Toolbar", window.transform);
        AuraToolsUi.SetFixedHeight(toolbar, AuraToolsUi.ToolbarHeight);
        var toolbarLayout = toolbar.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        toolbarLayout.spacing = 10f;
        toolbarLayout.childControlWidth = true;
        toolbarLayout.childControlHeight = true;
        toolbarLayout.childForceExpandHeight = false;
        hintText = AuraToolsUi.AddText(toolbar.transform, TextCatalog.Text("为每个角色选择本地播放音频。"), 14, TextAnchor.MiddleLeft, AuraToolsUi.MutedText, 34f, 1f);
        AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("扫描角色"), () =>
        {
            EnsureRoleEntries(true);
            RefreshRows();
        }, 92f);
        AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("保存"), Save, 78f);

        roleContent = AuraToolsUi.CreateScroll(window.transform, "AudioRoles");
        EnsureRoleEntries(false);
        RefreshRows();
    }

    private static AudioFeatureSettings Feature => editingBattleBgm
        ? AuraToolsConfigService.Audio.BattleBgm
        : AuraToolsConfigService.Audio.CardUse;

    private static void EnsureRoleEntries(bool forceScan)
    {
        foreach (var role in RoleCatalog.GetRoles(forceScan))
        {
            if (!Feature.Roles.TryGetValue(role.Id, out var settings) || settings == null)
            {
                Feature.Roles[role.Id] = new AudioRoleSettings
                {
                    Enabled = false,
                    RoleId = role.Id,
                    DisplayName = role.DisplayName,
                    Priority = editingBattleBgm ? 100 : 100,
                    HardClaim = false
                };
            }
            else if (string.IsNullOrWhiteSpace(settings.DisplayName))
            {
                settings.DisplayName = role.DisplayName;
            }
        }
    }

    private static void RefreshRows()
    {
        if (roleContent == null)
        {
            return;
        }

        var viewState = AuraUiViewState.CaptureForContent(roleContent);
        AuraToolsUi.ClearChildren(roleContent);
        var columns = ToolboxDetailUi.FormSheet(roleContent, "RoleAudio");
        foreach (var pair in Feature.Roles.OrderBy(pair => pair.Value.DisplayName).ThenBy(pair => pair.Key))
        {
            CreateRoleBlock(columns, pair.Key, pair.Value);
        }
        AuraUiViewState.RestoreAfterLayout(
            roleContent,
            viewState,
            "AuraTools.Audio.Roles");
    }

    private static void CreateRoleBlock(Transform parent, string key, AudioRoleSettings settings)
    {
        var block=ToolboxDetailUi.FormGroup(parent,RoleDisplayName(settings));
        ToolboxDetailUi.ToggleField(block,TextCatalog.Text("角色音频"),settings.Enabled,value=>settings.Enabled=value);
        AuraToolsUi.AddInput(ToolboxDetailUi.Field(block,TextCatalog.Text("优先级")),settings.Priority.ToString(),value=>
        {if(int.TryParse(value,out var priority))settings.Priority=priority;},120,40);
        var file=ToolboxDetailUi.Field(block,TextCatalog.Text("音频文件"),TextCatalog.Text("留空时沿用默认配置。"));
        AuraToolsUi.AddInput(file,settings.RelativePath,value=>ApplyRoleAudioPath(settings,value,false),480,40);
        var actions=ToolboxDetailUi.Actions(file,"RoleAudioActions");
        AuraToolsUi.AddButton(actions,TextCatalog.Text("选择音频"),()=>PickRoleAudio(settings),104,40);
        AuraToolsUi.AddButton(actions,TextCatalog.Text("打开目录"),()=>FileResourceUtil.OpenDirectory(FileResourceUtil.RoleAudioDirectory(settings.RoleId)),104,40);
    }

    private static void PickRoleAudio(AudioRoleSettings settings)
    {
        var directory = FileResourceUtil.RoleAudioDirectory(settings.RoleId);
        SetHint(TextCatalog.Text("正在打开音频选择器..."));
        OptionalFileDialog.PickAudioFileAsync(directory, result =>
        {
            if (result.Selected)
            {
                ApplyRoleAudioPath(settings, result.Path, true);
                return;
            }

            if (result.Status == OptionalFileDialogStatus.Cancelled)
            {
                SetHint(TextCatalog.Text("已取消选择音频。"));
                return;
            }

            AuraToolsLog.Warn("[AudioRoleEditor] audio picker unavailable: " + result.Message);
            SetHint(TextCatalog.Text("无法打开系统文件选择器；请使用路径输入框修改，或先把音频放进角色目录。"));
        });
    }

    private static void ApplyRoleAudioPath(AudioRoleSettings settings, string path, bool refresh)
    {
        var trimmed = path?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            settings.RelativePath = "";
            SetHint(TextCatalog.Text("已清空音频路径。"));
            if (refresh)
            {
                RefreshRows();
            }

            return;
        }

        var baseName = editingBattleBgm ? "battle_bgm" : "card_use";
        var imported = FileResourceUtil.ImportAudioPath(trimmed, FileResourceUtil.RoleAudioDirectory(settings.RoleId), baseName, out var message);
        if (string.IsNullOrWhiteSpace(imported))
        {
            AuraToolsLog.Warn("[AudioRoleEditor] audio import rejected; current configuration preserved: " + message);
            SetHint(TextCatalog.Text("导入失败，当前配置未更改：{0}", message));
        }
        else
        {
            var role = RoleCatalog.GetRoles().FirstOrDefault(candidate =>
                string.Equals(candidate.Id, RoleCatalog.NormalizeRoleId(settings.RoleId), StringComparison.OrdinalIgnoreCase));
            FileResourceUtil.RegisterManualDirectory(
                AuraShared.Core.AuraSharedSystems.Audio,
                "LocalAudio",
                "Role",
                settings.RoleId,
                role?.OwnerModId ?? AuraToolsIds.ModId,
                "user-imports",
                FileResourceUtil.RoleAudioDirectory(settings.RoleId),
                out _);
            settings.RelativePath = imported;
            settings.Enabled = true;
            SetHint(message + " " + settings.RelativePath);
        }

        if (refresh)
        {
            RefreshRows();
        }
    }

    private static string RoleDisplayName(AudioRoleSettings settings)
    {
        var displayName = string.IsNullOrWhiteSpace(settings.DisplayName)
            ? AuraToolsPlayerDisplay.RoleName(settings.RoleId)
            : settings.DisplayName.Trim();
        return string.IsNullOrWhiteSpace(displayName)
            ? AuraToolsPlayerDisplay.RoleName(settings.RoleId)
            : displayName;
    }

    private static void Save()
    {
        Feature.Normalize(editingBattleBgm ? "Audio/Common/battle_bgm.mp3" : "Audio/Common/card_use.mp3", -1000, false);
        AuraToolsConfigService.SaveAudioFeature(editingBattleBgm);
        SetHint(TextCatalog.Text("已保存角色音频配置。"));
    }

    private static void SetHint(string message)
    {
        if (hintText != null)
        {
            hintText.text = message;
        }
    }
}
