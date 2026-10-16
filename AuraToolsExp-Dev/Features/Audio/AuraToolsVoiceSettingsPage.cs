using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AudioArbiter.Shared;
using AuraAudio.Shared;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Features.Settings;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.UI;

namespace AuraToolsExp.Dll.Features.Audio;

public static class AuraToolsVoiceSettingsPage
{
    public static void Show(Transform parent)
    {
        AuraToolsAudioRuntime.RegisterProviders();
        var window = AuraToolsUi.CreateOverlay(
            "AuraTools.VoiceSettings",
            parent,
            TextCatalog.Text("角色语音管理"),
            Save);
        var content = AuraToolsUi.CreateScroll(window.transform, "VoiceBindings");
        var entries = Entries();
        ToolboxDetailUi.Constrain(content,1144);
        var columns = content;
        foreach (var entry in entries)
        {
            AddBinding(columns, entry);
        }
        if (entries.Count == 0) ToolboxDetailUi.Empty(content, TextCatalog.Text("暂无角色语音"), TextCatalog.Text("启用包含角色语音的内容 MOD 后，可在这里管理播放与触发配置。"));
    }

    private static IReadOnlyList<VoiceEntry> Entries()
    {
        var result = new List<VoiceEntry>();
        foreach (var contribution in AuraAudioRegistryRuntime.GetSnapshot().Contributions)
        {
            var defaults = contribution.Manifest.defaults ?? new AudioRegistryDefaults();
            foreach (var provider in contribution.Manifest.providers ?? Array.Empty<AudioProviderManifest>())
            {
                if (provider == null || string.IsNullOrWhiteSpace(provider.providerId)) continue;
                var owner = string.IsNullOrWhiteSpace(provider.ownerModId)
                    ? contribution.OwnerModId
                    : provider.ownerModId.Trim();
                var qualifiedId = owner + ":" + provider.providerId.Trim();
                if (!AuraToolsConfigService.Audio.Voice.Bindings.TryGetValue(
                        qualifiedId,
                        out var settings)
                    || settings == null)
                {
                    settings = new AuraToolsVoiceBindingSettings
                    {
                        ProviderId = qualifiedId,
                        Signal = provider.kind,
                        Stage = provider.match?.stages?.FirstOrDefault() ?? "",
                        ActionId = FirstActionId(provider),
                        SkillSlot = provider.match?.skillSlot
                    };
                    settings.Normalize(qualifiedId);
                    AuraToolsConfigService.Audio.Voice.Bindings[qualifiedId] = settings;
                }
                result.Add(new VoiceEntry(owner, provider, defaults, settings));
            }
        }
        return result
            .OrderBy(entry => entry.DisplayName, StringComparer.Ordinal)
            .ToList();
    }

    private static void AddBinding(Transform parent, VoiceEntry entry)
    {
        var binding=entry.Settings;
        var row=ToolboxDetailUi.DataRow(parent,"Voice-"+binding.ProviderId,new float[]{32,-1,220,104},72);
        AuraToolsUi.AddToggle(row.transform,binding.Enabled,value=>binding.Enabled=value);
        ToolboxDetailUi.Identity(row.transform,entry.DisplayName,TargetName(entry));
        AuraToolsUi.AddText(row.transform,AuraToolsPlayerDisplay.AudioTrigger(
            string.IsNullOrWhiteSpace(binding.Signal)?entry.Provider.kind:binding.Signal,
            string.IsNullOrWhiteSpace(binding.Stage)?entry.Provider.match?.stages?.FirstOrDefault()??"":binding.Stage),
            14,TextAnchor.MiddleLeft,AuraToolsUi.MutedText,48,1);
        AuraToolsUi.AddButton(row.transform,TextCatalog.Text("调整参数"),()=>OpenBinding(row.transform,entry),104,40);
    }

    private static void OpenBinding(Transform parent,VoiceEntry entry)
    {
        var binding=entry.Settings;
        var window=AuraToolsUi.CreateOverlay("AuraTools.VoiceBinding",parent,entry.DisplayName,Save);
        var content=AuraToolsUi.CreateScroll(window.transform,"VoiceParameters");
        var sheet=ToolboxDetailUi.FormSheet(content,"VoiceParameters");
        var group=ToolboxDetailUi.FormGroup(sheet,TextCatalog.Text("资源与播放"));
        var resource=ToolboxDetailUi.Field(group,TextCatalog.Text("音频资源"));
        var caption=AuraToolsUi.AddText(resource,AuraToolsPlayerDisplay.ResourceName(string.IsNullOrWhiteSpace(binding.ResourcePath)?entry.Provider.path:binding.ResourcePath),16,TextAnchor.MiddleLeft,AuraToolsUi.Text,40,1);
        if(!string.IsNullOrWhiteSpace(binding.ResourcePath))AuraToolsUi.AddButton(resource,TextCatalog.Text("恢复默认"),()=>{binding.ResourcePath="";caption.text=AuraToolsPlayerDisplay.ResourceName(entry.Provider.path);},112,40);
        NumberField(group,TextCatalog.Text("音量"),binding.GainDb??entry.Provider.gainDb??entry.Defaults.gainDb,value=>binding.GainDb=value);
        NumberField(group,TextCatalog.Text("播放间隔"),binding.CooldownSeconds??entry.Provider.cooldownSeconds??entry.Defaults.cooldownSeconds,value=>binding.CooldownSeconds=value);
        if(string.Equals(entry.Provider.kind,SoundEventKinds.SkillVoice,StringComparison.OrdinalIgnoreCase))
            NumberField(group,TextCatalog.Text("技能序号"),binding.SkillSlot??entry.Provider.match?.skillSlot,value=>binding.SkillSlot=NormalizeSkillSlot(entry.Provider,value));
    }

    private static void NumberField(
        Transform parent,
        string label,
        float? value,
        Action<float?> changed)
    {
        AuraToolsUi.AddInput(ToolboxDetailUi.Field(parent,label),value?.ToString("0.##")??"",
            text=>changed(float.TryParse(text,out var parsed)?parsed:null),120,40);
    }

    private static string TargetName(VoiceEntry entry)
    {
        var provider = entry.Provider;
        if (string.Equals(provider.kind, SoundEventKinds.SkillVoice, StringComparison.OrdinalIgnoreCase))
        {
            var slot = entry.Settings.SkillSlot ?? provider.match?.skillSlot;
            var skill = ResolveProviderSkills(provider).FirstOrDefault(value => value.Slot == slot);
            return slot.HasValue
                ? TextCatalog.Text("技能{0}·{1}", slot.Value, (skill?.DisplayName ?? skill?.Id ?? "未配置"))
                : TextCatalog.Text("技能序号未配置");
        }

        var card = (provider.match?.cardIds ?? Array.Empty<string>())
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && !value.Contains("*"));
        if (!string.IsNullOrWhiteSpace(card)) return AuraToolsPlayerDisplay.CardName(card);
        var buff = (provider.match?.buffIds ?? Array.Empty<string>())
            .FirstOrDefault(value => !string.IsNullOrWhiteSpace(value) && !value.Contains("*"));
        if (!string.IsNullOrWhiteSpace(buff)) return AuraToolsPlayerDisplay.BuffName(buff);
        var result = provider.match?.battleResults?.FirstOrDefault();
        if (string.Equals(result, "Win", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("胜利时");
        if (string.Equals(provider.kind, SoundEventKinds.VocalState, StringComparison.OrdinalIgnoreCase)
            && string.Equals(provider.vocalState, "Dying", StringComparison.OrdinalIgnoreCase))
            return TextCatalog.Text("游戏主体濒危判定");
        return "";
    }

    private static int? NormalizeSkillSlot(AudioProviderManifest provider, float? value)
    {
        if (!value.HasValue)
        {
            return null;
        }

        var slot = (int)Math.Round(value.Value);
        return ResolveProviderSkills(provider).Any(skill => skill.Slot == slot) ? slot : null;
    }

    private static IReadOnlyList<RoleSkillInfo> ResolveProviderSkills(AudioProviderManifest provider)
    {
        foreach (var roleId in (provider.match?.roleIds ?? Array.Empty<string>())
                     .Concat(provider.match?.careerIds ?? Array.Empty<string>())
                     .Where(value => !string.IsNullOrWhiteSpace(value))
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var skills = RoleCatalog.GetRoleSkills(roleId);
            if (skills.Count > 0) return skills;
        }

        return Array.Empty<RoleSkillInfo>();
    }

    private static string FirstActionId(AudioProviderManifest provider)
    {
        return provider.match?.cardIds?.FirstOrDefault()
               ?? provider.match?.buffIds?.FirstOrDefault()
               ?? provider.match?.battleResults?.FirstOrDefault()
               ?? provider.vocalState
               ?? "";
    }

    private static void Save()
    {
        AuraToolsConfigService.SaveVoice();
        AuraToolsAudioRuntime.RegisterProviders();
    }

    private sealed class VoiceEntry
    {
        internal VoiceEntry(
            string ownerModId,
            AudioProviderManifest provider,
            AudioRegistryDefaults defaults,
            AuraToolsVoiceBindingSettings settings)
        {
            OwnerModId = ownerModId;
            Provider = provider;
            Defaults = defaults;
            Settings = settings;
        }

        internal string OwnerModId { get; }
        internal AudioProviderManifest Provider { get; }
        internal AudioRegistryDefaults Defaults { get; }
        internal AuraToolsVoiceBindingSettings Settings { get; }

        internal string DisplayName
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(Provider.displayName)) return TextCatalog.Text(Provider.displayName.Trim());
                var role = Provider.match?.roleIds?.FirstOrDefault()
                           ?? Provider.match?.careerIds?.FirstOrDefault()
                           ?? "";
                var roleName = AuraToolsPlayerDisplay.RoleName(role);
                return roleName + "·" + AuraToolsPlayerDisplay.AudioTrigger(Provider.kind, "");
            }
        }
    }
}
