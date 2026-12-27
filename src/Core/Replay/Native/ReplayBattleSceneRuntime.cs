using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Replay.Contract;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aura.Core.Replay.Native;

/// <summary>
/// Owns an isolated native-prefab replay world. Visible state is projected into
/// sanitized HUD/combatant views; observed presentation tracks supply temporal motion.
/// Gameplay managers, scripts, rewards, hooks, and networking are never initialized.
/// </summary>
internal sealed class ReplayBattleSceneRuntime : IDisposable
{
    private readonly GameObject root;
    private readonly ReplayAssetCache assets;
    private readonly ReplayRenderHost renderHost;
    private readonly ReplayVisibleBattleView view;
    private readonly ReplayEffectRuntime effects;
    private bool disposed;
    private long logicalTicks;

    internal ReplayBattleSceneRuntime(ReplayPresentationCapsule presentation, bool includeHud,RenderTexture target,Action<string>? log)
    {
        if (presentation == null) throw new ArgumentNullException(nameof(presentation));
        var extensionIntents = new ReplayExtensionIntentVisuals(path => ReplayResourceResolver.Sprite(path)!=null);
        root = new GameObject("Aura.Core.Replay.BattleWorld");
        Object.DontDestroyOnLoad(root);
        ReplayRenderHost? createdHost = null;
        ReplayAssetCache? createdAssets = null;
        ReplayVisibleBattleView? createdView = null;
        try
        {
            createdAssets = new ReplayAssetCache(Array.Empty<ReplayAsset>(),log);
            assets = createdAssets;
            using var originalArt=new ReplayOriginalArt(assets);

            createdHost = new ReplayRenderHost(root.transform, presentation.Scene,target);
            renderHost = createdHost;
            createdView = new ReplayVisibleBattleView(
                presentation,
                renderHost.CaptureRoot,
                renderHost.CaptureCanvas.transform,
                renderHost.Camera,
                includeHud,
                extensionIntents);
            view = createdView;
            effects = new ReplayEffectRuntime(
                renderHost.CaptureRoot,
                assets,
                presentation.Effects.ToDictionary(item => item.DescriptorId, StringComparer.Ordinal));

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
    internal ReplayOriginalArt BeginArt()=>new(assets);

    internal void Draw() => renderHost.Draw();
    internal Canvas HudCanvas => renderHost.CaptureCanvas;

    internal void Restore(ReplayVisibleState state, ReplayPresentationCheckpoint? checkpoint)
    {
        effects.Clear();
        view.Restore(state, checkpoint);
    }

    internal void ApplyState(ReplayVisibleState state)
    {
        view.ApplyState(state);
    }

    internal void BindBirth(ReplayEntityPresentationBinding birth, ReplayVisibleState state)
        => view.BindEntity(birth, state);

    internal void RestoreTimedPresentationsAt(
        IEnumerable<ReplayJournalEvent> presentationEvents,
        long targetTicks,
        bool includeAudio)
    {
        effects.Clear();
        view.ClearTransientPresentation();
        var ordered = (presentationEvents ?? Array.Empty<ReplayJournalEvent>())
                     .Where(item => ReplayPresentationTiming.EffectiveTimeTicks(item) <= targetTicks)
                     .OrderBy(ReplayPresentationTiming.EffectiveTimeTicks)
                     .ThenBy(item => item.Sequence)
                     .ToList();
        var cameraState = ordered.LastOrDefault(item => item.Presentation?.HasCameraState == true);
        if (cameraState?.Presentation != null) view.ApplyCamera(cameraState.Presentation);
        foreach (var value in ordered)
        {
            var message = value.Presentation;
            if (message == null) continue;
            var start = ReplayPresentationTiming.EffectiveTimeTicks(value);
            var end = start + Math.Max(1L, message.DurationTicks);
            if (value.EventType == ReplayEventTypes.CardMotionPresented && targetTicks < end)
                view.PresentCardMotion(message, start);
            else if ((value.EventType == ReplayEventTypes.ActorAnimationPresented
                      || value.EventType == ReplayEventTypes.HitReactionPresented) && targetTicks < end)
                view.PlayEntityAnimation(message, start);
            else if (value.EventType == ReplayEventTypes.DamageTextPresented && targetTicks < end)
                view.PresentDamageText(message, start);
            else if (value.EventType == ReplayEventTypes.TurnTransitionPresented && targetTicks < end)
                view.PresentTurnTransition(message, start);
            else if (value.EventType == ReplayEventTypes.ExtensionPresented
                     && (message.Persistent || targetTicks < end))
                view.PresentExtension(message, start);
            else if (value.EventType == ReplayEventTypes.EffectPresented)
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
        ReplayJournalEvent value,
        ReplayVisibleState state,
        bool suppressAudio)
    {
        var message = value.Presentation;
        if (message == null) return;
        var start = ReplayPresentationTiming.EffectiveTimeTicks(value);
        switch (value.EventType)
        {
            case ReplayEventTypes.EntityPresented:
            case ReplayEventTypes.EntityPresentationChanged:
                if (message.EntityBinding != null) view.BindEntity(message.EntityBinding, state);
                break;
            case ReplayEventTypes.CardMotionPresented:
                view.PresentCardMotion(message, start);
                break;
            case ReplayEventTypes.ActorAnimationPresented:
            case ReplayEventTypes.HitReactionPresented:
                view.PlayEntityAnimation(message, start);
                break;
            case ReplayEventTypes.DamageTextPresented:
                view.PresentDamageText(message, start);
                break;
            case ReplayEventTypes.TurnTransitionPresented:
                view.PresentTurnTransition(message, start);
                break;
            case ReplayEventTypes.ExtensionPresented:
                view.PresentExtension(message, start);
                break;
            case ReplayEventTypes.EffectPresented:
                effects.Play(message, view.PositionForEntity(
                    message.TargetIds.FirstOrDefault() ?? message.ActorId), start);
                break;
            case ReplayEventTypes.AudioPresented:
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
