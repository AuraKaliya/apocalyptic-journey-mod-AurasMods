using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Content;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal sealed partial class RecordsPanel
{
    private sealed partial class RecordsBook
    {
        private const string Screen="Replay/",Bar=Screen+"Playback/",Review=Screen+"Review/";
        private PlaybackSession? session;
        private ReplaySegment? segment;
        private ReplayFrame? frame;
        private IDisposable? observer;
        private IReplayApi Replay=>owner.replayApi;
        private RecordFact[] actions=Array.Empty<RecordFact>(),rounds=Array.Empty<RecordFact>();
        private RecordFact? strongest;
        private bool review,hidden,returnToPlayback;
        internal void ClosedAnalysis()
        {
            if(!returnToPlayback)return;
            Advanced=returnToPlayback=false;
        }
        private int watching;
        private double speed=1;
        private void Stop()
        {
            observer?.Dispose();observer=null;
            var was=session;session=null;segment=null;frame=null;
            if(was!=null)Replay.CloseReplay(was);
            hidden=review=false;speed=1;
            actions=rounds=Array.Empty<RecordFact>();strongest=null;
        }
        private void Latest()
        {
            int index=CanWatch(fight)?fight:Enumerable.Range(0,Battles.Count).Where(CanWatch).DefaultIfEmpty(-1).Last();
            if(index<0){page=Page.Watch;return;}
            Start(index,null);
        }
        private void Start(int index,long? at)
        {
            if(!CanWatch(index)||Self==""){Notice("本场没有本人的完整回放。");return;}
            LoadFacts();
            if(session==null)
            {
                var result=Replay.RequestReplay(id,owner.scopes.LocalPlayer);
                if(!result.IsSuccess){Notice("这次冒险的本人回放暂时不可用。");return;}
                session=result.Value;
                if(session.Perspective!=Self||session.RecordId!=id){Stop();Notice("这场回放的本人视角不匹配。");return;}
            }
            var target=session.Segments.FirstOrDefault(s=>s.BattleId==Battles[index].Id&&
                (!at.HasValue||s.FirstSequence<=at&&at<=s.LastSequence));
            if(target==null)
            {
                if(frame==null)Stop();
                Notice(at.HasValue?"这次命中落在回放缺失的区间。":"本场缺少可还原的连续战斗记录。");return;
            }
            var position=Replay.Seek(session,at??target.FirstSequence);
            if(!position.IsSuccess){if(frame==null)Stop();Notice("当前片段不可用。");return;}
            var current=session;
            if(observer==null)
            {
                var listen=Replay.ObservePosition(current,f=>
                {
                    if(session!=current||f.BattleId!=segment?.BattleId)return;
                    frame=f;
                    if(!current.IsPlaying)hidden=false;
                    if(owner.panel!=null)owner.views.Refresh(owner.panel);
                });
                if(!listen.IsSuccess){Stop();Notice("无法读取战斗进度。");return;}
                observer=listen.Value;
            }
            watching=index;segment=target;frame=position.Value;hidden=review=false;
            var rows=facts!.Where(f=>f.BattleId==target.BattleId&&f.Sequence>=target.FirstSequence&&f.Sequence<=target.LastSequence).ToArray();
            actions=rows.Where(f=>f.Kind==RecordEventKind.EffectSettled&&f.Outcome==CombatOutcome.Applied&&
                (Loss(f)>0||f.EffectiveHeal>0||f.ShieldGained>0||f.BuffDelta!=0)).ToArray();
            rounds=rows.Where(f=>f.Kind==RecordEventKind.RoundOpened).ToArray();
            var total=ScoresAt(index);
            strongest=total==null?null:Hits(total).Where(f=>f.Sequence>=target.FirstSequence&&f.Sequence<=target.LastSequence)
                .OrderByDescending(Loss).FirstOrDefault();
            if(!at.HasValue&&target.FirstSequence!=target.LastSequence)Play();
        }
        private void Play()
        {
            review=hidden=false;
            if(frame!.Sequence==segment!.LastSequence)Seek(segment.FirstSequence);
            if(!Replay.SetPlayback(session!,PlaybackState.Playing,speed).IsSuccess)Notice("这段回放暂时无法播放。");
        }
        private void Pause()
        {
            if(session?.IsPlaying==true)Replay.SetPlayback(session,PlaybackState.Paused);
            hidden=false;
        }
        private void Toggle(){if(session!.IsPlaying)Pause();else Play();}
        private void Seek(long sequence)
        {
            var position=Replay.Seek(session!,sequence);
            if(position.IsSuccess){frame=position.Value;hidden=false;}
            else Notice("无法跳转到这个时刻。");
        }
        private void SeekTime(int value)
        {
            var span=segment!;
            long target=span.StartMilliseconds+(long)Math.Round((span.EndMilliseconds-span.StartMilliseconds)*(value/10000d));
            var next=Replay.SeekTime(session!,span,target);
            if(next.IsSuccess){frame=next.Value;hidden=false;}
            else Notice("这段时间缺少回放。");
        }
        private void Step(bool forward)
        {
            var now=frame!.Sequence;
            Seek(forward?actions.FirstOrDefault(a=>a.Sequence>now)?.Sequence??segment!.LastSequence:
                actions.LastOrDefault(a=>a.Sequence<now)?.Sequence??segment!.FirstSequence);
        }
        private void ChooseBattle()
        {
            var rows=new List<(string,Action?)>();
            foreach(var span in session!.Segments)
            {
                if(!indexes.TryGetValue(span.BattleId,out int index)||!CanWatch(index))continue;
                long duration=span.EndMilliseconds-span.StartMilliseconds;
                rows.Add(($"第 {index+1} 战　{Enemy(index)}　·　{Clock(duration)}",()=>Start(index,span.FirstSequence)));
            }
            rows.Add(("切换冒险",ChooseRun));
            rows.Add(("导出视频与隔离分析",()=>
            {
                var seq=frame!.Sequence;Pause();
                var error=owner.playback.Open(item!,owner.scopes.LocalPlayer,seq);
                if(!owner.playback.Visible)Notice(SafeText(error,"无法打开回放工具。"));
                else Advanced=returnToPlayback=true;
            }));
            Choose("本局回放",rows);
        }
        private static string Clock(long ms)=>$"{ms/60000:00}:{ms/1000%60:00}";
        private int Relative(long ms,int scale)
        {
            var span=segment!;
            double part=(ms-span.StartMilliseconds)/(double)Math.Max(1,span.EndMilliseconds-span.StartMilliseconds);
            return (int)Math.Round(Math.Min(1,Math.Max(0,part))*scale);
        }
        private void DrawReplay()
        {
            var current=frame!;var span=segment!;
            bool playing=session!.IsPlaying;
            // Only the native rendering target contains the personal HUD, hand, action animations and battlefield.
            foreach(var part in new[]{"Player","Hand","Cast","Hit","Round","Field/Sky","Field/Layers","Field/Shade","Field/Enemy",
                "Field/Impact","Field/Ally0","Field/Ally1","Field/Ally2","Field/Ally3"})ui.Visible(Screen+part,false);
            ui.Visible(Screen+"Menu",!hidden);ui.Visible(Screen+"Playback",!hidden);
            ui.Visible(Screen+"Reveal",hidden);ui.Visible(Screen+"Review",review);
            ui.Image(Bar+"Fade","Panel");ui.Image(Review+"Fade","Panel","090720FF");
            ui.Text(Screen+"Menu/Battle/Label",$"第 {watching+1} 战　{Enemy(watching)}　﹀");
            ui.Text(Screen+"Menu/Back/Label",page==Page.Scores?"返回统计":"返回场次");
            Bind(Screen+"Menu/Battle","SelectBattle","切换战斗",ChooseBattle);
            Bind(Screen+"Menu/Back","Return","返回",()=>{review=false;Back();});
            Bind(Screen+"Reveal","Show","显示控件",()=>hidden=false);
            Bind("Replay","Watch","播放或暂停",Toggle);
            Key("Close",Back);Key("Space",Toggle);Key("PrevMember",()=>Step(false));Key("NextMember",()=>Step(true));
            Key("ToggleControls",()=>{hidden=!hidden;review=false;});
            if(playing){Key("FocusLost",Pause);if(!hidden)Key("Idle",()=>hidden=true);}
            if(hidden)Key("Reveal",()=>hidden=false);
            ui.Slider(Bar+"Time","Seek"+span.FirstSequence,"回放进度",Relative(current.PresentationMilliseconds,10000),
                !modal&&!hidden&&span.EndMilliseconds>span.StartMilliseconds);
            ui.Text(Bar+"Clock",Clock(current.PresentationMilliseconds-span.StartMilliseconds)+"   /   "+Clock(span.EndMilliseconds-span.StartMilliseconds));
            ui.Text(Bar+"Play/Label",playing?"Ⅱ":current.Sequence==span.LastSequence?"↻":"▶");
            ui.Text(Bar+"Speed/Label",speed.ToString("0.#")+" ×");
            ui.Text(Bar+"Review/Label",review?"收起记录":"回合记录");
            Bind(Bar+"Play","Play","播放或暂停",Toggle);
            Bind(Bar+"Previous","Previous","上一条",()=>Step(false));Bind(Bar+"Next","Next","下一条",()=>Step(true));
            Bind(Bar+"Speed","Speed","播放速度",()=>{speed=speed==1?1.5:speed==1.5?2:speed==2?.5:1;if(playing)Play();});
            Bind(Bar+"Review","Review","回合记录",()=>{Pause();review=!review;});
            Bind(Bar+"Hide","Hide","隐藏",()=>{review=false;hidden=true;});
            ui.Visible(Bar+"Marker",strongest!=null);ui.Visible(Bar+"Peak",strongest!=null);
            if(strongest!=null)
            {
                ui.Rect(Bar+"Marker",39+Relative(strongest.PresentationMilliseconds,1506),23);
                Bind(Bar+"Peak","Peak","最强一击",()=>Seek(strongest.Sequence));
            }
            int active=Math.Max(0,Array.FindLastIndex(rounds,r=>r.Sequence<=current.Sequence));
            int start=Math.Max(0,Math.Min(active-2,rounds.Length-5)),lastX=-90;
            for(int i=0;i<5;i++)
            {
                int index=start+i;string path=Bar+"Turn"+i;
                ui.Visible(path,index<rounds.Length);if(index>=rounds.Length)continue;
                var row=rounds[index];int time=47+Relative(row.PresentationMilliseconds,1506);
                int x=Math.Min(1510-84*(Math.Min(rounds.Length-start,5)-i-1),Math.Max(lastX+86,Math.Max(4,time-42)));
                ui.Rect(path,x,17);ui.Rect(path+"/Tick",time-x,35);lastX=x;
                ui.Text(path+"/Label",$"第 {Turn(row)} 回合",index==active?Gold:Muted);
                Bind(path,"Jump"+row.Sequence,"定位回合",()=>Seek(row.Sequence));
            }
            if(review)DrawReview(current);
        }
        private string Effect(RecordFact fact)
        {
            if(Origin(fact).OwnerId==Self&&Source(fact)!=null)return SourceLabel(fact);
            return fact.EffectiveHeal>0?"恢复生命":fact.ShieldGained>0?"获得护盾":fact.BuffDelta!=0?"状态变化":
                fact.HealthLost==0?"削减护盾":fact.ShieldAbsorbed>0?"伤害与破盾":"造成伤害";
        }
        private string Actor(RecordFact fact)
        {
            var source=Origin(fact);
            return source.ExecutorTeam==CombatTeam.Enemies?"敌方":Who(source.OwnerId??"");
        }
        private void DrawReview(ReplayFrame current)
        {
            var start=rounds.LastOrDefault(r=>r.Sequence<=current.Sequence);
            var available=actions.Where(a=>a.Sequence>=(start?.Sequence??segment!.FirstSequence)&&a.Sequence<=current.Sequence&&
                a.PresentationMilliseconds<=current.PresentationMilliseconds).ToArray();
            var moves=available.Skip(Math.Max(0,available.Length-5)).ToArray();
            ui.Text(Review+"Title/Label",start==null?"开场":$"第 {Turn(start)} 回合");
            Bind(Review+"Collapse","Collapse","收起记录",()=>review=false);
            if(available.Length>5)Extra(Review,"AllMoves",268,9,168,"全部 "+available.Length+" 条  ›",
                ()=>Choose("已播放的行动",available.Select(a=>Option(Actor(a)+"　"+Effect(a)+"　"+Clock(a.PresentationMilliseconds-segment!.StartMilliseconds),
                    (Action?)(()=>Seek(a.Sequence))))));
            for(int i=0;i<5;i++)
            {
                string row=Review+"Move"+i;ui.Visible(row,i<moves.Length);if(i>=moves.Length)continue;
                var hit=moves[i];ui.Image(row,i==moves.Length-1?"CandidateSelected":"Candidate",pixelBorder:true);
                Bind(row,"Move"+i,Effect(hit),()=>Seek(hit.Sequence));
                if(Origin(hit).OwnerId==Self)Icon(row+"/Icon",Source(hit));
                else Art(row+"/Icon",RoleId(Origin(hit).OwnerId??"",watching),ResourceUse.Avatar,37,37);
                ui.Text(row+"/Name",Effect(hit));ui.Text(row+"/Detail",Actor(hit)+" · "+Clock(hit.PresentationMilliseconds-segment!.StartMilliseconds));
                ui.Text(row+"/Damage",Loss(hit)>0?Amount(Loss(hit)):hit.BuffDelta!=0?hit.BuffDelta.ToString("+0;-0;0"):"+"+Amount(hit.ShieldGained+hit.EffectiveHeal));
            }
            var last=moves.LastOrDefault();
            ui.Text(Review+"Action",last==null?"尚无已结算的行动":Actor(last)+"  ·  "+Effect(last));
            ui.Text(Review+"Result",last?.Before is {} prior&&last.After is {} after?
                (prior.Name==prior.Id?"":prior.Name)+$"　生命 {prior.Health} → {after.Health}　护盾 {prior.Shield} → {after.Shield}":"");
            Bind(Review+"Stats","Stats","本战统计",()=>{Stop();Navigate(Page.Scores,watching,true);});
        }
    }
}
