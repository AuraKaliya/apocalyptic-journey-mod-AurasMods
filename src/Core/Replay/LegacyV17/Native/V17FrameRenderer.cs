using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;

namespace Aura.Core.Replay.LegacyV17.Native;

// Replays signed visual state commits separately from truth. The same renderer owns preview and AVI frame semantics.
internal sealed class V17FrameRenderer:IDisposable
{
    private readonly V17Timeline source;
    private readonly ReplayStateReducerV17 truth=new(false);
    private V17VisibleCommits? commits;
    private readonly HashSet<long> waits;
    private readonly Dictionary<(string Id,int Birth),ReplayEntityPresentationBindingV17> bindings=new();
    private readonly int width,height;
    private RenderTexture? target;
    private ReplayBattleSceneRuntimeV17? world;
    private Color32[]? bars;
    private ReplayVisibleStateV17 current=null!;
    private int cursor;
    private long lastTicks=-1;
    private bool restore=true;
    internal V17FrameRenderer(V17Timeline source,int width,int height)
    {
        this.source=source;this.width=width;this.height=height;
        var commits=source.Document.PresentationEvents.Where(e=>e.EventType==ReplayEventTypesV17.VisualStateCommitted).ToArray();
        if(commits.Any(e=>e.Presentation!.TruthEventSequence>=e.Sequence))
            throw new InvalidOperationException("可见提交早于对应的原状态记录。");
        waits=new HashSet<long>(commits.Select(e=>e.Presentation!.TruthEventSequence));
        Reset();
    }
    private void Reset()
    {
        cursor=0;lastTicks=-1;restore=true;bindings.Clear();commits=null;
        current=source.Document.InitialState;truth.Reset(current);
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
            if(stop<cursor||ticks<lastTicks)Reset();
            bool jump=restore||ticks-lastTicks>ReplayProtocolV17.TimebaseTicksPerSecond/2;
            while(cursor<stop)
            {
                var item=source.Events[cursor++];
                bool changed=Apply(item);
                if(!jump)
                {
                    if(changed)scene.ApplyState(current);
                    if(item.Presentation!=null)scene.ApplyPresentation(item,current,true);
                }
            }
            var active=current.Entities.Where(e=>e.IsPresent).ToArray();
            if(active.Any(e=>!bindings.ContainsKey((e.EntityId,e.SpawnGeneration))))
                throw new InvalidOperationException("该原时点缺少在场单位的实际出生与画面位置。");
            if(jump)
            {
                var checkpoint=new ReplayPresentationCheckpointV17{TimeTicks=ticks,EntityBindings=active.Select(e=>bindings[(e.EntityId,e.SpawnGeneration)]).ToList()};
                scene.Restore(current,checkpoint);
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
    private bool Apply(ReplayJournalEventV17 item)
    {
        if(item.Lane==ReplayJournalLanesV17.Truth)
        {
            bool wait=waits.Contains(item.Sequence);
            if(wait&&commits==null)commits=new V17VisibleCommits(current);
            truth.Apply(item,false);
            if(item.EventType is ReplayEventTypesV17.EntitySpawned or ReplayEventTypesV17.EntityDespawned or ReplayEventTypesV17.StateDeltaApplied)
            {
                var after=truth.Current;
                if(commits!=null)
                {
                    if(!commits.Observe(after,item.Sequence,wait))return false;
                    current=commits.State();
                }
                else current=after;
                return true;
            }
        }
        else if(item.Presentation is ReplayPresentationMessageV17 message)
        {
            if(message.EntityBinding is ReplayEntityPresentationBindingV17 birth)bindings[(birth.EntityId,birth.SpawnGeneration)]=birth;
            if(item.EventType==ReplayEventTypesV17.VisualStateCommitted&&commits!=null)
            {
                bool changed=commits.Commit(message.TruthEventSequence);
                if(!commits.Waiting){current=truth.Current;commits=null;}
                else if(changed)current=commits.State();
                return changed;
            }
        }
        return false;
    }
    public void Dispose()
    {
        try{world?.SetWorldActive(false);world?.Dispose();}
        finally{world=null;if(target!=null){target.Release();UnityEngine.Object.Destroy(target);}target=null;}
    }
}
