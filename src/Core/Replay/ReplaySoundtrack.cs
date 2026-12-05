using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Records;
using UnityEngine;

namespace Aura.Core.Replay
{
    internal sealed class ReplaySoundtrack
    {
        internal sealed class Voice
        {
            internal readonly string Channel;
            internal readonly double Start, Offset, Pitch;
            internal readonly float Gain;
            internal readonly bool Loop;
            internal readonly RecordedMediaCue Cue;
            internal double End;
            internal AudioClip? Clip;
            internal Voice(string channel,double start,double end,double offset,double pitch,float gain,bool loop,RecordedMediaCue cue)
            { Channel=channel; Start=start; End=end; Offset=offset; Pitch=pitch; Gain=gain; Loop=loop; Cue=cue; }
            internal double Position(double at) => Offset + (at-Start)*Pitch;
            private int first=-1;
            private float[] buffer=Array.Empty<float>();
            internal void Mix(double time,ref double left,ref double right)
            {
                var clip=Clip!;
                double sourceSample=Position(time)*clip.frequency;
                if(Loop)sourceSample%=clip.samples;
                if(sourceSample<0 || sourceSample>=clip.samples)return;
                int sample=(int)sourceSample;
                if(first<0 || sample<first || sample>=first+buffer.Length/clip.channels)
                {
                    first=sample/4096*4096;
                    int size=Math.Min(4096,clip.samples-first)*clip.channels;
                    if(buffer.Length!=size)buffer=new float[size];
                    if(!clip.GetData(buffer,first))throw new IOException("导出中途无法读取原音轨 " + Cue.ResourceKey);
                }
                int index=(sample-first)*clip.channels;
                left+=buffer[index]*Gain; right+=buffer[index+(clip.channels>1?1:0)]*Gain;
            }
        }
        internal readonly List<Voice> Voices = new List<Voice>();
        internal readonly List<string> Missing = new List<string>();
        internal readonly LegacyV17.Native.V17AudioTrack? Historical;
        internal bool HasAudio=>Historical?.HasAudio??Voices.Count>0;
        internal ReplaySoundtrack(IReadOnlyList<RecordObservation> observations, RecordInfo record, long fromMs, long throughMs, bool pcm,LegacyV17.V17Timeline? archive=null)
        {
            if(archive!=null){Historical=new LegacyV17.Native.V17AudioTrack(archive,fromMs,throughMs);Missing.AddRange(Historical.Missing);return;}
            var active=new Dictionary<string,Voice>(StringComparer.Ordinal);
            var all=new List<Voice>();
            foreach(var observation in observations.Where(o=>o.Kind==RecordObservationKind.MediaCue && o.Media!=null &&
                o.Player==record.Perspective && o.AdventureId==record.AdventureId && o.PresentationMilliseconds<=throughMs)
                .OrderBy(o=>o.PresentationMilliseconds).ThenBy(o=>o.ObservedUtc,StringComparer.Ordinal))
            {
                var cue=observation.Media!; double time=observation.PresentationMilliseconds/1000d;
                active.TryGetValue(cue.Channel,out var old);
                if(cue.Kind!="Start" && cue.Kind!="Stop" && cue.Kind!="Gain")continue;
                if(old!=null){old.End=Math.Min(old.End,time);active.Remove(cue.Channel);}
                if(cue.Kind=="Stop" || cue.Kind=="Gain" && old==null)continue;
                var source=cue.Kind=="Gain"?old!.Cue:cue;
                double offset=cue.SourceOffsetSeconds;
                double pitch=cue.Pitch;
                if(double.IsNaN(offset)||double.IsInfinity(offset)||double.IsNaN(pitch)||double.IsInfinity(pitch)||pitch<=0||
                    float.IsNaN(cue.Volume)||float.IsInfinity(cue.Volume)||offset<0 || source.DurationSeconds<=0)
                { if(time<=throughMs/1000d)Missing.Add(cue.Channel+" 的音频位置、时长或速度缺少记录。");continue; }
                bool loop=cue.Loop;
                double end=loop?double.PositiveInfinity:time+Math.Max(0,(source.DurationSeconds-offset)/pitch);
                var voice=new Voice(cue.Channel,time,end,offset,pitch,Math.Max(0,cue.Volume),loop,source);
                active[cue.Channel]=voice; all.Add(voice);
            }
            foreach(var voice in all.Where(v=>v.End>fromMs/1000d && v.Start<=throughMs/1000d && v.End>v.Start))
            {
                var resolved=NativeRecordedAudio.Resolve(voice.Cue,record.GameBuild);
                if(!resolved.IsSuccess){Missing.Add(voice.Channel+" "+voice.Cue.ResourceKey+"　"+(voice.Cue.Reason.Length>0?voice.Cue.Reason:resolved.Error.Message));continue;}
                var clip=resolved.Value;
                if(pcm && (clip.channels<1 || clip.channels>2 || clip.loadType!=AudioClipLoadType.DecompressOnLoad ||
                    !clip.GetData(new float[clip.channels],0)))
                { Missing.Add(voice.Channel+" "+voice.Cue.ResourceKey+"　音源未提供可读取的单声道或立体声采样。");continue; }
                voice.Clip=clip;Voices.Add(voice);
            }
        }
        internal byte[] Mix(long firstSample,int count,long startMs)
        {
            if(Historical!=null)return Historical.Pcm(checked(startMs*48+firstSample),count);
            var pcm=new byte[checked(count*4)];
            double begin=startMs/1000d+(double)firstSample/AviMovie.SampleRate, end=begin+(double)count/AviMovie.SampleRate;
            var playing=Voices.Where(v=>v.Start<end && v.End>begin).ToArray();
            for(int i=0;i<count;i++)
            {
                double time=begin+(double)i/AviMovie.SampleRate,left=0,right=0;
                foreach(var v in playing)if(time>=v.Start && time<v.End)v.Mix(time,ref left,ref right);
                void Write(int at,double value)
                { short sample=(short)Math.Round(Math.Max(-1,Math.Min(1,value))*(value<0?32768:32767));pcm[at]=(byte)sample;pcm[at+1]=(byte)(sample>>8); }
                Write(i*4,left); Write(i*4+2,right);
            }
            return pcm;
        }
    }
}
