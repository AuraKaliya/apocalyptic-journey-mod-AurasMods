using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Records;
using HarmonyLib;
using UnityEngine;

namespace Aura.Core.Records
{
    /// <summary>Observes the game's AudioManager after playback passed its resource, cooldown and source checks.</summary>
    internal sealed class NativeRecordMedia : IDisposable
    {
        private const string PatchId="Aura.Core.Records.Audio";
        private sealed class Asset
        {
            internal readonly string Resolver,Key;internal readonly int Index;
            internal Asset(string resolver,string key,int index=-1){Resolver=resolver;Key=key;Index=index;}
        }
        private sealed class Context
        {
            internal Context? Before;
            internal string? Path;
            internal AudioClip? Clip;
            internal AudioSource? Source;
        }
        private sealed class Bus
        {
            internal AudioSource Source=null!;
            internal AudioClip Clip=null!;
            internal RecordedMediaCue Start=null!;
            internal float Gain,Pitch;
            internal bool Loop;
        }
        private static NativeRecordMedia? current;
        [ThreadStatic] private static Context? context;
        private readonly AdventureRecordService service;
        private readonly Action<string> log;
        private readonly Harmony harmony=new Harmony(PatchId);
        private readonly Dictionary<string,Bus> buses=new Dictionary<string,Bus>(StringComparer.Ordinal);
        private readonly ConditionalWeakTable<AudioClip,Asset> clips=new ConditionalWeakTable<AudioClip,Asset>();
        private readonly FieldInfo? main=AccessTools.Field(typeof(AudioManager),"_bgmSource");
        private readonly FieldInfo? background=AccessTools.Field(typeof(AudioManager),"_backgroundBgmSource");
        private readonly FieldInfo? voices=AccessTools.Field(typeof(AudioManager),"_vocalSources");
        private readonly FieldInfo? mixer=AccessTools.Field(typeof(AudioManager),"audioMixer");
        private string archive="";
        internal bool Ready {get;}

        internal NativeRecordMedia(AdventureRecordService service,Action<string> log)
        {
            this.service=service;this.log=log;current=this;
            try
            {
                Hook("PlayEffect",new[]{typeof(string)},nameof(EffectPath),null,nameof(Pop));
                Hook("PlayEffect",new[]{typeof(AudioClip)},nameof(EffectClip),nameof(EffectPlayed),nameof(Pop));
                Hook("GetAvailableEffectSource",Type.EmptyTypes,null,nameof(EffectSource));
                Hook("PlayVocal",new[]{typeof(string),typeof(string)},nameof(VocalPath),null,nameof(Pop));
                Hook("PlayVocal",new[]{typeof(string),typeof(AudioClip)},null,nameof(VocalPlayed));
                Hook("PlayBGMList",new[]{typeof(string),typeof(bool)},nameof(MusicPath),null,nameof(Pop));
                Hook("PlayBGMListInternal",new[]{typeof(List<AudioClip>),typeof(string),typeof(bool),typeof(bool)},nameof(MusicList));
                Hook("PlayGameBgmList",new[]{typeof(bool)},nameof(MusicBefore),nameof(MusicAfter));
                Hook("PlayBackgroundBgmList",new[]{typeof(bool)},nameof(MusicBefore),nameof(MusicAfter));
                Hook("PromoteBackgroundBgm",Type.EmptyTypes,null,nameof(GainOrStop));
                Hook("RefreshBgmSourceVolumes",Type.EmptyTypes,null,nameof(GainOrStop));
                Ready=true;
            }
            catch(Exception ex){harmony.UnpatchAll(PatchId);Diag.For(log, "records.audio-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        private void Hook(string name,Type[] args,string? before=null,string? after=null,string? finish=null)
        {
            var target=AccessTools.Method(typeof(AudioManager),name,args)??throw new MissingMethodException(typeof(AudioManager).FullName,name);
            HarmonyMethod? H(string? entry)=>entry==null?null:new HarmonyMethod(typeof(NativeRecordMedia),entry);
            harmony.Patch(target,H(before),H(after),finalizer:H(finish));
        }
        private static void Push(string? path,AudioClip? clip,out Context __state){context=__state=new Context{Before=context,Path=path,Clip=clip};}
        private static void EffectPath(string __0,out Context __state)=>Push(string.IsNullOrEmpty(__0)?null:__0.StartsWith("Sounds/",StringComparison.Ordinal)?__0:"Sounds/"+__0,null,out __state);
        private static void EffectClip(AudioClip __0,out Context __state)=>Push(context?.Path,__0,out __state);
        private static void VocalPath(string __1,out Context __state)=>Push(__1,null,out __state);
        private static void MusicPath(string __0,out Context __state)=>Push("Configs/Musics/"+__0,null,out __state);
        private static void Pop(Context? __state){if(__state!=null&&ReferenceEquals(context,__state))context=__state.Before;}
        private static void EffectSource(AudioSource __result){if(context?.Clip!=null)context.Source=__result;}
        private static void EffectPlayed(AudioManager __instance,Context __state)=>current?.Observe(()=>
        {
            var world=current!;var source=__state.Source;var clip=__state.Clip;
            if(source==null||clip==null||!world.Collecting())return;
            var cue=world.Describe(clip,__state.Path);
            float scale=__instance.EffectVolume*(world.mixer?.GetValue(__instance) is UnityEngine.Object m&&m!=null?1:__instance.masterVolume);
            Set(cue,"Start","Effect/"+Guid.NewGuid().ToString("N"),0,source.volume*scale,source.pitch,false);world.service.Media(cue);
        });
        private static void VocalPlayed(AudioManager __instance,string __0,AudioClip __1)=>current?.Observe(()=>
        {
            var world=current!;
            if(__1==null||string.IsNullOrEmpty(__0)||!world.Collecting()||world.voices?.GetValue(__instance) is not Dictionary<string,AudioSource> voices||
                !voices.TryGetValue(__0,out var audio)||audio==null||audio.clip!=__1)return;
            var cue=world.Describe(__1,context?.Path);world.Start("Vocal/"+__0,audio,cue);
        });
        private static void MusicList(List<AudioClip> __0)=>current?.Observe(()=>
        {
            var world=current!;string? key=NativeRecordedAudio.Canonical(context?.Path);
            if(key==null||__0==null||ResourceLoader.Load<BGMList>(key)?.list is not List<AudioClip> source||!ReferenceEquals(source,__0))return;
            for(int i=0;i<source.Count;i++)
            {
                var clip=source[i];if(clip!=null&&!world.clips.TryGetValue(clip,out _))
                    world.clips.Add(clip,new Asset(NativeRecordedAudio.ListResolver,key,i));
            }
        });
        private static void MusicBefore(AudioManager __instance,bool __0,MethodBase __originalMethod,out bool __state)
        {
            var media=current;
            __state=false;if(media==null)return;
            try
            {
                var source=media.MusicSource(__instance,__originalMethod.Name);
                __state=!__0||source==null||source.clip==null||!source.isPlaying;
            }
            catch(Exception ex){Diag.For(media.log, "records.audio-query-unavailable")?.Write(("reason", ex.GetBaseException()));}
        }
        private static void MusicAfter(AudioManager __instance,bool __state,MethodBase __originalMethod)=>current?.Observe(()=>
        {
            var world=current!;
            if(!__state||!world.Collecting())return;
            var source=world.MusicSource(__instance,__originalMethod.Name);
            if(source!=null&&source.isPlaying&&source.clip!=null)world.Start(Channel(__originalMethod.Name),source,world.Describe(source.clip,null));
        });
        private static string Channel(string method)=>method=="PlayBackgroundBgmList"?"Bgm.Background":"Bgm.Main";
        private AudioSource? MusicSource(AudioManager manager,string method)=>(Channel(method)=="Bgm.Main"?main:background)?.GetValue(manager) as AudioSource;
        private static void GainOrStop()=>current?.Poll();
        private RecordedMediaCue Describe(AudioClip clip,string? path)
        {
            if(path!=null)
            {
                var named=NativeRecordedAudio.Describe(clip,NativeRecordedAudio.ClipResolver,path,-1,NativeRecordHooks.CurrentGameBuild);
                if(named.Resolvable)
                {
                    if(!clips.TryGetValue(clip,out _))clips.Add(clip,new Asset(named.Resolver,named.ResourceKey));
                    return named;
                }
            }
            clips.TryGetValue(clip,out var known);
            return NativeRecordedAudio.Describe(clip,known?.Resolver,known?.Key,known?.Index??-1,NativeRecordHooks.CurrentGameBuild);
        }
        private bool Collecting()
        {
            string selected=service.MediaArchive;
            if(selected!=archive){buses.Clear();archive=selected;}
            return selected.Length!=0;
        }
        private static void Set(RecordedMediaCue cue,string kind,string channel,double offset,float volume,float pitch,bool loop)
        {cue.Kind=kind;cue.Channel=channel;cue.SourceOffsetSeconds=offset;cue.Volume=volume;cue.Pitch=pitch;cue.Loop=loop;}
        private void Start(string channel,AudioSource source,RecordedMediaCue cue)
        {
            Stop(channel);
            Set(cue,"Start",channel,source.time,source.volume,source.pitch,source.loop);
            buses[channel]=new Bus{Source=source,Clip=source.clip,Start=cue,Gain=source.volume,Pitch=source.pitch,Loop=source.loop};
            service.Media(cue);
        }
        private void Stop(string channel)
        {
            if(!buses.TryGetValue(channel,out var bus))return;
            var cue=RecordJson.Decode<RecordedMediaCue>(RecordJson.Encode(bus.Start));cue.Kind="Stop";
            if(bus.Source!=null&&bus.Source.clip==bus.Clip)cue.SourceOffsetSeconds=bus.Source.time;
            service.Media(cue);buses.Remove(channel);
        }
        internal void Poll()=>Observe(()=>
        {
            if(!Ready||!Collecting())return;
            var manager=AudioManager.Instance;if(manager==null)return;
            Watch("Bgm.Main",main?.GetValue(manager) as AudioSource);Watch("Bgm.Background",background?.GetValue(manager) as AudioSource);
            if(voices?.GetValue(manager) is Dictionary<string,AudioSource> actors)
                foreach(var p in actors.ToArray())Watch("Vocal/"+p.Key,p.Value);
        });
        private void Watch(string channel,AudioSource? audio)
        {
            if(audio==null||!audio.isPlaying||audio.clip==null){Stop(channel);return;}
            if(!buses.TryGetValue(channel,out var bus)||bus.Clip!=audio.clip||bus.Source!=audio){Start(channel,audio,Describe(audio.clip,null));return;}
            if(Math.Abs(bus.Gain-audio.volume)<.0001f&&Math.Abs(bus.Pitch-audio.pitch)<.0001f&&bus.Loop==audio.loop)return;
            var cue=RecordJson.Decode<RecordedMediaCue>(RecordJson.Encode(bus.Start));
            Set(cue,"Gain",channel,audio.time,audio.volume,audio.pitch,audio.loop);
            bus.Gain=audio.volume;bus.Pitch=audio.pitch;bus.Loop=audio.loop;service.Media(cue);
        }
        private void Observe(Action read)
        {
            try{read();}catch(Exception ex){Diag.For(log, "records.audio-observation-failed")?.Write(("reason", ex.GetBaseException()));}
        }
        public void Dispose()
        {if(ReferenceEquals(current,this)){current=null;context=null;harmony.UnpatchAll(PatchId);}buses.Clear();}
    }
}
