using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using AuraMode.Shared;
using AuraGameData.Shared.GameApi;
using AuraShared.Core;
using AuraToolsExp.Dll.Infrastructure;
using AuraToolsExp.Dll.Modules.Contracts;
using AuraToolsExp.Dll.Config;
using AuraToolsExp.Dll.Modules;
using Witch.Core;

namespace AuraToolsExp.Dll.Features.Settings;

internal readonly struct AuraToolsDisplayOption<T>
{
    internal AuraToolsDisplayOption(T value, string label)
    {
        Value = value;
        Label = label ?? "";
    }

    internal T Value { get; }
    internal string Label { get; }
}

internal static class AuraToolsPlayerDisplay
{
    private static readonly object ContentNameGate = new();
    private static readonly Dictionary<string, string> ContentNameCache =
        new(StringComparer.Ordinal);
    private static long contentNameEpoch = -1;

    internal static string ModuleStatus(AuraToolModuleState state)
    {
        if (state.ModuleId == AuraToolModuleIds.EventCg && !AuraToolsEventCgAvailability.IsAvailable)
            return AuraToolsEventCgAvailability.Status;
        return state.Availability switch
        {
            AuraToolModuleAvailability.Unavailable => TextCatalog.Text("当前不可用"),
            AuraToolModuleAvailability.Degraded => TextCatalog.Text("部分功能不可用"),
            AuraToolModuleAvailability.Busy => TextCatalog.Text("处理中"),
            AuraToolModuleAvailability.RestartRequired => TextCatalog.Text("重启游戏后生效"),
            _ => ""
        };
    }

    internal static string OwnerName(string ownerModId)
    {
        var owner = (ownerModId ?? "").Trim();
        if (string.Equals(owner, "Terrias", StringComparison.OrdinalIgnoreCase)) return "Terrias";
        if (string.Equals(owner, AuraToolsIds.ModId, StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("妙妙工具");
        if (string.Equals(owner, "Witch", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("游戏本体");
        return TextCatalog.Text("扩展 MOD");
    }

    internal static string RoleName(string roleId)
    {
        return NonTechnical(RoleCatalog.GetDisplayName(roleId), TextCatalog.Text("未知角色"));
    }

    internal static string CardName(string cardId)
    {
        return ContentName(DataType.Card, cardId, TextCatalog.Text("已失效卡牌"));
    }

    internal static string PartnerName(string partnerId)
    {
        return ContentName(DataType.Partner, partnerId, TextCatalog.Text("未知使魔"));
    }

    internal static string CardPackName(string cardPackId)
    {
        return ContentName(DataType.CardPack, cardPackId, TextCatalog.Text("未知卡包"));
    }

    internal static string BuffName(string buffId)
    {
        return ContentName(DataType.Buff, buffId, TextCatalog.Text("已失效状态"));
    }

    internal static string RelicName(string relicId)
    {
        return ContentName(DataType.Relic, relicId, TextCatalog.Text("已失效遗物"));
    }

    internal static string BlessingName(string blessingId)
    {
        return ContentName(DataType.Bless, blessingId, TextCatalog.Text("已失效祝福"));
    }

    internal static string LevelName(string levelId)
    {
        var explicitName = ContentName(DataType.Level, levelId, "");
        if (!string.IsNullOrWhiteSpace(explicitName)) return explicitName;
        try
        {
            var identity = AuraToolsContentIdentity.Parse(levelId);
            var level = AuraGameDataHostApi.AcquireSnapshot()
                .Resolve(DataType.Level.ToString(), new[] { identity.ContentId });
            if (level != null)
            {
                if (level.Fields.TryGetValue("Note", out var note)
                    && !string.IsNullOrWhiteSpace(note)
                    && !LooksTechnical(note))
                {
                    var normalized = note.Trim();
                    if (string.Equals(normalized, "Normal", StringComparison.OrdinalIgnoreCase))
                        return TextCatalog.Text("普通战斗");
                    if (normalized.Length <= 40) return normalized;
                }
                if (level.Fields.TryGetValue("EnemyIds", out var enemyIds))
                {
                    var names = (enemyIds ?? "")
                        .Split(new[] { ',', ';', '|', '&' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(value => ContentName(DataType.Enemy, value.Trim(), ""))
                        .Where(value => !string.IsNullOrWhiteSpace(value))
                        .Distinct(StringComparer.Ordinal)
                        .Take(3)
                        .ToArray();
                    if (names.Length > 0) return TextCatalog.Text("{0}战", string.Join("、", names));
                }
            }
        }
        catch
        {
        }
        return TextCatalog.Text("战斗记录");
    }

    internal static string ModeName(string modeId)
    {
        var value = (modeId ?? "").Trim();
        if (value.Length == 0 || value.Equals("Normal", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("默认模式");
        if (value.Equals("Sublimation", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("升华模式");
        if (value.Equals("SlotMachine", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("命运轮盘");
        try
        {
            var active = AuraModeRuntime.Current(AuraToolsIds.ModId);
            var activeName = active?.Display?.FallbackName;
            if (active != null
                && string.Equals(active.ModeId, value, StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(activeName))
            {
                return TextCatalog.Text(activeName!.Trim());
            }
            var registered = AuraModeRuntime.ReadMode(AuraToolsIds.ModId, value);
            var registeredName = registered.Value?.Display?.FallbackName;
            if (registered.Found
                && !string.IsNullOrWhiteSpace(registeredName))
            {
                return TextCatalog.Text(registeredName!.Trim());
            }
        }
        catch
        {
        }
        return TextCatalog.Text("自定义模式");
    }

    internal static string AdventureStage(string stage)
    {
        var value = (stage ?? "").Trim().ToLowerInvariant();
        if (value.Contains("battle")) return TextCatalog.Text("战斗");
        if (value.Contains("map")) return TextCatalog.Text("地图");
        if (value.Contains("reward")) return TextCatalog.Text("奖励");
        if (value.Contains("event")) return TextCatalog.Text("事件");
        if (value.Contains("complete") || value.Contains("end")) return TextCatalog.Text("已结束");
        return LooksTechnical(value) ? TextCatalog.Text("冒险中") : (stage ?? "").Trim();
    }

    internal static string BattleResult(string result)
    {
        var value = (result ?? "").Trim();
        if (value.Equals("Win", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Victory", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("胜利");
        if (value.Equals("Lose", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Defeat", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("失败");
        return value.Length == 0 ? TextCatalog.Text("已结束") : TextCatalog.Text("已结算");
    }

    internal static string AudioTrigger(string kind, string stage)
    {
        var normalized = (kind ?? "").Trim();
        if (normalized.Equals("CareerSelected", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("选择角色后");
        if (normalized.Equals("SkillVoice", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("技能成功使用后");
        if (normalized.Equals("CardUse", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("卡牌成功使用后");
        if (normalized.Equals("BuffApplied", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("获得状态后");
        if (normalized.Equals("VocalState", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("角色语音状态变化时");
        if (normalized.Equals("LowHealth", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("生命值降至阈值时");
        if (normalized.Equals("BattleCompleted", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("战斗结束后");
        return TextCatalog.Text("触发条件由内容 MOD 提供");
    }

    internal static string CgKind(string kind)
    {
        if (string.Equals(kind, "skill", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("技能 CG");
        if (string.Equals(kind, "cardUse", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("卡牌使用 CG");
        if (string.Equals(kind, "feast", StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("美餐 CG");
        return "CG";
    }

    internal static string SelectionMode(string value)
    {
        if (string.Equals(value, AuraSharedSelectionModes.Random, StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("随机播放");
        if (string.Equals(value, AuraSharedSelectionModes.Sequential, StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("依次播放");
        if (string.Equals(value, AuraSharedSelectionModes.All, StringComparison.OrdinalIgnoreCase)) return TextCatalog.Text("全部播放");
        return TextCatalog.Text("优先级最高");
    }

    internal static string PresentationMode(string value)
    {
        return (value ?? "").Trim() switch
        {
            "slide" => TextCatalog.Text("侧边滑入"),
            "fullscreenFade" => TextCatalog.Text("全屏淡入淡出"),
            "centerFade" => TextCatalog.Text("居中淡入淡出"),
            "" => TextCatalog.Text("沿用资源设置"),
            _ => TextCatalog.Text("沿用资源设置")
        };
    }

    internal static string FitMode(string value)
    {
        return (value ?? "").Trim() switch
        {
            "cover" => TextCatalog.Text("铺满画面"),
            "stretch" => TextCatalog.Text("拉伸填充"),
            "contain" => TextCatalog.Text("完整显示"),
            "" => TextCatalog.Text("沿用资源设置"),
            _ => TextCatalog.Text("沿用资源设置")
        };
    }

    internal static string AlphaMode(string value)
    {
        return string.Equals(value, "blackKey", StringComparison.OrdinalIgnoreCase)
            ? TextCatalog.Text("移除黑色背景")
            : string.IsNullOrWhiteSpace(value) ? TextCatalog.Text("沿用资源设置") : TextCatalog.Text("保留原图");
    }

    internal static string FlashMode(string value)
    {
        return (value ?? "").Trim() switch
        {
            "screen" => TextCatalog.Text("全屏闪光"),
            "maskedInvert" => TextCatalog.Text("主体反相闪光"),
            "screenBwPulse" => TextCatalog.Text("黑白脉冲"),
            "hybridBwPulse" => TextCatalog.Text("混合黑白脉冲"),
            "" => TextCatalog.Text("沿用资源设置"),
            _ => TextCatalog.Text("关闭闪光")
        };
    }

    internal static string OriginKind(string value)
    {
        return (value ?? "").Trim() switch
        {
            AuraSharedOriginKinds.ContentRegistered => TextCatalog.Text("内容 MOD 自带"),
            AuraSharedOriginKinds.ToolRegistered => TextCatalog.Text("妙妙工具自带"),
            AuraSharedOriginKinds.ToolDefault => TextCatalog.Text("妙妙工具默认"),
            AuraSharedOriginKinds.FoundationDefault => TextCatalog.Text("共享默认"),
            AuraSharedOriginKinds.UserManual => TextCatalog.Text("玩家导入"),
            _ => TextCatalog.Text("共享资源")
        };
    }

    internal static string ResourceName(string path)
    {
        var normalized = (path ?? "").Trim().Replace('\\', '/').TrimEnd('/');
        if (normalized.Length == 0) return TextCatalog.Text("未设置资源");
        var file = Path.GetFileName(normalized);
        if (file.StartsWith("content.", StringComparison.OrdinalIgnoreCase))
        {
            var parent = Path.GetFileName(Path.GetDirectoryName(normalized)?.Replace('\\', '/').TrimEnd('/'));
            return string.IsNullOrWhiteSpace(parent) ? file : parent;
        }
        return string.IsNullOrWhiteSpace(file) ? TextCatalog.Text("已配置资源") : file;
    }

    internal static string TimelineKind(string kind)
    {
        return (kind ?? "").Trim().ToLowerInvariant() switch
        {
            "battle" => TextCatalog.Text("战斗"),
            "event" => TextCatalog.Text("事件"),
            "reward" => TextCatalog.Text("奖励"),
            "shop" => TextCatalog.Text("商店"),
            "map" => TextCatalog.Text("地图"),
            "event-choice" => TextCatalog.Text("事件选择"),
            "card-change" => TextCatalog.Text("卡牌变化"),
            "relic-change" => TextCatalog.Text("遗物变化"),
            "blessing-change" => TextCatalog.Text("祝福变化"),
            "resource-change" => TextCatalog.Text("资源变化"),
            "adventure-start" => TextCatalog.Text("启程"),
            "adventure-ready" => TextCatalog.Text("准备完成"),
            "adventure-end" => TextCatalog.Text("冒险结束"),
            "snapshot" => TextCatalog.Text("关键记录"),
            _ => TextCatalog.Text("冒险记录")
        };
    }

    private static string ContentName(DataType type, string id, string fallback)
    {
        var raw = (id ?? "").Trim();
        if (raw.Length == 0) return fallback;
        var identity = AuraToolsContentIdentity.Parse(raw);
        try
        {
            var catalog = AuraGameDataHostApi.AcquireSnapshot();
            var epoch = catalog.Version.Epoch;
            var cacheKey = type + "|" + raw;
            lock (ContentNameGate)
            {
                if (contentNameEpoch != epoch)
                {
                    ContentNameCache.Clear();
                    contentNameEpoch = epoch;
                }
                if (ContentNameCache.TryGetValue(cacheKey, out var cached))
                {
                    return cached;
                }
            }

            var resolved = catalog.Resolve(type.ToString(), new[] { identity.ContentId });
            if (identity.IsQualified
                && resolved != null
                && !string.Equals(resolved.OwnerModId, identity.OwnerModId, StringComparison.OrdinalIgnoreCase))
            {
                resolved = catalog.GetTable(type.ToString()).FirstOrDefault(candidate =>
                    string.Equals(candidate.Id, identity.ContentId, StringComparison.Ordinal)
                    && string.Equals(candidate.OwnerModId, identity.OwnerModId, StringComparison.OrdinalIgnoreCase));
            }
            var row = resolved?.Fields.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            if (row != null)
            {
                var localized = row.Localize("Name");
                if (!string.IsNullOrWhiteSpace(localized)
                    && !string.Equals(localized, "Name", StringComparison.OrdinalIgnoreCase)
                    && !LooksTechnical(localized))
                {
                    return CacheContentName(cacheKey, localized.Trim());
                }
                if (row.TryGetValue("Name", out var name) && !LooksTechnical(name))
                {
                    return CacheContentName(cacheKey, name.Trim());
                }
            }
        }
        catch
        {
        }
        return fallback;
    }

    private static string CacheContentName(string key, string value)
    {
        lock (ContentNameGate)
        {
            ContentNameCache[key] = value;
        }
        return value;
    }

    private static string NonTechnical(string value, string fallback)
    {
        return string.IsNullOrWhiteSpace(value) || LooksTechnical(value) ? fallback : value.Trim();
    }

    private static bool LooksTechnical(string value)
    {
        var text = (value ?? "").Trim();
        return text.Length == 0
               || text.Contains("_")
               || text.Contains("::");
    }
}
