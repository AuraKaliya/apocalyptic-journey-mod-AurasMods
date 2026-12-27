using System;
using System.Collections.Generic;
using Aura.Core.Adventure.Worlds;
using Aura.Core.Api.Adventure.Worlds;
using Aura.Core.Presentation.Media;
using UnityEngine;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation;

// Belongs to the journey, not a particular redraw. Retain silence if a recording is missing.
internal sealed class JourneyAudio : IDisposable
{
    readonly Dictionary<WorldCue,AudioClip?> clips=new();
    readonly Dictionary<(WorldCue,float),float> played=new();
    readonly WorldCatalog world;
    readonly Action<string> log;
    readonly AudioSource[] sources=new AudioSource[9];
    int next;
    float routeDue,wind;
    bool awake=true;
    public JourneyAudio(WorldCatalog world,Transform root,Action<string> log)
    {
        this.world=world;this.log=log;
        var output=new GameObject("World ambience");
        output.transform.SetParent(root,false);
        for(int i=0;i<sources.Length;i++)
        {
            var source=sources[i]=output.AddComponent<AudioSource>();
            source.playOnAwake=false;source.spatialBlend=0;source.priority=i==0?200:128;
            NativeMediaPlayer.RouteEffect(source);
        }
        var air=sources[0];air.loop=true;air.clip=Get(WorldCue.Wind);
        if(air.clip!=null){air.volume=0;air.Play();}
    }
    AudioClip? Get(WorldCue cue)
    {
        if(clips.TryGetValue(cue,out var clip))return clip;
        try
        {
            var samples=WorldSound.Decode(world.Sound(cue));
            clip=AudioClip.Create("Journey."+cue,samples.Length,1,WorldSound.Rate,false);
            if(!clip.SetData(samples,0))throw new InvalidOperationException("PCM rejected");
        }
        catch(Exception ex)
        {
            if(clip!=null)Object.Destroy(clip);
            clip=null;log("[World] Sound "+cue+" "+ex.GetBaseException().Message);
        }
        clips[cue]=clip;return clip;
    }
    public void Tick(bool focus,float target)
    {
        if(focus!=awake)
        {
            awake=focus;
            foreach(var s in sources)if(awake)s.UnPause();else s.Pause();
        }
        if(!awake)return;
        var air=sources[0];
        if(Time.unscaledTime>=routeDue)
        {
            routeDue=Time.unscaledTime+.3f;
            NativeMediaPlayer.RouteEffect(air);wind=air.volume;
        }
        air.volume=wind*target;
    }
    public void Play(WorldCue cue,float gain=1,float pitch=1,float pan=0)
    {
        float now=Time.unscaledTime;
        // Echo claims and spell releases share the chime sample, at distinct pitches.
        var key=(cue,cue==WorldCue.Chime||cue==WorldCue.Bell?pitch:0);
        if(!awake||!Application.isFocused||played.TryGetValue(key,out var t)&&now-t<.065f)return;
        var clip=Get(cue);if(clip==null)return;
        played[key]=now;
        var s=sources[1+(next++%8)];
        s.Stop();s.clip=clip;NativeMediaPlayer.RouteEffect(s);
        s.volume*=Mathf.Clamp01(gain);s.pitch=pitch;s.panStereo=Mathf.Clamp(pan,-.85f,.85f);
        s.Play();
    }
    public void Dispose()
    {
        foreach(var s in sources)if(s!=null){s.Stop();s.clip=null;}
        foreach(var clip in clips.Values)if(clip!=null)Object.Destroy(clip);
        clips.Clear();
    }
}
