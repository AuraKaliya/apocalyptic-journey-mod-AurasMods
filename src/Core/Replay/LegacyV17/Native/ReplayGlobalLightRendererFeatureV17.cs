using Aura.Core.Replay.LegacyV17.Contract;
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Aura.Core.Replay.LegacyV17.Native;

/// <summary>
/// Use only the archive world's lighting in this renderer's own light list.
/// The selected original scene prefab supplies its globals when available.
/// </summary>
internal sealed class ReplayGlobalLightRendererFeatureV17 : ScriptableRendererFeature
{
    private const BindingFlags InstanceMembers = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private ScriptableRenderer? boundRenderer;
    private List<Light2D>? visibleLights;

    public override void Create()
    {
        boundRenderer = null;
        visibleLights = null;
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        var camera = renderingData.cameraData.camera;
        if (camera.cullingMask != 1 << 30)
            throw new InvalidOperationException("Replay ambient lighting requires the isolated replay camera mask.");
        if (!ReferenceEquals(boundRenderer, renderer))
        {
            var type = renderer.GetType();
            var data = type.GetField("m_Renderer2DData", InstanceMembers)?.GetValue(renderer)
                       ?? throw new MissingFieldException(type.FullName, "m_Renderer2DData");
            var cull = data.GetType().GetProperty("lightCullResult", InstanceMembers)?.GetValue(data)
                       ?? throw new MissingMemberException(data.GetType().FullName, "lightCullResult");
            visibleLights = cull.GetType().GetProperty("visibleLights", InstanceMembers)?.GetValue(cull) as List<Light2D>
                            ?? throw new MissingMemberException(cull.GetType().FullName, "visibleLights");
            boundRenderer = renderer;
        }
        var original=camera.transform.parent;
        visibleLights!.RemoveAll(light=>light==null||original==null||!light.transform.IsChildOf(original));
        if(original!=null)foreach(var light in original.GetComponentsInChildren<Light2D>())
            if(light.isActiveAndEnabled&&light.lightType==Light2D.LightType.Global&&!visibleLights.Contains(light))visibleLights.Add(light);
        visibleLights!.Sort((left, right) => left.lightOrder.CompareTo(right.lightOrder));
    }

    protected override void Dispose(bool disposing) => Create();
}
