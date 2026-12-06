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

        // Skip repeated frames in long still intervals. The first and last frames pin
        // the selected steps even when several journal entries have the same clock.
        internal IEnumerable<long> HistoricalSteps()
        {
            int index=0;
            while(true)
            {
                long sequence=Position(index).Sequence;
                yield return sequence;
                if(index==Frames-1||sequence==Last)yield break;
                long next=Timeline.Time(sequence+1)-Start;
                long sample=(next*Profile.FramesPerSecond+999)/1000;
                index=(int)Math.Min(Frames-1,Math.Max(index+1L,sample));
            }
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
                var sound=new ReplaySoundtrack(media.Where(o=>o.AfterSequence<=last).ToArray(),timeline.Record,timeline.Time(first),timeline.Time(last),true,visual?.Historical);
                var missing=timeline.Session.Gaps.Where(g=>g.FromSequence<=last&&g.ThroughSequence>=first&&
                    (g.Kind==RecordGapKind.Audio||g.Kind==RecordGapKind.Visual)).Select(g=>g.Reason).Concat(sound.Missing).Distinct().ToList();
                var request=new VideoRequest(timeline,profile,sound,first,last){Visual=visual};
                if(visual!=null)missing.AddRange(visual.Coverage(request));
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
        private AviMovie? movie;
        private ReplayImage? renderer;
        private bool ownsTemporary;
        private readonly bool allowFallback;
        internal VideoExportJob(string root,VideoRequest request,string name,bool allowFallback=true)
        {
            this.allowFallback=allowFallback;
            if(string.IsNullOrWhiteSpace(name)||name.Length>80||name!=name.Trim()||name.EndsWith(".",StringComparison.Ordinal)||
                name.IndexOfAny(Path.GetInvalidFileNameChars())>=0||name.IndexOfAny(new[]{'/','\\',':'})>=0||name.Any(char.IsControl))
                throw new ArgumentException("请给视频指定一个有效的文件名。");
            this.request=request;this.root=root; Status=new VideoExport(request.Frames);
            string stem=name.EndsWith(".avi",StringComparison.OrdinalIgnoreCase)?name.Substring(0,name.Length-4):name;
            if(string.IsNullOrWhiteSpace(stem))throw new ArgumentException("视频文件名为空。");
            string dir="Exports/"+AtomicFileStore.Key(request.Timeline.Session.Perspective).Substring(0,24)+"/";
            relative=dir+"Replay-"+stem+".avi";temporary=dir+"."+Status.Id+".incomplete";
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
                    renderer=new ReplayImage(request.Profile,request.Visual);
                    string path=AtomicFileStore.Resolve(root,temporary);
                    if(File.Exists(path))throw new IOException("临时输出名发生冲突。");
                    ownsTemporary=true;
                    movie=new AviMovie(path,request.Profile,request.Sound.HasAudio);
                    Status.State=ExportState.Encoding;
                }
                int index=Status.FramesWritten,rate=request.Profile.FramesPerSecond;
                var (seq,time)=request.Position(index);
                var frame=request.Timeline.Frame(seq,time);
                if(!frame.IsSuccess)throw new InvalidDataException(frame.Error.Message);
                long a=(long)index*AviMovie.SampleRate/rate,b=(long)(index+1)*AviMovie.SampleRate/rate;
                byte[]? pcm=null;
                if(request.Sound.HasAudio)
                {
                    long stop=(request.End-request.Start)*AviMovie.SampleRate/1000+1;
                    int valid=(int)Math.Max(0,Math.Min(b,stop)-a);
                    pcm=request.Sound.Mix(a,valid,request.Start);
                    if(valid!=b-a)Array.Resize(ref pcm,checked((int)(b-a)*4));
                }
                movie.Write(renderer!.Encode(frame.Value,request.Segment,allowFallback),pcm);Status.FramesWritten++;
                if(Status.FramesWritten==request.Frames)
                {
                    if(renderer.FallbackReasons.Count>0)Status.Reason="部分画面使用战况面板："+string.Join("，",renderer.FallbackReasons.Take(8));
                    movie.Finish();ReleaseMedia();
                    string output=AtomicFileStore.Resolve(root,relative);
                    File.Move(AtomicFileStore.Resolve(root,temporary),output);ownsTemporary=false;
                    Status.OutputPath=output;Status.State=ExportState.Completed;
                }
            }
            catch(Exception ex){Status.Reason=ex.GetBaseException().Message;Status.State=ExportState.Failed;Dispose();}
        }
        private void ReleaseMedia(){movie?.Dispose();movie=null;renderer?.Dispose();renderer=null;}
        public void Dispose()
        {
            if(Status.State==ExportState.Queued||Status.State==ExportState.Encoding)Status.State=ExportState.Canceled;
            try{ReleaseMedia();}
            catch(Exception ex){Status.Reason=ex.GetBaseException().Message;}
            if(!ownsTemporary)return;
            try{File.Delete(AtomicFileStore.Resolve(root,temporary));ownsTemporary=false;}
            catch(Exception ex){Status.Reason="未能清理未完成的视频 "+Path.GetFileName(temporary)+"　"+ex.GetBaseException().Message;}
        }
    }
}
