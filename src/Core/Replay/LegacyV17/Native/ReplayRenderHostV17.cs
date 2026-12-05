using System;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Replay.LegacyV17.Native;

// This camera is only ever enabled for an explicit offscreen render. The scene lives inside the calling preview or export.
internal sealed class ReplayRenderHostV17 : IDisposable
{
    private const int ReplayLayer=30;
    private readonly ReplayUrpRendererIsolationApi.ReplayUrpRendererIsolationLease lease;
    internal Camera Camera { get; }
    internal Canvas CaptureCanvas { get; }
    internal Transform CaptureRoot { get; }
    private readonly RenderTexture target;
    internal ReplayRenderHostV17(Transform root,ReplaySceneDescriptorV17 scene,RenderTexture target)
    {
        this.target=target;
        var owner=new GameObject("V17 sealed battle"){hideFlags=HideFlags.HideAndDontSave};
        CaptureRoot=owner.transform;CaptureRoot.SetParent(root,false);
        CaptureRoot.localPosition=new Vector3(10000,10000,0);
        Camera=CreateManualCamera(CaptureRoot,scene,target,out lease);
        try{CaptureCanvas=CreateCaptureCanvas(CaptureRoot,Camera,scene);V17ArchiveLighting.Add(CaptureRoot,scene);}
        catch{lease.Dispose();throw;}
    }
    internal void Draw()
    {
        if(Camera.enabled||Camera.targetTexture!=target||!target.IsCreated())throw new InvalidOperationException("旧回放截图目标已更换。");
        lease.Validate(Camera);
        Canvas.ForceUpdateCanvases();
        Camera.Render();
    }
    public void Dispose(){Camera.enabled=false;Camera.targetTexture=null;lease.Dispose();}
    private static Camera CreateManualCamera(
        Transform parent,
        ReplaySceneDescriptorV17 scene,
        RenderTexture target,
        out ReplayUrpRendererIsolationApi.ReplayUrpRendererIsolationLease rendererLease)
    {
        var cameraObject = new GameObject("ReplayCamera");
        cameraObject.SetActive(false);
        cameraObject.transform.SetParent(parent, false);
        cameraObject.transform.localPosition = new Vector3(
            ReplayPresentationPrimitivesV17.FromQ16(scene.CameraPosition.X),
            ReplayPresentationPrimitivesV17.FromQ16(scene.CameraPosition.Y),
            ReplayPresentationPrimitivesV17.FromQ16(scene.CameraPosition.Z));
        cameraObject.transform.localEulerAngles = new Vector3(
            ReplayPresentationPrimitivesV17.FromQ16(scene.CameraRotation.X),
            ReplayPresentationPrimitivesV17.FromQ16(scene.CameraRotation.Y),
            ReplayPresentationPrimitivesV17.FromQ16(scene.CameraRotation.Z));
        cameraObject.layer = ReplayLayer;
        var camera = cameraObject.AddComponent<Camera>();
        camera.enabled = false;
        camera.orthographic = scene.CameraOrthographic;
        camera.orthographicSize = Math.Max(1f, ReplayPresentationPrimitivesV17.FromQ16(scene.CameraOrthographicSizeQ16));
        camera.fieldOfView = Math.Max(1f, ReplayPresentationPrimitivesV17.FromQ16(scene.CameraFieldOfViewQ16));
        camera.aspect = target.width / (float)Math.Max(1, target.height);
        camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = ReplayPresentationPrimitivesV17.Color(scene.ClearColor);
        camera.depth = -1000f;
        camera.cullingMask = 1 << ReplayLayer;
        camera.allowHDR = false;
        camera.allowMSAA = false;
        camera.allowDynamicResolution = false;
        camera.useOcclusionCulling = false;
        camera.forceIntoRenderTexture = true;
        camera.targetTexture = target;
        var acquired = ReplayUrpRendererIsolationApi.Acquire(camera);
        try
        {
            cameraObject.SetActive(true);
            camera.enabled = false;
            acquired.Validate(camera);
            rendererLease = acquired;
            return camera;
        }
        catch (Exception activationFailure)
        {
            try { acquired.Dispose(); }
            catch (Exception cleanupFailure)
            {
                throw new AggregateException(
                    "Replay camera activation and renderer cleanup both failed.",
                    activationFailure,
                    cleanupFailure);
            }
            throw;
        }
    }

    private static Canvas CreateCaptureCanvas(
        Transform parent,
        Camera camera,
        ReplaySceneDescriptorV17 scene)
    {
        var value = new GameObject("ReplayCanvas", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
        value.transform.SetParent(parent, false);
        value.layer = ReplayLayer;
        var canvas = value.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = camera;
        canvas.planeDistance = 1f;
        canvas.sortingOrder = 1000;
        var scaler = value.GetComponent<CanvasScaler>();
        scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution=new Vector2(scene.ReferenceWidth,scene.ReferenceHeight);
        scaler.screenMatchMode=CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
        scaler.matchWidthOrHeight=0;
        canvas.additionalShaderChannels=AdditionalCanvasShaderChannels.TexCoord1|AdditionalCanvasShaderChannels.TexCoord2|
            AdditionalCanvasShaderChannels.Normal|AdditionalCanvasShaderChannels.Tangent;
        scaler.enabled=false;scaler.enabled=true;
        Canvas.ForceUpdateCanvases();
        return canvas;
    }

}
