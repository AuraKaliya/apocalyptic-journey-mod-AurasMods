using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using System.Linq;

namespace Aura.Core.Replay.Contract;

internal static class ReplayProtocol
{
    internal const long TimebaseTicksPerSecond = 1_000_000L;
}

internal static class ReplayLimits
{
    internal const int MaximumFramesPerAnimation = 4_096;
}

internal static class ReplayJournalLanes
{
    internal const string Truth = "Truth";
    internal const string Presentation = "Presentation";
}

internal static class ReplayEventTypes
{
    internal const string EntityPresented = "EntityPresented";
    internal const string EntityPresentationChanged = "EntityPresentationChanged";
    internal const string ActorAnimationPresented = "ActorAnimationPresented";
    internal const string EffectPresented = "EffectPresented";
    internal const string HitReactionPresented = "HitReactionPresented";
    internal const string AudioPresented = "AudioPresented";
    internal const string CardMotionPresented = "CardMotionPresented";
    internal const string DamageTextPresented = "DamageTextPresented";
    internal const string TurnTransitionPresented = "TurnTransitionPresented";
    internal const string ExtensionPresented = "ExtensionPresented";
}

internal static class ReplayPresentationTiming
{
    internal static long EffectiveTimeTicks(ReplayJournalEvent value)
    {
        if (value == null) return 0L;
        var delay = value.Lane == ReplayJournalLanes.Presentation
            ? Math.Max(0L, value.Presentation?.DelayTicks ?? 0L)
            : 0L;
        return value.TimeTicks > long.MaxValue - delay ? long.MaxValue : value.TimeTicks + delay;
    }
}

internal static class ReplayTeams
{
    internal const string Friendly = "Friendly";
    internal const string Enemy = "Enemy";
    internal const string Neutral = "Neutral";
}

internal static class ReplayEntityArchetypes
{
    internal const string PlayerCombatant = "PlayerCombatant";
    internal const string EnemyCombatant = "EnemyCombatant";
    internal const string AlliedCombatant = "AlliedCombatant";
    internal const string NeutralCombatant = "NeutralCombatant";
}

internal sealed class ReplayContentProvenance
{
    public string OwnerModId { get; set; } = "Witch";

    public string ContentKind { get; set; } = "";

    public string StableContentId { get; set; } = "";

    public string SourceVersion { get; set; } = "";
}

internal sealed class ReplayVisibleState
{
    public string LevelId { get; set; } = "";

    public string PerspectivePlayerId { get; set; } = "";

    public string BattlePhase { get; set; } = "Bootstrap";

    public int RoundSequence { get; set; }

    public int ActorTurnSequence { get; set; }

    public string ActiveActorId { get; set; } = "";

    public string Outcome { get; set; } = "";

    public long StateVersion { get; set; }

    public List<ReplayEntityState> Entities { get; set; } = new();

    public List<ReplayVisibleCardState> Cards { get; set; } = new();

    public List<ReplayVisibleZoneCount> ZoneCounts { get; set; } = new();

    public List<ReplayIntentState> Intents { get; set; } = new();

    public List<ReplayVisibleResourceState> Resources { get; set; } = new();

    public List<ReplayVisibleExtensionState> Extensions { get; set; } = new();
}

internal sealed class ReplayEntityState
{
    public string EntityId { get; set; } = "";

    public string DescriptorId { get; set; } = "";

    public int SpawnGeneration { get; set; } = 1;

    public string Team { get; set; } = ReplayTeams.Neutral;

    public string OwnerPlayerId { get; set; } = "";

    public int SlotIndex { get; set; }

    public bool IsPresent { get; set; } = true;

    public bool IsAlive { get; set; } = true;

    public int MaxHp { get; set; }

    public int CurrentHp { get; set; }

    public int Defense { get; set; }

    public List<ReplayBuffState> Buffs { get; set; } = new();
}

internal sealed class ReplayBuffState
{
    public string InstanceId { get; set; } = "";

    public string DescriptorId { get; set; } = "";

    public int Level { get; set; }

    public int UpperBound { get; set; }

    public int VisibleDuration { get; set; }
}

internal sealed class ReplayVisibleCardState
{
    public string CardInstanceId { get; set; } = "";

    public string DescriptorId { get; set; } = "";

    public string OwnerPlayerId { get; set; } = "";

    public string Zone { get; set; } = "";

    public int Order { get; set; }

    public int DisplayedCost { get; set; }

    public string RenderedName { get; set; } = "";

    public string RenderedDescription { get; set; } = "";

    public string EnchantIconResourcePath { get; set; } = "";

    public bool IsRevealed { get; set; } = true;

    public bool HasMeasuredLayout { get; set; }

    public ReplayVector2Q16 CanvasPosition { get; set; } = new();

    public ReplayVector2Q16 CanvasSize { get; set; } = new();

    public int RotationZQ16 { get; set; }

    public ReplayVector3Q16 LocalScale { get; set; } = ReplayVector3Q16.One();
}

internal sealed class ReplayVisibleZoneCount
{
    public string OwnerPlayerId { get; set; } = "";

    public string Zone { get; set; } = "";

    public int Count { get; set; }
}

internal sealed class ReplayIntentState
{
    public string IntentInstanceId { get; set; } = "";

    public string ActorId { get; set; } = "";

    public string DescriptorId { get; set; } = "";

    public int SlotIndex { get; set; }

    public string DisplayValue { get; set; } = "";

    public List<string> TargetIds { get; set; } = new();
}

internal sealed class ReplayVisibleResourceState
{
    public string OwnerPlayerId { get; set; } = "";

    public string ResourceId { get; set; } = "";

    public int Value { get; set; }

    public int Maximum { get; set; }

    public string DisplayText { get; set; } = "";

    public string Name { get; set; } = "";

    public string ResourcePath { get; set; } = "";
}

internal sealed class ReplayVisibleExtensionState
{
    public string OwnerModId { get; set; } = "";

    public string TypeId { get; set; } = "";

    public string InstanceId { get; set; } = "";

    public int SchemaVersion { get; set; } = 1;

    public string DisplayText { get; set; } = "";

    public string PayloadJson { get; set; } = "";
}

internal sealed class ReplayJournalEvent
{
    public string Lane { get; set; } = ReplayJournalLanes.Truth;

    public long Sequence { get; set; }

    public string EventId { get; set; } = "";

    public int RoundSequence { get; set; }

    public int ActorTurnSequence { get; set; }

    public string TransactionId { get; set; } = "";

    public int StepOrdinal { get; set; }

    public string CauseEventId { get; set; } = "";

    public string ParentTransactionId { get; set; } = "";

    public long TimeTicks { get; set; }

    public string AuthorityKind { get; set; } = "Host";

    public string IssuerPlayerId { get; set; } = "";

    public string ActorId { get; set; } = "";

    public string EventType { get; set; } = "";

    public ReplayEntityState? Entity { get; set; }

    public string EntityId { get; set; } = "";

    public int SpawnGeneration { get; set; }

    public ReplayPresentationMessage? Presentation { get; set; }

    public string StateHashBefore { get; set; } = "";

    public string StateHashAfter { get; set; } = "";

    public string PreviousLaneEventHash { get; set; } = "";

    public string EventHash { get; set; } = "";
}

internal sealed class ReplayPresentationMessage
{
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public ReplayVisibleCardState? CardView { get; set; }
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? VisualInstanceId { get; set; }
    public string Kind { get; set; } = "";

    public string DescriptorId { get; set; } = "";

    public string ActorId { get; set; } = "";

    public List<string> TargetIds { get; set; } = new();

    public string SourceInstanceId { get; set; } = "";

    public string SourceZone { get; set; } = "";

    public int SourceSlot { get; set; } = -1;

    public string AnimationState { get; set; } = "";

    public string EffectDescriptorId { get; set; } = "";

    public string Phase { get; set; } = "";

    public int PhaseOrdinal { get; set; }

    public long TruthEventSequence { get; set; }

    public long DelayTicks { get; set; }

    public long DurationTicks { get; set; }

    public long Value { get; set; }

    public ReplayEntityPresentationBinding? EntityBinding { get; set; }

    public ReplayAudioCue? Audio { get; set; }

    public ReplayVector2Q16 ScreenPosition { get; set; } = new();

    public string DisplayText { get; set; } = "";

    public string FinalDisplayText { get; set; } = "";

    public string ExtensionOwnerModId { get; set; } = "";

    public string ExtensionTypeId { get; set; } = "";

    public int ExtensionSchemaVersion { get; set; } = 1;

    public string ExtensionPayloadJson { get; set; } = "";

    public string ExtensionEventId { get; set; } = "";

    public string OwnerEntityId { get; set; } = "";

    public string ResourcePath { get; set; } = "";

    public List<ReplayTransformSample> TransformSamples { get; set; } = new();

    public List<ReplayWorldTransformSample> WorldTransformSamples { get; set; } = new();

    public bool Persistent { get; set; }

    public bool HasCameraState { get; set; }

    public ReplayVector3Q16 CameraPosition { get; set; } = new();

    public ReplayVector3Q16 CameraRotation { get; set; } = new();

    public int CameraOrthographicSizeQ16 { get; set; }
}

internal sealed class ReplayTransformSample
{
    public long OffsetTicks { get; set; }
    public ReplayVector2Q16 CanvasPosition { get; set; } = new();
    public ReplayVector2Q16 CanvasSize { get; set; } = new();
    public ReplayVector3Q16 LocalScale { get; set; } = ReplayVector3Q16.One();
    public int RotationZQ16 { get; set; }
    public int AlphaQ16 { get; set; } = 65_536;
    public bool HasMaterialFade { get; set; }
    public int MaterialFadeQ16 { get; set; }
}

internal sealed class ReplayWorldTransformSample
{
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public ReplayBoundsQ16? AttachmentBounds { get; set; }
    public long OffsetTicks { get; set; }
    public ReplayVector3Q16 WorldPosition { get; set; } = new();
    public ReplayVector3Q16 RootScale { get; set; } = ReplayVector3Q16.One();
    public ReplayVector3Q16 BodyLocalPosition { get; set; } = new();
    public ReplayVector3Q16 BodyLocalScale { get; set; } = ReplayVector3Q16.One();
    public string SortingLayerName { get; set; } = "Default";
    public int SortingOrder { get; set; }
}

internal sealed class ReplayAudioCue
{
    public string AssetSha256 { get; set; } = "";

    public string ResourcePath { get; set; } = "";

    public string ProviderId { get; set; } = "";

    public string Kind { get; set; } = "";

    public string Bus { get; set; } = "Effect";

    public long StartSample { get; set; }

    public long SourceOffsetSample { get; set; }

    public long DurationSamples { get; set; }

    public int GainQ16 { get; set; } = 65_536;

    public int PanQ16 { get; set; }

    public int PlaybackRateQ16 { get; set; } = 65_536;

    public long LoopStartSample { get; set; }

    public long LoopEndSample { get; set; }

    public long FadeInSamples { get; set; }

    public long FadeOutSamples { get; set; }
}

internal sealed class ReplayPresentationCheckpoint
{
    public long EventSequence { get; set; }

    public long TimeTicks { get; set; }

    public string LastPresentationEventHash { get; set; } = "";

    public string SceneDescriptorId { get; set; } = "scene";

    public List<ReplayEntityPresentationBinding> EntityBindings { get; set; } = new();

    public List<ReplayEntityViewState> EntityViews { get; set; } = new();

    public string CheckpointSha256 { get; set; } = "";
}

internal sealed class ReplayEntityViewState
{
    public string EntityId { get; set; } = "";

    public int SpawnGeneration { get; set; }

    public string AnimationState { get; set; } = "Idle";

    public int FrameIndex { get; set; }

    public long AnimationStartedTicks { get; set; }

    public long AnimationEndsTicks { get; set; }
}

internal sealed class ReplayPresentationCapsule
{
    public ReplaySceneDescriptor Scene { get; set; } = new();

    public ReplayUiTemplateDescriptor Ui { get; set; } = new();

    public List<ReplayEntityDescriptor> Entities { get; set; } = new();

    public List<ReplayCardDescriptor> Cards { get; set; } = new();

    public List<ReplayBuffDescriptor> Buffs { get; set; } = new();

    public List<ReplayIntentDescriptor> Intents { get; set; } = new();

    public List<ReplayEffectDescriptor> Effects { get; set; } = new();

    public List<ReplayPresentationModuleRequirement> Modules { get; set; } = new();
}

internal sealed class ReplayPresentationModuleRequirement
{
    public string OwnerModId { get; set; } = "";
    public string TypeId { get; set; } = "";
    public int SchemaVersion { get; set; } = 1;
    public string Portability { get; set; } = "Portable";
    public string BuildIdentity { get; set; } = "";
    public string RendererCapability { get; set; } = "";
}

internal sealed class ReplaySceneDescriptor
{
    public string DescriptorId { get; set; } = "scene";

    public int ReferenceWidth { get; set; } = 1920;

    public int ReferenceHeight { get; set; } = 1080;

    public string BackgroundAssetSha256 { get; set; } = "";

    public ReplayColorQ8 ClearColor { get; set; } = new() { R = 10, G = 12, B = 18, A = 255 };

    public int CameraOrthographicSizeQ16 { get; set; } = 5 * 65_536;

    public ReplayVector3Q16 CameraPosition { get; set; } = new() { Z = -10 * 65_536 };

    public ReplayVector3Q16 CameraRotation { get; set; } = new();

    public bool CameraOrthographic { get; set; } = true;

    public int CameraFieldOfViewQ16 { get; set; } = 60 * 65_536;

    public string SceneResourcePath { get; set; } = "";

    public string SceneResourceId { get; set; } = "";

}

internal sealed class ReplayUiTemplateDescriptor
{
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? DecisionTimingContract { get; set; }

    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public string? HandPresentationContract { get; set; }
    public string FightUiResourcePath { get; set; } = "UI/FightUI";

    public string StatusBarResourcePath { get; set; } = "UI/StatusBarUI";

    public string HpItemResourcePath { get; set; } = "UI/HpItem";

    public string BuffBarResourcePath { get; set; } = "UI/BuffBarUI";

    public string BuffItemResourcePath { get; set; } = "UI/BuffItem";

    public string ActionContentResourcePath { get; set; } = "UI/ActionContent";

    public string ActionItemResourcePath { get; set; } = "UI/ActionMsg";

    public string CardItemResourcePath { get; set; } = "UI/CardItem";

    public string CloneMode { get; set; } = "NativePrefabSanitized";
}

internal sealed class ReplayEntityDescriptor
{
    public string DescriptorId { get; set; } = "";

    public string Archetype { get; set; } = ReplayEntityArchetypes.NeutralCombatant;

    public ReplayContentProvenance Provenance { get; set; } = new();

    public string Name { get; set; } = "";

    public string Subtitle { get; set; } = "";

    public string NativePrefabResourcePath { get; set; } = "";

    public string IdleResourcePath { get; set; } = "";

    public string PortraitResourcePath { get; set; } = "";

    public List<ReplayAnimationDescriptor> Animations { get; set; } = new();

    public string SafeActionProfile { get; set; } = "default";
}

internal sealed class ReplayEntityPresentationBinding
{
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    public ReplayBoundsQ16? AttachmentBounds { get; set; }
    public string EntityId { get; set; } = "";

    public int SpawnGeneration { get; set; } = 1;

    public string DescriptorId { get; set; } = "";

    public bool HasMeasuredLayout { get; set; }

    public ReplayVector3Q16 WorldPosition { get; set; } = new();

    public ReplayVector3Q16 WorldEulerAngles { get; set; } = new();

    public ReplayVector3Q16 RootScale { get; set; } = ReplayVector3Q16.One();

    public ReplayVector3Q16 BodyLocalPosition { get; set; } = new();

    public ReplayVector3Q16 BodyLocalEulerAngles { get; set; } = new();

    public ReplayVector3Q16 BodyLocalScale { get; set; } = ReplayVector3Q16.One();

    public ReplayVector3Q16 HeadLocalPosition { get; set; } = new();

    public ReplayVector3Q16 BottomLocalPosition { get; set; } = new();

    public ReplayVector3Q16 CenterLocalPosition { get; set; } = new();

    public ReplayVector2Q16 StatusBarSize { get; set; } = new()
    {
        X = 280 * 65_536,
        Y = 78 * 65_536
    };

    public int HudScaleQ16 { get; set; } = 65_536;

    public string SortingLayerName { get; set; } = "Default";

    public int SortingOrder { get; set; }

    public bool FlipX { get; set; }

    public ReplayColorQ8 Color { get; set; } = new() { R = 255, G = 255, B = 255, A = 255 };

    public ReplayCustomEntityPresentation? CustomPresentation { get; set; }
}

internal sealed class ReplayCustomEntityPresentation
{
    public string OwnerModId { get; set; } = "";
    public int SchemaVersion { get; set; } = 1;
    public string PresentationMode { get; set; } = "WorldEntity";
    public string OwnerEntityId { get; set; } = "";
    public int ReferenceHeightPixels { get; set; }
    public int HorizontalOverlapQ16 { get; set; }
    public int SortingOrderOffset { get; set; }
    public string HudMode { get; set; } = "NativeHorizontal";
    public int HudScaleQ16 { get; set; } = 65_536;
    public int HudRotationQ16 { get; set; }
    public string BadgeIconResourcePath { get; set; } = "";
    public string BadgeText { get; set; } = "";
    public int AttackFocusTravelPixels { get; set; }
    public int InterferenceFocusTravelPixels { get; set; }
    public int SupportFocusTravelPixels { get; set; }
}

internal sealed class ReplayBoundsQ16
{
    public ReplayVector3Q16 Center { get; set; } = new();
    public ReplayVector3Q16 Size { get; set; } = new();
}

internal sealed class ReplayAnimationDescriptor
{
    public string State { get; set; } = "Idle";

    public string ResourcePath { get; set; } = "";

    public long FrameDurationTicks { get; set; } = 120_000L;

    public bool Loop { get; set; } = true;

    public string Direction { get; set; } = "Left";

    public string Size { get; set; } = "Normal";

    public int YOffsetQ16 { get; set; }

    public int FightYOffsetQ16 { get; set; }

    public int FightXOffsetQ16 { get; set; }

    public int TargetScaleQ16 { get; set; } = 65_536;

    public string SoundResourcePath { get; set; } = "";

    public List<string> FrameNames { get; set; } = new();

    public List<ReplaySpriteFrame> Frames { get; set; } = new();
}

internal sealed class ReplaySpriteFrame
{
    public string AssetSha256 { get; set; } = "";

    public int RectX { get; set; }

    public int RectY { get; set; }

    public int RectWidth { get; set; }

    public int RectHeight { get; set; }

    public int PivotXQ16 { get; set; } = 32_768;

    public int PivotYQ16 { get; set; } = 32_768;

    public int PixelsPerUnitQ16 { get; set; } = 100 * 65_536;

    public ReplayVector4Q16 Border { get; set; } = new();
}

internal sealed class ReplayCardDescriptor
{
    public string DescriptorId { get; set; } = "";

    public ReplayContentProvenance Provenance { get; set; } = new();

    public string Name { get; set; } = "";

    public string Description { get; set; } = "";

    public string Tag { get; set; } = "";

    public string CostFormat { get; set; } = "{0}";

    public string ArtworkAssetSha256 { get; set; } = "";

    public string FrameAssetSha256 { get; set; } = "";

    public string ThemeProfile { get; set; } = "default";

    public string SkinId { get; set; } = "";

    public string ResolvedSkinFrameResourcePath { get; set; } = "";

    public string ResolvedSkinBackgroundResourcePath { get; set; } = "";

    public string DynamicEffectId { get; set; } = "";

    public string DynamicEffectParametersJson { get; set; } = "";

    public bool NativeVisualTemplateRequired { get; set; } = true;

    public ReplayColorQ8 AccentColor { get; set; } = new() { R = 210, G = 210, B = 220, A = 255 };

    public string NativeCardType { get; set; } = "Common";

    public string NativeResourcePath { get; set; } = "UI/CardItem";

    public string IconResourcePath { get; set; } = "";

    public string FrameResourcePath { get; set; } = "";

    public string Rarity { get; set; } = "1";
}

internal sealed class ReplayBuffDescriptor
{
    public string DescriptorId { get; set; } = "";

    public ReplayContentProvenance Provenance { get; set; } = new();

    public string Name { get; set; } = "";

    public string Description { get; set; } = "";

    public string IconAssetSha256 { get; set; } = "";

    public string IconResourcePath { get; set; } = "";

    public string LevelFormat { get; set; } = "{0}";

    public string Type { get; set; } = "";

    public int SortOrder { get; set; } = 100;
}

internal sealed class ReplayIntentDescriptor
{
    public string DescriptorId { get; set; } = "";

    public ReplayContentProvenance Provenance { get; set; } = new();

    public string Name { get; set; } = "";

    public string Description { get; set; } = "";

    public string IconAssetSha256 { get; set; } = "";

    public string IconResourcePath { get; set; } = "";

    public string BackIconResourcePath { get; set; } = "";

    public string TargetFormat { get; set; } = "{0}";
}

internal sealed class ReplayEffectDescriptor
{
    public string DescriptorId { get; set; } = "";

    public string ResourcePath { get; set; } = "";

    public string Primitive { get; set; } = "SpriteSequence";

    public List<ReplaySpriteFrame> Frames { get; set; } = new();

    public int FramesPerSecondQ16 { get; set; } = 12 * 65_536;

    public long DurationTicks { get; set; }

    public ReplayColorQ8 Color { get; set; } = new() { R = 255, G = 255, B = 255, A = 255 };
}

internal sealed class ReplayAsset
{
    public string Sha256 { get; set; } = "";

    public string MediaType { get; set; } = "";

    public string Extension { get; set; } = "";

    public string Usage { get; set; } = "";

    public long ByteLength { get; set; }

    public int Width { get; set; }

    public int Height { get; set; }

    public int SampleRate { get; set; }

    public int Channels { get; set; }

    public long SampleFrames { get; set; }

    public bool Required { get; set; } = true;

    [JsonIgnore]
    public byte[] Payload { get; set; } = Array.Empty<byte>();
}

internal sealed class ReplayVector2Q16
{
    public int X { get; set; }

    public int Y { get; set; }
}

internal sealed class ReplayVector3Q16
{
    public int X { get; set; }

    public int Y { get; set; }

    public int Z { get; set; }

    internal static ReplayVector3Q16 One() => new() { X = 65_536, Y = 65_536, Z = 65_536 };
}

internal sealed class ReplayVector4Q16
{
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    public int W { get; set; }
}

internal sealed class ReplayColorQ8
{
    public byte R { get; set; }

    public byte G { get; set; }

    public byte B { get; set; }

    public byte A { get; set; } = 255;
}
