using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.Networking;
using UnityEngine.UI;
using UnityEngine.Video;

namespace Aura.Core.Presentation.Media
{
    internal sealed class NativeMediaPlayer:MonoBehaviour,IDisposable
    {
        private sealed class Loaded
        {
            internal readonly HashSet<string> Users=new HashSet<string>(StringComparer.Ordinal);
            internal readonly List<Action<bool>> Waiting=new List<Action<bool>>();
            internal bool Complete,Good,Owned;internal AudioClip? Clip;internal Texture2D? Texture;internal Sprite? Sprite;
            internal string? Video;internal double VideoLength;internal UnityWebRequest? Request;internal GameObject? ProbeVideo;
        }
        private sealed class Live
        {
            internal Action? ReleaseMaterial;
            internal string Id="",Channel="";internal GameObject Object=null!;internal Action<bool> End=null!;internal Action Begin=null!;
            internal float Remaining;internal double Duration;internal AudioSource? Audio,Output;internal VideoPlayer? Video;internal PresentationSlot Slot;internal string Subject="";
            internal bool Persistent,Paused,Started;internal float StartLimit,StallUntil;internal double LastVideoTime=-1;internal readonly List<(AudioSource Source,bool WasMuted)> Muted=new List<(AudioSource,bool)>();
        }
        private readonly Dictionary<string,Loaded> cache=new Dictionary<string,Loaded>(StringComparer.Ordinal);
        private readonly Dictionary<string,Live> live=new Dictionary<string,Live>(StringComparer.Ordinal);
        private readonly Dictionary<string,List<Live>> stacks=new Dictionary<string,List<Live>>(StringComparer.Ordinal);
        private static readonly MethodInfo? Redirect=AccessTools.Method(typeof(ResourceLoader),"GetRedirectedPath",new[]{typeof(string)});
        private Action<string> log=_=>{};
        internal static bool Canonical(string path)
        {
            if(string.IsNullOrEmpty(path)||Path.HasExtension(path))return false;
            try{return Redirect?.Invoke(null,new object[]{path}) is string actual&&path==actual;}
            catch{return false;}
        }
        internal static bool MusicKey(string value,out string path,out int index)
        {
            path="";index=-1;if(value==null||!value.StartsWith("game:music/",StringComparison.Ordinal))return false;
            string[] parts=value.Substring(11).Split('/');if(parts.Length!=2||!int.TryParse(parts[1],out index)||index<0)return false;
            try{if(PresentationAssets.NativeMusic(parts[0],index)!=value)return false;}catch(ArgumentException){return false;}
            path="Configs/Musics/"+parts[0];return true;
        }
        internal static AudioClip? MusicClip(string path,int index)
        {
            var list=Canonical(path)?ResourceLoader.Load<BGMList>(path):null;
            return list!=null&&list.list!=null&&index>=0&&index<list.list.Count?list.list[index]:null;
        }
        internal static NativeMediaPlayer Create(Action<string> log)
        {
            var go=new GameObject("Aura.Core.Presentation.Media");DontDestroyOnLoad(go);
            var player=go.AddComponent<NativeMediaPlayer>();player.log=log;return player;
        }
        internal void Probe(MediaService.Asset asset,string user,Action<bool> ready,bool mapCard=false)
        {
            string identity=asset.Identity;
            if(cache.TryGetValue(identity,out var existing))
            {
                existing.Users.Add(user);if(existing.Complete)ready(existing.Good);else existing.Waiting.Add(ready);return;
            }
            var entry=new Loaded();entry.Users.Add(user);entry.Waiting.Add(ready);cache.Add(identity,entry);
            // Small published node PNGs can be resident before the first visible frame. Larger
            // assets and host addresses use the normal asynchronous loader. Both share one lease cache.
            if(mapCard&&TrySmallPng(entry,asset.Path)){Complete(entry,true);return;}
            StartCoroutine(Load(entry,asset));
        }
        private static bool TrySmallPng(Loaded item,string path)
        {
            if(!path.EndsWith(".png",StringComparison.OrdinalIgnoreCase))return false;
            Texture2D? texture=null;
            try
            {
                using var stream=File.OpenRead(path);
                if(stream.Length<24||stream.Length>384*1024)return false;
                using var reader=new BinaryReader(stream);
                var bytes=reader.ReadBytes((int)stream.Length);
                int Side(int i)=>(bytes[i]<<24)|(bytes[i+1]<<16)|(bytes[i+2]<<8)|bytes[i+3];
                if(bytes.Length<24||Side(0)!=unchecked((int)0x89504e47)||Side(16) is <1 or >512||Side(20) is <1 or >512)return false;
                texture=new Texture2D(2,2,TextureFormat.RGBA32,false);
                if(!texture.LoadImage(bytes,false))return false;
                item.Sprite=Sprite.Create(texture,new Rect(0,0,texture.width,texture.height),Vector2.one*.5f);
                if(item.Sprite==null)return false;
                item.Texture=texture;item.Owned=true;return true;
            }
            catch(Exception e) when(e is IOException or UnauthorizedAccessException or ArgumentException or UnityException){return false;}
            finally{if(texture!=null&&item.Sprite==null)Destroy(texture);}
        }
        private IEnumerator Load(Loaded item,MediaService.Asset asset)
        {
            if(MusicKey(asset.Path,out var music,out int index)){item.Clip=MusicClip(music,index);Complete(item,item.Clip!=null);yield break;}
            if(GameMedia.TryResolveAddress(asset.Path,out var gameKind,out var key))
            {
                if(Canonical(key))
                {
                    if(gameKind==ResourceKind.Image){item.Sprite=ResourceLoader.Load<Sprite>(key);item.Texture=item.Sprite?.texture;}
                    if(gameKind==ResourceKind.Audio)item.Clip=ResourceLoader.Load<AudioClip>(key);
                }
                Complete(item,item.Sprite!=null||item.Clip!=null);yield break;
            }
            if(!File.Exists(asset.Path)){Complete(item,false);yield break;}
            string uri=new Uri(Path.GetFullPath(asset.Path)).AbsoluteUri;
            if(asset.Kind==nameof(ResourceKind.Video))
            {
                var go=new GameObject("Aura.Core.Video.Prepare");go.transform.SetParent(transform,false);item.ProbeVideo=go;
                var video=go.AddComponent<VideoPlayer>();video.playOnAwake=false;video.renderMode=VideoRenderMode.APIOnly;
                video.audioOutputMode=VideoAudioOutputMode.None;video.source=VideoSource.Url;video.url=uri;
                float until=Time.realtimeSinceStartup+8;bool error=false;video.errorReceived+=(_,__)=>error=true;video.Prepare();
                while(video!=null&&!video.isPrepared&&!error&&Time.realtimeSinceStartup<until)yield return null;
                bool good=video!=null&&video.isPrepared&&video.width>0&&video.height>0;
                if(good){item.Video=uri;item.VideoLength=video!.length;}
                if(go!=null)Destroy(go);item.ProbeVideo=null;Complete(item,good);yield break;
            }
            UnityWebRequest loading=asset.Kind==nameof(ResourceKind.Audio)?
                UnityWebRequestMultimedia.GetAudioClip(uri,TypeFor(asset.Path)):UnityWebRequestTexture.GetTexture(uri);
            item.Owned=true;item.Request=loading;yield return loading.SendWebRequest();
            if(item.Request!=loading)yield break;
            if(loading.result==UnityWebRequest.Result.Success)
            {
                if(asset.Kind==nameof(ResourceKind.Audio))item.Clip=DownloadHandlerAudioClip.GetContent(loading);
                else
                {
                    item.Texture=DownloadHandlerTexture.GetContent(loading);
                    if(item.Texture!=null&&item.Texture.width>0&&item.Texture.height>0)
                        item.Sprite=Sprite.Create(item.Texture,new Rect(0,0,item.Texture.width,item.Texture.height),Vector2.one*.5f);
                }
            }
            loading.Dispose();item.Request=null;Complete(item,item.Sprite!=null||item.Clip!=null);
        }
        private static AudioType TypeFor(string file)=>Path.GetExtension(file).ToLowerInvariant() switch
        {".wav"=>AudioType.WAV,".ogg"=>AudioType.OGGVORBIS,".mp3"=>AudioType.MPEG,".aif"=>AudioType.AIFF,".aiff"=>AudioType.AIFF,_=>AudioType.UNKNOWN};
        private void Complete(Loaded item,bool good)
        {
            item.Complete=true;item.Good=good;
            foreach(var pending in item.Waiting.ToArray())try{pending(good);}catch(Exception ex){Diag.For(log, "presentation.prepare-callback-failed")?.Write(("reason", ex.GetBaseException()));}
            item.Waiting.Clear();
        }
        internal Sprite? SpriteFor(MediaService.Asset asset)=>cache.TryGetValue(asset.Identity,out var c)&&c.Good?c.Sprite:null;
        internal AudioClip? ClipFor(MediaService.Asset asset)=>cache.TryGetValue(asset.Identity,out var c)&&c.Good?c.Clip:null;
        internal AudioClip? HoldClip(MediaService.Asset asset,string user)
        {
            if(!cache.TryGetValue(asset.Identity,out var entry)||!entry.Good||entry.Clip==null)return null;
            entry.Users.Add(user);return entry.Clip;
        }
        internal bool TryProgress(string id,out double position,out double duration,out bool paused)
        {
            position=duration=0;paused=false;
            if(!live.TryGetValue(id,out var instance))return false;
            duration=instance.Duration;paused=instance.Paused||instance.Audio!=null&&AudioListener.pause;
            if(!instance.Started)return paused;
            position=instance.Audio!=null?instance.Audio.time:instance.Video!=null?instance.Video.time:Math.Max(0,duration-instance.Remaining);
            return true;
        }
        private static void Started(Live item){if(!item.Started){item.Started=true;item.StallUntil=Time.realtimeSinceStartup+14;item.Begin();}}
        internal Func<ScopeRef,string,MediaService.Asset,Image,Sprite,Action?>? MaterialPreview;
        internal bool Play(string id,ScopeRef scope,PresentationSlot slot,string subject,MediaService.Asset asset,bool persistent,Action begin,Action<bool> end)
        {
            if(live.ContainsKey(id)||!cache.TryGetValue(asset.Identity,out var source)||!source.Good)return false;
            var go=new GameObject("Aura.Core.Media."+slot);go.transform.SetParent(transform,false);
            var instance=new Live{Id=id,Object=go,End=end,Begin=begin,Remaining=(float)asset.Seconds,Duration=asset.Seconds,Persistent=persistent,StartLimit=Time.realtimeSinceStartup+8,Slot=slot,Subject=subject};
            live.Add(id,instance);
            if(source.Clip!=null)
            {
                var audio=go.AddComponent<AudioSource>();instance.Audio=audio;audio.playOnAwake=false;audio.loop=persistent;audio.clip=source.Clip;
                instance.Remaining=persistent?float.PositiveInfinity:source.Clip.length+.2f;
                instance.Duration=source.Clip.length;
                AudioSource? original=NativeSource(slot,subject);
                instance.Output=audio;Route(instance);
                if(slot==PresentationSlot.BattleMusic){Push(instance,"music");MuteBase(instance,original);MuteBase(instance,Source("_backgroundBgmSource"));}
                else if(slot==PresentationSlot.Voice){Push(instance,"voice/"+VoiceChannel(subject));MuteBase(instance,original);}
                audio.Play();if(audio.isPlaying)Started(instance);return true;
            }
            Push(instance,"visual");
            var overlay=go.AddComponent<Canvas>();overlay.renderMode=RenderMode.ScreenSpaceOverlay;overlay.sortingOrder=29000;
            var canvasGroup=go.AddComponent<CanvasGroup>();canvasGroup.interactable=false;canvasGroup.blocksRaycasts=false;
            var surface=new GameObject("Artwork",typeof(RectTransform),typeof(AspectRatioFitter));surface.transform.SetParent(go.transform,false);
            var rect=(RectTransform)surface.transform;rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            var fit=surface.GetComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
            if(source.Video!=null)
            {
                var image=surface.AddComponent<RawImage>();image.raycastTarget=false;
                var video=go.AddComponent<VideoPlayer>();instance.Video=video;instance.Duration=source.VideoLength;video.playOnAwake=false;video.renderMode=VideoRenderMode.APIOnly;
                var output=go.AddComponent<AudioSource>();output.playOnAwake=false;instance.Output=output;Route(instance);
                video.audioOutputMode=VideoAudioOutputMode.AudioSource;video.controlledAudioTrackCount=1;video.SetTargetAudioSource(0,output);
                video.source=VideoSource.Url;video.url=source.Video;video.isLooping=false;
                video.errorReceived+=(_,__)=>CompleteLive(instance,false);video.loopPointReached+=_=>CompleteLive(instance,instance.Started);
                image.color=Color.clear;video.prepareCompleted+=v=>{if(!live.TryGetValue(id,out var active)||active!=instance)return;image.color=Color.white;image.texture=v.texture;
                    fit.aspectRatio=v.height==0?1f:(float)v.width/v.height;instance.Duration=v.length;if(!instance.Paused)v.Play();};
                video.Prepare();return true;
            }
            if(source.Sprite==null)return false;
            var s=source.Sprite;var picture=surface.AddComponent<Image>();picture.raycastTarget=false;picture.preserveAspect=true;picture.sprite=s;
            if(slot==PresentationSlot.CardMaterial)
            {
                instance.ReleaseMaterial=MaterialPreview?.Invoke(scope,subject,asset,picture,s);
                if(instance.ReleaseMaterial==null){StopSurface(id);return false;}
                s=picture.sprite;
            }
            fit.aspectRatio=s.rect.width/s.rect.height;Started(instance);return true;
        }
        private static AudioSource? Source(string name)=>AudioManager.Instance==null?null:AccessTools.Field(typeof(AudioManager),name)?.GetValue(AudioManager.Instance) as AudioSource;
        private static string VoiceChannel(string subject)=>PresentationSubjects.LocalVocal(subject)?FightPlayer.Instance?.Status?.InstanceId??RoleTable.Instance?.Id??subject:subject;
        private static AudioSource? NativeSource(PresentationSlot slot,string subject)
        {
            if(slot==PresentationSlot.BattleMusic)return Source("_bgmSource");
            if(slot==PresentationSlot.Voice)subject=VoiceChannel(subject);
            if(slot==PresentationSlot.Voice&&AudioManager.Instance!=null&&AccessTools.Field(typeof(AudioManager),"_vocalSources")?.GetValue(AudioManager.Instance)
                is Dictionary<string,AudioSource> voices&&voices.TryGetValue(subject,out var voice))return voice;
            return null;
        }
        private static readonly FieldInfo? Mixer=AccessTools.Field(typeof(AudioManager),"audioMixer"),BgmGroup=AccessTools.Field(typeof(AudioManager),"bgmGroup"),
            VocalGroup=AccessTools.Field(typeof(AudioManager),"vocalGroup"),EffectsGroup=AccessTools.Field(typeof(AudioManager),"effectGroup");
        private static void Route(Live item)
        {
            if(item.Output!=null&&AudioManager.Instance!=null)RouteAudio(item.Output,NativeSource(item.Slot,item.Subject),
                item.Slot==PresentationSlot.BattleMusic,item.Slot==PresentationSlot.Voice);
        }
        internal static void RoutePreview(AudioSource player)=>RouteAudio(player,null,false,true);
        private static void RouteAudio(AudioSource? source,AudioSource? native,bool music,bool voice)
        {
            var game=AudioManager.Instance;if(source==null||game==null)return;
            var group=native!=null?native.outputAudioMixerGroup:null;
            if(group==null)group=(music?BgmGroup:voice?VocalGroup:EffectsGroup)?.GetValue(game) as AudioMixerGroup;
            source.outputAudioMixerGroup=group;
            bool mixer=group!=null&&Mixer?.GetValue(game) is AudioMixer;
            if(music)
            {
                var background=Source("_backgroundBgmSource");
                source.volume=native==null&&background==null?(mixer?1:game.bgmVolume*game.masterVolume):Mathf.Max(native!=null?native.volume:0,background!=null?background.volume:0);
            }
            else source.volume=Mathf.Clamp01((voice?game.NarrationVolume:game.EffectVolume)*(mixer?1:game.masterVolume));
        }
        private void MuteBase(Live actor,AudioSource? source)
        {
            if(source==null||!stacks.TryGetValue(actor.Channel,out var stack)||stack.Count==0)return;
            var lease=stack[0];if(lease.Muted.Any(m=>m.Source==source))return;
            lease.Muted.Add((source,source.mute));source.mute=true;
        }
        private void Push(Live actor,string channel)
        {
            actor.Channel=channel;if(!stacks.TryGetValue(channel,out var stack))stacks[channel]=stack=new List<Live>();
            if(stack.Count>0){var prior=stack[stack.Count-1];prior.Paused=true;prior.Audio?.Pause();prior.Video?.Pause();
                if(prior.Object.GetComponent<Canvas>() is Canvas canvas)canvas.enabled=false;}
            stack.Add(actor);
        }
        private void CompleteLive(Live item,bool ok)
        {
            if(!live.TryGetValue(item.Id,out var current)||current!=item)return;
            var done=item.End;
            // An ordered fallback still holds this lease until the playback owner closes it.
            if(!ok&&!item.Started)StopSurface(item.Id);else Stop(item.Id);
            done(ok);
        }
        private void Update()
        {
            foreach(var item in live.Values.ToArray())
            {
                if(item.Paused)continue;
                Route(item);
                if(item.Slot==PresentationSlot.BattleMusic){MuteBase(item,Source("_bgmSource"));MuteBase(item,Source("_backgroundBgmSource"));}
                else if(item.Slot==PresentationSlot.Voice)MuteBase(item,NativeSource(item.Slot,item.Subject));
                if(!item.Started)
                {
                    if(item.Audio!=null&&item.Audio.isPlaying||item.Video!=null&&item.Video.isPlaying&&item.Video.texture!=null)Started(item);
                    else if(Time.realtimeSinceStartup>=item.StartLimit){CompleteLive(item,false);continue;}
                    else continue;
                }
                if(item.Audio!=null){if(!item.Audio.isPlaying&&!AudioListener.pause)CompleteLive(item,!item.Persistent);continue;}
                if(item.Video!=null)
                {
                    if(item.Video.isPlaying&&item.Object.GetComponentInChildren<RawImage>() is RawImage raw)raw.texture=item.Video.texture;
                    double position=item.Video.time;
                    if(position>item.LastVideoTime+.02){item.LastVideoTime=position;item.StallUntil=Time.realtimeSinceStartup+14;}
                    else if(Time.realtimeSinceStartup>=item.StallUntil)CompleteLive(item,false);
                    continue;
                }
                item.Remaining-=Time.unscaledDeltaTime;if(item.Remaining<=0)CompleteLive(item,true);
            }
        }
        internal void StopSurface(string id)
        {
            if(live.TryGetValue(id,out var instance))
            {
                live.Remove(id);if(instance.Audio!=null)instance.Audio.Stop();if(instance.Video!=null)instance.Video.Stop();
                if(stacks.TryGetValue(instance.Channel,out var stack)&&stack.Remove(instance))
                {
                    if(stack.Count==0){stacks.Remove(instance.Channel);foreach(var m in instance.Muted)if(m.Source!=null&&m.Source.mute)m.Source.mute=m.WasMuted;}
                    else
                    {
                        if(instance.Muted.Count>0)stack[0].Muted.AddRange(instance.Muted);
                        var previous=stack[stack.Count-1];if(previous.Paused){previous.Paused=false;previous.StartLimit=Time.realtimeSinceStartup+8;previous.StallUntil=Time.realtimeSinceStartup+14;previous.Audio?.UnPause();
                            if(previous.Video!=null&&previous.Video.isPrepared)previous.Video.Play();if(previous.Object.GetComponent<Canvas>() is Canvas canvas)canvas.enabled=true;}
                    }
                }
                instance.ReleaseMaterial?.Invoke();instance.ReleaseMaterial=null;
                if(instance.Object!=null)Destroy(instance.Object);
            }
        }
        internal void Stop(string id)
        {
            StopSurface(id);
            foreach(var pair in cache.ToArray())
            {
                var e=pair.Value;if(!e.Users.Remove(id)||e.Users.Count!=0)continue;
                cache.Remove(pair.Key);e.Waiting.Clear();
                if(e.Request!=null){e.Request.Abort();e.Request.Dispose();e.Request=null;}
                if(e.ProbeVideo!=null)Destroy(e.ProbeVideo);
                if(e.Owned){if(e.Clip!=null)Destroy(e.Clip);if(e.Sprite!=null)Destroy(e.Sprite);if(e.Texture!=null)Destroy(e.Texture);}
            }
        }
        public void Dispose()
        {
            foreach(var id in live.Keys.Concat(cache.Values.SelectMany(c=>c.Users)).Distinct().ToArray())Stop(id);
            StopAllCoroutines();if(gameObject!=null)Destroy(gameObject);
        }
    }
}
