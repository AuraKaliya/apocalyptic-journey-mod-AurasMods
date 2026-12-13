using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Replay.Contract;

internal static class ReplayStateReducer
{
    internal static ReplayVisibleState Normalize(ReplayVisibleState? source)
    {
        source ??= new ReplayVisibleState();
        var value = new ReplayVisibleState
        {
            LevelId = source.LevelId ?? "",
            PerspectivePlayerId = source.PerspectivePlayerId ?? "",
            BattlePhase = source.BattlePhase ?? "",
            RoundSequence = Math.Max(0, source.RoundSequence),
            ActorTurnSequence = Math.Max(0, source.ActorTurnSequence),
            ActiveActorId = source.ActiveActorId ?? "",
            Outcome = source.Outcome ?? "",
            StateVersion = Math.Max(0, source.StateVersion),
            Entities = (source.Entities ?? new List<ReplayEntityState>())
            .Where(item => item != null)
            .Select(Clone)
            .OrderBy(item => item.EntityId, StringComparer.Ordinal)
            .ThenBy(item => item.SpawnGeneration)
            .ToList(),
            Cards = (source.Cards ?? new List<ReplayVisibleCardState>())
            .Where(item => item != null)
            .Select(Clone)
            .OrderBy(item => item.OwnerPlayerId, StringComparer.Ordinal)
            .ThenBy(item => item.Zone, StringComparer.Ordinal)
            .ThenBy(item => item.Order)
            .ThenBy(item => item.CardInstanceId, StringComparer.Ordinal)
            .ToList(),
            ZoneCounts = (source.ZoneCounts ?? new List<ReplayVisibleZoneCount>())
            .Where(item => item != null)
            .Select(Clone)
            .OrderBy(item => item.OwnerPlayerId, StringComparer.Ordinal)
            .ThenBy(item => item.Zone, StringComparer.Ordinal)
            .ToList(),
            Intents = (source.Intents ?? new List<ReplayIntentState>())
            .Where(item => item != null)
            .Select(Clone)
            .OrderBy(item => item.ActorId, StringComparer.Ordinal)
            .ThenBy(item => item.SlotIndex)
            .ThenBy(item => item.IntentInstanceId, StringComparer.Ordinal)
            .ToList(),
            Resources = (source.Resources ?? new List<ReplayVisibleResourceState>())
            .Where(item => item != null)
            .Select(Clone)
            .OrderBy(item => item.OwnerPlayerId, StringComparer.Ordinal)
            .ThenBy(item => item.ResourceId, StringComparer.Ordinal)
            .ToList(),
            Extensions = (source.Extensions ?? new List<ReplayVisibleExtensionState>())
            .Where(item => item != null)
            .Select(Clone)
            .OrderBy(item => item.OwnerModId, StringComparer.Ordinal)
            .ThenBy(item => item.TypeId, StringComparer.Ordinal)
            .ThenBy(item => item.InstanceId, StringComparer.Ordinal)
            .ToList()
        };
        return value;
    }

    internal static ReplayEntityState Clone(ReplayEntityState value) => new()
    {
        EntityId = value?.EntityId ?? "",
        DescriptorId = value?.DescriptorId ?? "",
        SpawnGeneration = value?.SpawnGeneration ?? 1,
        Team = value?.Team ?? ReplayTeams.Neutral,
        OwnerPlayerId = value?.OwnerPlayerId ?? "",
        SlotIndex = value?.SlotIndex ?? 0,
        IsPresent = value?.IsPresent ?? false,
        IsAlive = value?.IsAlive ?? false,
        MaxHp = value?.MaxHp ?? 0,
        CurrentHp = value?.CurrentHp ?? 0,
        Defense = value?.Defense ?? 0,
        Buffs = (value?.Buffs ?? new List<ReplayBuffState>())
            .Where(item => item != null)
            .Select(Clone)
            .OrderBy(item => item.InstanceId, StringComparer.Ordinal)
            .ToList()
    };

    internal static ReplayBuffState Clone(ReplayBuffState value) => new()
    {
        InstanceId = value?.InstanceId ?? "",
        DescriptorId = value?.DescriptorId ?? "",
        Level = value?.Level ?? 0,
        UpperBound = value?.UpperBound ?? 0,
        VisibleDuration = value?.VisibleDuration ?? 0
    };

    internal static ReplayIntentState Clone(ReplayIntentState value) => new()
    {
        IntentInstanceId = value?.IntentInstanceId ?? "",
        ActorId = value?.ActorId ?? "",
        DescriptorId = value?.DescriptorId ?? "",
        SlotIndex = value?.SlotIndex ?? 0,
        DisplayValue = value?.DisplayValue ?? "",
        TargetIds = (value?.TargetIds ?? new List<string>())
            .Select(item => item ?? "")
            .OrderBy(item => item, StringComparer.Ordinal)
            .ToList()
    };

    internal static ReplayVisibleCardState Clone(ReplayVisibleCardState value) => new()
    {
        CardInstanceId = value?.CardInstanceId ?? "",
        DescriptorId = value?.DescriptorId ?? "",
        OwnerPlayerId = value?.OwnerPlayerId ?? "",
        Zone = value?.Zone ?? "",
        Order = value?.Order ?? 0,
        DisplayedCost = value?.DisplayedCost ?? 0,
        RenderedName = value?.RenderedName ?? "",
        RenderedDescription = value?.RenderedDescription ?? "",
        EnchantIconResourcePath = value?.EnchantIconResourcePath ?? "",
        IsRevealed = value?.IsRevealed ?? false,
        HasMeasuredLayout = value?.HasMeasuredLayout ?? false,
        CanvasPosition = ReplayFastClone.Vector(value?.CanvasPosition),
        CanvasSize = ReplayFastClone.Vector(value?.CanvasSize),
        RotationZQ16 = value?.RotationZQ16 ?? 0,
        LocalScale = ReplayFastClone.Vector(value?.LocalScale)
    };

    internal static ReplayVisibleZoneCount Clone(ReplayVisibleZoneCount value) => new()
    {
        OwnerPlayerId = value?.OwnerPlayerId ?? "",
        Zone = value?.Zone ?? "",
        Count = value?.Count ?? 0
    };

    internal static ReplayVisibleResourceState Clone(ReplayVisibleResourceState value) => new()
    {
        OwnerPlayerId = value?.OwnerPlayerId ?? "",
        ResourceId = value?.ResourceId ?? "",
        Value = value?.Value ?? 0,
        Maximum = value?.Maximum ?? 0,
        DisplayText = value?.DisplayText ?? "",
        Name = value?.Name ?? "",
        ResourcePath = value?.ResourcePath ?? ""
    };

    internal static ReplayVisibleExtensionState Clone(ReplayVisibleExtensionState value) => new()
    {
        OwnerModId = value?.OwnerModId ?? "",
        TypeId = value?.TypeId ?? "",
        InstanceId = value?.InstanceId ?? "",
        SchemaVersion = value?.SchemaVersion ?? 1,
        DisplayText = value?.DisplayText ?? "",
        PayloadJson = value?.PayloadJson ?? ""
    };
}
