using System;
using System.Collections.Generic;
using System.Linq;
using AuraGameData.Shared;
using AuraGameData.Shared.GameApi;
using AuraShared.Core;
using AuraSkin.Shared.GameApi;
using AuraSkin.Shared.Infrastructure;
using AuraSkin.Shared.Models;
using AuraSkin.Shared.Services;
using UnityEngine;

namespace AuraSkin.Shared.Mechanics;

public static class SkinRuntime
{
    private static readonly Dictionary<string, SkinSelectionSnapshot> RemoteSelections = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, SkinSelectionResolveResult> RemoteStatuses = new(StringComparer.OrdinalIgnoreCase);
    private static bool catalogListenerRegistered;
    private static long selectionRevision;
    private static long lastAppliedSelectionRevision = -1;
    private static long lastAppliedCatalogEpoch = -1;

    public static bool FeatureEnabled { get; private set; } = true;

    public static bool EntryPanelEnabled { get; private set; } = true;

    public static event Action<SkinSelectionSnapshot>? LocalSelectionChanged;
    public static event Action? PresentationChanged;

    public static void Initialize()
    {
        if (!catalogListenerRegistered)
        {
            AuraGameDataCatalogRuntime.SnapshotChanged += OnGameDataSnapshotChanged;
            SkinCharacterRegistry.Changed += Reload;
            SkinScopedSelectionStore.Changed += () => { selectionRevision++; ScheduleApplyAllKnownSelections(); };
            SkinSelectionStore.Changed += () =>
            {
                selectionRevision++; ScheduleApplyAllKnownSelections();
            };
            catalogListenerRegistered = true;
        }

        Reload();
    }

    public static void Reload()
    {
        SkinAppearanceResources.Reload();
        // Remote selections are synchronized state. Preserve the latest snapshots
        // while the local registry is rebuilt so they can be reconciled afterwards.
        SkinRegistry.Reload();
        SkinAppearanceResources.RefreshNativeSkins();
        SkinSelectionStore.Load();
        selectionRevision++;
        lastAppliedSelectionRevision = -1;
        lastAppliedCatalogEpoch = -1;
        ScheduleApplyAllKnownSelections();
    }

    public static IReadOnlyList<SkinDefinition> GetSkins(string careerId) => SkinRegistry.GetForCareer(careerId);

    public static IReadOnlyList<SkinDefinition> GetAllSkins(string careerId) => SkinRegistry.GetAllForCareer(careerId);

    public static IReadOnlyList<SkinDefinition> GetAllSkinCandidates() => SkinRegistry.GetAll();

    public static void ConfigureCandidates(bool configured, IEnumerable<string>? enabledQualifiedSkinIds)
    {
        SkinRegistry.ConfigureCandidateEnablement(configured, enabledQualifiedSkinIds);
        selectionRevision++;
        ScheduleApplyAllKnownSelections();
    }

    public static void ConfigureCandidateOverrides(IEnumerable<KeyValuePair<string, bool>>? overrides)
    {
        SkinRegistry.ConfigureCandidateOverrides(overrides);
        selectionRevision++;
        ScheduleApplyAllKnownSelections();
    }

    public static void ConfigurePresentation(bool featureEnabled, bool entryPanelEnabled)
    {
        var changed = FeatureEnabled != featureEnabled || EntryPanelEnabled != entryPanelEnabled;
        FeatureEnabled = featureEnabled;
        EntryPanelEnabled = entryPanelEnabled;
        if (changed) { selectionRevision++; ScheduleApplyAllKnownSelections(); }
    }

    public static SkinDefinition? GetSelectedSkin(string careerId, string instanceId = "")
    {
        if (!FeatureEnabled || SkinCharacterRegistry.IsExcluded(careerId))
        {
            return null;
        }

        if (SkinScopedSelectionStore.TryGet(careerId, instanceId, out var scoped))
            return SkinRegistry.ResolveReference(careerId, scoped, effectiveOnly: false);

        var remote = GetRemoteSelection(instanceId);
        if (remote != null)
        {
            if (!string.Equals(remote.CareerId, CareerConfigApi.NormalizeId(careerId), StringComparison.OrdinalIgnoreCase)
                || !ResolveRemoteSelection(remote).Success || string.IsNullOrWhiteSpace(remote.SkinId)) return null;
            var remoteReference = string.IsNullOrWhiteSpace(remote.QualifiedSkinId)
                ? remote.SkinId
                : remote.QualifiedSkinId;
            return SkinRegistry.ResolveReference(
                remote.CareerId,
                remoteReference,
                string.IsNullOrWhiteSpace(remote.QualifiedSkinId) ? remote.OwnerModId : "",
                remote.ContentHash);
        }

        var localPlayer = PlayerManager.Instance?.PlayerId ?? "";
        if (instanceId.Length > 0 && localPlayer.Length > 0
            && !string.Equals(instanceId, localPlayer, StringComparison.OrdinalIgnoreCase)) return null;
        return SkinRegistry.ResolveReference(careerId, SkinSelectionStore.Get(careerId));
    }

    public static IDisposable PushScopedSelection(
        string ownerId,
        string careerId,
        string instanceId,
        string qualifiedSkinId)
    {
        return SkinScopedSelectionStore.Push(ownerId, careerId, instanceId, qualifiedSkinId);
    }

    public static string GetSelectedSkinId(string careerId, string instanceId = "")
    {
        return GetSelectedSkin(careerId, instanceId)?.SkinId ?? "";
    }

    public static string GetSelectedQualifiedSkinId(string careerId, string instanceId = "")
    {
        return GetSelectedSkin(careerId, instanceId)?.QualifiedSkinId ?? "";
    }

    public static void Select(DataConfig career, string skinId)
    {
        if (!FeatureEnabled)
        {
            return;
        }

        var careerId = CareerId(career);
        if (string.IsNullOrWhiteSpace(careerId) || SkinCharacterRegistry.IsExcluded(careerId))
        {
            return;
        }

        var skin = SkinRegistry.ResolveReference(careerId, skinId);
        if (!string.IsNullOrWhiteSpace(skinId) && skin == null) return;
        SkinSelectionStore.Set(careerId, skin?.QualifiedSkinId ?? "");
        LocalSelectionChanged?.Invoke(CreateLocalSelectionSnapshot(career,"",""));
    }

    public static bool TryRemapSelection(string careerId, string oldSkinId, string newSkinId)
    {
        var replacement = SkinRegistry.ResolveReference(careerId, newSkinId, effectiveOnly: false);
        var changed = SkinSelectionStore.TryRemapSelection(
            careerId,
            oldSkinId,
            replacement?.QualifiedSkinId ?? newSkinId);
        if (changed)
        {
            selectionRevision++;
            ScheduleApplyAllKnownSelections();
        }

        return changed;
    }

    public static void EnsureAnimation(DataConfig? career) => EnsureAnimation(career, "");

    public static void EnsureAnimation(DataConfig? career, string instanceId)
    {
        if (career != null) ResolveAnimationRoot(CareerId(career), instanceId);
    }

    public static string ResolveAnimationRoot(string careerId, string instanceId = "")
    {
        var skin = GetSelectedSkin(careerId, instanceId);
        return skin == null ? "" : SkinAppearanceResources.AnimationRoot(skin);
    }

    public static void ClearRemoteSelections()
    {
        RemoteSelections.Clear(); RemoteStatuses.Clear();
        selectionRevision++; ScheduleApplyAllKnownSelections();
    }

    public static void ApplyAllKnownSelections()
    {
        var started = AuraGameDataDiagnostics.Timestamp();
        try
        {
            var snapshot = AuraGameDataHostApi.AcquireSnapshot();
            if (!snapshot.Version.NativeReady)
            {
                SkinLog.DebugOnce("apply-selections-await-native",
                    "Saved skin application deferred until the native game-data catalog is ready.");
                return;
            }

            var catalogEpoch = snapshot.Version.Epoch;
            if (lastAppliedCatalogEpoch == catalogEpoch
                && lastAppliedSelectionRevision == selectionRevision)
            {
                return;
            }

            if (lastAppliedCatalogEpoch != catalogEpoch) SkinAppearanceResources.RefreshNativeSkins();
            ReconcileRemoteSelections();

            lastAppliedCatalogEpoch = catalogEpoch;
            lastAppliedSelectionRevision = selectionRevision;
            PresentationChanged?.Invoke();
        }
        finally
        {
            AuraGameDataDiagnostics.RecordOperation("ModeSelection.ApplySkins", started);
        }
    }

    public static void ScheduleApplyAllKnownSelections()
    {
        AuraSharedFrameScheduler.RunOnceNextFrame(new AuraSharedFrameActionRequest
        {
            OwnerId = "AuraSkinShared",
            Key = "apply-known-selections",
            Source = "AuraSkin.GameData.Refresh",
            Phase = AuraSharedFramePhase.Reconcile,
            EstimatedCost = 2,
            Action = ApplyAllKnownSelections
        });
    }

    public static Sprite? LoadSprite(DataConfig? career, string field, string instanceId = "")
    {
        if (career?.data == null || !career.data.TryGetValue(field, out var defaultPath))
        {
            return null;
        }

        var resourcePath = ResolveResourcePath(career, field, defaultPath, instanceId);
        if (string.IsNullOrWhiteSpace(resourcePath))
        {
            return null;
        }

        try
        {
            return AuraSharedResourceCache.Load<Sprite>("AuraSkinShared", resourcePath, true, "Skin", SkinLog.Warn);
        }
        catch (Exception ex)
        {
            SkinLog.Warn("Failed to load " + field + " for " + CareerId(career) + ": " + ex.Message);
            return null;
        }
    }

    public static Sprite? LoadSelectedSprite(DataConfig? career, string field, string instanceId = "")
    {
        if (!FeatureEnabled || career == null)
        {
            return null;
        }

        var skin = GetSelectedSkin(CareerId(career), instanceId);
        var assetPath = skin == null ? "" : SkinAppearanceResources.AssetPath(skin, field);
        if (string.IsNullOrWhiteSpace(assetPath))
        {
            return null;
        }

        try
        {
            return AuraSharedResourceCache.Load<Sprite>("AuraSkinShared", assetPath, true, "Skin", SkinLog.Warn);
        }
        catch (Exception ex)
        {
            SkinLog.Warn("Failed to load selected " + field + " for " + CareerId(career) + ": " + ex.Message);
            return null;
        }
    }

    public static Sprite? LoadPreview(DataConfig? career)
    {
        if (career == null)
        {
            return null;
        }

        var skin = GetSelectedSkin(CareerId(career));
        var path = skin == null ? "" : SkinAppearanceResources.PreviewPath(skin);
        if (string.IsNullOrWhiteSpace(path))
        {
            return LoadSprite(career, "CareerImage");
        }

        try
        {
            return AuraSharedResourceCache.Load<Sprite>("AuraSkinShared", path, true, "Skin", SkinLog.Warn);
        }
        catch
        {
            return LoadSprite(career, "CareerImage");
        }
    }

    public static string CareerId(DataConfig? career)
    {
        return career?.data != null && career.data.TryGetValue("Id", out var id)
            ? CareerConfigApi.NormalizeId(id)
            : "";
    }

    public static SkinSelectionSnapshot CreateLocalSelectionSnapshot(DataConfig? career, string playerId, string playerName)
    {
        var careerId = CareerId(career);
        // Network declarations describe the saved local choice, never a replay's temporary scope.
        var skin = !FeatureEnabled || SkinCharacterRegistry.IsExcluded(careerId) ? null
            : SkinRegistry.ResolveReference(careerId,SkinSelectionStore.Get(careerId));
        return new SkinSelectionSnapshot
        {
            PlayerId = playerId?.Trim() ?? "",
            PlayerName = playerName?.Trim() ?? "",
            CareerId = careerId,
            SkinId = skin?.SkinId ?? "",
            QualifiedSkinId = skin?.QualifiedSkinId ?? "",
            ContentHash = skin?.ContentHash ?? "",
            PackageId = skin?.PackageId ?? "",
            PackageVersion = skin?.PackageVersion ?? 0,
            OwnerModId = skin?.OwnerModId ?? ""
        };
    }

    public static SkinSelectionResolveResult ApplyRemoteSelection(SkinSelectionSnapshot? snapshot)
    {
        var result = ResolveRemoteSelection(snapshot);
        var playerId = snapshot?.PlayerId?.Trim() ?? "";
        if (string.IsNullOrWhiteSpace(playerId))
        {
            return result;
        }

        RemoteStatuses[playerId] = result;
        if (!SkinRemoteSelectionPolicy.ShouldRetain(snapshot, result))
        {
            if (RemoteSelections.Remove(playerId))
            {
                selectionRevision++;
            }

            if (!string.IsNullOrWhiteSpace(result.Warning))
            {
                SkinLog.Warn(result.Warning);
            }

            return result;
        }

        var normalized = CloneSnapshot(snapshot!);
        normalized.CareerId = CareerConfigApi.NormalizeId(normalized.CareerId);
        normalized.SkinId = normalized.SkinId.Trim();
        normalized.QualifiedSkinId = normalized.QualifiedSkinId.Trim();
        RemoteSelections[playerId] = normalized;
        selectionRevision++;
        if (!result.Success)
        {
            if (!string.IsNullOrWhiteSpace(result.Warning))
            {
                SkinLog.Warn(result.Warning);
            }

            ScheduleApplyAllKnownSelections();
            return result;
        }

        ScheduleApplyAllKnownSelections();

        return result;
    }

    private static void ReconcileRemoteSelections()
    {
        foreach (var snapshot in RemoteSelections.Values.ToArray())
        {
            var playerId = snapshot.PlayerId?.Trim() ?? "";
            if (string.IsNullOrWhiteSpace(playerId))
            {
                continue;
            }

            var previousWarning = RemoteStatuses.TryGetValue(playerId, out var previous)
                ? previous.Warning
                : "";
            var result = ResolveRemoteSelection(snapshot);
            RemoteStatuses[playerId] = result;
            if (!result.Success)
            {
                if (!string.IsNullOrWhiteSpace(result.Warning)
                    && !string.Equals(previousWarning, result.Warning, StringComparison.Ordinal))
                {
                    SkinLog.Warn(result.Warning);
                }

                continue;
            }

        }
    }

    public static string[] RemoteStatusLines()
    {
        return RemoteStatuses.Values
            .OrderBy(item => item.PlayerId, StringComparer.OrdinalIgnoreCase)
            .Select(item => string.IsNullOrWhiteSpace(item.Warning) ? item.Status : item.Status + " / " + item.Warning)
            .ToArray();
    }

    private static string ResolveResourcePath(DataConfig career, string field, string defaultPath, string instanceId)
    {
        var skin = GetSelectedSkin(CareerId(career), instanceId);
        var assetPath = skin == null ? "" : SkinAppearanceResources.AssetPath(skin, field);
        return string.IsNullOrWhiteSpace(assetPath) ? defaultPath : assetPath;
    }

    private static SkinSelectionSnapshot? GetRemoteSelection(string instanceId)
    {
        if (string.IsNullOrWhiteSpace(instanceId))
        {
            return null;
        }

        return RemoteSelections.TryGetValue(instanceId.Trim(), out var remote) ? remote : null;
    }

    private static void OnGameDataSnapshotChanged(AuraGameDataCatalogVersion version) => Reload();

    private static SkinSelectionResolveResult ResolveRemoteSelection(SkinSelectionSnapshot? snapshot)
    {
        var playerId = snapshot?.PlayerId?.Trim() ?? "";
        var careerId = CareerConfigApi.NormalizeId(snapshot?.CareerId);
        var skinId = snapshot?.SkinId?.Trim() ?? "";
        var qualifiedSkinId = snapshot?.QualifiedSkinId?.Trim() ?? "";
        var prefix = "player=" + (string.IsNullOrWhiteSpace(playerId) ? "<unknown>" : playerId)
                     + ", career=" + (string.IsNullOrWhiteSpace(careerId) ? "<missing>" : careerId)
                     + ", skin=" + (string.IsNullOrWhiteSpace(skinId) ? "<default>" : skinId);
        var result = new SkinSelectionResolveResult
        {
            PlayerId = playerId,
            CareerId = careerId,
            SkinId = skinId,
            QualifiedSkinId = qualifiedSkinId
        };

        if (string.IsNullOrWhiteSpace(playerId) || string.IsNullOrWhiteSpace(careerId))
        {
            result.Warning = "[SkinSync] Invalid remote skin selection. " + prefix + ". Fallback to default skin.";
            result.Status = prefix + " / fallback default";
            return result;
        }

        if (string.IsNullOrWhiteSpace(skinId))
        {
            result.Success = true;
            result.DefaultSkin = true;
            result.Status = prefix + " / default";
            return result;
        }

        var reference = string.IsNullOrWhiteSpace(qualifiedSkinId) ? skinId : qualifiedSkinId;
        var skin = SkinRegistry.ResolveReference(
            careerId,
            reference,
            string.IsNullOrWhiteSpace(qualifiedSkinId) ? snapshot?.OwnerModId ?? "" : "",
            snapshot?.ContentHash ?? "");
        if (skin == null)
        {
            result.Warning = "[SkinSync] Missing remote skin resource. " + prefix + ". Fallback to default skin.";
            result.Status = prefix + " / missing resource";
            return result;
        }

        var incomingHash = snapshot?.ContentHash ?? "";
        if (!string.IsNullOrWhiteSpace(incomingHash)
            && !string.IsNullOrWhiteSpace(skin.ContentHash)
            && !string.Equals(incomingHash, skin.ContentHash, StringComparison.OrdinalIgnoreCase))
        {
            result.Warning = "[SkinSync] Remote skin hash mismatch. " + prefix + ". Fallback to default skin.";
            result.Status = prefix + " / hash mismatch";
            return result;
        }

        result.Success = true;
        result.QualifiedSkinId = skin.QualifiedSkinId;
        result.Status = prefix + " / synced";
        return result;
    }

    private static SkinSelectionSnapshot CloneSnapshot(SkinSelectionSnapshot snapshot)
    {
        return new SkinSelectionSnapshot
        {
            SchemaVersion = snapshot.SchemaVersion,
            PlayerId = snapshot.PlayerId ?? "",
            PlayerName = snapshot.PlayerName ?? "",
            CareerId = snapshot.CareerId ?? "",
            SkinId = snapshot.SkinId ?? "",
            QualifiedSkinId = snapshot.QualifiedSkinId ?? "",
            ContentHash = snapshot.ContentHash ?? "",
            PackageId = snapshot.PackageId ?? "",
            PackageVersion = snapshot.PackageVersion,
            OwnerModId = snapshot.OwnerModId ?? ""
        };
    }

}
