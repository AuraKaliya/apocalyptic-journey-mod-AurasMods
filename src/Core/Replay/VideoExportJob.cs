using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Foundation.Storage;

namespace Aura.Core.Replay
{
    internal sealed class VideoRequest
    {
        internal readonly ReplayTimeline Timeline;
        internal readonly VideoProfile Profile;
        internal readonly ReplaySoundtrack Sound;
        internal ReplaySceneTrack? Visual;
        internal readonly ReplaySegment Segment;
        internal readonly long First, Last, Start, End;
        internal readonly int Frames;
        internal VideoRequest(ReplayTimeline timeline,VideoProfile profile,ReplaySoundtrack sound,long first,long last)
        {
            Timeline=timeline;Profile=profile;Sound=sound;First=first;Last=last;
            Segment=timeline.Segment(first)!;
            Start=timeline.Time(first);End=timeline.Time(last);
            long elapsed=checked(End-Start);
            Frames=checked((int)Math.Max(first==last?1L:2L,1+(elapsed*profile.FramesPerSecond+999)/1000));
        }
        internal (long Sequence,long Time) Position(int index)
        {
            long time=index==Frames-1?End:Math.Min(End,Start+1000L*index/Profile.FramesPerSecond);
            long sequence=index==0?First:index==Frames-1?Last:Timeline.SequenceAt(time,First,Last);
            return (sequence,time);
        }

        internal static Result<VideoPlan> Prepare(ReplayTimeline timeline,IReadOnlyList<RecordObservation> media,long first,long last,VideoProfile profile,ReplaySceneTrack? visual=null)
        {
            var segment=timeline.Segment(first);
            if(segment==null||last<first||last>segment.LastSequence)
                return Result<VideoPlan>.Failure(CoreErrorCode.SourceUnavailable,"该选段跨越了状态缺口或战斗边界。请从同一连续区间选择起止步。");
            if(profile==null||profile.Width<320||profile.Height<180||profile.Width>1920||profile.Height>1080||
                (profile.Width&1)!=0||(profile.Height&1)!=0||profile.FramesPerSecond<1||profile.FramesPerSecond>60)
                return Result<VideoPlan>.Failure(CoreErrorCode.InvalidInput,"视频尺寸须为偶数，支持 320×180 至 1920×1080，每秒 1 至 60 帧。");
            try
            {
                var sound=new ReplaySoundtrack(profile.IncludeAudio?media.Where(o=>o.AfterSequence<=last).ToArray():Array.Empty<RecordObservation>(),timeline.Record,timeline.Time(first),timeline.Time(last),true);
                var missing=timeline.Session.Gaps.Where(g=>g.FromSequence<=last&&g.ThroughSequence>=first&&
                    (profile.IncludeAudio&&g.Kind==RecordGapKind.Audio||g.Kind==RecordGapKind.Visual)).Select(g=>g.Reason).Concat(sound.Missing).Distinct().ToList();
                var request=new VideoRequest(timeline,profile,sound,first,last){Visual=visual};
                if(visual!=null)missing.AddRange(visual.Coverage(request).Except(missing).ToArray());
                return Result<VideoPlan>.Success(new VideoPlan(first,last,request.Frames,missing,request));
            }
            catch(Exception ex){return Result<VideoPlan>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
        }
    }

    internal sealed class VideoExportJob : IDisposable
    {
        private readonly VideoRequest request;
        internal readonly VideoExport Status;
        private readonly string root, relative, temporary;
        private Mp4Movie? movie;
        private ReplayImage? renderer;
        private bool ownsTemporary;
        private readonly Func<string>? encoder;
        private readonly bool allowFallback;
        private readonly Action<string>? log;
        internal VideoExportJob(string root,VideoRequest request,string name,Func<string>? encoder,bool allowFallback,Action<string>? log)
        {
            this.encoder=encoder;this.allowFallback=allowFallback;this.log=log;
            if(string.IsNullOrWhiteSpace(name)||name.Length>80||name!=name.Trim()||name.EndsWith(".",StringComparison.Ordinal)||
                name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.IndexOfAny(new[]{'/','\\',':'})>=0||name.Any(char.IsControl))
                throw new ArgumentException("请给视频指定一个有效的文件名。");
            this.request=request;this.root=root; Status=new VideoExport(request.Frames);
            string stem=name.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)?name.Substring(0,name.Length-4):name;
            if(string.IsNullOrWhiteSpace(stem))throw new ArgumentException("视频文件名为空。");
            string dir="Exports/"+AtomicFileStore.Key(request.Timeline.Session.Perspective).Substring(0,24)+"/";
            relative=dir+"Replay-"+stem+".mp4";temporary=dir+"."+Status.Id+".incomplete";
            string output=AtomicFileStore.Resolve(root,relative);
            if(File.Exists(output))throw new IOException("已存在同名视频。请使用其他名称。");
            Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        }
        internal void Tick()
        {
            if(Status.State!=ExportState.Queued&&Status.State!=ExportState.Encoding)return;
            try
            {
                if(movie==null)
                {
                    using var setup=Diag.Time(log,"replay.export.setup");
                    renderer=new ReplayImage(request.Profile,request.Visual,log);
                    string path=AtomicFileStore.Resolve(root,temporary);
                    if(File.Exists(path))throw new IOException("临时输出名发生冲突。");
                    movie=new Mp4Movie(encoder?.Invoke()??throw new FileNotFoundException("尚未安装视频编码组件。"),path,request.Profile,request.Frames,request.Sound.HasAudio,log);
                    ownsTemporary=true;
                    Status.State=ExportState.Encoding;
                }
                if(!movie.Ready(request.Sound,request.Start))return;
                // A queued pipe write may still fail or be canceled. Only publish acknowledged writes.
                Status.FramesWritten=movie.DeliveredFrames;
                if(Status.FramesWritten<request.Frames)
                {
                    using var render=Diag.Time(log,"replay.export.render");
                    var (seq,time)=request.Position(Status.FramesWritten);
                    var frame=request.Timeline.Frame(seq,time);
                    if(!frame.IsSuccess)throw new InvalidDataException(frame.Error.Message);
                    movie.Write(renderer!.Encode(frame.Value,request.Segment,allowFallback));
                    return;
                }
                if(movie.Finished())
                {
                    if(renderer!.FallbackReasons.Count>0)Status.Reason="部分画面使用战况面板："+string.Join("，",renderer.FallbackReasons.Take(8));
                    ReleaseMedia();
                    string output=AtomicFileStore.Resolve(root,relative);
                    File.Move(AtomicFileStore.Resolve(root,temporary),output);ownsTemporary=false;
                    Status.OutputPath=output;Status.State=ExportState.Completed;
                    ReportEnd(Status.Reason==null?"complete":"fallback");
                }
            }
            catch(Exception ex)
            {
                Status.Reason=ex.GetBaseException().Message;Status.State=ExportState.Failed;
                Cleanup();
                ReportEnd(ex.GetBaseException().GetType().Name);
            }
        }
        private void ReleaseMedia()
        {
            var active=movie;movie=null;
            var image=renderer;renderer=null;
            try{active?.Dispose();}
            finally{image?.Dispose();}
        }
        internal void Cancel(CancelReason cause)
        {
            if(Status.State!=ExportState.Queued&&Status.State!=ExportState.Encoding)return;
            using var timing=Diag.Time(log,"replay.export.cancel");
            Status.State=ExportState.Canceled;
            Cleanup();
            ReportEnd(cause.ToString());
        }
        public void Dispose()
        {
            if(Status.State==ExportState.Queued||Status.State==ExportState.Encoding)Cancel(CancelReason.ScopeEnded);
            else if(ownsTemporary)Cleanup();
        }
        private void Cleanup()
        {
            try{ReleaseMedia();}
            catch(Exception ex){Status.Reason=ex.GetBaseException().Message;}
            if(!ownsTemporary)return;
            try{File.Delete(AtomicFileStore.Resolve(root,temporary));ownsTemporary=false;}
            catch(Exception ex){Status.Reason="未能清理未完成的视频。"+ex.GetBaseException().Message;}
        }
        private void ReportEnd(string cause)
        {
            var result=Status.State switch
            {
                ExportState.Completed=>OperationStatus.Committed,
                ExportState.Canceled=>OperationStatus.Cancelled,
                _=>OperationStatus.Rejected
            };
            Diag.For(log,"replay.export-end")?.Write(
                ("record",request.Timeline.Session.RecordId),("job",Status.Id),("operation",Status.Id),
                ("status",result),("exportState",Status.State),("cause",cause),("frames",Status.FramesWritten),
                ("totalFrames",Status.TotalFrames),("temporaryRetained",ownsTemporary));
        }
    }
}
