using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Hosting.Modules;
using Aura.Core.Networking.Commands;
using Aura.Core.Records;

namespace Aura.Core.Replay
{
    internal sealed partial class ReplayService : IDisposable
    {
        private readonly AdventureRecordService records;
        private readonly NetworkActionService network;
        private readonly string dataRoot;
        internal Func<string>? Encoder;
        private readonly Action<string> log;
        private readonly List<Api> clients=new List<Api>();
        private readonly Stopwatch clock=Stopwatch.StartNew();
        internal ReplayService(AdventureRecordService records,NetworkActionService network,string dataRoot,Action<string> log)
        {this.records=records;this.network=network;this.dataRoot=dataRoot;this.log=log;network.Ticked+=Tick;}
        internal IReplayApi Bind(SessionAccess access)
        {
            var client=new Api(this,access,records.Bind(access)); clients.Add(client);access.OnClose(client.Close);return client;
        }
        private void Tick(){foreach(var client in clients.ToArray())client.Tick(clock.ElapsedMilliseconds);}
        public void Dispose(){network.Ticked-=Tick;foreach(var client in clients.ToArray())client.Close();}

        // An opaque session may only present its native scene to the module which opened it.
        // A mounted GUI borrows the texture. The player retains the GPU target until close.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<PlaybackSession,Api> screens=new();
        internal static UnityEngine.RenderTexture? Display(SessionAccess owner,PlaybackSession session)
            =>screens.TryGetValue(session,out var api)?api.Display(owner,session):null;

        private sealed class Player : IDisposable
        {
            internal readonly ReplayTimeline Timeline;
            internal readonly IReadOnlyList<RecordObservation> Media;
            internal readonly ReplaySceneTrack Native;
            internal ReplayImage? Preview;
            internal StructuredFrameRenderer? Screen;
            internal long DrawnAt=-1,DrawnSequence=-1;
            internal UnityEngine.RenderTexture? Image;
            internal string? Missing;
            internal (int Width,int Height) PreviewSize;
            internal readonly ReplayPlaybackAudio Audio=new ReplayPlaybackAudio();
            internal readonly List<Action<ReplayFrame>> Listeners=new List<Action<ReplayFrame>>();
            internal readonly Dictionary<VideoExport,VideoExportJob> Jobs=new Dictionary<VideoExport,VideoExportJob>();
            internal readonly Dictionary<VideoExport,List<Action<VideoExport>>> Progress=new Dictionary<VideoExport,List<Action<VideoExport>>>();
            internal ReplaySoundtrack? Sound;
            internal double Speed=1;
            internal long Sequence,Milliseconds,Started,Origin,Notified;
            internal bool Playing { get=>Timeline.Session.IsPlaying; set=>Timeline.Session.IsPlaying=value; }
            internal Player(ReplayTimeline timeline,IReadOnlyList<RecordObservation> media,ReplaySceneTrack native)
            {
                Timeline=timeline;Media=media;Native=native;var first=timeline.Session.Segments.FirstOrDefault();
                if(first!=null){Sequence=first.FirstSequence;Milliseconds=first.StartMilliseconds;}
            }
            internal void Pause(){Playing=false;Audio.Dispose();}
            public void Dispose()
            {
                Pause();
                screens.Remove(Timeline.Session);
                Screen?.Dispose();Screen=null;Image=null;
                Preview?.Dispose();Preview=null;
                foreach(var job in Jobs.Values)job.Dispose();
                foreach(var observers in Progress.Values)observers.Clear();
                Jobs.Clear();Progress.Clear();Listeners.Clear();
            }
        }

        private sealed partial class Api : IReplayApi,IReplayPictureApi
        {
            private readonly ReplayService service;
            private readonly SessionAccess access;
            private readonly IRecordApi archive;
            private readonly Dictionary<PlaybackSession,Player> players=new Dictionary<PlaybackSession,Player>();
            internal Api(ReplayService service,SessionAccess access,IRecordApi archive){this.service=service;this.access=access;this.archive=archive;}
            private Result<Player> Find(PlaybackSession session,bool change=false)
            {
                var check=change?access.CheckControl():access.CheckRead(access.Runtime);
                if(!check.IsSuccess)return Result<Player>.Failure(check.Error);
                if(session==null||!players.TryGetValue(session,out var player))return Result<Player>.Failure(CoreErrorCode.ScopeClosed,"回放已关闭或属于另一个模块。");
                if(!access.HasLocalPlayer||access.LocalPlayer.Id!=session.Perspective)return Result<Player>.Failure(CoreErrorCode.NotAuthorized,"此记录属于另一位玩家。");
                return Result<Player>.Success(player);
            }
            public Result<PlaybackSession> RequestReplay(string recordId,OwnerRef perspective)
            {
                var allowed=access.CheckControl();if(!allowed.IsSuccess)return Result<PlaybackSession>.Failure(allowed.Error);
                if(!access.HasLocalPlayer||!perspective.Equals(access.LocalPlayer))return Result<PlaybackSession>.Failure(CoreErrorCode.NotAuthorized,"只能打开本机已认证玩家获准的视角。");
                var list=archive.ListRecords();if(!list.IsSuccess)return Result<PlaybackSession>.Failure(list.Error);
                var record=list.Value.FirstOrDefault(r=>r.Id==recordId&&r.Perspective==perspective.Id);
                if(record==null)return Result<PlaybackSession>.Failure(CoreErrorCode.SourceUnavailable,"该玩家没有这份冒险记录。");
                using var open=Diag.Time(service.log,"replay.open");
                var timeline=ReplayTimeline.Open(archive,record);if(!timeline.IsSuccess)return Result<PlaybackSession>.Failure(timeline.Error);
                var media=archive.GetLocalObservations(recordId,0,record.LastSequence);
                if(!media.IsSuccess)return Result<PlaybackSession>.Failure(media.Error);
                ReplaySceneTrack visual;
                try{visual=new ReplaySceneTrack(record,media.Value,
                    service.records.FreezePresentation(perspective.Id,record.Id,record.LastSequence,media.Value));}
                catch(Exception e){return Result<PlaybackSession>.Failure(CoreErrorCode.SourceUnavailable,e.GetBaseException().Message);}
                var player=new Player(timeline.Value,media.Value,visual);
                players.Add(timeline.Value.Session,player);screens.Add(timeline.Value.Session,this);return Result<PlaybackSession>.Success(timeline.Value.Session);
            }
            internal UnityEngine.RenderTexture? Display(SessionAccess owner,PlaybackSession session)
            {
                if(!ReferenceEquals(owner,access))return null;
                var found=Find(session);
                if(!found.IsSuccess)return null;
                var player=found.Value;
                if(player.DrawnAt==player.Milliseconds&&player.DrawnSequence==player.Sequence)return player.Image;
                using var render=Diag.Time(service.log,"replay.display");
                player.DrawnAt=player.Milliseconds;player.DrawnSequence=player.Sequence;
                player.Image=null;
                var segment=player.Timeline.Segment(player.Sequence);
                if(segment==null)return null;
                var current=player.Timeline.Frame(player.Sequence,player.Milliseconds);
                if(!current.IsSuccess)return null;
                try
                {
                    player.Screen??=new StructuredFrameRenderer(player.Native.Structured,1600,900,service.log);
                    player.Image=player.Screen.Display(current.Value,segment);
                    player.Missing=null;
                }
                catch(Exception ex)
                {
                    var why=ex.GetBaseException().Message;
                    if(player.Missing!=why)Diag.For(service.log,"replay.scene-render-failed")?.Write(
                        ("record",session.RecordId),("sequence",player.Sequence),("reason",why));
                    player.Missing=why;
                }
                return player.Image;
            }
            public Result<ReplayFrame> ReadFrame(PlaybackSession session,long sequence)
            {var found=Find(session);return found.IsSuccess?found.Value.Timeline.Frame(sequence):Result<ReplayFrame>.Failure(found.Error);}
            public Result<ReplayAnalysisPoint> GetAnalysisPoint(PlaybackSession session,long sequence)
            {var found=Find(session);return found.IsSuccess?found.Value.Timeline.Analysis(sequence,found.Value.Media):Result<ReplayAnalysisPoint>.Failure(found.Error);}
            public Result<ReplayFrame> GetPosition(PlaybackSession session)
            {var found=Find(session);return found.IsSuccess?found.Value.Timeline.Frame(found.Value.Sequence,found.Value.Milliseconds):Result<ReplayFrame>.Failure(found.Error);}
            public Result<RenderedReplayPicture> GetCurrentPicture(PlaybackSession session,int width,int height)
            {
                var found=Find(session);if(!found.IsSuccess)return Result<RenderedReplayPicture>.Failure(found.Error);
                if(width<320||height<180||width>1920||height>1080)return Result<RenderedReplayPicture>.Failure(CoreErrorCode.InvalidInput,"画面尺寸须在 320×180 至 1920×1080 以内。");
                using var preview=Diag.Time(service.log,"replay.preview");
                var p=found.Value;var span=p.Timeline.Segment(p.Sequence);
                if(span==null)return Result<RenderedReplayPicture>.Failure(CoreErrorCode.SourceUnavailable,"该位置缺少可还原的状态区间。");
                var frame=p.Timeline.Frame(p.Sequence,p.Milliseconds);if(!frame.IsSuccess)return Result<RenderedReplayPicture>.Failure(frame.Error);
                try
                {
                    if(p.Preview==null||p.PreviewSize!=(width,height))
                    {
                        p.Preview?.Dispose();p.Preview=null;
                        p.Preview=new ReplayImage(new VideoProfile(width,height,15),p.Native,service.log);p.PreviewSize=(width,height);
                    }
                    return Result<RenderedReplayPicture>.Success(p.Preview.Preview(frame.Value,span));
                }
                catch(Exception ex){return Result<RenderedReplayPicture>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
            }
            public Result<ReplayFrame> Seek(PlaybackSession session,long sequence)
            {
                var found=Find(session,true);if(!found.IsSuccess)return Result<ReplayFrame>.Failure(found.Error);
                using var seek=Diag.Time(service.log,"replay.seek.sequence");
                var p=found.Value;var frame=p.Timeline.Frame(sequence);if(!frame.IsSuccess)return frame;
                p.Pause(); p.Sequence=sequence;p.Milliseconds=frame.Value.PresentationMilliseconds;Notify(p.Listeners,frame.Value);return frame;
            }
            public Result<Unit> SetPlayback(PlaybackSession session,PlaybackState state,double speed=1)
            {
                var found=Find(session,true);if(!found.IsSuccess)return Result<Unit>.Failure(found.Error);
                if(!Enum.IsDefined(typeof(PlaybackState),state)||double.IsNaN(speed)||speed<.25||speed>2)
                    return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"支持 0.25 至 2 倍速。");
                var p=found.Value;p.Pause();p.Speed=speed;
                if(state==PlaybackState.Paused)return Result<Unit>.Success(Unit.Value);
                var segment=p.Timeline.Segment(p.Sequence);
                if(segment==null||p.Sequence==segment.LastSequence)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"已到区间终点。请选择可播放的起点。");
                p.Sound=new ReplaySoundtrack(p.Media,p.Timeline.Record,p.Milliseconds,segment.EndMilliseconds,false);
                p.Playing=true;p.Started=service.clock.ElapsedMilliseconds;p.Origin=p.Milliseconds;return Result<Unit>.Success(Unit.Value);
            }
            public Result<ReplayFrame> SeekTime(PlaybackSession session,ReplaySegment segment,long presentationMilliseconds)
            {
                var found=Find(session,true);if(!found.IsSuccess)return Result<ReplayFrame>.Failure(found.Error);
                if(segment==null||!session.Segments.Contains(segment)||presentationMilliseconds<segment.StartMilliseconds||presentationMilliseconds>segment.EndMilliseconds)
                    return Result<ReplayFrame>.Failure(CoreErrorCode.InvalidInput,"时间位于所选可还原区间之外。");
                using var seek=Diag.Time(service.log,"replay.seek.time");
                var p=found.Value;long sequence=p.Timeline.SequenceAt(presentationMilliseconds,segment.FirstSequence,segment.LastSequence);
                var frame=p.Timeline.Frame(sequence,presentationMilliseconds);if(!frame.IsSuccess)return frame;
                p.Pause();p.Sequence=sequence;p.Milliseconds=presentationMilliseconds;Notify(p.Listeners,frame.Value);return frame;
            }
            public Result<IDisposable> ObservePosition(PlaybackSession session,Action<ReplayFrame> changed)
            {
                var found=Find(session);if(!found.IsSuccess)return Result<IDisposable>.Failure(found.Error);
                return Listen(found.Value.Listeners,changed);
            }
            private static Result<IDisposable> Listen<T>(List<Action<T>> listeners,Action<T> changed)
            {
                if(changed==null)return Result<IDisposable>.Failure(CoreErrorCode.InvalidInput,"缺少订阅回调。");
                listeners.Add(changed);return Result<IDisposable>.Success(new ReleaseAction(()=>listeners.Remove(changed)));
            }
            private void Notify<T>(List<Action<T>> listeners,T value)
            {
                foreach(var listener in listeners.ToArray())
                {
                    if(listeners.Count==0)break;
                    try{using(ExecutionGuard.Restrict(access))listener(value);}
                    catch(Exception ex){Diag.For(service.log, "replay.listener-failed")?.Write(("reason", ex.GetBaseException()));}
                }
            }
            public Result<Unit> CloseReplay(PlaybackSession session)
            {
                // Releasing the caller's own player is valid from a scope-close callback. Keep the
                // session, host-thread, module and perspective checks. Playback commands still require control.
                var found=Find(session);if(!found.IsSuccess)return Result<Unit>.Failure(found.Error);
                Remove(session,found.Value);return Result<Unit>.Success(Unit.Value);
            }
            public Result<VideoPlan> PlanVideo(PlaybackSession session,long firstSequence,long lastSequence,VideoProfile profile)
            {
                using var plan=Diag.Time(service.log,"replay.export.plan");
                var found=Find(session);return found.IsSuccess?VideoRequest.Prepare(found.Value.Timeline,found.Value.Media,firstSequence,lastSequence,profile,found.Value.Native):Result<VideoPlan>.Failure(found.Error);
            }
            public Result<VideoExport> ExportVideo(PlaybackSession session,VideoPlan plan,string destinationName,bool acceptMissingMedia)
            {
                var found=Find(session,true);if(!found.IsSuccess)return Result<VideoExport>.Failure(found.Error);
                if(plan?.Token is not VideoRequest request||request.Timeline!=found.Value.Timeline)return Result<VideoExport>.Failure(CoreErrorCode.NotAuthorized,"导出计划属于另一段回放。");
                if(plan.MissingMedia.Count>0&&!acceptMissingMedia)return Result<VideoExport>.Failure(CoreErrorCode.Conflict,"请先核对音画缺项并确认降级。");
                try
                {
                    var job=new VideoExportJob(service.dataRoot,request,destinationName,service.Encoder,acceptMissingMedia,service.log);
                    found.Value.Jobs.Add(job.Status,job);found.Value.Progress.Add(job.Status,new List<Action<VideoExport>>());
                    Diag.For(service.log, "replay.export-start")?.Write(
                        ("record", session.RecordId), ("job", job.Status.Id), ("operation",job.Status.Id), ("first", request.First),
                        ("last", request.Last),("status",OperationStatus.Accepted));
                    return Result<VideoExport>.Success(job.Status);
                }
                catch(Exception ex) when(ex is IOException||ex is InvalidDataException||ex is ArgumentException||ex is UnauthorizedAccessException)
                {return Result<VideoExport>.Failure(CoreErrorCode.InvalidInput,ex.GetBaseException().Message);}
            }
            private Result<Player> JobOwner(VideoExport job,bool change)
            {
                var player=job==null?null:players.FirstOrDefault(p=>p.Value.Jobs.ContainsKey(job)).Key;
                return player!=null?Find(player,change):Result<Player>.Failure(CoreErrorCode.ScopeClosed,"导出已关闭或属于另一个模块。");
            }
            public Result<IDisposable> ObserveExport(VideoExport job,Action<VideoExport> changed)
            {var owner=JobOwner(job,false);return owner.IsSuccess?Listen(owner.Value.Progress[job],changed):Result<IDisposable>.Failure(owner.Error);}
            public Result<Unit> CancelExport(VideoExport job)
            {
                var owner=JobOwner(job,true);if(!owner.IsSuccess)return Result<Unit>.Failure(owner.Error);
                if(job.State==ExportState.Queued||job.State==ExportState.Encoding)
                {
                    owner.Value.Jobs[job].Cancel(CancelReason.Requested);
                    Notify(owner.Value.Progress[job],job);
                }
                return Result<Unit>.Success(Unit.Value);
            }
            internal void Tick(long now)
            {
                foreach(var pair in players.ToArray())
                {
                    if(!players.ContainsKey(pair.Key))continue;
                    var p=pair.Value;
                    if(!access.IsActive||!access.HasLocalPlayer||access.LocalPlayer.Id!=pair.Key.Perspective){Remove(pair.Key,p);continue;}
                    if(p.Playing)
                    {
                        var segment=p.Timeline.Segment(p.Sequence)!;
                        long time=Math.Min(segment.EndMilliseconds,p.Origin+(long)((now-p.Started)*p.Speed));
                        long next=p.Timeline.SequenceAt(time,p.Sequence,segment.LastSequence);
                        bool notify=next!=p.Sequence||now-p.Notified>=200;
                        p.Milliseconds=time;p.Sequence=next;
                        try{if(next==segment.LastSequence)p.Pause();else p.Audio.Show(p.Sound!,time,p.Speed);}
                        catch(Exception ex){p.Pause();Diag.For(service.log, "replay.audio-failed")?.Write(("reason", ex.GetBaseException()));}
                        if(notify){p.Notified=now;var frame=p.Timeline.Frame(next,time);if(frame.IsSuccess)Notify(p.Listeners,frame.Value);}
                    }
                    foreach(var job in p.Jobs.Values.Where(x=>x.Status.State==ExportState.Encoding||x.Status.State==ExportState.Queued).Take(1).ToArray())
                    {
                        var status=job.Status;
                        var previous=status.State;
                        int delivered=status.FramesWritten;
                        job.Tick();
                        if(previous!=status.State||delivered!=status.FramesWritten&&status.FramesWritten%6==0)
                            Notify(p.Progress[status],status);
                    }
                }
            }
            private void Remove(PlaybackSession handle,Player p){players.Remove(handle);p.Dispose();}
            internal void Close(){foreach(var p in players.Values)p.Dispose();players.Clear();service.clients.Remove(this);access.RemoveCleanup(Close);}
        }
    }
}
