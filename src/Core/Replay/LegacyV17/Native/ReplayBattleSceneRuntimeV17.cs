using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aura.Core.Replay.LegacyV17.Native;

/// <summary>
/// Owns an isolated native-prefab replay world. Visible state is projected into
/// sanitized HUD/combatant views; observed presentation tracks supply temporal motion.
/// Gameplay managers, scripts, rewards, hooks, and networking are never initialized.
/// </summary>
internal sealed class ReplayBattleSceneRuntimeV17 : IDisposable
{
    private readonly GameObject root;
    private readonly ReplayAssetCacheV17 assets;
    private readonly ReplayRenderHostV17 renderHost;
    private readonly ReplayVisibleBattleViewV17 view;
    private readonly ReplayEffectRuntimeV17 effects;
    private bool disposed;
    private long logicalTicks;

    internal ReplayBattleSceneRuntimeV17(ReplayDocumentV17 document, bool includeHud,RenderTexture target)
    {
        if (document == null) throw new ArgumentNullException(nameof(document));
        var extensionIntents = new ReplayExtensionIntentVisualsV17(path => ReplayResourceResolverV17.Sprite(path)!=null);
        root = new GameObject("Aura.Core.Replay.BattleWorldV17");
        Object.DontDestroyOnLoad(root);
        ReplayRenderHostV17? createdHost = null;
        ReplayAssetCacheV17? createdAssets = null;
        ReplayVisibleBattleViewV17? createdView = null;
        try
        {
            createdAssets = new ReplayAssetCacheV17(document.Assets);
            assets = createdAssets;
            using var originalArt=new V17OriginalArt(assets);

            createdHost = new ReplayRenderHostV17(root.transform, document.Presentation.Scene,target);
            renderHost = createdHost;
            createdView = new ReplayVisibleBattleViewV17(
                document.Presentation,
                renderHost.CaptureRoot,
                renderHost.CaptureCanvas.transform,
                renderHost.Camera,
                includeHud,
                extensionIntents);
            view = createdView;
            effects = new ReplayEffectRuntimeV17(
                renderHost.CaptureRoot,
                assets,
                document.Presentation.Effects.ToDictionary(item => item.DescriptorId, StringComparer.Ordinal));

        }
        catch
        {
            root.SetActive(false);
            try { createdView?.Dispose(); }
            finally
            {
                try { createdHost?.Dispose(); }
                finally
                {
                    try { createdAssets?.Dispose(); }
                    finally { Object.Destroy(root); }
                }
            }
            throw;
        }
    }

    internal void SetWorldActive(bool enabled) => root.SetActive(enabled);
    internal V17OriginalArt BeginArt()=>new(assets);

    internal void Draw() => renderHost.Draw();
    internal Canvas HudCanvas => renderHost.CaptureCanvas;

    internal void Restore(ReplayVisibleStateV17 state, ReplayPresentationCheckpointV17? checkpoint)
    {
        effects.Clear();
        view.Restore(state, checkpoint);
    }

    internal void ApplyState(ReplayVisibleStateV17 state)
    {
        view.ApplyState(state);
    }

    internal void BindBirth(ReplayEntityPresentationBindingV17 birth, ReplayVisibleStateV17 state)
        => view.BindEntity(birth, state);

    internal void RestoreTimedPresentationsAt(
        IEnumerable<ReplayJournalEventV17> presentationEvents,
        long targetTicks,
        bool includeAudio)
    {
        effects.Clear();
        view.ClearTransientPresentation();
        var ordered = (presentationEvents ?? Array.Empty<ReplayJournalEventV17>())
                     .Where(item => ReplayPresentationTimingV17.EffectiveTimeTicks(item) <= targetTicks)
                     .OrderBy(ReplayPresentationTimingV17.EffectiveTimeTicks)
                     .ThenBy(item => item.Sequence)
                     .ToList();
        var cameraState = ordered.LastOrDefault(item => item.Presentation?.HasCameraState == true);
        if (cameraState?.Presentation != null) view.ApplyCamera(cameraState.Presentation);
        foreach (var value in ordered)
        {
            var message = value.Presentation;
            if (message == null) continue;
            var start = ReplayPresentationTimingV17.EffectiveTimeTicks(value);
            var end = start + Math.Max(1L, message.DurationTicks);
            if (value.EventType == ReplayEventTypesV17.CardMotionPresented && targetTicks < end)
                view.PresentCardMotion(message, start);
            else if ((value.EventType == ReplayEventTypesV17.ActorAnimationPresented
                      || value.EventType == ReplayEventTypesV17.HitReactionPresented) && targetTicks < end)
                view.PlayEntityAnimation(message, start);
            else if (value.EventType == ReplayEventTypesV17.DamageTextPresented && targetTicks < end)
                view.PresentDamageText(message, start);
            else if (value.EventType == ReplayEventTypesV17.TurnTransitionPresented && targetTicks < end)
                view.PresentTurnTransition(message, start);
            else if (value.EventType == ReplayEventTypesV17.ExtensionPresented
                     && (message.Persistent || targetTicks < end))
                view.PresentExtension(message, start);
            else if (value.EventType == ReplayEventTypesV17.EffectPresented)
            {
                var duration = Math.Max(120_000L, message.DurationTicks);
                if (start <= targetTicks && targetTicks < start + duration)
                    effects.Play(message, view.PositionForEntity(
                        message.TargetIds.FirstOrDefault() ?? message.ActorId), start);
            }

        }
        Tick(targetTicks);
    }

    internal void ApplyPresentation(
        ReplayJournalEventV17 value,
        ReplayVisibleStateV17 state,
        bool suppressAudio)
    {
        var message = value.Presentation;
        if (message == null) return;
        var start = ReplayPresentationTimingV17.EffectiveTimeTicks(value);
        switch (value.EventType)
        {
            case ReplayEventTypesV17.EntityPresented:
            case ReplayEventTypesV17.EntityPresentationChanged:
                if (message.EntityBinding != null) view.BindEntity(message.EntityBinding, state);
                break;
            case ReplayEventTypesV17.CardMotionPresented:
                view.PresentCardMotion(message, start);
                break;
            case ReplayEventTypesV17.ActorAnimationPresented:
            case ReplayEventTypesV17.HitReactionPresented:
                view.PlayEntityAnimation(message, start);
                break;
            case ReplayEventTypesV17.DamageTextPresented:
                view.PresentDamageText(message, start);
                break;
            case ReplayEventTypesV17.TurnTransitionPresented:
                view.PresentTurnTransition(message, start);
                break;
            case ReplayEventTypesV17.ExtensionPresented:
                view.PresentExtension(message, start);
                break;
            case ReplayEventTypesV17.EffectPresented:
                effects.Play(message, view.PositionForEntity(
                    message.TargetIds.FirstOrDefault() ?? message.ActorId), start);
                break;
            case ReplayEventTypesV17.AudioPresented:
                break;
        }
    }

    internal void Tick(long logicalTicks)
    {
        this.logicalTicks = logicalTicks;
        view.Tick(logicalTicks);
        effects.Tick(logicalTicks);
    }

    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        Exception? failure = null;
        void Cleanup(Action action)
        {
            try { action(); }
            catch (Exception ex) { failure ??= ex; }
        }

        Cleanup(view.Dispose);
        Cleanup(effects.Dispose);
        Cleanup(assets.Dispose);
        Cleanup(renderHost.Dispose);
        Cleanup(() => { if (root != null) Object.Destroy(root); });
        if (failure != null)
            throw new InvalidOperationException("Replay battle world teardown was incomplete.", failure);
    }
}
