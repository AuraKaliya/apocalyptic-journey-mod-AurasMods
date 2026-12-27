using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using UnityEngine;

namespace Aura.Core.Presentation.Media;

internal sealed partial class NativeMediaSignals
{
    // Only the local player's installed battle skin can own this view. Host
    // animation arrays, state, bounds, index and per-frame timers stay native.
    private sealed class BuffView
    {
        internal FightSkin Skin=null!;
        internal SpriteRenderer Renderer=null!;
        internal RoleBuffAppearance Rule=null!;
        internal readonly string Lease="battle-appearance/"+Guid.NewGuid().ToString("N");
        internal readonly CancellationTokenSource Cancellation=new();
        internal readonly Dictionary<Sprite,(string State,int Index)> Originals=new();
        internal readonly Dictionary<string,Sprite> Poses=new(StringComparer.Ordinal);
        internal readonly RoleBuffPlayback Clock=new();
        internal RoleLevelPlayback? Levels;
        internal Task<(RoleFrameTransition? Frames,Exception? Error)> Loading=null!;
        internal RoleFrameTransition? Frames;
        internal Sprite? Source,Shown;
        internal RoleFrameSurface? Surface;
        internal bool Ready,Failed,Dead,PendingReflection;
        internal float LastTime;
        internal long Revision;
    }
    private BuffView? buffView;
    private bool animateOpeningBuff;

    private void WatchRoleBuff(FightSkin skin)
    {
        if(!battle.Equals(skin.Scope)||skin.Actor is not FightPlayer||!skin.LocalCostume||skin.Applied==null||
            !ReferenceEquals(FightPlayer.Instance?.Status,skin.Body)||skin.Plan is not {} set||!set.Sprites.TryGetValue("Idle",out var idle)||
            skin.BuffRevision==skin.Revision||!SameFightSkin(skin)||!CardSceneHistory.Active(skin.Fight.fightType))return;
        skin.BuffRevision=skin.Revision;
        try
        {
            var plan=media.BuffFrames(skin.Scope,set,skin.Subject);
            if(buffView is {} prior)
            {
                if(prior.Skin==skin&&plan!=null&&ReferenceEquals(plan.Rule,prior.Rule))
                {prior.Revision=skin.Revision;return;}
                ReleaseRoleBuff();
            }
            if(plan==null||set.Sprites.Count!=set.Tracks.Count){animateOpeningBuff=false;return;}
            if(skin.Body.transform.Find("body")?.GetComponent<SpriteRenderer>() is not {} renderer)
            {skin.BuffRevision=-1;return;}
            bool opening=animateOpeningBuff;
            animateOpeningBuff=false;
            var v=buffView=new BuffView{Skin=skin,Renderer=renderer,Rule=plan.Rule,Revision=skin.Revision};
            if(v.Rule.Levels is {} levels)v.Levels=new RoleLevelPlayback(levels,opening);
            foreach(var track in set.Tracks)
            {
                var frames=set.Sprites[track.State];
                for(int i=0;i<frames.Length;i++)v.Originals.Add(frames[i],(track.State,v.Levels==null?i:v.Originals.Count));
            }
            v.Dead=skin.Body.state==IStatusManager.State.Dead;
            v.Clock.Snap(!opening&&!v.Dead&&HasRoleBuff(v));
            // Decode immutable, verified bytes off the Unity thread. Polling
            // only the current view prevents late completion from attaching.
            var token=v.Cancellation.Token;
            int count=v.Levels==null?idle.Length:v.Originals.Count;
            string file=plan.File,digest=plan.Rule.IdleTransition.Sha256;
            v.Loading=Task.Run<(RoleFrameTransition?,Exception?)>(()=>{
                try{return (RoleFrameTransition.Load(file,digest,count,token),null);}
                catch(Exception ex){return (null,ex);}
            });
            foreach(var pose in plan.Poses)
            {
                player.Probe(pose.Value,v.Lease,ok=>{
                    if(buffView!=v)return;
                    if(!ok||player.SpriteFor(pose.Value) is not {} sprite)v.Failed=true;
                    else v.Poses[pose.Key]=sprite;
                });
            }
        }
        catch(Exception ex){FailRoleBuff(skin,ex);}
    }

    private static bool HasRoleBuff(BuffView v)=>v.Skin.Body.GetBuff(v.Rule.Buff)?.buffConfig?.Level>0;

    private void ObserveRoleLevel(IBuffItemConfig written)
    {
        if(buffView is not {Ready:true,Dead:false,Levels:{} playback} v)return;
        try
        {
            if(ReferenceEquals(written.status,v.Skin.Body)&&written.BuffId==v.Rule.Buff)
                playback.Observe(written,written.Level);
        }
        catch(Exception ex){FailRoleBuff(v.Skin,ex);}
    }

    private bool CurrentBuffSkin(BuffView v)
    {
        if(v.Revision==media.SceneryResourceRevision)return true;
        // A catalog update can be unrelated to this character. Re-authorize
        // immediately so the discovery interval cannot flash the normal skin.
        var s=v.Skin;
        var options=media.BattleRoleAssets(s.Scope,s.Body.InstanceId,s.Subject,true);
        if(!RetainFightSkin(s,s.Scope,FightSkinKey(options),options))
        {ReleaseRoleBuff(true);return false;}
        WatchRoleBuff(s);
        return buffView==v&&v.Revision==media.SceneryResourceRevision;
    }

    private void TickRoleBuff()
    {
        if(buffView is not {} v)return;
        var skin=v.Skin;
        try
        {
            if(!battle.Equals(skin.Scope)||!SameFightSkin(skin)||!CardSceneHistory.Active(skin.Fight.fightType)||
                v.Renderer==null||!ReferenceEquals(skin.Actor.AnimatedStateSprites,skin.Applied))
            {ReleaseRoleBuff(true);return;}
            if(!CurrentBuffSkin(v))return;
            if(v.Failed)throw new InvalidDataException("A battle appearance pose could not be loaded.");
            if(skin.Body.state==IStatusManager.State.Dead)
            {
                v.Dead=true;RestoreBuffFrame(v);return;
            }
            if(!v.Ready)
            {
                if(!v.Loading.IsCompleted||v.Poses.Count!=v.Rule.Poses.Count)return;
                var result=v.Loading.GetAwaiter().GetResult();
                v.Frames=result.Frames??throw result.Error!;
                if(v.Levels is {} levels&&levels.Steps!=v.Frames.Steps)
                    throw new InvalidDataException("Incorrect number of battle appearance level samples.");
                foreach(var sprite in v.Originals.Keys)CheckFrame(v.Frames,sprite);
                foreach(var sprite in v.Poses.Values)CheckFrame(v.Frames,sprite);
                v.Ready=true;v.LastTime=Time.time;
            }
            float now=Time.time;
            if(v.Levels is {} playback)
            {
                var buff=skin.Body.GetBuff(v.Rule.Buff)?.buffConfig;
                playback.Tick(buff,buff?.Level??0,v.Dead,(now-v.LastTime)*GameSpeed.Multiplier,v.Rule.EnterSeconds);
            }
            else
            {
                bool active=HasRoleBuff(v);
                if(!v.Dead&&(active?v.Clock.Progress<1:v.Clock.Progress>0))
                    v.Clock.Advance(active,now-v.LastTime,GameSpeed.Duration((float)v.Rule.EnterSeconds),GameSpeed.Duration((float)v.Rule.ExitSeconds));
                else v.Clock.Snap(active);
            }
            v.Dead=false;
            v.LastTime=now;
            ShowBuffFrame(v,true);
        }
        catch(Exception ex){FailRoleBuff(skin,ex);}
    }

    private static void CheckFrame(RoleFrameTransition frames,Sprite sprite)
    {
        if(sprite==null||sprite.rect.width!=frames.Width||sprite.rect.height!=frames.Height)
            throw new InvalidDataException("Battle appearance and installed frame sizes differ.");
    }

    // PlayAnimatedPerFrame advances its index *after* SetSprite. Use the actual
    // displayed source, including the confirmed Skill temporarily held in Idle.
    private static void AfterRoleSprite(StatusManager __instance)
    {
        if(current is not {} h||h.buffView is not { Ready:true,Dead:false } v||!ReferenceEquals(__instance,v.Skin.Body)||
            !ReferenceEquals(v.Skin.Actor.AnimatedStateSprites,v.Skin.Applied))return;
        try{if(h.CurrentBuffSkin(v))ShowBuffFrame(v,false);}
        catch(Exception ex){h.FailRoleBuff(v.Skin,ex);}
    }

    private static void BeforeRoleReflection(FightObject __instance,ref Sprite __0)
    {
        if(current?.buffView is {} v&&ReferenceEquals(v.Skin.Actor,__instance)&&ReferenceEquals(v.Source,__0)&&
            v.Shown!=null&&v.Renderer!=null&&v.Renderer.sprite==v.Shown)
        {__0=v.Shown;v.PendingReflection=false;}
    }

    private static void ShowBuffFrame(BuffView v,bool reflect)
    {
        var renderer=v.Renderer;
        if(renderer==null||v.Skin.Body.state==IStatusManager.State.Dead)return;
        var shown=renderer.sprite;
        var original=v.Shown!=null&&shown==v.Shown?v.Source:shown;
        if(original==null||!v.Originals.TryGetValue(original,out var source))
        {v.Source=v.Shown=null;return;}
        var action=v.Skin.Body.animatedState;
        if(!v.Skin.Written.TryGetValue(action,out var written)||!v.Skin.Applied!.TryGetValue(action,out var used)||
            !ReferenceEquals(written,used)){RestoreBuffFrame(v);return;}
        Sprite target=original;
        if(v.Levels is {} playback)
        {
            if(playback.Step>0)target=(v.Surface??=new RoleFrameSurface(v.Frames!,original)).Draw(source.Index,playback.Step);
        }
        else if(source.State=="Idle")
        {
            int step=v.Clock.Step(v.Frames!.Steps);
            if(step!=0)target=(v.Surface??=new RoleFrameSurface(v.Frames,original)).Draw(source.Index,step);
        }
        else if(v.Clock.ShowPose())target=v.Poses[source.State];
        v.Source=original;v.Shown=target==original?null:target;
        if(shown!=target)
        {
            renderer.sprite=target;
            v.PendingReflection=true;
        }
        // FightUI also calls SetSprite directly without SyncReflectionSprite.
        if(reflect&&v.PendingReflection)ReflectBuffFrame(v);
    }

    private static void ReflectBuffFrame(BuffView v)
    {
        v.PendingReflection=false;
        if(v.Skin.Actor!=null&&v.Skin.Body!=null&&ReferenceEquals(v.Skin.Actor.Status,v.Skin.Body)&&
            v.Skin.Body.state!=IStatusManager.State.Dead)
            v.Skin.Actor.SyncReflectionFromRenderer(v.Renderer,v.Renderer.enabled&&v.Skin.Body.animatedState==IStatusManager.AnimatedState.Idle);
    }

    private static void RestoreBuffFrame(BuffView v)
    {
        if(v.Shown!=null&&v.Source!=null&&v.Renderer!=null&&v.Renderer.sprite==v.Shown)
        {v.Renderer.sprite=v.Source;ReflectBuffFrame(v);}
        v.Source=v.Shown=null;
    }

    private void FailRoleBuff(FightSkin skin,Exception ex)
    {
        Diag.For(log,"presentation.skin-unavailable")?.Write(("option",skin.Plan?.Portrait.Id),("reason",ex.GetBaseException()));
        ReleaseRoleBuff();
    }

    private void ReleaseRoleBuff(bool temporary=false)
    {
        if(buffView is not {} v)return;
        buffView=null;
        if(temporary)v.Skin.BuffRevision=-1;
        v.Cancellation.Cancel();v.Cancellation.Dispose();
        try{RestoreBuffFrame(v);}
        catch(Exception ex){Diag.For(log,"presentation.signal-failed")?.Write(("reason",ex.GetBaseException()));}
        finally
        {
            v.Surface?.Dispose();
            player.Stop(v.Lease);
        }
    }
}
