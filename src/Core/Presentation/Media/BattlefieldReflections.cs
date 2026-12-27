using System;
using System.Collections.Generic;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

// A water surface borrows the visible body sprite. No texture readback, native CanRef call or change to the actor.
internal sealed class BattlefieldReflections : IDisposable
{
    private readonly Transform parent;
    private readonly Material material;
    private readonly List<SpriteRenderer> sources=new(12),copies=new(12);
    private Predicate<SpriteRenderer>? resting;
    private readonly int motif;
    private bool quiet;
    private float power;
    internal void SetEffects(bool reduced,float strength){quiet=reduced;power=strength;}
    private static readonly int Mirror=Shader.PropertyToID("_Mirror");
    internal BattlefieldReflections(Transform owner,Shader shader,int kind,bool reduced,float strength)
    {
        parent=owner;material=new Material(shader);motif=kind;quiet=reduced;power=strength;
    }
    internal void Bind(List<SpriteRenderer> live,Predicate<SpriteRenderer> visible)
    {
        resting=visible;
        sources.Clear();
        foreach(var source in live)
        {
            if(source==null||sources.Contains(source))continue;
            if(sources.Count==copies.Count)
            {
                var obj=new GameObject("Water reflection");obj.transform.SetParent(parent,false);obj.layer=parent.gameObject.layer;
                var copy=obj.AddComponent<SpriteRenderer>();
                copy.enabled=false;copy.sharedMaterial=material;
                copy.sortingLayerName=Application.isEditor&&!Application.isPlaying?"Default":"middleground";
                copy.sortingOrder=Application.isEditor&&!Application.isPlaying?282:82;
                copies.Add(copy);
            }
            sources.Add(source);
        }
        for(int i=sources.Count;i<copies.Count;i++)
        {
            copies[i].enabled=false;copies[i].sprite=null;
        }
    }
    internal void Draw(float y,float water,float pixel,float clock)
    {
        if(sources.Count==0||pixel<=0)return;
        var basis=parent.lossyScale;
        material.SetVector(Mirror,new Vector4(water,1/(pixel*BattlefieldWaterLayout.ReflectionDepth),0,0));
        BattlefieldSurface.Bind(material,motif,1,BattlefieldSurface.Pass.Reflection,power,clock,quiet,0,0);
        for(int i=0;i<sources.Count;i++)
        {
            var source=sources[i];var copy=copies[i];
            if(source==null||!source.enabled||source.forceRenderingOff||!source.gameObject.activeInHierarchy||
                source.sprite==null||resting?.Invoke(source)!=true||source.color.a<=.01f||Mathf.Abs(basis.x)<.0001f||Mathf.Abs(basis.y)<.0001f)
            {copy.enabled=false;copy.sprite=null;continue;}
            var anchor=source.transform;
            var origin=anchor.position;var scale=anchor.lossyScale;
            var reflection=copy.transform;
            origin.y=water-(origin.y-y)*BattlefieldWaterLayout.ReflectionScale;
            reflection.SetPositionAndRotation(origin,Quaternion.Inverse(anchor.rotation));
            reflection.localScale=new Vector3((source.flipX?-1:1)*scale.x/basis.x,(source.flipY?1:-1)*BattlefieldWaterLayout.ReflectionScale*scale.y/basis.y,1);
            if(copy.sprite!=source.sprite)copy.sprite=source.sprite;
            copy.color=source.color;copy.enabled=true;
        }
    }
    public void Dispose()
    {
        foreach(var copy in copies)
        {
            if(copy==null)continue;
            copy.enabled=false;copy.sprite=null;
            if(Application.isPlaying)Object.Destroy(copy.gameObject);else Object.DestroyImmediate(copy.gameObject);
        }
        resting=null;copies.Clear();sources.Clear();
        if(Application.isPlaying)Object.Destroy(material);else Object.DestroyImmediate(material);
    }
}
