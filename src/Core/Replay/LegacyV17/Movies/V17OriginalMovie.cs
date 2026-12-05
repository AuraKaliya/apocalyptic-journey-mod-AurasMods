using System;
using System.Collections.Generic;
using System.IO;
using Aura.Core.Api.Records;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.Video;
using Object=UnityEngine.Object;

namespace Aura.Core.Replay.LegacyV17.Movies;

internal sealed class V17OriginalMovie:IDisposable
{
    internal readonly HistoricalMoviePlayback Session;
    internal readonly List<Action<HistoricalMovieStatus>> Listeners=new();
    private FileStream? file;
    private GameObject? obj;
    private VideoPlayer? video;
    private AudioSource? sound;
    private RenderTexture? output;
    private Texture2D? reader;
    private ViewBitmap? bitmap;
    private HistoricalMoviePhase phase=HistoricalMoviePhase.Preparing;
    private string reason="";
    private bool wanted=true,muted,dirty=true;
    private long shown=-1,currentFrame=-1,currentTime,lastNotify,opening;
    private long activeSeek=-1,requestedSeek=-1,seekStarted,lastTick;
    private readonly Func<bool> original;

    internal V17OriginalMovie(HistoricalReplayMovie source,FileStream pin,Func<bool> stillOriginal,long now)
    {
        Session=new HistoricalMoviePlayback(source);file=pin;original=stillOriginal;opening=lastTick=now;
        try
        {
            obj=new GameObject("Aura.V17.LocalMovie"){hideFlags=HideFlags.HideAndDontSave};
            Object.DontDestroyOnLoad(obj);video=obj.AddComponent<VideoPlayer>();
            video.playOnAwake=false;video.source=VideoSource.Url;video.renderMode=VideoRenderMode.RenderTexture;
            double scale=Math.Min(640d/source.Width,360d/source.Height);
            int width=Math.Max(1,(int)Math.Round(source.Width*scale)),height=Math.Max(1,(int)Math.Round(source.Height*scale));
            output=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32){hideFlags=HideFlags.HideAndDontSave};
            if(!output.Create())throw new InvalidOperationException("无法创建旧录像的屏幕外画面。");
            video.targetTexture=output;video.aspectRatio=VideoAspectRatio.FitInside;
            sound=obj.AddComponent<AudioSource>();sound.playOnAwake=false;sound.spatialBlend=0;
            video.audioOutputMode=VideoAudioOutputMode.AudioSource;video.controlledAudioTrackCount=1;video.SetTargetAudioSource(0,sound);
            video.isLooping=false;video.waitForFirstFrame=true;
            video.sendFrameReadyEvents=true;video.prepareCompleted+=Prepared;video.errorReceived+=Failed;
            video.frameReady+=Frame;video.loopPointReached+=Ended;video.seekCompleted+=Seeked;
            video.url=new Uri(Path.GetFullPath(pin.Name),UriKind.Absolute).AbsoluteUri;
            video.Prepare();
        }
        catch{Release();throw;}
    }
    private void Prepared(VideoPlayer source)
    {
        if(!ReferenceEquals(source,video))return;
        try
        {
            if(!original()){Fail("旧录像所属的玩家或回放已退出。");return;}
            var info=Session.Movie;
            double duration=source.length*1000,rate=source.frameRate;
            if(source.width!=info.Width||source.height!=info.Height||!double.IsFinite(duration)||duration<=0||!double.IsFinite(rate)||rate<=0||
                Math.Abs(duration-info.DurationMilliseconds)>Math.Max(400,3000d/info.FramesPerSecond)||
                Math.Abs(rate-info.FramesPerSecond)>Math.Max(.51d,info.FramesPerSecond*.02))
            {Fail("原文件解码得到的画幅、时长或帧率与旧库不符。");return;}
            if(source.audioTrackCount>1){Fail("原录像包含旧规范单音轨以外的音轨。");return;}
            SetMute();phase=HistoricalMoviePhase.Paused;dirty=true;
            if(requestedSeek>=0)BeginSeek(source);else ApplyRequested(source);
        }
        catch(Exception e){Fail(e.GetBaseException().Message);}
    }
    private void Frame(VideoPlayer source,long frame)
    {
        if(!ReferenceEquals(source,video)||frame<0||activeSeek>=0)return;
        if(currentFrame<0||phase==HistoricalMoviePhase.Paused)dirty=true;
        currentFrame=frame;currentTime=Milliseconds(source.time);
        if(source.frameCount>0&&(ulong)frame+1>=source.frameCount&&output!=null)Capture();
    }
    private long Milliseconds(double time)=>!double.IsFinite(time)||time<0?0:Math.Min(Session.Movie.DurationMilliseconds,(long)Math.Round(time*1000));
    private void Ended(VideoPlayer source)
    {
        if(!ReferenceEquals(source,video)||activeSeek>=0)return;
        if(currentFrame>=0&&output!=null&&shown!=currentFrame)
        {
            try{Capture();}catch(Exception e){reason="原解码器没有提供末帧："+e.GetBaseException().Message;}
        }
        currentTime=Session.Movie.DurationMilliseconds;phase=HistoricalMoviePhase.Ended;wanted=false;dirty=true;
    }
    private void Failed(VideoPlayer source,string error){if(ReferenceEquals(source,video))Fail(error);}
    private void Fail(string error)
    {phase=HistoricalMoviePhase.Failed;reason=error;dirty=true;Release();}
    private void SetMute()
    {if(sound!=null)sound.mute=muted;}

    internal HistoricalMovieStatus Status=>new(phase,currentTime,muted,reason);
    internal void Control(bool play,bool mute)
    {
        if(phase==HistoricalMoviePhase.Failed)throw new InvalidOperationException(reason);
        wanted=play;muted=mute;dirty=true;SetMute();
        if(phase==HistoricalMoviePhase.Preparing||activeSeek>=0)return;
        if(phase==HistoricalMoviePhase.Ended)
        {
            if(play)Seek(0);
            return;
        }
        ApplyRequested(video!);
    }
    private void ApplyRequested(VideoPlayer source)
    {
        if(wanted){source.Play();phase=HistoricalMoviePhase.Playing;}
        else{source.Pause();phase=HistoricalMoviePhase.Paused;}
    }
    internal void Seek(long time)
    {
        if(phase==HistoricalMoviePhase.Failed)throw new InvalidOperationException(reason);
        if(time<0||time>Session.Movie.DurationMilliseconds)throw new ArgumentOutOfRangeException(nameof(time));
        if(video==null)throw new InvalidOperationException("该原视频已关闭。");
        if(!video.isPrepared)
        {
            if(phase!=HistoricalMoviePhase.Preparing&&phase!=HistoricalMoviePhase.Ended)
                throw new InvalidOperationException("原解码器已经失去该媒体。");
            requestedSeek=time;
            if(phase==HistoricalMoviePhase.Ended)
            {phase=HistoricalMoviePhase.Preparing;opening=lastTick;dirty=true;currentFrame=shown=-1;bitmap=null;video.Prepare();}
            return;
        }
        if(!video.canSetTime)throw new InvalidOperationException("原视频解码器不支持跳转。");
        if(activeSeek<0&&currentFrame>=0&&Math.Abs(time-currentTime)<=Math.Max(1,500d/Session.Movie.FramesPerSecond))return;
        // Keep the previous verified position until the decoder produces a frame at the requested time.
        currentFrame=-1;shown=-1;bitmap=null;
        requestedSeek=time;
        if(activeSeek<0)BeginSeek(video);
        if(phase==HistoricalMoviePhase.Ended)phase=HistoricalMoviePhase.Paused;
        dirty=true;
    }
    private void BeginSeek(VideoPlayer player)
    {
        activeSeek=requestedSeek;seekStarted=lastTick;
        if(player.isPlaying)player.Pause();
        player.time=Math.Min(activeSeek/1000d,Math.Max(0,player.length-1d/Math.Max(1,player.frameRate)));
    }
    private void Seeked(VideoPlayer source)
    {
        if(!ReferenceEquals(source,video)||activeSeek<0)return;
        if(requestedSeek!=activeSeek){BeginSeek(source);return;}
        activeSeek=requestedSeek=-1;
        currentFrame=source.frame;currentTime=Milliseconds(source.time);dirty=true;ApplyRequested(source);
    }
    internal bool Tick(long now)
    {
        lastTick=now;
        if(phase==HistoricalMoviePhase.Preparing&&now-opening>30000)Fail("游戏解码器等待原文件超时。");
        if(activeSeek>=0&&now-seekStarted>15000)Fail("原视频的解码器未确认本次跳转。");
        if(!dirty&&(phase!=HistoricalMoviePhase.Playing||now-lastNotify<150))return false;
        dirty=false;lastNotify=now;return true;
    }
    internal ViewBitmap Picture()
    {
        if(phase==HistoricalMoviePhase.Failed)throw new InvalidOperationException(reason);
        if(phase==HistoricalMoviePhase.Ended&&bitmap!=null)return bitmap;
        if(currentFrame<0||output==null||video==null||!video.isPrepared)
            throw new InvalidOperationException("等待原录像的已解码画面。");
        return Capture();
    }
    private ViewBitmap Capture()
    {
        if(shown==currentFrame&&bitmap!=null)return bitmap;
        if(output==null)throw new InvalidOperationException("旧录像画面已释放。");
        reader??=new Texture2D(output.width,output.height,TextureFormat.RGBA32,false){hideFlags=HideFlags.HideAndDontSave};
        var previous=RenderTexture.active;
        try
        {
            RenderTexture.active=output;reader.ReadPixels(new Rect(0,0,output.width,output.height),0,0,false);
            reader.Apply(false,false);
            bitmap=new ViewBitmap(output.width,output.height,reader.GetRawTextureData(),false);
            shown=currentFrame;return bitmap;
        }
        finally{RenderTexture.active=previous;}
    }
    private void Release()
    {
        var player=video;video=null;
        try
        {
            if(player!=null)
            {
                player.prepareCompleted-=Prepared;player.frameReady-=Frame;player.loopPointReached-=Ended;player.errorReceived-=Failed;player.seekCompleted-=Seeked;
                player.Stop();player.targetTexture=null;player.url="";
            }
        }
        finally
        {
            if(obj!=null){obj.SetActive(false);Object.Destroy(obj);obj=null;}
            if(reader!=null){Object.Destroy(reader);reader=null;}
            if(output!=null){output.Release();Object.Destroy(output);output=null;}
            bitmap=null;sound=null;activeSeek=requestedSeek=-1;file?.Dispose();file=null;
        }
    }
    public void Dispose(){Listeners.Clear();Release();}
}
