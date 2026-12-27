using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Replay.Contract;
using Aura.Core.Replay.Native;
using UnityEngine;

namespace Aura.Core.Replay;

// Used only by preview and offline export. No live combat objects or gameplay callbacks are installed in this world.
internal sealed class StructuredFrameRenderer : IDisposable
{
    private readonly StructuredTrack source;
    private readonly Action<string>? log;
    private readonly int width,height;
    private readonly bool hud;
    private StructuredTrack.Take? take;
    private RenderTexture? target;
    private ReplayBattleSceneRuntime? world;
    private ReplayNotation? notes;
    private ReplayPickups? pickups;
    private ReplayAim? aim;
    private StructuredArt? art;
    private Color32[]? bars;
    private int lastLayout=-1;
    private long lastTicks=-1,lastSequence=-1;
    private ReplayVisibleState? visible;
    private readonly Dictionary<string,long> durations=new(StringComparer.Ordinal);
    internal StructuredFrameRenderer(StructuredTrack source,int width,int height,Action<string>? log,bool hud=true)
    {
        if(width<1||height<1)throw new ArgumentOutOfRangeException(nameof(width));
        this.log=log;this.hud=hud;this.source=source;this.width=width;this.height=height;
    }
    private void Prepare(StructuredTrack.Take selected)
    {
        if(take==selected&&world!=null)return;
        Dispose();
        var scene=selected.Catalog.Scene;
        double scale=Math.Min((double)width/scene.ReferenceWidth,(double)height/scene.ReferenceHeight);
        int w=Math.Max(1,(int)Math.Round(scene.ReferenceWidth*scale)),h=Math.Max(1,(int)Math.Round(scene.ReferenceHeight*scale));
        target=new RenderTexture(w,h,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB){hideFlags=HideFlags.HideAndDontSave};
        if(!target.Create())throw new InvalidOperationException("无法建立战场重建目标。");
        art=new StructuredArt(source.Content,selected.Art);
        var previous=StructuredArt.Active;
        try
        {
            StructuredArt.Active=art;
            world=new ReplayBattleSceneRuntime(selected.Catalog,hud,target,log);
        }
        finally{StructuredArt.Active=previous;}
        take=selected;
        if(take.Aim.Length>0)aim=new ReplayAim(world.HudCanvas,take.Aim);
        if(take.Pickups.Length>0)pickups=new ReplayPickups(source,take,world.HudCanvas);
        if(take.Notes.Length>0)notes=new ReplayNotation(source,take,world.HudCanvas,w,h);
    }
    internal static ReplayVisibleState State(StructuredTrack.Take take,int index,ReplayFrame picture)
    {
        var local=take.Layouts[index].Data;
        var state=ReplayStateReducer.Normalize(local.State!);
        var owner=take.Layouts[index].Row.Player;
        if(string.IsNullOrWhiteSpace(owner)||state.PerspectivePlayerId!=owner)
            throw new InvalidDataException("这段画面与本人的回放视角不符。");
        state.Cards.RemoveAll(card=>card.OwnerPlayerId!=owner);
        state.Resources.RemoveAll(resource=>resource.OwnerPlayerId!=owner);
        state.ZoneCounts.RemoveAll(zone=>zone.OwnerPlayerId!=owner);
        var units=picture.Units.ToDictionary(x=>x.Id,StringComparer.Ordinal);
        foreach(var actor in state.Entities)
        {
            if(!units.TryGetValue(actor.EntityId,out var unit))
            {
                actor.IsPresent=false;
                continue;
            }
            if(local.UnitGenerations!=null&&local.UnitGenerations.TryGetValue(actor.EntityId,out var generation)&&generation!=unit.Generation)
                throw new InvalidDataException("本次出场的角色布局尚未到达 "+actor.EntityId);
            actor.CurrentHp=unit.Health;actor.MaxHp=unit.MaximumHealth;actor.Defense=unit.Shield;actor.IsAlive=!unit.Dead;
            // ReplayTimeline has folded every confirmed intermediate state, including earlier hits at this timestamp.
            foreach(var descriptor in take.Catalog.Buffs)
            {
                string id=descriptor.Provenance.StableContentId;
                int level=unit.Buffs.FirstOrDefault(b=>b.Id==id)?.Level??0;
                var old=actor.Buffs.FirstOrDefault(x=>x.DescriptorId==descriptor.DescriptorId);
                if(old!=null){if(level<=0)actor.Buffs.Remove(old);else old.Level=level;}
                else if(level>0)actor.Buffs.Add(new ReplayBuffState{DescriptorId=descriptor.DescriptorId,InstanceId=actor.EntityId+"|"+id,Level=level});
            }
        }
        state.Entities.RemoveAll(actor=>!actor.IsPresent||picture.Fact.Kind==RecordEventKind.UnitRetired&&
            picture.Fact.FinalDefeat==true&&actor.EntityId==picture.Fact.After?.Id);
        return state;
    }
    private ReplayJournalEvent Timed(ReplayJournalEvent cue)
    {
        if(cue.EventType!=ReplayEventTypes.EffectPresented)return cue;
        var key=cue.Presentation!.EffectDescriptorId;
        if(!durations.TryGetValue(key,out var duration))
        {
            var effect=take!.Catalog.Effects.FirstOrDefault(d=>d.DescriptorId==key)??throw new InvalidDataException("缺少技能特效描述 "+key);
            duration=ReplayNativeEffectCompatibilityApi.Resolve(effect.ResourcePath).Select(x=>x.DurationMicroseconds).DefaultIfEmpty(120000).Max();
            durations[key]=duration;
        }
        var clone=ReplayFastClone.Event(cue);
        clone.Presentation!.DurationTicks=duration;
        return clone;
    }
    internal RenderTexture Display(ReplayFrame picture,ReplaySegment span)
    {
        Draw(picture,span,null);
        return target!;
    }
    internal string Draw(ReplayFrame picture,ReplaySegment span,Texture2D? destination)
    {
        var (selected,index)=source.Select(span,picture.Sequence,picture.PresentationMilliseconds);
        Prepare(selected);
        var scene=world!;
        var previous=RenderTexture.active;
        var previousArt=StructuredArt.Active;
        long ticks=checked(picture.PresentationMilliseconds*(ReplayProtocol.TimebaseTicksPerSecond/1000));
        try
        {
            StructuredArt.Active=art;
            using var original=scene.BeginArt();
            scene.SetWorldActive(true);
            bool restore=index!=lastLayout||lastTicks>ticks||lastSequence>picture.Sequence||ticks-lastTicks>500_000;
            if(restore||lastSequence!=picture.Sequence)visible=State(selected,index,picture);
            bool Eligible(ReplayJournalEvent e)=>e.TimeTicks<=ticks&&
                (e.EventType!=ReplayEventTypes.CardMotionPresented||e.Presentation!.CardView?.OwnerPlayerId==visible!.PerspectivePlayerId)&&
                e.Presentation!.TruthEventSequence<=picture.Sequence&&
                e.Presentation.TruthEventSequence>=span.FirstSequence&&e.TimeTicks>=span.StartMilliseconds*1000;
            if(restore)
            {
                scene.Restore(visible!,selected.Layouts[index].Data.Layout);
                scene.RestoreTimedPresentationsAt(selected.Cues.Where(Eligible).Select(Timed),ticks,false);
            }
            else
            {
                if(picture.Sequence!=lastSequence)scene.ApplyState(visible!);
                foreach(var e in selected.Cues)
                {
                    if(e.TimeTicks>ticks)break;
                    if((e.TimeTicks>lastTicks||e.Presentation!.TruthEventSequence>lastSequence)&&Eligible(e))
                        scene.ApplyPresentation(Timed(e),visible!,true);
                }
                scene.Tick(ticks);
            }
            pickups?.At(picture,span);
            notes?.At(picture,span);
            aim?.At(picture,span);
            scene.Draw();
            if(destination!=null)
            {
                CopyFrame(destination);
            }
            lastTicks=ticks;lastLayout=index;lastSequence=picture.Sequence;
            return selected.Layouts[index].Row.Id;
        }
        catch{lastLayout=-1;throw;}
        finally{StructuredArt.Active=previousArt;RenderTexture.active=previous;scene.SetWorldActive(false);}
    }
    private void CopyFrame(Texture2D destination)
    {
            if(width!=target!.width||height!=target.height)
            {
                if(bars==null){bars=new Color32[width*height];Array.Fill(bars,new Color32(0,0,0,255));}
                destination.SetPixels32(bars);
            }
            RenderTexture.active=target;
            destination.ReadPixels(new Rect(0,0,target.width,target.height),(width-target.width)/2,(height-target.height)/2,false);
            destination.Apply(false,false);
    }
    public void Dispose()
    {
        try{pickups?.Dispose();pickups=null;notes?.Dispose();world?.SetWorldActive(false);world?.Dispose();}
        finally
        {
            notes=null;aim=null;world=null;take=null;visible=null;lastLayout=-1;lastTicks=lastSequence=-1;durations.Clear();
            art?.Dispose();art=null;
            if(target!=null){target.Release();UnityEngine.Object.Destroy(target);}target=null;
        }
    }
}
