using System;
using System.Linq;
using System.Reflection;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Aura.Core.Replay.LegacyV17.Native;

internal static class V17ArchiveLighting
{
    internal static void Add(Transform isolated,ReplaySceneDescriptorV17 scene)
    {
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
            light.lightType=Light2D.LightType.Global;light.color=source!=null?source.color:Color.white;
            light.intensity=source!=null?source.intensity:1;light.blendStyleIndex=source!=null?source.blendStyleIndex:0;
            field.SetValue(light,source!=null&&field.GetValue(source) is int[] layers?layers.ToArray():SortingLayer.layers.Select(l=>l.id).ToArray());
            obj.SetActive(true);
        }
        if(originals.Length==0)NewLight(null);else foreach(var light in originals)NewLight(light);
    }
}
