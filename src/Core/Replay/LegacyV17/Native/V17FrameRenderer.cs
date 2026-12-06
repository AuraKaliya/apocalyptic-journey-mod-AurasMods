using System;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;

namespace Aura.Core.Replay.LegacyV17.Native;

// Replays signed visual state commits separately from truth. The same renderer owns preview and AVI frame semantics.
internal sealed class V17FrameRenderer:IDisposable
{
    private readonly V17Timeline source;
    private readonly V17FrameState state;
    private readonly int width,height;
    private RenderTexture? target;
    private ReplayBattleSceneRuntimeV17? world;
    private Color32[]? bars;
    private long lastTicks=-1;
    private bool restore=true;
    internal V17FrameRenderer(V17Timeline source,int width,int height)
    {
        this.source=source;this.width=width;this.height=height;
        state=new V17FrameState(source);
    }
    private void Prepare()
    {
        if(world!=null)return;
        V17NativeResources.CheckBuild(source.Document.Header.GameBuildProvenance);
        var scene=source.Document.Presentation.Scene;
        if(scene.ReferenceWidth<=0||scene.ReferenceHeight<=0)throw new InvalidOperationException("原战斗画布缺少尺寸。");
        double scale=Math.Min((double)width/scene.ReferenceWidth,(double)height/scene.ReferenceHeight);
        int w=Math.Max(1,(int)Math.Round(scene.ReferenceWidth*scale)),h=Math.Max(1,(int)Math.Round(scene.ReferenceHeight*scale));
        if(target==null)
        {
            target=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){hideFlags=HideFlags.HideAndDontSave};
            if(!target.Create())throw new InvalidOperationException("无法建立原回放独立截图目标。");
        }
        world=new ReplayBattleSceneRuntimeV17(source.Document,true,target);
    }
    internal void Draw(ReplayFrame picture,Texture2D destination)
    {
        Prepare();var scene=world!;var oldTarget=RenderTexture.active;
        try
        {
            using var art=scene.BeginArt();scene.SetWorldActive(true);
            int stop=(int)Math.Min(picture.Sequence,source.Events.Length);
            long ticks=checked(picture.PresentationMilliseconds*(ReplayProtocolV17.TimebaseTicksPerSecond/1000));
            if(stop>0)ticks=Math.Max(ticks,ReplayPresentationTimingV17.EffectiveTimeTicks(source.Events[stop-1]));
            if(stop<state.Cursor||ticks<lastTicks){state.Reset();restore=true;}
            bool jump=restore||ticks-lastTicks>ReplayProtocolV17.TimebaseTicksPerSecond/2;
            void Apply(ReplayJournalEventV17 item,ReplayVisibleStateV17 current,bool changed)
            {
                if(changed)scene.ApplyState(current);
                if(item.Presentation!=null)scene.ApplyPresentation(item,current,true);
            }
            state.Advance(stop,jump?null:Apply,jump?null:scene.BindBirth);
            state.RequireBindings(jump?null:scene.BindBirth);
            if(jump)
            {
                scene.Restore(state.Current,state.Checkpoint(ticks));
                scene.RestoreTimedPresentationsAt(source.Events.Take(stop).Where(e=>e.Presentation!=null),ticks,false);
            }
            else scene.Tick(ticks);
            scene.Draw();
            if(width!=target!.width||height!=target.height)
            {
                if(bars==null){bars=new Color32[width*height];Array.Fill(bars,new Color32(0,0,0,255));}
                destination.SetPixels32(bars);
            }
            RenderTexture.active=target;
            destination.ReadPixels(new Rect(0,0,target.width,target.height),(width-target.width)/2,(height-target.height)/2,false);
            destination.Apply(false,false);lastTicks=ticks;restore=false;
        }
        catch{restore=true;throw;}
        finally{RenderTexture.active=oldTarget;scene.SetWorldActive(false);}
    }
    public void Dispose()
    {
        try{world?.SetWorldActive(false);world?.Dispose();}
        finally{world=null;if(target!=null){target.Release();UnityEngine.Object.Destroy(target);}target=null;}
    }
}
