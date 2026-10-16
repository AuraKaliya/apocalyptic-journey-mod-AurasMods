using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace MasqueradeGameProbe;

public sealed partial class Probe
{
    private void CaptureCombat(string file)
    {
        var canvases = Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None)
            .Where(canvas => canvas.isRootCanvas && canvas.isActiveAndEnabled).ToArray();
        var saved = canvases.Select(canvas => (canvas, canvas.renderMode, canvas.worldCamera, canvas.planeDistance)).ToArray();
        var host = new GameObject("MasqueradeProbe.Camera");
        var camera = host.AddComponent<Camera>();
        var source = Camera.main;
        if (source != null) { camera.CopyFrom(source); camera.transform.SetPositionAndRotation(source.transform.position, source.transform.rotation); }
        else { camera.orthographic = true; camera.orthographicSize = Screen.height * .5f; camera.transform.position = new Vector3(0, 0, -10); }
        camera.enabled = false; camera.clearFlags = CameraClearFlags.SolidColor;
        camera.backgroundColor = Color.black; camera.rect = new Rect(0, 0, 1, 1); camera.cullingMask = -1;
        var target = new RenderTexture(Screen.width, Screen.height, 24);
        target.Create();
        var previous = RenderTexture.active;
        Texture2D? image = null;
        try
        {
            foreach (var canvas in canvases.Where(canvas => canvas.renderMode != RenderMode.WorldSpace))
            {
                canvas.renderMode = RenderMode.ScreenSpaceCamera; canvas.worldCamera = camera;
                canvas.planeDistance = Mathf.Max(camera.nearClipPlane + 1, Mathf.Min(canvas.planeDistance, camera.farClipPlane - 1));
            }
            Canvas.ForceUpdateCanvases();
            RenderPipeline.SubmitRenderRequest(camera, new UniversalRenderPipeline.SingleCameraRequest { destination = target });
            RenderTexture.active = target;
            image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0); image.Apply();
            Check(image.GetPixels32().Count(pixel => pixel.r > 90 || pixel.g > 90 || pixel.b > 90) > 1000,
                "native combat UI renders visible pixels through URP");
            File.WriteAllBytes(file, image.EncodeToPNG());
        }
        finally
        {
            foreach (var entry in saved)
            { entry.canvas.renderMode = entry.renderMode; entry.canvas.worldCamera = entry.worldCamera; entry.canvas.planeDistance = entry.planeDistance; }
            Canvas.ForceUpdateCanvases(); RenderTexture.active = previous;
            if (image != null) Destroy(image);
            target.Release(); Destroy(target); Destroy(host);
        }
    }
}
