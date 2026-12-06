using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Aura.Core.Replay.LegacyV17.Native;

internal sealed class V17ArchiveLighting
{
    private readonly List<Light2D> registered;
    private readonly List<Light2D> archived = new();
    private readonly List<(int Index, Light2D Light)> displaced = new();

    internal V17ArchiveLighting(Transform isolated, ReplaySceneDescriptorV17 scene)
    {
        var manager = typeof(Light2D).Assembly.GetType("UnityEngine.Rendering.Universal.Light2DManager");
        registered = manager?.GetProperty("lights", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as List<Light2D>
            ?? throw new InvalidOperationException("无法隔离当前渲染管线的全局灯光。");
        GameObject? template=null;
        // An archived full background can outlive its author's former scene directory, including its lights.
        if(!string.IsNullOrEmpty(scene.SceneResourcePath))
        {
            if(string.IsNullOrEmpty(scene.BackgroundAssetSha256))template=V17NativeResources.Load<GameObject>(scene.SceneResourcePath,true);
            else
            {
                try{template=V17NativeResources.Load<GameObject>(scene.SceneResourcePath,true);}
                catch(Exception e){V17RenderLog.Error("旧场景灯光不可核实，封存背景使用中性白光。",e);}
            }
        }
        var originals=template?.GetComponentsInChildren<Light2D>(true).Where(l=>l.enabled&&l.lightType==Light2D.LightType.Global).ToArray()??Array.Empty<Light2D>();
        var field=typeof(Light2D).GetField("m_ApplyToSortingLayers",BindingFlags.Instance|BindingFlags.NonPublic)
            ??throw new InvalidOperationException("无法隔离旧文件的原场景灯光。");
        void NewLight(Light2D? source)
        {
            var obj=new GameObject("V17 archive lighting"){layer=30,hideFlags=HideFlags.HideAndDontSave};
            obj.SetActive(false);obj.transform.SetParent(isolated,false);var light=obj.AddComponent<Light2D>();
            light.enabled = false;
            archived.Add(light);
            // The Global setter checks every affected layer synchronously, before this inactive object's Awake.
            field.SetValue(light, source != null && field.GetValue(source) is int[] layers
                ? layers.ToArray() : SortingLayer.layers.Select(layer => layer.id).ToArray());
            light.blendStyleIndex = source != null ? source.blendStyleIndex : 0;
            light.color = source != null ? source.color : Color.white;
            light.intensity = source != null ? source.intensity : 1;
            light.lightType = Light2D.LightType.Global;
            obj.SetActive(true);
        }
        if(originals.Length==0)NewLight(null);else foreach(var light in originals)NewLight(light);
    }

    // URP 2D's GetGlobalColor consults the global registry before the camera's
    // visible lights. Temporarily exclude scene globals without disabling their objects.
    internal void Render(Camera camera)
    {
        try
        {
            for (int i = registered.Count - 1; i >= 0; i--)
            {
                var light = registered[i];
                if (light == null || light.lightType != Light2D.LightType.Global) continue;
                displaced.Add((i, light));
                registered.RemoveAt(i);
            }
            foreach (var light in archived) light.enabled = true;
            camera.Render();
        }
        finally
        {
            foreach (var light in archived)
                if (light != null) light.enabled = false;
            for (int i = displaced.Count - 1; i >= 0; i--)
            {
                var (index, light) = displaced[i];
                if (light != null && light.isActiveAndEnabled && !registered.Contains(light))
                    registered.Insert(Math.Min(index, registered.Count), light);
            }
            displaced.Clear();
        }
    }
}
