using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;

namespace Aura.Core.Replay.LegacyV17.Native;

internal sealed class V17AudioTrack
{
    internal const int Frequency=48000;
    private sealed class Voice
    {
        internal readonly ReplayAudioDataV17 Samples;
        internal readonly ReplayAudioCueV17 Cue;
        internal readonly long Start,End;
        internal Voice(ReplayAudioDataV17 data,ReplayAudioCueV17 cue,long selectionEnd)
        {
            Cue=cue;Samples=data;Start=cue.StartSample;
            long frames=data.Samples.LongLength/data.Channels;
            if(cue.SourceOffsetSample<0||cue.SourceOffsetSample>=frames||cue.LoopEndSample>frames||cue.LoopStartSample<0||
                cue.LoopEndSample!=0&&cue.LoopEndSample<=cue.LoopStartSample)throw new InvalidDataException("原声音的起点或循环界限不在这份音频内。");
            long natural=cue.LoopEndSample>cue.LoopStartSample?Math.Max(0,selectionEnd-Start):
                (long)Math.Floor((frames-cue.SourceOffsetSample)*(double)Frequency/data.SampleRate/Rate);
            End=checked(Start+(cue.DurationSamples>0?Math.Min(cue.DurationSamples,natural):natural));
        }
        private double Rate=>Math.Max(1d/16,Cue.PlaybackRateQ16/65536d);
        internal void Mix(float[] destination,int count,long first)
        {
            long begin=Math.Max(first,Start),end=Math.Min(first+count,End);
            if(end<=begin)return;
            var cue=Cue;var data=Samples;long frames=data.Samples.Length/data.Channels;
            float pan=Math.Max(-1f,Math.Min(1f,cue.PanQ16/65536f)),gain=cue.GainQ16/65536f;
            float left=gain*(pan>0?1-pan:1),right=gain*(pan<0?1+pan:1);
            for(long at=begin;at<end;at++)
            {
                long elapsed=at-Start;double pos=cue.SourceOffsetSample+elapsed*data.SampleRate/(double)Frequency*Rate;
                if(cue.LoopEndSample>cue.LoopStartSample&&pos>=cue.LoopEndSample)
                    pos=cue.LoopStartSample+(pos-cue.LoopStartSample)%(cue.LoopEndSample-cue.LoopStartSample);
                int lo=(int)Math.Min(frames-1,(long)Math.Floor(pos)),hi=(int)Math.Min(frames-1,lo+1);
                float t=(float)(pos-lo),env=1;
                if(cue.FadeInSamples>0&&elapsed<cue.FadeInSamples)env=Math.Min(env,elapsed/(float)cue.FadeInSamples);
                if(cue.FadeOutSamples>0&&End-at<=cue.FadeOutSamples)env=Math.Min(env,(End-at)/(float)cue.FadeOutSamples);
                float FromChannel(int ch){int a=lo*data.Channels+ch,b=hi*data.Channels+ch;return data.Samples[a]+(data.Samples[b]-data.Samples[a])*t;}
                int i=checked((int)(at-first)*2);
                destination[i]=Clamp(destination[i]+FromChannel(0)*left*env);
                destination[i+1]=Clamp(destination[i+1]+FromChannel(data.Channels-1)*right*env);
            }
        }
    }
    private readonly List<Voice> voices=new();
    internal readonly List<string> Missing=new();
    internal bool HasAudio=>voices.Count!=0;
    internal V17AudioTrack(V17Timeline source,long fromMs,long throughMs)
    {
        using var originalAssets=new V17NativeAssets();
        using var originalScope=originalAssets.Enter();
        var cache=new Dictionary<string,ReplayAudioDataV17>(StringComparer.Ordinal);
        var issues=new HashSet<string>(StringComparer.Ordinal);
        long total=0,begin=checked(fromMs*48),end=checked(throughMs*48+1);
        foreach(var row in source.Document.PresentationEvents)
        {
            var cue=row.Presentation?.Audio;if(cue==null||cue.StartSample>=end||cue.DurationSamples>0&&cue.StartSample+cue.DurationSamples<=begin)continue;
            try
            {
                string key=ReplayAudioResourceIdentityV17.Key(cue);
                if(!cache.TryGetValue(key,out var audio))
                {
                    if(!string.IsNullOrEmpty(cue.AssetSha256))audio=ReplayAudioDataV17.FromWave(source.ReadAsset(cue.AssetSha256));
                    else
                    {
                        V17NativeResources.CheckBuild(source.Document.Header.GameBuildProvenance);
                        string path=ReplayAudioResourceIdentityV17.ResourcePath(cue);
                        var clip=V17NativeResources.Load<AudioClip>(path,true)??V17NativeResources.Load<AudioClip>(path,false)??throw new InvalidDataException("缺原游戏声音 "+path);
                        long values=checked((long)clip.samples*clip.channels);
                        if(values<=0||values>ReplayAudioDataV17.MaximumSampleValues||values>64L*1024*1024-total||clip.channels is <1 or >2)
                            throw new InvalidDataException("原音轨超出可解码预算。");
                        if(clip.loadState==AudioDataLoadState.Unloaded)clip.LoadAudioData();
                        var pcm=new float[(int)values];if(!clip.GetData(pcm,0))throw new InvalidDataException("原音轨未提供可读的采样。");
                        audio=new ReplayAudioDataV17(pcm,clip.frequency,clip.channels);
                    }
                    if(audio.Samples.LongLength>64L*1024*1024-total)throw new InvalidDataException("本段旧音轨超出可解码总量。");
                    total+=audio.Samples.LongLength;cache.Add(key,audio);
                }
                var voice=new Voice(audio,cue,end);if(voice.End>begin)voices.Add(voice);
            }
            catch(Exception e){issues.Add("原声音 #"+row.Sequence+" "+e.GetBaseException().Message);}
        }
        Missing.AddRange(issues);
    }
    private static float Clamp(float value)=>Math.Max(-1f,Math.Min(1f,value));
    internal void Mix(float[] destination,long first)
    {
        Array.Clear(destination,0,destination.Length);int count=destination.Length/2;
        foreach(var voice in voices)voice.Mix(destination,count,first);
    }
    internal byte[] Pcm(long first,int count)
    {
        var samples=new float[checked(count*2)];Mix(samples,first);var bytes=new byte[checked(samples.Length*2)];
        for(int i=0;i<samples.Length;i++){short s=(short)Math.Round(samples[i]*32767f);bytes[2*i]=(byte)s;bytes[2*i+1]=(byte)(s>>8);}
        return bytes;
    }
}
