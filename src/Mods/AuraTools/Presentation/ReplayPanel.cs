using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.GUI;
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
        private readonly ISimulationSamplesApi? samples;
        private readonly ReplayAnalysis analysis;
        private readonly Action refresh;
        private readonly Dictionary<string,Action<string?>> actions=new Dictionary<string,Action<string?>>();
        private PlaybackSession? session;
        private ReplaySegment? section;
        private ReplayFrame? frame;
        private ReplayReview? review;
        private readonly Stack<long> reviewHistory=new();
        private long reviewPage;
        private void CloseReview(){review=null;reviewHistory.Clear();}
        private VideoPlan? plan;
        private VideoExport? export;
        private IDisposable? watch,progress;
        private string message="",filename="";
        private bool fullHd,withAudio=true,withHud=true;
        private VideoProfile Profile()=>new VideoProfile(fullHd?1920:1280,fullHd?1080:720,30,withAudio,withHud);
        private string? rememberedRecordId;
        private long? rememberedSequence;
        private long from,to;
        private double speed=1;
        private int segmentPage;
        private bool selecting,exporting,showStatus,showGaps,showTech;
        internal bool Visible=>session!=null;
        internal ReplayPanel(ICoreSession module,Action refresh)
        {
            replay=module.GetService<IReplayApi>().Value;this.refresh=refresh;
            analysis=new ReplayAnalysis(replay,module.GetService<ISimulationApi>().Value);
            samples=module.GetService<ISimulationApi>().Value as ISimulationSamplesApi;
        }
        internal void ResetHistory(){rememberedRecordId=null;rememberedSequence=null;}
        internal string Open(RecordInfo record,OwnerRef owner,long? near)
        {
            long? target=near??(string.Equals(rememberedRecordId,record.Id,StringComparison.Ordinal)?rememberedSequence:null);
            Dispose();
            rememberedRecordId=record.Id;
            return Start(replay.RequestReplay(record.Id,owner),target);
        }
        private string Start(Result<PlaybackSession> opened,long? near)
        {
            if(!opened.IsSuccess)return opened.Error.Message;
            session=opened.Value;var first=session.Segments.FirstOrDefault(s=>near.HasValue&&s.FirstSequence<=near&&s.LastSequence>=near)??session.Segments.FirstOrDefault();
            if(first!=null)Select(first,near.HasValue&&near.Value>=first.FirstSequence&&near.Value<=first.LastSequence?near.Value:first.FirstSequence);
            var listen=replay.ObservePosition(session,f=>{frame=f;rememberedSequence=f.Sequence;refresh();});
            if(!listen.IsSuccess){string error=listen.Error.Message;Dispose();return error;}watch=listen.Value;
            return "";
        }
        private void Select(ReplaySegment value,long sequence)
        {
            var seek=replay.Seek(session!,sequence);if(!seek.IsSuccess){message=seek.Error.Message;return;}
            CloseReview();section=value;frame=seek.Value;rememberedSequence=frame.Sequence;from=value.FirstSequence;to=value.LastSequence;plan=null;selecting=false;exporting=false;message="";analysis.Dispose();
            filename="战斗-"+DateTime.Now.ToString("yyyyMMdd-HHmmss",CultureInfo.InvariantCulture);
        }
        private void Seek(long sequence)
        {var next=replay.Seek(session!,sequence);if(next.IsSuccess){frame=next.Value;rememberedSequence=frame.Sequence;message="";}else message=next.Error.Message;}
        internal ViewComponent Render()
        {
            var playback=session!;actions.Clear();
            int keySeq=0;
            string NextKey(string prefix)=>prefix+(keySeq++);
            ViewComponent Text(string label)=>GuiControls.Label(NextKey("ReplayText"),label);
            ViewComponent Btn(string key,string label,Action apply,GuiActionRole role=GuiActionRole.Standard,bool selectedFlag=false,bool enabled=true)
            {
                actions[key]=_=>apply();
                return role switch
                {
                    GuiActionRole.Primary=>GuiControls.Primary(key,label,enabled),
                    GuiActionRole.Danger=>GuiControls.Danger(key,label,enabled),
                    GuiActionRole.Choice=>GuiControls.Choice(key,label,selectedFlag,enabled),
                    GuiActionRole.Switch=>GuiControls.Switch(key,label,selectedFlag,enabled),
                    _=>GuiControls.Action(key,label,enabled)
                };
            }
            ViewComponent Input(string key,string value,string prompt,Action<string> apply)
            {actions[key]=v=>apply(v??"");return new ViewComponent(key,ComponentKind.Input,value,accessibleName:prompt);}
            void DisplayResult(Result<Unit> result){if(!result.IsSuccess)message=result.Error.Message;}
            bool exportActive=export!=null&&(export.State==ExportState.Encoding||export.State==ExportState.Queued);
            ViewComponent BackButton()=>Btn("Back",exportActive?"关闭回放并取消导出":"返回冒险记录",Dispose);

            if(analysis.Active)
            {
                var extraFooter=new List<ViewComponent>();
                if(export!=null)
                {
                    extraFooter.Add(Text("导出 "+StateName(export.State)+" "+export.FramesWritten+"/"+export.TotalFrames));
                    if(exportActive)extraFooter.Add(Btn("CancelExport","取消导出",()=>DisplayResult(replay.CancelExport(export)),GuiActionRole.Danger));
                }
                if(message.Length>0)extraFooter.Add(Text(message));
                return analysis.RenderWorkspace((k,a)=>actions[k]=_=>a(),Btn("LeaveAnalysis","结束隔离分析",analysis.Dispose),BackButton(),extraFooter);
            }

            if(selecting||section==null||frame==null)
            {
                var gaps=playback.Gaps.Where(g=>g.Kind==RecordGapKind.State||g.Kind==RecordGapKind.Storage).ToList();
                var header=new ViewComponent("SegmentsHeader",ComponentKind.Column,children:new[]{
                    GuiControls.Heading("SegmentsTitle","可还原区间与缺段说明"),
                    GuiControls.Row("SegmentsHeaderRow",
                        Text("可还原战斗区间 "+playback.Segments.Count+" 段 · 不可重建区间 "+gaps.Count+" 处"),
                        Btn("ToggleTech",showTech?"收起技术详情":"展开技术详情",()=>showTech=!showTech,GuiActionRole.Switch,showTech))});

                var segmentItems=new List<ViewComponent>{GuiControls.Section("SegmentListHeading","可还原的战斗区间")};
                if(playback.Segments.Count==0)segmentItems.Add(Text("当前记录没有可还原的连续战斗区间。"));
                int segIndex=segmentPage*10;
                foreach(var s in playback.Segments.Skip(segmentPage*10).Take(10))
                {
                    segIndex++;
                    bool isCurrent=section!=null&&section.FirstSequence==s.FirstSequence&&section.LastSequence==s.LastSequence;
                    string label="第 "+segIndex+" 段 · "+Time(s.StartMilliseconds)+" – "+Time(s.EndMilliseconds)+"（共 "+(s.LastSequence-s.FirstSequence+1)+" 步）";
                    if(showTech)label+=" [#"+s.FirstSequence+"–#"+s.LastSequence+"]";
                    segmentItems.Add(Btn("Segment"+s.FirstSequence,label,()=>Select(s,s.FirstSequence),GuiActionRole.Choice,isCurrent));
                }

                var gapItems=new List<ViewComponent>{GuiControls.Section("GapListHeading","不可重建区间与缺段说明")};
                if(gaps.Count==0)gapItems.Add(Text("当前回放未发现状态或存储缺段。"));
                foreach(var gap in gaps.Skip(segmentPage*10).Take(10))
                {
                    string reason=SafeText(gap.Reason,"存在不可重建区间")+(gap.NextCheckpoint.HasValue?"（后续存在可恢复检查点）":"（后续无检查点）");
                    if(showTech)reason="["+gap.Kind+" #"+gap.FromSequence+"–#"+gap.ThroughSequence+(gap.NextCheckpoint.HasValue?" · 下一检查点 #"+gap.NextCheckpoint:"")+"] "+reason;
                    gapItems.Add(Text(reason));
                }

                var footerItems=new List<ViewComponent>();
                if(segmentPage>0)footerItems.Add(Btn("PrevSegments","上一页",()=>segmentPage--));
                int pages=Math.Max(playback.Segments.Count,gaps.Count);
                if((segmentPage+1)*10<pages)footerItems.Add(Btn("NextSegments","下一页",()=>segmentPage++));
                if(section!=null&&frame!=null)footerItems.Add(Btn("ReturnToPlayback","返回播放",()=>selecting=false,GuiActionRole.Primary));
                if(message.Length>0)footerItems.Add(Text(message));
                footerItems.Add(BackButton());

                return GuiControls.Detail("SegmentsWorkspace",GuiDetailLayout.Records,header,
                    GuiControls.DetailSplit("SegmentsSplit",GuiControls.List("SegmentList",segmentItems),GuiControls.List("GapList",gapItems)),
                    GuiControls.Row("SegmentsFooter",footerItems.ToArray()),section!=null&&frame!=null?"ReturnToPlayback":"Back");
            }

            var span=section;var picture=frame;

            if(exporting)
            {
                var header=new ViewComponent("ExportHeader",ComponentKind.Column,children:new[]{
                    GuiControls.Heading("ExportTitle","导出战斗视频"),
                    Text("当前播放位置："+Time(picture.PresentationMilliseconds)+" · "+(fullHd?"1080p":"720p")+" · 30 fps · MP4")});

                var exportItems=new List<ViewComponent>{
                    GuiControls.Section("ExportRangeHeading","第一步：选定导出范围与文件名"),
                    Text("已选区间：共 "+Math.Max(1,to-from+1)+" 步"+(showTech?"（#"+from+" – #"+to+"）":"")),
                    GuiControls.Row("ExportRangeButtons",
                        Btn("First","用当前步作起点",()=>{from=picture.Sequence;to=Math.Max(from,to);plan=null;}),
                        Btn("Last","用当前步作终点",()=>{to=picture.Sequence;from=Math.Min(from,to);plan=null;}),
                        Btn("ResetRange","恢复整段区间",()=>{from=span.FirstSequence;to=span.LastSequence;plan=null;})),
                    Text("导出文件名"),
                    Input("Filename",filename,"导出文件名",v=>filename=v),
                    GuiControls.Row("VideoOptions",
                        Btn("FullHd","1080p",()=>{fullHd=!fullHd;plan=null;},GuiActionRole.Switch,fullHd,!exportActive),
                        Btn("Audio","保留声音",()=>{withAudio=!withAudio;plan=null;},GuiActionRole.Switch,withAudio,!exportActive),
                        Btn("Hud","战斗界面",()=>{withHud=!withHud;plan=null;},GuiActionRole.Switch,withHud,!exportActive)),
                    GuiControls.Section("ExportPlanHeading","第二步：检查范围与音画素材")};

                if(!exportActive&&plan==null)
                    exportItems.Add(Btn("Plan","检查选段与音画素材",()=>{var prepared=replay.PlanVideo(playback,from,to,Profile());
                        if(prepared.IsSuccess){plan=prepared.Value;message="";}else message=prepared.Error.Message;},GuiActionRole.Primary));
                if(!exportActive&&plan!=null)
                {
                    if(plan.MissingMedia.Count==0)exportItems.Add(Text("素材检查通过：未发现音画缺项，可以开始导出。"));
                    else
                    {
                        exportItems.Add(Text("检测到 "+plan.MissingMedia.Count+" 项音画素材缺失，确认后可继续导出或取消："));
                        foreach(string missing in plan.MissingMedia)exportItems.Add(Text("· "+missing));
                    }
                    exportItems.Add(GuiControls.Row("ExportConfirmRow",
                        Btn("Encode",plan.MissingMedia.Count>0?"接受列出的音画缺项并导出":"导出所选区间",()=>Begin(playback),GuiActionRole.Primary),
                        Btn("DiscardPlan","取消本次选段导出",()=>plan=null)));
                }

                if(export!=null)
                {
                    exportItems.Add(GuiControls.Section("ExportStatusHeading","第三步：导出进度与结果"));
                    double ratio=export.TotalFrames>0?(double)export.FramesWritten/export.TotalFrames:0;
                    exportItems.Add(GuiControls.Progress("ExportProgress",StateName(export.State)+" · "+export.FramesWritten+" / "+export.TotalFrames+" 帧",ratio));
                    if(export.OutputPath!=null)exportItems.Add(Text("输出文件："+export.OutputPath));
                    if(export.Reason!=null)exportItems.Add(Text("结果说明："+export.Reason));
                    if(exportActive)exportItems.Add(Btn("CancelExport","取消导出",()=>DisplayResult(replay.CancelExport(export)),GuiActionRole.Danger));
                }

                var exportFooter=new List<ViewComponent>();
                if(message.Length>0)exportFooter.Add(Text(message));
                exportFooter.Add(Btn("CloseExport","返回播放",()=>{exporting=false;plan=null;},GuiActionRole.Primary));
                exportFooter.Add(BackButton());
                return GuiControls.Detail("ExportWorkspace",GuiDetailLayout.Form,header,GuiControls.List("ExportBody",exportItems),GuiControls.Row("ExportFooter",exportFooter.ToArray()),"CloseExport");
            }

            var headerToolbar=GuiControls.Row("ReplayHeaderActions",
                Btn("ToggleStatus",showStatus?"收起战况":"展开战况",()=>showStatus=!showStatus,GuiActionRole.Switch,showStatus),
                Btn("ToggleGaps",showGaps?"收起缺段说明":"展开缺段说明",()=>showGaps=!showGaps,GuiActionRole.Switch,showGaps),
                Btn("ToggleTech",showTech?"收起技术详情":"展开技术详情",()=>showTech=!showTech,GuiActionRole.Switch,showTech),
                Btn("Segments","查看区间与缺段",()=>{DisplayResult(replay.SetPlayback(playback,PlaybackState.Paused));selecting=true;}),
                Btn("OpenExport","导出视频",()=>{DisplayResult(replay.SetPlayback(playback,PlaybackState.Paused));exporting=true;}),
                Btn("ExportPoint","导出检查点",()=>{
                    var found=replay.GetAnalysisPoint(playback,picture.Sequence);
                    if(!found.IsSuccess){message=found.Error.Message;return;}
                    var saved=samples!.ExportBattleState(found.Value.Checkpoint.Simulation!);
                    message=saved.IsSuccess?"已导出到 Exports/States":saved.Error.Message;
                },enabled:samples!=null),
                Btn("Analyze","检查点试算",()=>{DisplayResult(replay.SetPlayback(playback,PlaybackState.Paused));message=analysis.Open(playback,picture);},GuiActionRole.Primary));

            var replayHeader=new ViewComponent("ReplayHeader",ComponentKind.Column,children:new[]{
                GuiControls.Heading("ReplayTitle","战斗回放 · "+Time(picture.PresentationMilliseconds)),
                headerToolbar});

            var infoItems=new List<ViewComponent>();
            var fact=picture.Fact;
            infoItems.Add(GuiControls.Section("CurrentFactHeading","当前动作"));
            infoItems.Add(Text(RecordsPanel.EventTitle(fact.Kind)+" · 损血 "+fact.HealthLost+" · 破盾 "+fact.ShieldAbsorbed));

            if(replay is IReplayReviewApi reviews)
            {
                void LoadReview(long start,bool back=false)
                {
                    var pause=replay.SetPlayback(playback,PlaybackState.Paused);
                    if(!pause.IsSuccess){message=pause.Error.Message;return;}
                    var page=reviews.Review(playback,start);
                    if(!page.IsSuccess){message=page.Error.Message;return;}
                    if(back)reviewHistory.Pop();
                    else if(review!=null)reviewHistory.Push(reviewPage);
                    review=page.Value;reviewPage=start;message="";
                }
                infoItems.Add(Btn("Review",review==null?"关键分歧":"收起分歧",()=>
                {
                    if(review==null)LoadReview(span.FirstSequence);else CloseReview();
                },GuiActionRole.Switch,review!=null));
                if(review is {} page)
                {
                    infoItems.Add(Text("本地复盘 · 检查 "+page.Examined+" 个时点，最多展示 3 处首步差异。"));
                    if(page.Missing>0)infoItems.Add(Text(page.Missing+" 处缺少可核对的手牌、规则或结算，已跳过。"));
                    if(page.Partial>0)infoItems.Add(Text(page.Partial+" 处只核对了部分备选，每步最多检查 16 个候选。"));
                    if(page.Decisions.Count==0)infoItems.Add(Text("本页没有可核实的首步差异。"));
                    foreach(var row in page.Decisions)
                    {
                        infoItems.Add(GuiControls.Section("Decision"+row.Sequence,Time(row.Milliseconds)+" · 当时的选择"));
                        infoItems.Add(Text(row.Played+"\n实况　"+row.Observed));
                        infoItems.Add(Text("当时可选 · 本地试算\n"+row.Alternative));
                        infoItems.Add(Text(row.Comparison));
                        infoItems.Add(Btn("Revisit"+row.Sequence,"回到出牌前",()=>
                        {
                            var pause=replay.SetPlayback(playback,PlaybackState.Paused);
                            if(!pause.IsSuccess){message=pause.Error.Message;return;}
                            Seek(row.Sequence);
                        }));
                    }
                    if(reviewHistory.Count>0)infoItems.Add(Btn("ReviewPrev","前一组",()=>LoadReview(reviewHistory.Peek(),true)));
                    if(page.Next is long next)infoItems.Add(Btn("ReviewNext","继续复盘",()=>LoadReview(next)));
                }
            }
            if(showStatus)
            {
                infoItems.Add(GuiControls.Section("UnitsStatusHeading","场上战况"));
                infoItems.Add(GuiControls.TableRow("ReplayUnitsHeader",Text("单位"),Text("生命"),Text("护盾"),Text("状态")));
                foreach(var unit in picture.Units)
                {
                    string state=(unit.Dead?"已倒下":"存活")+(unit.Buffs.Count>0?" · "+(showTech?string.Join("、",unit.Buffs.Select(b=>b.Id+"×"+b.Level)):unit.Buffs.Count+" 种状态"):"");
                    infoItems.Add(GuiControls.TableRow(NextKey("ReplayUnitRow"),
                        Text(SafeText(unit.Name,"未命名单位")),
                        Text(unit.Health+"/"+unit.MaximumHealth),
                        Text(unit.Shield.ToString()),
                        Text(state)));
                }
            }

            if(showGaps)
            {
                var gaps=playback.Gaps.Where(g=>g.Kind==RecordGapKind.State||g.Kind==RecordGapKind.Storage).ToList();
                infoItems.Add(GuiControls.Section("GapInfoHeading","缺段与不可重建区间说明"));
                if(gaps.Count==0)infoItems.Add(Text("当前记录未发现状态或存储缺段。"));
                else foreach(var gap in gaps)
                    infoItems.Add(Text("· "+SafeText(gap.Reason,"不可重建区间")+(gap.NextCheckpoint.HasValue?"（后续存在检查点）":"")));
            }

            if(showTech)
            {
                infoItems.Add(GuiControls.Section("ReplayTechHeading","技术详情"));
                infoItems.Add(Text("当前帧序号 #"+picture.Sequence+" · 区间 #"+span.FirstSequence+"–#"+span.LastSequence));
                infoItems.Add(Text("战斗 "+picture.BattleId+"　回合 "+picture.RoundId));
                if(fact.OwnerId==playback.Perspective)
                    infoItems.Add(Text("来源 "+fact.Source+"　操作 "+fact.OperationId+" / 步骤 "+fact.StepId));
                foreach(var unit in picture.Units)
                    infoItems.Add(Text(SafeText(unit.Name,"未命名单位")+" · ID "+unit.Id+" · 代次 #"+unit.Generation));
                foreach(var gap in playback.Gaps.Where(g=>g.Kind==RecordGapKind.State||g.Kind==RecordGapKind.Storage))
                    infoItems.Add(Text("缺段 "+gap.Kind+" #"+gap.FromSequence+"–#"+gap.ThroughSequence+(gap.NextCheckpoint.HasValue?" · 下一检查点 #"+gap.NextCheckpoint:"")));
            }

            var stageItems=new List<ViewComponent>{GuiControls.Section("StageHeading","战场画面")};
            if(replay is IReplayPictureApi images)
            {
                var rendered=images.GetCurrentPicture(playback,640,360);
                if(rendered.IsSuccess)
                {
                    var view=rendered.Value;
                    string caption=view.Source switch
                    {
                        ReplayPictureSource.StructuredBattle=>"战场重建",
                        _=>"战况面板"
                    };
                    stageItems.Add(new ViewComponent("PlaybackImage",view.Image,caption));
                    if(view.Reasons.Count>0)infoItems.Add(Text("画面说明　"+string.Join("，",view.Reasons.Take(3))));
                }
                else stageItems.Add(Text("画面不可用　"+rendered.Error.Message));
            }
            else stageItems.Add(Text("当前会话未提供战场画面输出。"));

            var body=GuiControls.DetailSplit("ReplaySplit",
                GuiControls.List("ReplayInfoPane",infoItems),
                stageItems.Count==2&&stageItems[1].Kind==ComponentKind.Bitmap?stageItems[1]:GuiControls.List("ReplayStagePane",stageItems));

            double duration=span.EndMilliseconds-span.StartMilliseconds;
            var timeline=new ViewComponent("SeekTime",ComponentKind.Slider,enabled:duration>0,
                fraction:duration>0?(picture.PresentationMilliseconds-span.StartMilliseconds)/duration:0,accessibleName:"回放时间轴");
            actions["SeekTime"]=v=>{if(!double.TryParse(v,NumberStyles.Float,CultureInfo.InvariantCulture,out double fraction))return;
                var moved=replay.SeekTime(playback,span,span.StartMilliseconds+(long)Math.Round(duration*Math.Max(0,Math.Min(1,fraction))));
                if(moved.IsSuccess){frame=moved.Value;rememberedSequence=frame.Sequence;message="";}else message=moved.Error.Message;};

            void SetSpeed(double nextSpeed)
            {
                speed=nextSpeed;
                if(playback.IsPlaying)DisplayResult(replay.SetPlayback(playback,PlaybackState.Playing,speed));
            }

            var controlRow=new List<ViewComponent>{
                Btn("PreviousFact","上一步",()=>Seek(picture.Sequence-1),enabled:picture.Sequence>span.FirstSequence),
                Btn("Playback",playback.IsPlaying?"暂停":"播放",()=>{
                    if(!playback.IsPlaying&&picture.Sequence==span.LastSequence)Seek(span.FirstSequence);
                    DisplayResult(replay.SetPlayback(playback,playback.IsPlaying?PlaybackState.Paused:PlaybackState.Playing,speed));},GuiActionRole.Primary),
                Btn("NextFact","下一步",()=>Seek(picture.Sequence+1),enabled:picture.Sequence<span.LastSequence),
                GuiControls.Segments("PlaybackSpeed",
                    Btn("Speed05","0.5×",()=>SetSpeed(0.5),GuiActionRole.Choice,Math.Abs(speed-0.5)<0.01),
                    Btn("Speed1","1×",()=>SetSpeed(1),GuiActionRole.Choice,Math.Abs(speed-1)<0.01),
                    Btn("Speed2","2×",()=>SetSpeed(2),GuiActionRole.Choice,Math.Abs(speed-2)<0.01)),
                BackButton()};

            var footerChildren=new List<ViewComponent>{timeline,GuiControls.Row("ReplayTransportRow",controlRow.ToArray())};
            if(export!=null)
            {
                var exportRow=new List<ViewComponent>{Text("导出 "+StateName(export.State)+"　"+export.FramesWritten+" / "+export.TotalFrames+
                    (export.OutputPath!=null?"　"+export.OutputPath:"")+(export.Reason!=null?"　"+export.Reason:""))};
                if(exportActive)exportRow.Add(Btn("CancelExport","取消导出",()=>DisplayResult(replay.CancelExport(export)),GuiActionRole.Danger));
                footerChildren.Add(GuiControls.Row("ReplayExportStatus",exportRow.ToArray()));
            }
            if(message.Length>0)footerChildren.Add(Text(message));
            var footer=new ViewComponent("ReplayFooter",ComponentKind.Column,children:footerChildren);
            return GuiControls.Detail("ReplayWorkspace",GuiDetailLayout.Editor,replayHeader,body,footer);
        }
        private void Begin(PlaybackSession playback)
        {
            var started=replay.ExportVideo(playback,plan!,filename,plan!.MissingMedia.Count>0);
            if(!started.IsSuccess){message=started.Error.Message;return;}
            progress?.Dispose();export=started.Value;plan=null;message="";
            var subscribed=replay.ObserveExport(export,_=>refresh());
            if(subscribed.IsSuccess)progress=subscribed.Value;else message=subscribed.Error.Message;
        }
        private static string SafeText(string? value,string fallback)=>string.IsNullOrWhiteSpace(value)?fallback:value!;
        private static string StateName(ExportState state)=>state switch{ExportState.Queued=>"排队中",ExportState.Encoding=>"编码中",ExportState.Completed=>"已完成",ExportState.Canceled=>"已取消",_=>"失败"};
        private static string Time(long ms)=>TimeSpan.FromMilliseconds(ms).ToString(@"hh\:mm\:ss\.fff",CultureInfo.InvariantCulture);
        internal Result<Unit> Click(ViewAction action)
        {
            if(!actions.TryGetValue(action.Key,out var apply))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"此回放控件已关闭。");
            apply(action.Value);refresh();return Result<Unit>.Success(Unit.Value);
        }
        public void Dispose()
        {
            CloseReview();watch?.Dispose();watch=null;progress?.Dispose();progress=null;analysis.Dispose();
            if(session!=null)replay.CloseReplay(session);session=null;frame=null;section=null;plan=null;export=null;
            selecting=false;exporting=false;showStatus=false;showGaps=false;showTech=false;segmentPage=0;actions.Clear();speed=1;message="";
        }
    }
}
