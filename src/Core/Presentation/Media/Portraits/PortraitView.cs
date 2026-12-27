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

/// <summary>One poster/model binding, shown either on a UI image or beside a world sprite.</summary>
internal sealed class PortraitView : MonoBehaviour, IDisposable
{
    private Image original = null!;
    private bool restoreOriginal;
    private GameEntryUI entry = null!;
    private RawImage surface = null!;
    internal WorldPortrait? World { get; private set; }
    private Texture displayed = null!;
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

    private void Load(MediaService.PortraitFiles files, MediaService.PortraitRule selection, long version)
    {
        rule = selection;
        revision = version;
        Animated = files.Animated;
        if (Animated) loading = files.ReadModel(cancellation.Token);
        resources = files.Resources;
        atlasDigests = files.Digests;
        posterLease = resources.VerifiedTexture(rule.Spec.Poster.Sha256, files.Poster);
        poster = posterLease.Value;
        frame = new PortraitFrame(files.Layout, poster.width, poster.height);
        posterUv = new Rect(frame.Left / frame.CanvasWidth, frame.Bottom / frame.CanvasHeight,
            (float)frame.Width / frame.CanvasWidth, (float)frame.Height / frame.CanvasHeight);
    }

    internal static PortraitView CreateWorld(SpriteRenderer role, MediaService.PortraitFiles files,
        MediaService.PortraitRule rule, long revision)
    {
        var node = new GameObject("Aura." + rule.Spec.Career) { layer = role.gameObject.layer };
        node.transform.SetParent(role.transform, false);
        var view = node.AddComponent<PortraitView>();
        try
        {
            view.Load(files, rule, revision);
            view.World = new WorldPortrait(node.transform, role, view.frame.Width, view.frame.Height);
            view.UsePoster();
            return view;
        }
        catch { view.Dispose(); throw; }
    }

    internal static PortraitView Create(Image original, MediaService.PortraitFiles files,
        MediaService.PortraitRule rule, long revision, bool fitHolder=false)
    {
        var node = new GameObject("Aura.CareerPortrait", typeof(RectTransform), typeof(RawImage));
        node.layer = original.gameObject.layer;
        var view = node.AddComponent<PortraitView>();
        try
        {
            view.Load(files, rule, revision);
            view.original = original;
            view.restoreOriginal = original.enabled;
            if(!fitHolder)view.entry = original.GetComponentInParent<GameEntryUI>(true);
            view.surface = node.GetComponent<RawImage>();
            view.surface.enabled = false;
            view.surface.raycastTarget = false;
            var rect = view.surface.rectTransform;
            rect.SetParent(original.rectTransform, false);
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.one * .5f;
            var layout = files.Layout;
            var size = ((RectTransform)original.transform.parent).rect.size;
            float units = size.x > 0 && size.y > 0
                ? Mathf.Min(size.x / layout.ReferenceWidth, size.y / layout.ReferenceHeight) : 1;
            var frame = view.frame;
            rect.anchoredPosition = new Vector2(frame.OffsetX, frame.OffsetY) * units;
            rect.sizeDelta = new Vector2(frame.Width, frame.Height) * (layout.Scale * units);
            if(fitHolder)
            {
                rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(.5f,0);
                var box=original.rectTransform.rect.size;
                rect.sizeDelta=new Vector2(frame.Width,frame.Height)*Mathf.Min(box.x/frame.Width,box.y/frame.Height);
            }
            view.UsePoster();
            return view;
        }
        catch { view.Dispose(); throw; }
    }

    private void UsePoster() => SetFrame(poster, posterUv);

    private void SetFrame(Texture texture, Rect uv)
    {
        if (World != null) World.SetFrame(texture, uv);
        else
        {
            surface.uvRect = uv;
            surface.texture = texture;
        }
        displayed = texture;
    }

    internal bool Showing=>showing&&!closed;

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
        if (World == null)
        {
            surface.color = original.color;
            surface.enabled = true;
            original.enabled = false;
        }
        actual((displayed == poster ? rule.Spec.Poster : rule.Spec.Model).Id.ToString());
    }

    internal void Hide()
    {
        if (!showing) return;
        showing = false;
        World?.Hide();
        if (surface != null) surface.enabled = false;
        if (restoreOriginal && original != null) original.enabled = true;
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
                model != null && model.Ready && displayed != model.Surface;
            if ((World == null && original == null) || !current(handover)) { Hide(); return; }
            if (World != null)
            {
                if (!World.Sync()) { Hide(); return; }
            }
            else surface.color = original.color;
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
            if (displayed != model.Surface)
            {
                if (!model.Ready)
                {
                    stage = "Camera";
                    if (Time.realtimeSinceStartup > deadline) throw new TimeoutException("备战立绘摄像机没有出帧。");
                    return;
                }
                stage = "FirstFrame";
                model.VerifyFirstFrame();
                SetFrame(model.Surface, new Rect(0, 0, 1, 1));
                actual(rule.Spec.Model.Id.ToString());
            }
            stage = "Update";
            using (ExecutionGuard.Restrict(rule.Owner))
            {
                if (World != null) model.SampleIdle();
                else model.Advance(surface.rectTransform, surface.canvas, Time.unscaledDeltaTime);
            }
        }
        catch (Exception error)
        {
            failed = true;
            bool returning = displayed != poster;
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
        World?.Dispose();
        World = null;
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
