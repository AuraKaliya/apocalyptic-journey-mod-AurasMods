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
        private AudioClip? legacyClip;
        internal void Show(ReplaySoundtrack soundtrack,double milliseconds,double speed)
        {
            if(soundtrack.Historical is LegacyV17.Native.V17AudioTrack historical)
            {
                if(!historical.HasAudio||output!=null)return;
                output=new GameObject("Aura.Core.Replay.V17Audio"){hideFlags=HideFlags.HideAndDontSave};
                UnityEngine.Object.DontDestroyOnLoad(output);
                long cursor=checked((long)Math.Round(milliseconds*48));
                legacyClip=AudioClip.Create("V17 original perspective",48000*5,2,48000,true,data=>
                {long first=System.Threading.Interlocked.Add(ref cursor,data.Length/2)-data.Length/2;historical.Mix(data,first);});
                var player=output.AddComponent<AudioSource>();player.playOnAwake=false;player.spatialBlend=0;player.clip=legacyClip;
                player.pitch=(float)speed;player.loop=true;player.Play();return;
            }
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
            if (output is null && legacyClip is null) return;
            if(output!=null){foreach(var source in playing.Values)if(source!=null)source.Stop();UnityEngine.Object.Destroy(output);}
            if(legacyClip!=null)UnityEngine.Object.Destroy(legacyClip);legacyClip=null;
            output=null;playing.Clear();
        }
    }
}
