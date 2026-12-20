using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Hosting.Modules;
using UnityEngine;
using UnityEngine.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Media;

/// <summary>The RoleBack child survives a change of selection. Its binding is replaced on every visit.</summary>
internal sealed class PortraitView : MonoBehaviour, IDisposable
{
    private Image original = null!;
    private GameEntryUI entry = null!;
    private RawImage surface = null!;
    private Texture2D poster = null!;
    private ResourceLease<Texture2D>? posterLease;
    private MediaResourcePool resources=null!;
    private IReadOnlyDictionary<string,string> atlasDigests=null!;
    private Rect posterUv;
    private PortraitFrame frame;
    private Func<bool, bool> current = null!;
    private Action<string, Exception> warn = null!;
    private Action<string> actual = null!;
    private MediaService.PortraitRule rule = null!;
    private long revision;
    private readonly CancellationTokenSource cancellation = new();
    private Task<Dictionary<string, byte[]>>? loading;
    private IEnumerator<int>? opening;
    private PortraitModel? model;
    private float deadline;
    private bool showing, closed, failed;

    internal bool Retainable => !closed && original != null && entry != null && entry.isActiveAndEnabled && (!failed || showing);
    internal bool Animated { get; private set; }
    internal bool Matches(MediaService.PortraitRule selection, long resources, bool animated)
        => showing && !closed && rule == selection && resources == revision && Animated == animated;

    internal static PortraitView Create(Image original, MediaService.PortraitFiles files,
        MediaService.PortraitRule rule, long revision)
    {
        var node = new GameObject("Aura.CareerPortrait", typeof(RectTransform), typeof(RawImage));
        node.layer = original.gameObject.layer;
        var view = node.AddComponent<PortraitView>();
        try
        {
            view.rule = rule;
            view.revision = revision;
            view.Animated = files.Animated;
            view.original = original;
            view.entry = original.GetComponentInParent<GameEntryUI>(true);
            view.surface = node.GetComponent<RawImage>();
            view.surface.enabled = false;
            view.surface.raycastTarget = false;
            if (files.Animated) view.loading = files.ReadModel(view.cancellation.Token);
            view.resources=files.Resources;
            view.atlasDigests=files.Digests;
            view.posterLease=files.Resources.VerifiedTexture(rule.Spec.Poster.Sha256,files.Poster);
            view.poster=view.posterLease.Value;
            var rect = view.surface.rectTransform;
            rect.SetParent(original.rectTransform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            var layout = files.Layout;
            var size = ((RectTransform)original.transform.parent).rect.size;
            float units = size.x > 0 && size.y > 0
                ? Mathf.Min(size.x / layout.ReferenceWidth, size.y / layout.ReferenceHeight) : 1;
            var frame = view.frame = new PortraitFrame(layout, view.poster.width, view.poster.height);
            rect.anchoredPosition = new Vector2(frame.OffsetX, frame.OffsetY) * units;
            rect.sizeDelta = new Vector2(frame.Width, frame.Height) * (layout.Scale * units);
            view.posterUv = new Rect(frame.Left / frame.CanvasWidth, frame.Bottom / frame.CanvasHeight,
                (float)frame.Width / frame.CanvasWidth, (float)frame.Height / frame.CanvasHeight);
            view.UsePoster();
            return view;
        }
        catch { view.Dispose(); throw; }
    }

    private void UsePoster()
    {
        surface.uvRect = posterUv;
        surface.texture = poster;
    }

    internal void Show(Func<bool, bool> isCurrent, Action<string, Exception> warning, Action<string> observed)
    {
        current = isCurrent;
        warn = warning;
        actual = observed;
        showing = true;
        if (model != null && opening == null)
        {
            model.SetVisible(true);
            if (!model.Ready) UsePoster();
            deadline = Time.realtimeSinceStartup + 3;
        }
        surface.color = original.color;
        surface.enabled = true;
        original.enabled = false;
        actual((surface.texture == poster ? rule.Spec.Poster : rule.Spec.Model).Id.ToString());
    }

    internal void Hide()
    {
        if (!showing) return;
        showing = false;
        if (surface != null) surface.enabled = false;
        if (original != null) original.enabled = true;
        model?.SetVisible(false);
        current = null!;
        warn = null!;
        actual = null!;
    }

    private void LateUpdate()
    {
        if (!showing) return;
        string stage = "Selection";
        try
        {
            bool handover = loading?.IsCompleted == true || opening != null ||
                model != null && model.Ready && surface.texture != model.Surface;
            if (original == null || !current(handover)) { Hide(); return; }
            surface.color = original.color;
            if (loading != null && handover)
            {
                stage = "ModelFiles";
                var task = loading;
                loading = null;
                var bytes = task.GetAwaiter().GetResult();
                model = new PortraitModel();
                opening = model.Open(bytes, rule.Spec, frame,resources,atlasDigests);
            }
            if (model == null) return;
            if (opening != null)
            {
                stage = "ModelOpen";
                using (ExecutionGuard.Restrict(rule.Owner))
                    if (opening.MoveNext()) return;
                opening.Dispose();
                opening = null;
                deadline = Time.realtimeSinceStartup + 3;
            }
            if (surface.texture != model.Surface)
            {
                if (!model.Ready)
                {
                    stage = "Camera";
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("备战立绘摄像机没有出帧。");
                    return;
                }
                stage = "FirstFrame";
                model.VerifyFirstFrame();
                surface.uvRect = new Rect(0, 0, 1, 1);
                surface.texture = model.Surface;
                actual(rule.Spec.Model.Id.ToString());
            }
            stage = "Update";
            using (ExecutionGuard.Restrict(rule.Owner))
                model.Advance(surface.rectTransform, surface.canvas, Time.unscaledDeltaTime);
        }
        catch (Exception error)
        {
            failed = true;
            bool returning = surface.texture != poster;
            UsePoster();
            ReleaseModel();
            warn(stage, error);
            if (returning) actual(rule.Spec.Poster.Id.ToString());
        }
    }

    private void ReleaseModel()
    {
        opening?.Dispose();
        opening = null;
        model?.Dispose();
        model = null;
    }

    private void Close()
    {
        if (closed) return;
        closed = true;
        Hide();
        cancellation.Cancel();
        cancellation.Dispose();
        if (loading != null)
            _ = loading.ContinueWith(t => { _ = t.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        loading = null;
        ReleaseModel();
        posterLease?.Dispose();posterLease=null;
    }

    public void Dispose()
    {
        if (closed) return;
        Close();
        if (this != null) Destroy(gameObject);
    }

    private void OnDisable() => Hide();
    private void OnDestroy() => Close();
}
