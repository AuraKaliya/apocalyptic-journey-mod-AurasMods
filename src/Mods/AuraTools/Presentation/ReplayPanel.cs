using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;

namespace AuraTools.Presentation
{
    internal sealed class ReplayPanel : IDisposable
    {
        private readonly IReplayApi replay;
        private readonly ReplayAnalysis analysis;
        private readonly ReplayMoviePanel movies;
        private readonly Action refresh;
        private readonly Dictionary<string,Action<string?>> actions=new Dictionary<string,Action<string?>>();
        private PlaybackSession? session;
        private ReplaySegment? section;
        private ReplayFrame? frame;
        private VideoPlan? plan;
        private VideoExport? export;
        private IDisposable? watch,progress;
        private string message="",filename="";
        private long from,to;
        private double speed=1;
        private int segmentPage;
        private bool selecting;
        internal bool Visible=>session!=null;
        internal ReplayPanel(ICoreSession module,Action refresh)
        {
            replay=module.GetService<IReplayApi>().Value;this.refresh=refresh;
            movies=new ReplayMoviePanel(replay,refresh);
            analysis=new ReplayAnalysis(replay,module.GetService<ISimulationApi>().Value);
        }
        internal string Open(RecordInfo record,OwnerRef owner,long? near)
        {
            Dispose();return Start(replay.RequestReplay(record.Id,owner),near);
        }
        internal Result<IDisposable> ListV17(Action<Result<HistoricalReplayList>> completed)=>replay is IHistoricalReplayApi history?history.ListV17(completed):
            Result<IDisposable>.Failure(CoreErrorCode.SourceUnavailable,"当前 Core 未提供旧回放读取。");
        internal Result<IDisposable> OpenV17(HistoricalReplay record,Action<Result<PlaybackSession>> completed)=>replay is IHistoricalReplayApi history?
            history.OpenV17(record,completed):Result<IDisposable>.Failure(CoreErrorCode.SourceUnavailable,"当前 Core 未提供旧回放读取。");
        internal string EnterV17(PlaybackSession ready){Dispose();return Start(Result<PlaybackSession>.Success(ready),null);}
        internal void ReleaseV17(PlaybackSession ready)=>replay.CloseReplay(ready);
        private string Start(Result<PlaybackSession> opened,long? near)
        {
            if(!opened.IsSuccess)return opened.Error.Message;
            session=opened.Value;var first=session.Segments.FirstOrDefault(s=>near.HasValue&&s.FirstSequence<=near&&s.LastSequence>=near)??session.Segments.FirstOrDefault();
            if(first!=null)Select(first,near.HasValue&&near.Value>=first.FirstSequence&&near.Value<=first.LastSequence?near.Value:first.FirstSequence);
            var listen=replay.ObservePosition(session,f=>{frame=f;refresh();});
            if(!listen.IsSuccess){string error=listen.Error.Message;Dispose();return error;}watch=listen.Value;
            return "";
        }
        private void Select(ReplaySegment value,long sequence)
        {
            var seek=replay.Seek(session!,sequence);if(!seek.IsSuccess){message=seek.Error.Message;return;}
            section=value;frame=seek.Value;from=value.FirstSequence;to=value.LastSequence;plan=null;selecting=false;message="";analysis.Dispose();
            filename="战斗-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
        }
        private void Seek(long sequence)
        {var next=replay.Seek(session!,sequence);if(next.IsSuccess){frame=next.Value;message="";}else message=next.Error.Message;}
        internal ViewComponent Render()
        {
            var rows=new List<ViewComponent>();actions.Clear();var playback=session!;
            void Label(string label)=>rows.Add(new ViewComponent("Line"+rows.Count,ComponentKind.Text,label));
            void Button(string key,string label,Action apply)
            {actions[key]=_=>apply();rows.Add(new ViewComponent(key,ComponentKind.Button,label));}
            void Input(string key,string value,Action<string> apply)
            {actions[key]=v=>apply(v??"");rows.Add(new ViewComponent(key,ComponentKind.Input,value));}
            void DisplayResult(Result<Unit> result){if(!result.IsSuccess)message=result.Error.Message;}
            if(movies.Active)
            {
                movies.Render(rows,actions,Label,Button);
                return new ViewComponent("Replay",ComponentKind.Column,children:new[]{new ViewComponent("ReplayRows",ComponentKind.Scroll,children:rows)});
            }
            if(movies.Available&&playback.RecordId.StartsWith("v17/",StringComparison.Ordinal))
                Button("OpenOriginalMovies","查看本人旧库登记的 MP4",()=>movies.Open(playback));
            if(analysis.Active)
            {
                analysis.Render(Label,Button,Input);
                Button("LeaveAnalysis","结束隔离分析",analysis.Dispose);
            }
            else if(selecting||section==null||frame==null)
            {
                Label("可还原的战斗区间　"+playback.Segments.Count);
                foreach(var s in playback.Segments.Skip(segmentPage*10).Take(10))
                    Button("Segment"+s.FirstSequence,"#"+s.FirstSequence+" – #"+s.LastSequence+"　"+Time(s.StartMilliseconds)+" – "+Time(s.EndMilliseconds),()=>Select(s,s.FirstSequence));
                foreach(var gap in playback.Gaps.Where(g=>g.Kind==RecordGapKind.State||g.Kind==RecordGapKind.Storage).Skip(segmentPage*10).Take(10))
                    Label("#"+gap.FromSequence+" – #"+gap.ThroughSequence+"　"+gap.Reason+(gap.NextCheckpoint.HasValue?"　下一检查点 #"+gap.NextCheckpoint:""));
                if(segmentPage>0)Button("PrevSegments","上一页",()=>segmentPage--);
                int pages=Math.Max(playback.Segments.Count,playback.Gaps.Count(g=>g.Kind==RecordGapKind.State||g.Kind==RecordGapKind.Storage));
                if((segmentPage+1)*10<pages)Button("NextSegments","下一页",()=>segmentPage++);
            }
            else
            {
                var span=section;var picture=frame;
                if(replay is IReplayPictureApi images)
                {
                    var rendered=images.GetCurrentPicture(playback,640,360);
                    if(rendered.IsSuccess)
                    {
                        var view=rendered.Value;
                        string caption=view.Source switch
                        {
                            ReplayPictureSource.StructuredBattle=>"战场重建",
                            ReplayPictureSource.NativeScene=>"历史战斗画面",
                            ReplayPictureSource.HistoricalNativePrefabs=>"V17 原预制体与观测姿态",
                            _=>"战况面板"
                        };
                        rows.Add(new ViewComponent("PlaybackImage",view.Image,caption));
                        if(view.Reasons.Count>0)Label("画面说明　"+string.Join("，",view.Reasons.Take(3)));
                    }
                    else Label("画面不可用　"+rendered.Error.Message);
                }
                Label("战斗 "+picture.BattleId+"　回合 "+(picture.RoundId??"—")+"　#"+picture.Sequence+"　"+Time(picture.PresentationMilliseconds));
                foreach(var unit in picture.Units)
                    Label("#"+unit.Generation+" "+unit.Name+"　"+unit.Id+"　生命 "+unit.Health+"/"+unit.MaximumHealth+"　护盾 "+unit.Shield+
                        (unit.Dead?"　已倒下":"")+(unit.Buffs.Count>0?"　"+string.Join("、",unit.Buffs.Select(b=>b.Id+" × "+b.Level)):""));
                var fact=picture.Fact;
                Label(fact.Kind+"　"+fact.Source+"　损血 "+fact.HealthLost+"　破盾 "+fact.ShieldAbsorbed+"　"+fact.OperationId+" / "+fact.StepId);
                double duration=span.EndMilliseconds-span.StartMilliseconds;
                rows.Add(new ViewComponent("SeekTime",ComponentKind.Slider,enabled:duration>0,
                    fraction:duration>0?(picture.PresentationMilliseconds-span.StartMilliseconds)/duration:0,accessibleName:"回放时间轴"));
                actions["SeekTime"]=v=>{if(!double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double fraction))return;
                    var moved=replay.SeekTime(playback,span,span.StartMilliseconds+(long)Math.Round(duration*Math.Max(0,Math.Min(1,fraction))));
                    if(moved.IsSuccess)frame=moved.Value;else message=moved.Error.Message;};
                if(picture.Sequence>span.FirstSequence)Button("PreviousFact","上一步",()=>Seek(picture.Sequence-1));
                if(picture.Sequence<span.LastSequence)Button("NextFact","下一步",()=>Seek(picture.Sequence+1));
                Button("Playback",playback.IsPlaying?"暂停":"播放",()=>{
                    if(!playback.IsPlaying&&picture.Sequence==span.LastSequence)Seek(span.FirstSequence);
                    DisplayResult(replay.SetPlayback(playback,playback.IsPlaying?PlaybackState.Paused:PlaybackState.Playing,speed));});
                Button("PlaybackSpeed","速度 "+speed+"×",()=>{speed=speed==1?2:speed==2?.5:1;if(playback.IsPlaying)DisplayResult(replay.SetPlayback(playback,PlaybackState.Playing,speed));});
                Button("Segments","查看区间与缺段",()=>{DisplayResult(replay.SetPlayback(playback,PlaybackState.Paused));selecting=true;});
                Button("Analyze","从获准的历史检查点试算",()=>{DisplayResult(replay.SetPlayback(playback,PlaybackState.Paused));message=analysis.Open(playback,picture);});
                Label("视频选段　#"+from+" – #"+to+"　640×360 · 15 fps · AVI");
                Button("First","用当前步作起点",()=>{from=picture.Sequence;to=Math.Max(from,to);plan=null;});
                Button("Last","用当前步作终点",()=>{to=picture.Sequence;from=Math.Min(from,to);plan=null;});
                Label("导出文件名");Input("Filename",filename,v=>filename=v);
                bool active=export!=null&&(export.State==ExportState.Encoding||export.State==ExportState.Queued);
                if(!active&&plan==null)Button("Plan","检查选段与音画素材",()=>{var prepared=replay.PlanVideo(playback,from,to,new VideoProfile());
                    if(prepared.IsSuccess){plan=prepared.Value;message="";}else message=prepared.Error.Message;});
                if(!active&&plan!=null)
                {
                    foreach(string missing in plan.MissingMedia)Label(missing);
                    Button("Encode",plan.MissingMedia.Count>0?"接受列出的音画缺项并导出":"导出所选区间",()=>Begin(playback));
                    if(plan.MissingMedia.Count==0&&playback.RecordId.StartsWith("v17/",StringComparison.Ordinal))
                        Button("EncodeFallback","缺少画面时使用战况摘要并导出",()=>Begin(playback,true));
                    Button("DiscardPlan","取消本次选段导出",()=>plan=null);
                }
            }
            if(export!=null)
            {
                Label("导出 "+StateName(export.State)+"　"+export.FramesWritten+" / "+export.TotalFrames+
                    (export.OutputPath!=null?"　"+export.OutputPath:"")+(export.Reason!=null?"　"+export.Reason:""));
                if(export.State==ExportState.Encoding||export.State==ExportState.Queued)Button("CancelExport","取消导出",()=>DisplayResult(replay.CancelExport(export)));
            }
            if(message.Length>0)Label(message);
            Button("Back",export?.State==ExportState.Encoding||export?.State==ExportState.Queued?"关闭回放并取消导出":"返回冒险记录",Dispose);
            return new ViewComponent("Replay",ComponentKind.Column,children:new[]{new ViewComponent("ReplayRows",ComponentKind.Scroll,children:rows)});
        }
        private void Begin(PlaybackSession playback,bool allowFutureFallback=false)
        {
            var started=replay.ExportVideo(playback,plan!,filename,allowFutureFallback||plan!.MissingMedia.Count>0);
            if(!started.IsSuccess){message=started.Error.Message;return;}
            progress?.Dispose();export=started.Value;plan=null;message="";
            var subscribed=replay.ObserveExport(export,_=>refresh());
            if(subscribed.IsSuccess)progress=subscribed.Value;else message=subscribed.Error.Message;
        }
        private static string StateName(ExportState state)=>state switch{ExportState.Queued=>"排队中",ExportState.Encoding=>"编码中",ExportState.Completed=>"已完成",ExportState.Canceled=>"已取消",_=>"失败"};
        private static string Time(long ms)=>TimeSpan.FromMilliseconds(ms).ToString(@"hh\:mm\:ss\.fff",CultureInfo.InvariantCulture);
        internal Result<Unit> Click(ViewAction action)
        {
            if(!actions.TryGetValue(action.Key,out var apply))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"此回放控件已关闭。");
            apply(action.Value);refresh();return Result<Unit>.Success(Unit.Value);
        }
        public void Dispose()
        {
            movies.Dispose();watch?.Dispose();watch=null;progress?.Dispose();progress=null;analysis.Dispose();
            if(session!=null)replay.CloseReplay(session);session=null;frame=null;section=null;plan=null;export=null;
            selecting=false;segmentPage=0;actions.Clear();speed=1;message="";
        }
    }
}
