using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Foundation.Storage;
using Live2D.Cubism.Core;
using Live2D.Cubism.Framework.Json;
using Live2D.Cubism.Rendering;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Object = UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

/// <summary>One isolated camera and one Cubism model. All methods run on the Unity thread.</summary>
internal sealed class PortraitModel : IDisposable
{
    private readonly Dictionary<string, ResourceLease<Texture2D>> textures = new(StringComparer.Ordinal);
    private readonly Dictionary<MeshRenderer, Material> sharedMaterials = new();
    private readonly HashSet<Material> instances = new();
    private CubismModel? model;
    private CubismRenderController? controller;
    private Camera camera = null!;
    private (CubismParameter Target, AnimationCurve Curve)[] tracks = null!;
    private PortraitFrame frame;
    private PortraitClock clock;
    private bool visible;
    private IPortraitGaze? gaze;
    private CubismRenderer left = null!, right = null!;
    private CubismParameter horizontal = null!, vertical = null!;
    private int rendered;
    private CubismParameter? attentionX,attentionY,offer;
    private float offeredAt=-10;
    internal RenderTexture Surface { get; private set; } = null!;
    internal bool Ready => rendered >= 2;

    internal IEnumerator<int> Open(Dictionary<string, byte[]> files, CareerPortraitDefinition spec, PortraitFrame framing,
        MediaResourcePool resources,IReadOnlyDictionary<string,string> atlasDigests)
    {
        frame = framing;
        int width = frame.CanvasWidth, height = frame.CanvasHeight;
        object Resolve(Type type, string path)
        {
            if (!files.TryGetValue(path, out var bytes)) throw new InvalidDataException("立绘缺少已登记的文件 " + path);
            if (type == typeof(byte[])) return bytes;
            if (type == typeof(string)) return AtomicFileStore.ReadUtf8(bytes);
            if (type != typeof(Texture2D)) throw new InvalidDataException("不支持的立绘文件类型 " + type);
            if (textures.TryGetValue(path, out var loaded)) return loaded.Value;
            if (!atlasDigests.TryGetValue(path,out var digest)) throw new InvalidDataException("立绘图集缺少登记 " + path);
            var texture=resources.VerifiedTexture(digest,bytes);
            textures.Add(path, texture);
            return texture.Value;
        }

        var description = CubismModel3Json.LoadAtPath(MediaService.PortraitFiles.ModelPath, Resolve);
        if (description == null || description.Version != 3 || description.FileReferences.Textures.Length == 0)
            throw new InvalidDataException("缺少 Cubism 模型或图集。");
        // LoadImage and ToModel must run on Unity's thread. Spread the two 4096 atlases and
        // motion parsing across frames while the matching poster is visible.
        foreach (var atlas in description.FileReferences.Textures)
        {
            Resolve(typeof(Texture2D), "Portrait/" + atlas);
            yield return 0;
        }
        var motions = description.FileReferences.Motions;
        int index = Array.IndexOf(motions.GroupNames, "Idle");
        if (index < 0 || motions.Motions[index].Length != 1)
            throw new InvalidDataException("立绘需要一段 Idle 待机。");
        var idle = CubismMotion3Json.LoadFrom((string)Resolve(typeof(string), "Portrait/" + motions.Motions[index][0].File));
        if (idle == null || !idle.Meta.Loop || !(idle.Meta.Duration > 0) || !float.IsFinite(idle.Meta.Duration) || idle.Curves.Length == 0)
            throw new InvalidDataException("立绘的待机循环无效。");
        var curves = idle.Curves.Select(c =>
        {
            if (c.Target != "Parameter") throw new InvalidDataException("立绘待机使用了不支持的曲线 " + c.Id);
            return (c.Id, Curve: new AnimationCurve(CubismMotion3Json.ConvertCurveSegmentsToKeyframes(c.Segments)));
        }).ToArray();
        yield return 0;

        // Keep ownership even if the SDK fails while assigning materials or masks.
        Material SelectMaterial(UnityEngine.Component part, Material shared)
        {
            model ??= part.GetComponentInParent<CubismModel>();
            if (shared == null) throw new InvalidDataException("宿主 Cubism 材质不可用。");
            var mesh = part.GetComponent<MeshRenderer>();
            if (mesh != null)
            {
                // The SDK's setter first accesses MeshRenderer.material, then overwrites that instance.
                var previous = mesh.material;
                if (previous != null && previous != shared) instances.Add(previous);
                sharedMaterials.Add(mesh, shared);
            }
            return shared;
        }
        model = description.ToModel(
            (sender, drawable) => SelectMaterial(drawable, CubismBuiltinPickers.DrawableMaterialPicker(sender, drawable)),
            CubismBuiltinPickers.TexturePicker,
            (sender, part) => SelectMaterial(part, CubismBuiltinPickers.OffscreenMaterialPicker(sender, part)))
            ?? throw new InvalidDataException("宿主 Cubism 无法读取该模型。");

        var renderer = controller = model.GetComponent<CubismRenderController>();
        if (!renderer.IsInitialized) throw new InvalidDataException("宿主 Cubism 渲染器初始化失败。");
        DetachController();
        foreach (var part in renderer.DrawableRenderers)
        {
            if (!sharedMaterials.TryGetValue(part.GetComponent<MeshRenderer>(), out var shared) || part.MainTexture == null)
                throw new InvalidDataException("宿主 Cubism 材质或图集不可用。");
            part.DrawMaterial = shared;
        }
        var parameters = model.Parameters.ToDictionary(p => p.Id, StringComparer.Ordinal);
        tracks = curves.Select(c =>
        {
            if (!parameters.TryGetValue(c.Id, out var target))
                throw new InvalidDataException("立绘待机参数缺失 " + c.Id);
            return (target, c.Curve);
        }).ToArray();

        if(spec.Career.Contains(".MarketHost."))
        {
            parameters.TryGetValue("ParamAttentionX",out attentionX);
            parameters.TryGetValue("ParamAttentionY",out attentionY);
            parameters.TryGetValue("ParamOffer",out offer);
        }
        gaze = spec.CreateGaze?.Invoke();
        if (gaze != null)
        {
            horizontal = parameters["ParamEyeBallX"];
            vertical = parameters["ParamEyeBallY"];
            var leftId = gaze.LeftEyeDrawable;
            var rightId = gaze.RightEyeDrawable;
            left = renderer.DrawableRenderers.Single(r => r.Drawable.Id == leftId);
            right = renderer.DrawableRenderers.Single(r => r.Drawable.Id == rightId);
        }

        var canvas = model.CanvasInformation;
        if (Math.Abs(canvas.CanvasWidth - width) > .5f || Math.Abs(canvas.CanvasHeight - height) > .5f || !(canvas.PixelsPerUnit > 0))
            throw new InvalidDataException("立绘静态首帧和模型画布不一致。");
        // Build 25641160 uses URP renderer 0 for Live2DCamera. Its render pass collects all controllers,
        // so keep this stage outside the native camera's frustum as well as on the Live2D layer.
        var origin = new Vector3(0, -128, 0);
        model.transform.position = origin + new Vector3(canvas.CanvasOriginX - width * .5f,
            height * .5f - canvas.CanvasOriginY, 0) / canvas.PixelsPerUnit;
        foreach (var part in model.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = 11;
        clock = new PortraitClock(Time.unscaledTimeAsDouble, idle.Meta.Duration);
        SampleIdle();
        model.ForceUpdateNow();
        Surface = new RenderTexture(frame.Width, frame.Height, 24, RenderTextureFormat.ARGB32)
            { name = "Aura.CareerPortrait", wrapMode = TextureWrapMode.Clamp };
        if (!Surface.Create()) throw new InvalidOperationException("无法创建立绘渲染纹理。");
        camera = new GameObject("Aura.CareerPortrait.Camera").AddComponent<Camera>();
        camera.enabled = false;
        camera.transform.position = origin + Vector3.back * 5 + new Vector3(
            frame.Left + (frame.Width - width) * .5f, frame.Bottom + (frame.Height - height) * .5f, 0) / canvas.PixelsPerUnit;
        camera.orthographic = true;
        camera.aspect = (float)frame.Width / frame.Height;
        camera.orthographicSize = frame.Height * .5f / canvas.PixelsPerUnit;
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.clear;
        camera.allowHDR = camera.allowMSAA = false;
        camera.cullingMask = 1 << 11;
        camera.nearClipPlane = .1f;
        camera.farClipPlane = 10;
        camera.targetTexture = Surface;
        camera.GetUniversalAdditionalCameraData().SetRenderer(0);
        SetVisible(true);
    }

    internal void SetVisible(bool show)
    {
        if (visible == show || camera == null || model == null) return;
        visible = show;
        if (!show)
        {
            RenderPipelineManager.beginCameraRendering -= BeforeRender;
            RenderPipelineManager.endCameraRendering -= AfterRender;
            camera.enabled = false;
            DetachController();
            model.gameObject.SetActive(false);
            return;
        }
        if (!model.gameObject.activeSelf)
        {
            model.gameObject.SetActive(true);
            DetachController();
            SampleIdle();
            model.ForceUpdateNow();
        }
        if (!Surface.IsCreated())
        {
            rendered = 0;
            if (!Surface.Create()) throw new InvalidOperationException("无法恢复立绘渲染纹理。");
        }
        RenderPipelineManager.beginCameraRendering += BeforeRender;
        RenderPipelineManager.endCameraRendering += AfterRender;
        camera.enabled = true;
    }

    // Cubism's URP pass ignores cullingMask. Keep our meshes out of the game's other cameras.
    private void BeforeRender(ScriptableRenderContext _, Camera source)
    {
        if (source == camera && controller != null)
            CubismRenderControllerGroup.GetInstance().AddRenderController(controller);
    }

    private void AfterRender(ScriptableRenderContext _, Camera source)
    {
        if (source != camera) return;
        DetachController();
        if (!Ready) rendered++;
    }

    private void DetachController()
    {
        if (controller == null) return;
        var groups = CubismRenderControllerGroup.GetInstance();
        groups.RemoveRenderController(controller);
        if (groups.RenderControllers.Length != 0) groups.SortingRenderControllerGroups();
    }

    // URP can finish a camera even if the Cubism pass skipped every drawable. Read back only at handover.
    internal void VerifyFirstFrame()
    {
        const int side = 32;
        var previous = RenderTexture.active;
        var sample = RenderTexture.GetTemporary(side, side, 0, RenderTextureFormat.ARGB32);
        Texture2D? pixels = null;
        try
        {
            Graphics.Blit(Surface, sample);
            RenderTexture.active = sample;
            pixels = new Texture2D(side, side, TextureFormat.RGBA32, false);
            pixels.ReadPixels(new Rect(0, 0, side, side), 0, 0, false);
            if (!pixels.GetPixels32().Any(pixel => pixel.a > 32))
                throw new InvalidDataException("备战立绘首帧全透明。");
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(sample);
            if (pixels != null) Object.Destroy(pixels);
        }
    }

    internal void SampleIdle()
    {
        float time = clock.Sample(Time.unscaledTimeAsDouble);
        foreach (var track in tracks) track.Target.Value = track.Curve.Evaluate(time);
    }

    internal void Advance(RectTransform rect, Canvas canvas, float dt)
    {
        SampleIdle();
        if (gaze == null && attentionX == null) return;
        var mouse = Mouse.current;
        var ui = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera ?? Camera.main;
        Vector2 local = default;
        bool tracking = Application.isFocused && mouse != null &&
            RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, mouse.position.ReadValue(), ui, out local)
            && rect.rect.Contains(local);
        if (gaze == null)
        {
            if(attentionX==null||attentionY==null||offer==null)return;
            var uv=Rect.PointToNormalized(rect.rect,local);
            float gain=1-Mathf.Exp(-9*Mathf.Max(dt,0));
            attentionX.Value=Mathf.Lerp(attentionX.Value,tracking?uv.x*2-1:0,gain);
            attentionY.Value=Mathf.Lerp(attentionY.Value,tracking?uv.y*2-1:0,gain);
            if(tracking&&mouse!.leftButton.wasPressedThisFrame&&uv.x<.83f&&uv.y>.18f)offeredAt=Time.unscaledTime;
            offer.Value=Mathf.Sin(Mathf.PI*Mathf.Clamp01((Time.unscaledTime-offeredAt)/.6f));
            return;
        }
        Vector3 Eye(CubismRenderer r) => r.transform.TransformPoint(r.Mesh.bounds.center);
        var center = camera.WorldToViewportPoint((Eye(left) + Eye(right)) * .5f);
        var cursor = Rect.PointToNormalized(rect.rect, local);
        var aim = frame.Gaze(cursor.x, cursor.y, center.x, center.y);
        var target = gaze.Evaluate(tracking && aim.Inside, aim.X, aim.Y,
            horizontal.Value, vertical.Value, dt);
        if (!float.IsFinite(target.X) || !float.IsFinite(target.Y))
            throw new InvalidDataException("视线参数无效。");
        horizontal.Value = Mathf.Clamp(target.X, horizontal.MinimumValue, horizontal.MaximumValue);
        vertical.Value = Mathf.Clamp(target.Y, vertical.MinimumValue, vertical.MaximumValue);
    }

    public void Dispose()
    {
        RenderPipelineManager.beginCameraRendering -= BeforeRender;
        RenderPipelineManager.endCameraRendering -= AfterRender;
        if (camera != null)
        {
            camera.enabled = false;
            camera.targetTexture = null;
            Object.Destroy(camera.gameObject);
        }
        foreach (var pair in sharedMaterials)
        {
            if (pair.Key == null) continue;
            var used = pair.Key.sharedMaterial;
            if (used != null && used != pair.Value) instances.Add(used);
        }
        instances.ExceptWith(sharedMaterials.Values);
        sharedMaterials.Clear();
        if (model != null)
        {
            DetachController();
            model.gameObject.SetActive(false);
            // The render pass can retain the last inactive controller until another model appears.
            var moc = model.Moc;
            CubismModel.ResetMocReference(model, null!);
            Object.Destroy(model.gameObject);
            Object.Destroy(moc);
        }
        if (Surface != null) { Surface.Release(); Object.Destroy(Surface); }
        foreach (var instance in instances) Object.Destroy(instance);
        instances.Clear();
        foreach (var texture in textures.Values) texture.Dispose();
        textures.Clear();
    }
}
