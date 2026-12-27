using System;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Media;

internal sealed partial class MediaService
{
    private long fieldRevision;
    internal Func<bool> FieldGuard(ScopeRef scope,VisualPose pose,Asset sky,Asset? sheet)
    {
        long revision=SceneryResourceRevision,catalog=fieldRevision;
        var profile=owner.LocalPlayer.Id;
        return ()=>
        {
            if(closed||!owner.HasLocalPlayer||owner.LocalPlayer.Id!=profile||!scopes.IsLive(scope))return false;
            if(pose.Source.DeclarationRevision is {} signature&&
                (!definitions.TryGetValue(pose.Option,out var declared)||declared.Signature!=signature))return false;
            if(catalog==fieldRevision&&revision==SceneryResourceRevision)return true;
            try
            {
                var now=PreviewField(scope,pose);
                revision=SceneryResourceRevision;catalog=fieldRevision;
                return sky.Identity==now.Sky.Identity&&sheet?.Identity==now.Sheet?.Identity;
            }
            catch(InvalidOperationException){return false;}
        };
    }

    // Selection in the inspector need not be the current selection in combat.
    internal (Asset Sky,Asset? Sheet,BattlefieldAtmosphere? Style) PreviewField(ScopeRef scope,VisualPose pose)
    {
        if(!owner.HasLocalPlayer||closed||!scopes.IsLive(scope)||pose.Slot!=PresentationSlot.BattlefieldBackdrop||
            !scope.Equals(pose.FieldScope)||pose.Subject=="*")throw new InvalidOperationException("Invalid field preview.");
        var options=Choices(scope,pose.Slot,pose.Subject,null);
        var option=options.IsSuccess?options.Value.Options.FirstOrDefault(o=>o.MatchesSource(pose.Source)):null;
        if(option==null)throw new InvalidOperationException("Field source changed.");
        var root=Resolve(pose.Slot,option.Id,option.Resource,3,scope,pose.Subject);
        if(!root.IsSuccess)throw new InvalidOperationException(root.Error.Message);
        var style=Atmosphere(root.Value);
        var atlas=style?.Layers is {} layers?SceneryAtlas(scope,root.Value,layers)??
            throw new InvalidOperationException("Missing field sheet."):null;
        return (root.Value,atlas,style);
    }
}

internal sealed partial class SceneryBackdrop
{
    internal void PreviewStrength(float value)=>SetEffects(reduced,value);

    // Draw the same five meshes in world order into a private texture. Never render a game camera.
    internal void PaintPreview(CommandBuffer buffer,float now,Action<CommandBuffer,float,float,float>? actors)
    {
        if(!DrawAt(false,now))throw new InvalidOperationException("No field preview geometry.");
        backdrop?.Paint(buffer);
        layers?.Paint(buffer,false);
        groundLight?.Paint(buffer);
        actors?.Invoke(buffer,clock,layers?.WaterLine??0,Pixel);
        layers?.Paint(buffer,true);
        particles?.Paint(buffer);
    }
}

internal sealed class FieldPreview : MonoBehaviour,IDisposable
{
    private ResourceLease<MediaFile>? distance,sheet;
    private GameObject? model;
    private SceneryBackdrop? field;
    private RenderTexture? target;
    private RawImage? picture;
    private CommandBuffer? commands;
    private bool quiet,disposed,background,reducedMotion;
    private int level;
    private float next;
    private Func<bool>? valid;
    private Action<Exception>? unavailable;
    private Action<CommandBuffer,float,float,float>? subjects;
    private MediaService? service;
    private VisualPose? source;
    private BattlefieldAtmosphere? declaration;
    private float brightness;
    private bool reducedSetting;

    internal static FieldPreview Bind(GameObject owner,MediaService media,VisualPose pose,Action<Exception> missing)
    {
        var scope=pose.FieldScope??throw new InvalidOperationException("Missing field scope.");
        var input=media.PreviewField(scope,pose);
        var config=media.SceneryPreferences(scope);
        var view=owner.AddComponent<FieldPreview>();
        try
        {
            view.valid=media.FieldGuard(scope,pose,input.Sky,input.Sheet);
            view.service=media;view.source=pose;view.unavailable=missing;
            view.declaration=input.Style;view.brightness=config.Strength;view.reducedSetting=config.Reduced;
            // Preview the selected artwork even if battle backgrounds are off. Join the live async file leases.
            view.distance=media.Resources.Request(input.Sky.Path,false,true);
            if(input.Sheet!=null)view.sheet=media.Resources.Request(input.Sheet.Path,false,true);
            var fit=owner.AddComponent<AspectRatioFitter>();
            fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;fit.aspectRatio=16f/9;
            return view;
        }
        catch{view.Dispose();throw;}
    }
    internal bool CanKeep(VisualPose pose)=>!disposed&&source!=null&&pose.Subject==source.Subject&&
        pose.FieldScope is {} scope&&scope.Equals(source.FieldScope)&&pose.Source.MatchesSource(source.Source)&&
        valid?.Invoke()==true&&service!.SceneryPreferences(scope).Reduced==reducedSetting;
    internal void RefreshStrength()
    {
        if(disposed||source?.FieldScope is not {} scope)return;
        var strength=service!.SceneryPreferences(scope).Strength;
        if(brightness==strength)return;
        brightness=strength;Strength(strength);
    }

    // Also used by the Unity gallery. The editor owns its sprites and supplies the same public declarations.
    internal void Open(Sprite? sky,Texture? atlas,BattlefieldAtmosphere? style,int stacks,bool paint,bool reduced,float intensity,int width,int height)
    {
        if(model!=null||disposed)throw new InvalidOperationException("Field preview already bound.");
        try
        {
            level=stacks;background=paint;reducedMotion=reduced||style==null;quiet=reducedMotion||intensity<=0;
            model=new GameObject("Field model"){hideFlags=HideFlags.HideAndDontSave};
            model.SetActive(false);
            var lens=new GameObject("Projection");lens.transform.SetParent(model.transform,false);
            var camera=lens.AddComponent<Camera>();camera.enabled=false;
            camera.orthographic=true;camera.orthographicSize=450;camera.aspect=(float)width/height;
            camera.transform.localPosition=new Vector3(0,0,-10);
            var ground=new GameObject("Landing point").transform;
            ground.SetParent(model.transform,false);ground.localPosition=Vector3.down*105;
            field=model.AddComponent<SceneryBackdrop>();
            var shader=Shader.Find("Sprites/Default")??throw new InvalidOperationException("No sprite shader.");
            field.Initialize(model.transform,shader,sky,camera,ground,style,paint,reduced,intensity,()=>true,()=>level);
            if(paint&&style?.Layers!=null)
                field.SetLayers(model.transform,shader,atlas??throw new InvalidOperationException("No atlas."),new BattlefieldDecorations());
            target=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32)
                {name="Field preview",hideFlags=HideFlags.HideAndDontSave,wrapMode=TextureWrapMode.Clamp};
            if(!target.Create())throw new InvalidOperationException("Field preview surface unavailable.");
            commands=new CommandBuffer{name="Battlefield preview"};
            picture=gameObject.AddComponent<RawImage>();picture.raycastTarget=false;picture.texture=target;
            Render(0);
        }
        catch{Dispose();throw;}
    }
    // Optional bodies in a composited preview sit behind foreground and particles.
    internal void SetSubjects(Action<CommandBuffer,float,float,float> paint)
    {
        subjects=paint;Render(0);
    }
    internal void SetLevel(int stacks)
    {
        level=stacks;Render(Time.unscaledTime);
    }
    internal void Strength(float amount)
    {
        if(disposed||field==null)return;
        quiet=reducedMotion||amount<=0;
        field.PreviewStrength(amount);Render(Time.unscaledTime);
    }
    internal void Render(float time)
    {
        if(disposed||commands==null||target==null||field==null)return;
        var w=450f*target.width/target.height;
        commands.Clear();
        commands.SetRenderTarget(target);
        commands.ClearRenderTarget(false,true,background?Color.black:Color.clear);
        commands.SetViewProjectionMatrices(Matrix4x4.identity,Matrix4x4.Ortho(-w,w,-450,450,-10,10));
        field.PaintPreview(commands,time,subjects);
        var active=RenderTexture.active;
        try{Graphics.ExecuteCommandBuffer(commands);}
        finally{RenderTexture.active=active;}
    }
    private void Update()=>Tick(Time.unscaledTime);
    internal void Tick(float time)
    {
        if(disposed)return;
        var missing=unavailable;
        try
        {
            if(valid!=null&&!valid())throw new InvalidOperationException("Field source changed.");
            if(target==null&&distance!=null)
            {
                if(!distance.Value.Poll()||sheet!=null&&!sheet.Value.Poll())return;
                if(valid?.Invoke()!=true)throw new InvalidOperationException("Field preview expired while loading.");
                Open(distance.Value.Picture(),sheet?.Value.Picture().texture,declaration,1,true,reducedSetting,brightness,960,540);
                next=time+1f/30;return;
            }
            if(target==null)return;
            if(!target.IsCreated())
            {
                if(!target.Create())throw new InvalidOperationException("Field preview surface unavailable.");
            }
            else if(quiet||time<next)return;
            next=time+1f/30;
            Render(time);
        }
        catch(Exception failure)
        {
            Dispose();
            if(missing==null)throw;
            missing(failure);
        }
    }
    public void Dispose()
    {
        if(disposed)return;
        disposed=true;valid=null;service=null;source=null;unavailable=null;declaration=null;subjects=null;
        if(picture!=null){picture.texture=null;picture.enabled=false;}
        commands?.Dispose();commands=null;
        if(field!=null)field.ReleaseResources();
        if(model!=null)Drop(model);
        if(target!=null){target.Release();Drop(target);}
        sheet?.Dispose();distance?.Dispose();sheet=distance=null;
        static void Drop(Object item){if(Application.isPlaying)Destroy(item);else DestroyImmediate(item);}
    }
    private void OnDestroy()=>Dispose();
}
