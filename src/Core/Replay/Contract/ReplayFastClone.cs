using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Replay.Contract;

internal static class ReplayFastClone
{
    internal static ReplayJournalEvent Event(ReplayJournalEvent value) => new()
    {
        Lane = value.Lane ?? "",
        Sequence = value.Sequence,
        EventId = value.EventId ?? "",
        RoundSequence = value.RoundSequence,
        ActorTurnSequence = value.ActorTurnSequence,
        TransactionId = value.TransactionId ?? "",
        StepOrdinal = value.StepOrdinal,
        CauseEventId = value.CauseEventId ?? "",
        ParentTransactionId = value.ParentTransactionId ?? "",
        TimeTicks = value.TimeTicks,
        AuthorityKind = value.AuthorityKind ?? "",
        IssuerPlayerId = value.IssuerPlayerId ?? "",
        ActorId = value.ActorId ?? "",
        EventType = value.EventType ?? "",
        Entity = value.Entity == null ? null : ReplayStateReducer.Clone(value.Entity),
        EntityId = value.EntityId ?? "",
        SpawnGeneration = value.SpawnGeneration,
        Presentation = value.Presentation == null ? null : Presentation(value.Presentation),
        StateHashBefore = value.StateHashBefore ?? "",
        StateHashAfter = value.StateHashAfter ?? "",
        PreviousLaneEventHash = value.PreviousLaneEventHash ?? "",
        EventHash = value.EventHash ?? ""
    };

    internal static ReplayPresentationMessage Presentation(ReplayPresentationMessage value) => new()
    {
        VisualInstanceId = value.VisualInstanceId,
        CardView = value.CardView == null ? null : ReplayStateReducer.Clone(value.CardView),
        Kind = value.Kind ?? "",
        DescriptorId = value.DescriptorId ?? "",
        ActorId = value.ActorId ?? "",
        TargetIds = (value.TargetIds ?? new List<string>()).Select(item => item ?? "").ToList(),
        SourceInstanceId = value.SourceInstanceId ?? "",
        SourceZone = value.SourceZone ?? "",
        SourceSlot = value.SourceSlot,
        AnimationState = value.AnimationState ?? "",
        EffectDescriptorId = value.EffectDescriptorId ?? "",
        Phase = value.Phase ?? "",
        PhaseOrdinal = value.PhaseOrdinal,
        TruthEventSequence = value.TruthEventSequence,
        DelayTicks = value.DelayTicks,
        DurationTicks = value.DurationTicks,
        Value = value.Value,
        EntityBinding = value.EntityBinding == null ? null : Binding(value.EntityBinding),
        Audio = value.Audio == null ? null : Audio(value.Audio),
        ScreenPosition = Vector(value.ScreenPosition),
        DisplayText = value.DisplayText ?? "",
        FinalDisplayText = value.FinalDisplayText ?? "",
        ExtensionOwnerModId = value.ExtensionOwnerModId ?? "",
        ExtensionTypeId = value.ExtensionTypeId ?? "",
        ExtensionSchemaVersion = value.ExtensionSchemaVersion,
        ExtensionPayloadJson = value.ExtensionPayloadJson ?? "",
        ExtensionEventId = value.ExtensionEventId ?? "",
        OwnerEntityId = value.OwnerEntityId ?? "",
        ResourcePath = value.ResourcePath ?? "",
        TransformSamples = (value.TransformSamples ?? new List<ReplayTransformSample>())
            .Select(item => new ReplayTransformSample
            {
                OffsetTicks = item.OffsetTicks,
                CanvasPosition = Vector(item.CanvasPosition),
                CanvasSize = Vector(item.CanvasSize),
                LocalScale = Vector(item.LocalScale),
                RotationZQ16 = item.RotationZQ16,
                AlphaQ16 = item.AlphaQ16,
                HasMaterialFade = item.HasMaterialFade,
                MaterialFadeQ16 = item.MaterialFadeQ16
            })
            .ToList(),
        WorldTransformSamples = (value.WorldTransformSamples ?? new List<ReplayWorldTransformSample>())
            .Select(item => new ReplayWorldTransformSample
            {
                AttachmentBounds = Bounds(item.AttachmentBounds),
                OffsetTicks = item.OffsetTicks,
                WorldPosition = Vector(item.WorldPosition),
                RootScale = Vector(item.RootScale),
                BodyLocalPosition = Vector(item.BodyLocalPosition),
                BodyLocalScale = Vector(item.BodyLocalScale),
                SortingLayerName = item.SortingLayerName ?? "",
                SortingOrder = item.SortingOrder
            })
            .ToList(),
        Persistent = value.Persistent,
        HasCameraState = value.HasCameraState,
        CameraPosition = Vector(value.CameraPosition),
        CameraRotation = Vector(value.CameraRotation),
        CameraOrthographicSizeQ16 = value.CameraOrthographicSizeQ16
    };

    internal static ReplayEntityPresentationBinding Binding(ReplayEntityPresentationBinding value) => new()
    {
        AttachmentBounds = Bounds(value.AttachmentBounds),
        EntityId = value.EntityId ?? "",
        SpawnGeneration = value.SpawnGeneration,
        DescriptorId = value.DescriptorId ?? "",
        HasMeasuredLayout = value.HasMeasuredLayout,
        WorldPosition = Vector(value.WorldPosition),
        WorldEulerAngles = Vector(value.WorldEulerAngles),
        RootScale = Vector(value.RootScale),
        BodyLocalPosition = Vector(value.BodyLocalPosition),
        BodyLocalEulerAngles = Vector(value.BodyLocalEulerAngles),
        BodyLocalScale = Vector(value.BodyLocalScale),
        HeadLocalPosition = Vector(value.HeadLocalPosition),
        BottomLocalPosition = Vector(value.BottomLocalPosition),
        CenterLocalPosition = Vector(value.CenterLocalPosition),
        StatusBarSize = Vector(value.StatusBarSize),
        HudScaleQ16 = value.HudScaleQ16,
        SortingLayerName = value.SortingLayerName ?? "",
        SortingOrder = value.SortingOrder,
        FlipX = value.FlipX,
        Color = Color(value.Color),
        CustomPresentation = value.CustomPresentation == null ? null : Custom(value.CustomPresentation)
    };

    internal static ReplayCustomEntityPresentation Custom(ReplayCustomEntityPresentation value) => new()
    {
        OwnerModId = value.OwnerModId ?? "",
        SchemaVersion = value.SchemaVersion,
        PresentationMode = value.PresentationMode ?? "",
        OwnerEntityId = value.OwnerEntityId ?? "",
        ReferenceHeightPixels = value.ReferenceHeightPixels,
        HorizontalOverlapQ16 = value.HorizontalOverlapQ16,
        SortingOrderOffset = value.SortingOrderOffset,
        HudMode = value.HudMode ?? "",
        HudScaleQ16 = value.HudScaleQ16,
        HudRotationQ16 = value.HudRotationQ16,
        BadgeIconResourcePath = value.BadgeIconResourcePath ?? "",
        BadgeText = value.BadgeText ?? "",
        AttackFocusTravelPixels = value.AttackFocusTravelPixels,
        InterferenceFocusTravelPixels = value.InterferenceFocusTravelPixels,
        SupportFocusTravelPixels = value.SupportFocusTravelPixels
    };

    internal static ReplayAudioCue Audio(ReplayAudioCue value) => new()
    {
        AssetSha256 = value.AssetSha256 ?? "",
        ResourcePath = value.ResourcePath ?? "",
        ProviderId = value.ProviderId ?? "",
        Kind = value.Kind ?? "",
        Bus = value.Bus ?? "",
        StartSample = value.StartSample,
        SourceOffsetSample = value.SourceOffsetSample,
        DurationSamples = value.DurationSamples,
        GainQ16 = value.GainQ16,
        PanQ16 = value.PanQ16,
        PlaybackRateQ16 = value.PlaybackRateQ16,
        LoopStartSample = value.LoopStartSample,
        LoopEndSample = value.LoopEndSample,
        FadeInSamples = value.FadeInSamples,
        FadeOutSamples = value.FadeOutSamples
    };

    internal static ReplayVector2Q16 Vector(ReplayVector2Q16? value) => new()
    {
        X = value?.X ?? 0,
        Y = value?.Y ?? 0
    };

    internal static ReplayBoundsQ16? Bounds(ReplayBoundsQ16? value) => value == null ? null : new()
    {
        Center = Vector(value.Center), Size = Vector(value.Size)
    };

    internal static ReplayVector3Q16 Vector(ReplayVector3Q16? value) => new()
    {
        X = value?.X ?? 0,
        Y = value?.Y ?? 0,
        Z = value?.Z ?? 0
    };

    internal static ReplayColorQ8 Color(ReplayColorQ8? value) => new()
    {
        R = value?.R ?? 0,
        G = value?.G ?? 0,
        B = value?.B ?? 0,
        A = value?.A ?? 0
    };
}
