using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Aura.Core.Replay
{
    internal sealed class ReplayPlaybackAudio : IDisposable
    {
        private readonly Dictionary<ReplaySoundtrack.Voice,AudioSource> playing=new Dictionary<ReplaySoundtrack.Voice,AudioSource>();
        private GameObject? output;
        internal void Show(ReplaySoundtrack soundtrack,double milliseconds,double speed)
        {
            double time=milliseconds/1000d;
            foreach(var previous in playing.Keys.Where(v=>time<v.Start||time>=v.End).ToArray())
            {var source=playing[previous];source.Stop();UnityEngine.Object.Destroy(source);playing.Remove(previous);}
            foreach(var voice in soundtrack.Voices.Where(v=>v.Start<=time && time<v.End))
            {
                if(playing.ContainsKey(voice)||voice.Clip==null)continue;
                if(output==null){output=new GameObject("Aura.Core.Replay.Audio"){hideFlags=HideFlags.HideAndDontSave};UnityEngine.Object.DontDestroyOnLoad(output);}
                var source=output.AddComponent<AudioSource>();
                source.playOnAwake=false;source.spatialBlend=0;source.clip=voice.Clip;source.loop=voice.Loop;
                source.volume=voice.Gain;source.pitch=(float)(voice.Pitch*speed);
                double position=voice.Position(time);
                if(voice.Loop)position%=voice.Clip.length;
                source.timeSamples=Mathf.Clamp((int)(position*voice.Clip.frequency),0,voice.Clip.samples-1);
                source.Play();playing.Add(voice,source);
            }
        }
        public void Dispose()
        {
            if (output is null) return;
            if(output!=null){foreach(var source in playing.Values)if(source!=null)source.Stop();UnityEngine.Object.Destroy(output);}
            output=null;playing.Clear();
        }
    }
}
