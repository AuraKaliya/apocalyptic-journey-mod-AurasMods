using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using AuraCg.Shared;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using AuraUi.Shared;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.SkillCg;

public static class AuraToolsSkillCgManager
{
    private static Transform? content;
    private static Text? hintText;

    public static void Show(Transform parent)
    {
        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.SkillCgManager",
            parent,
            TextCatalog.Text("卡牌使用CG"),
            RefreshRows);
        var toolbar = AuraToolsUi.CreateLayout("Toolbar", window.transform);
        AuraToolsUi.SetFixedHeight(toolbar, AuraToolsUi.ToolbarHeight);
        var toolbarLayout = toolbar.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        toolbarLayout.spacing = 10f;
        toolbarLayout.childControlWidth = true;
        toolbarLayout.childControlHeight = true;
        toolbarLayout.childForceExpandWidth = false;
        toolbarLayout.childForceExpandHeight = false;
        hintText = AuraToolsUi.AddText(
            toolbar.transform,
            TextCatalog.Text("已注册的卡牌使用CG：可预览、启用或关闭，不修改内容 Mod 配置。"),
            14,
            TextAnchor.MiddleLeft,
            AuraToolsUi.MutedText,
            34f,
            1f);
        AuraToolsUi.AddButton(toolbar.transform, TextCatalog.Text("刷新"), RefreshRows, 82f);

        content = AuraToolsUi.CreateScroll(window.transform, "SkillCgRegisteredEntries");
        RefreshRows();
    }

    private static void RefreshRows()
    {
        if (content == null)
        {
            return;
        }

        var viewState = AuraUiViewState.CaptureForContent(content);
        AuraToolsUi.ClearChildren(content);
        var entries = SkillCgArbiterRuntime.GetRegisteredCardUseCgEntries().ToList();
        SetHint(TextCatalog.Text("共 {0} 个已注册卡牌使用CG。", entries.Count));
        if (entries.Count == 0)
        {
            AuraToolsUi.AddText(
                content,
                TextCatalog.Text("尚未检测到已注册的卡牌使用CG。"),
                AuraToolsUi.BodyFontSize,
                TextAnchor.MiddleLeft,
                AuraToolsUi.MutedText,
                AuraToolsUi.TextMinHeight,
                1f);
            return;
        }

        foreach (var group in entries.GroupBy(entry => entry.OwnerModId).OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase))
        {
            CreateOwnerHeader(group.Key, group.Count());
            foreach (var entry in group.OrderBy(entry => DisplayName(entry), StringComparer.OrdinalIgnoreCase))
            {
                CreateEntryRow(entry);
            }
        }
        AuraUiViewState.RestoreAfterLayout(
            content,
            viewState,
            "AuraTools.CardUseCg.Rows");
    }

    private static void CreateOwnerHeader(string ownerModId, int count)
    {
        var header = AuraToolsUi.CreateLayout("Owner-" + ownerModId, content!);
        AuraToolsUi.SetFixedHeight(header, AuraToolsUi.SectionHeight);
        AuraToolsUi.AddImage(header, AuraToolsUi.Header);
        var layout = header.AddComponent<AuraTools.DetailUi.ToolboxFlowLayout>();
        layout.padding = new RectOffset(12, 12, 3, 3);
        layout.childControlWidth = true;
        layout.childControlHeight = true;
        layout.childForceExpandWidth = false;
        layout.childForceExpandHeight = false;
        AuraToolsUi.AddText(
            header.transform,
            AuraToolsPlayerDisplay.OwnerName(ownerModId) + "  (" + count + ")",
            AuraToolsUi.SectionFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.Accent,
            AuraToolsUi.TextMinHeight,
            1f);
    }

    private static void CreateEntryRow(SkillCgRegisteredEntryView entry)
    {
        var row = AuraToolsUi.CreateLayout("SkillCg-" + entry.QualifiedCgId, content!);
        AuraUiStableId.Assign(row, "card-use-cg." + entry.QualifiedCgId);
        AuraToolsUi.SetFixedHeight(row, 54f);
        AuraToolsUi.AddListRowImage(row, entry.Enabled ? AuraToolsUi.ActiveRow : AuraToolsUi.Row);
        var layout = row.AddComponent<AuraTools.DetailUi.ToolboxDataRowLayout>();
        layout.Columns = new float[]{32,-1,80,80,80};
        layout.padding = new RectOffset(12,12,8,8);

        var toggle = AuraToolsUi.AddToggle(row.transform, entry.Enabled, enabled =>
        {
            AuraToolsConfigService.SkillCg.CardUseCg.RegisteredEntries[entry.QualifiedCgId] = enabled;
            AuraCgActivationRuntime.SetLocalOverride(
                AuraToolsIds.ModId,
                entry.OwnerModId,
                entry.CgId,
                enabled);
            AuraToolsConfigService.SaveCardUseCg();
            SetHint((enabled ? TextCatalog.Text("已启用：") : TextCatalog.Text("已关闭：")) + DisplayName(entry));
            RefreshRows();
        });
        AuraUiStableId.Assign(
            toggle.gameObject,
            "card-use-cg." + entry.QualifiedCgId + ".toggle");

        var text = AuraToolsUi.AddText(
            row.transform,
            DisplayName(entry),
            AuraToolsUi.BodyFontSize,
            TextAnchor.MiddleLeft,
            AuraToolsUi.Text,
            AuraToolsUi.TextMinHeight,
            1f);

        AuraToolsUi.AddButton(row.transform, TextCatalog.Text("预览"), () => PreviewEntry(entry), 68f, 34f);
        AuraToolsUi.AddButton(row.transform, TextCatalog.Text("配置"), () => OpenEntrySettings(entry), 68f, 34f);
        AuraToolsUi.AddButton(row.transform, TextCatalog.Text("目录"), () => OpenEntryDirectory(entry), 68f, 34f);
    }

    private static void PreviewEntry(SkillCgRegisteredEntryView entry)
    {
        var played = AuraToolsSkillCgRuntime.PreviewRegisteredCardUseCg(entry.OwnerModId, entry.CgId);
        SetHint((played ? TextCatalog.Text("已预览：") : TextCatalog.Text("预览失败：")) + DisplayName(entry));
    }

    private static void OpenEntrySettings(SkillCgRegisteredEntryView entry)
    {
        var overrides = AuraToolsConfigService.SkillCg.CardUseCg.PresentationOverrides;
        if (!overrides.TryGetValue(entry.QualifiedCgId, out var settings) || settings == null)
        {
            settings = new CardUseCgPresentationOverrideSettings();
            overrides[entry.QualifiedCgId] = settings;
        }

        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.CardUseCg.Settings." + entry.QualifiedCgId,
            content!,
            DisplayName(entry),
            () =>
            {
                settings.Normalize();
                AuraToolsConfigService.SaveCardUseCg();
            });
        var settingsContent = AuraToolsUi.CreateScroll(window.transform, "CardUseCgPresentation");
        var editor=ToolboxDetailUi.FormSheet(settingsContent,"CardCgPresentation");
        AddChoiceSettingRow(editor, settings);
        AddSettingRow(editor, TextCatalog.Text("时长"), new[]
        {
            Field(TextCatalog.Text("淡入"), Format(settings.FadeIn), value => settings.FadeIn = ParseFloat(value)),
            Field(TextCatalog.Text("停留"), Format(settings.Hold), value => settings.Hold = ParseFloat(value)),
            Field(TextCatalog.Text("淡出"), Format(settings.FadeOut), value => settings.FadeOut = ParseFloat(value))
        });
        AddSettingRow(editor, TextCatalog.Text("序列"), new[]
        {
            Field(TextCatalog.Text("帧间隔"), Format(settings.FrameSeconds), value => settings.FrameSeconds = ParseFloat(value)),
            Field(TextCatalog.Text("黑键"), Format(settings.KeyThreshold), value => settings.KeyThreshold = ParseFloat(value)),
            Field(TextCatalog.Text("边缘"), Format(settings.KeySoftness), value => settings.KeySoftness = ParseFloat(value))
        });
        AddSettingRow(editor, TextCatalog.Text("闪屏"), new[]
        {
            Field(TextCatalog.Text("时刻"), Format(settings.FlashAtSeconds), value => settings.FlashAtSeconds = ParseFloat(value)),
            Field(TextCatalog.Text("时长"), Format(settings.FlashDuration), value => settings.FlashDuration = ParseFloat(value)),
            Field(TextCatalog.Text("强度"), Format(settings.FlashStrength), value => settings.FlashStrength = ParseFloat(value))
        });
        AddSettingRow(editor, TextCatalog.Text("帧闪屏"), new[]
        {
            Field(TextCatalog.Text("起始帧"), Format(settings.FlashStartFrame), value => settings.FlashStartFrame = ParseInt(value)),
            Field(TextCatalog.Text("结束帧"), Format(settings.FlashEndFrame), value => settings.FlashEndFrame = ParseInt(value)),
            Field(TextCatalog.Text("脉冲间隔"), Format(settings.FlashPulseEveryFrames), value => settings.FlashPulseEveryFrames = ParseInt(value))
        });
    }

    private static void AddChoiceSettingRow(Transform parent, CardUseCgPresentationOverrideSettings settings)
    {
        var row=ToolboxDetailUi.FormGroup(parent,TextCatalog.Text("显示方式")).gameObject;
        AddChoice(row.transform, TextCatalog.Text("表现"), settings.PresentationMode,
            new[] { "", SkillCgPresentationModes.Slide, SkillCgPresentationModes.FullscreenFade, SkillCgPresentationModes.CenterFade },
            value => settings.PresentationMode = value);
        AddChoice(row.transform, TextCatalog.Text("适配"), settings.FitMode,
            new[] { "", SkillCgFitModes.Contain, SkillCgFitModes.Cover, SkillCgFitModes.Stretch },
            value => settings.FitMode = value);
        AddChoice(row.transform, TextCatalog.Text("背景"), settings.AlphaMode,
            new[] { "", SkillCgAlphaModes.None, SkillCgAlphaModes.BlackKey },
            value => settings.AlphaMode = value);
        AddChoice(row.transform, TextCatalog.Text("闪屏"), settings.FlashMode,
            new[] { "", SkillCgFlashModes.Screen, SkillCgFlashModes.MaskedInvert, SkillCgFlashModes.ScreenBwPulse, SkillCgFlashModes.HybridBwPulse },
            value => settings.FlashMode = value);
    }

    private static void AddChoice(Transform parent, string label, string current, string[] values, Action<string> apply)
    {
        var labels=values.Select(value=>ChoiceLabel(label,value)).ToArray();
        var index=Array.FindIndex(values,value=>string.Equals(value,current,StringComparison.OrdinalIgnoreCase));
        AuraToolsUi.AddSelectButton(ToolboxDetailUi.Field(parent,label),labels,Math.Max(0,index),value=>apply(values[value]),240,40);
    }

    private static string ChoiceLabel(string field, string value)
    {
        if (field == TextCatalog.Text("表现")) return AuraToolsPlayerDisplay.PresentationMode(value);
        if (field == TextCatalog.Text("适配")) return AuraToolsPlayerDisplay.FitMode(value);
        if (field == TextCatalog.Text("背景")) return AuraToolsPlayerDisplay.AlphaMode(value);
        if (field == TextCatalog.Text("闪屏")) return AuraToolsPlayerDisplay.FlashMode(value);
        return string.IsNullOrWhiteSpace(value) ? TextCatalog.Text("沿用资源设置") : value;
    }

    private static void AddSettingRow(Transform parent, string title, System.Collections.Generic.IEnumerable<SettingField> fields)
    {
        var section=ToolboxDetailUi.FormGroup(parent,title);
        foreach(var field in fields)
            AuraToolsUi.AddInput(ToolboxDetailUi.Field(section,field.Label),field.Value,value=>field.Apply(value.Trim()),120,40);
    }

    private static SettingField Field(string label, string value, Action<string> apply)
    {
        return new SettingField(label, value, apply);
    }

    private static string Format(float? value) => value?.ToString("0.###", CultureInfo.InvariantCulture) ?? "";
    private static string Format(int? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";
    private static float? ParseFloat(string value) => float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
    private static int? ParseInt(string value) => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;

    private readonly struct SettingField
    {
        public SettingField(string label, string value, Action<string> apply)
        {
            Label = label;
            Value = value;
            Apply = apply;
        }

        public string Label { get; }
        public string Value { get; }
        public Action<string> Apply { get; }
    }

    private static void OpenEntryDirectory(SkillCgRegisteredEntryView entry)
    {
        var resource = string.IsNullOrWhiteSpace(entry.Resource) ? entry.FallbackImage : entry.Resource;
        var path = SkillCgArbiterRuntime.ResolveImagePath(entry.OwnerModId, resource);
        var directory = "";
        if (Directory.Exists(path))
        {
            directory = path;
        }
        else if (File.Exists(path))
        {
            directory = Path.GetDirectoryName(path) ?? "";
        }
        else if (!string.IsNullOrWhiteSpace(entry.BundlePath))
        {
            var bundlePath = AuraToolsConfigService.ResolveConfiguredPath(entry.BundlePath);
            directory = File.Exists(bundlePath)
                ? Path.GetDirectoryName(bundlePath) ?? ""
                : Path.GetDirectoryName(bundlePath) ?? "";
        }

        if (!string.IsNullOrWhiteSpace(directory))
        {
            FileResourceUtil.OpenDirectory(directory);
        }
    }

    private static string DisplayName(SkillCgRegisteredEntryView entry)
    {
        return string.IsNullOrWhiteSpace(entry.DisplayName) ? entry.CgId : TextCatalog.Text(entry.DisplayName);
    }

    private static string JoinOrAny(System.Collections.Generic.IEnumerable<string> values)
    {
        var list = (values ?? Array.Empty<string>())
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Take(4)
            .ToList();
        return list.Count == 0 ? "*" : string.Join(", ", list);
    }

    private static void SetHint(string message)
    {
        if (hintText != null)
        {
            hintText.text = message;
        }
    }
}
