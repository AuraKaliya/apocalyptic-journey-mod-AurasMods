using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.Linq;
using AuraGameData.Shared;
using AuraGameData.Shared.GameApi;
using AuraShared.Core;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;
using UnityEngine.AddressableAssets;
using Witch.Core;

namespace AuraToolsExp.Dll.Features.CustomCards;

/// <summary>Runtime metadata only. Sprite loading belongs to visible tiles and the selected preview.</summary>
internal static class CustomCardArtworkCatalog
{
    private const string CacheCategory = "CustomCardArtwork";
    internal static void RefreshImages() => AuraSharedResourceCache.ClearCategory("AuraTools", CacheCategory);
    internal static CustomCardArtworkSnapshot Capture(string currentKey)
    {
        var source = AuraGameDataHostApi.AcquireSnapshot();
        var entries = new Dictionary<string, CustomCardArtworkEntry>(StringComparer.Ordinal);
        CustomCardArtworkEntry Get(string key)
        {
            if (!entries.TryGetValue(key, out var entry))
            {
                int slash = key.LastIndexOf('/');
                entries.Add(key, entry = new() { Key = key, Name = slash < 0 ? key : key.Substring(slash + 1) });
            }
            return entry;
        }
        foreach (var locator in Addressables.ResourceLocators)
        {
            foreach (string key in locator.Keys.OfType<string>())
            {
                if (!key.StartsWith("Icon/Card/", StringComparison.Ordinal)) continue;
                if (locator.Locate(key, typeof(Sprite), out var locations) && locations != null && locations.Count > 0)
                    Get(key).NativeIndexed = true;
            }
        }
        int nativeCount = entries.Count;
        var iconReferences = new HashSet<string>(StringComparer.Ordinal);
        var manager = Singleton<GameConfigManager>.Instance;
        foreach (var row in source.GetTable("Card"))
        {
            if (!row.Fields.TryGetValue("Icon", out var icon) || string.IsNullOrWhiteSpace(icon)) continue;
            iconReferences.Add(icon);
            var entry = Get(icon);
            entry.CardIds.Add(row.Id);
            if (row.Fields.TryGetValue("Name", out var name) && !string.IsNullOrWhiteSpace(name))
            {
                entry.Aliases.Add(name);
                if (!entry.NativeIndexed && entry.CardIds.Count == 1) entry.Name = name;
            }
            string ownerName = "";
            if (row.SourceKind == AuraGameDataSourceKinds.Native)
            {
                if (manager != null && manager.TryGetModDataConfigOwner(row.Id, out var owner) && owner != null)
                    ownerName = string.IsNullOrWhiteSpace(owner.ModName) ? owner.ModId : owner.ModName;
            }
            else if (!string.IsNullOrWhiteSpace(row.OwnerModId))
                ownerName = manager?.modConfigs.FirstOrDefault(m => m.ModId == row.OwnerModId)?.ModName ?? row.OwnerModId;
            if (!string.IsNullOrWhiteSpace(ownerName)) entry.ReferencingSources.Add(ownerName);
        }
        if (!string.IsNullOrWhiteSpace(currentKey)) Get(currentKey).CurrentReference = true;
        return new()
        {
            Ready = source.Version.NativeReady,
            Epoch = source.Version.Epoch,
            NativeKeys = nativeCount,
            CardReferences = iconReferences.Count,
            Entries = entries.Values.OrderByDescending(e => e.NativeIndexed).ThenBy(e => e.Name, StringComparer.Ordinal).ThenBy(e => e.Key, StringComparer.Ordinal).ToArray()
        };
    }

    internal static Sprite? Load(CustomCardArtworkEntry entry)
    {
        try
        {
            var sprite = AuraSharedResourceCache.Load<Sprite>("AuraTools", entry.Key, true, CacheCategory);
            entry.Availability = sprite != null ? CardArtworkAvailability.Available : CardArtworkAvailability.Unavailable;
            entry.Failure = sprite != null ? "" : TextCatalog.Text("资源不可用，请确认相关 MOD 或文件已加载。");
            return sprite;
        }
        catch (Exception ex)
        {
            entry.Availability = CardArtworkAvailability.Unavailable;
            entry.Failure = TextCatalog.Text("卡面加载失败：{0}", ex.Message);
            return null;
        }
    }

    internal static IDisposable Watch(Action changed) => new Subscription(changed);
    private sealed class Subscription : IDisposable
    {
        private Action<AuraGameDataCatalogVersion>? handler;
        internal Subscription(Action action)
        {
            handler = _ => action();
            AuraGameDataCatalogRuntime.SnapshotChanged += handler;
        }
        public void Dispose()
        {
            if (handler == null) return;
            AuraGameDataCatalogRuntime.SnapshotChanged -= handler;
            handler = null;
        }
    }
}
