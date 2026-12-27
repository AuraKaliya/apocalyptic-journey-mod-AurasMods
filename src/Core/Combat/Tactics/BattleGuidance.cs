using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed class PlanProposal
{
    internal RouteStep[] Path=Array.Empty<RouteStep>();
    internal string Strategy="";
    internal BattleMark[] Marks=Array.Empty<BattleMark>();
    internal static bool TryRead(TacticalPlanner planner,string route,string strategy,string marks,out PlanProposal result)
    {
        result=new PlanProposal();
        if(!planner.FollowPrefix(route,out var path,out _)||strategy.Length>160||strategy.Any(char.IsControl))return false;
        var f=planner.Frame;var hints=new List<BattleMark>();
        if(marks.Length!=0)foreach(var part in marks.Split(','))
        {
            var data=part.Trim().Split(':');
            if(hints.Count>=6||data.Length!=2||data[1].Length<2)return false;
            var ink=data[0] switch{"keep"=>BattleInk.Keep,"risk"=>BattleInk.Risk,"focus"=>BattleInk.Focus,"choose"=>BattleInk.Choose,_=>(BattleInk?)null};
            if(!ink.HasValue)return false;
            string token=data[1];
            if(token is "draw" or "discard")
            {
                var pile=token=="draw"?BattleAnchor.DrawPile:BattleAnchor.DiscardPile;
                if(ink is BattleInk.Keep or BattleInk.Choose||hints.Any(x=>x.Anchor==pile))return false;
                hints.Add(new BattleMark(pile,"",ink.Value));continue;
            }
            if(!int.TryParse(token.Substring(1),out int position)||position<1||token.Substring(1)!=position.ToString())return false;
            int index=position-1;
            BattleAnchor anchor;string? id;
            switch(data[1][0])
            {
                case 'H':anchor=BattleAnchor.Hand;id=f.State.Hand.ElementAtOrDefault(index)?.InstanceId;break;
                case 'S':anchor=BattleAnchor.Skill;id=f.Clock.Keys.ElementAtOrDefault(index);break;
                case 'U':anchor=BattleAnchor.Unit;id=f.State.Units.Where(x=>x.Active).ElementAtOrDefault(index)?.InstanceId;break;
                case 'R':
                    anchor=BattleAnchor.Relic;id=f.Brief.RelicIds.ElementAtOrDefault(index);
                    if(string.IsNullOrEmpty(id)||f.Brief.RelicIds.Count(x=>x==id)!=1)return false;
                    break;
                case 'B':anchor=BattleAnchor.Status;id=BattleBrief.Statuses(f).ElementAtOrDefault(index).instance;break;
                default:return false;
            }
            if(string.IsNullOrEmpty(id)||anchor!=BattleAnchor.Hand&&ink is BattleInk.Keep or BattleInk.Choose||
                hints.Any(x=>x.Anchor==anchor&&x.Instance==id)||ink==BattleInk.Keep&&path.Any(x=>x.Move.Action.Id==id))return false;
            if(ink==BattleInk.Choose&&path.FirstOrDefault()?.Move.PreferredCard!=id)return false;
            hints.Add(new BattleMark(anchor,id,ink.Value));
        }
        if(path.Length==0&&hints.Count==0&&string.IsNullOrWhiteSpace(strategy))return false;
        result=new PlanProposal{Path=path,Strategy=strategy,Marks=hints.ToArray()};
        return true;
    }
}

internal sealed partial class TacticalService
{
    private sealed partial class Encounter
    {
        internal BattleNotes Notes=new();
        internal string Strategy="",Origin="",Timing="";
        internal long FirstPlanMs,SearchMs=-1,SearchStart;
        internal RouteStep[] Route=Array.Empty<RouteStep>();
        internal BattleMark[] Annotations=Array.Empty<BattleMark>();
        internal long PlanVersion;
        internal string ChangeReason="",Clue="";
        internal object OptionOwner=new();
        internal TacticalComparison? Comparison;
        private Task<RouteStep[]>? comparisonJob;
        internal bool Comparing=>comparisonJob!=null;
        internal RouteStep[] Preview=Array.Empty<RouteStep>();
        internal void ClearOffers()
        {
            Clue="";Suggested=Array.Empty<RouteStep>();Offered=null;OptionOwner=new object();
        }
        internal void Publish(RouteStep[] path,string origin,string reason,TacticalPlanner? planner=null)
        {
            if(Advice.Pending!=null&&!Advice.Comment)Stale("计划已更新，上一份分析已停止。");
            ClearMarks();ClearOffers();PlanRequest=0;PlanVersion++;Comparison=null;Preview=Array.Empty<RouteStep>();
            Route=path;Origin=origin;ChangeReason=reason;
            if(planner!=null)Trace?.Plan(planner,PlanVersion,path,origin,reason);
            else Trace?.Record("withdrawn",PlanVersion,new{});
        }
        internal int Calls,TurnCalls,Turn=-1,Reused;
        internal string LastRequest="",LastThreat="",Choice="",ChoiceType="";
        internal long StableSince,NextRequest;
        internal bool Suspended;
        private CancellationTokenSource? searchStop;
        private Task<RouteStep[]>? search;
        private BattleSnapshot? expected;
        private TacticalFrame? originFrame;
        private static bool Compatible(TacticalFrame? a,TacticalFrame b)
        {
            if(a==null||a.Career!=b.Career||!a.Clock.SequenceEqual(b.Clock)||!a.Relics.SequenceEqual(b.Relics)||
                !a.Brief.RelicIds.SequenceEqual(b.Brief.RelicIds)||
                !a.Signals.SequenceEqual(b.Signals)||!a.Brief.Get("intents").SequenceEqual(b.Brief.Get("intents"))||
                !a.Brief.Get("draw").SequenceEqual(b.Brief.Get("draw")))return false;
            if(a.Skills.Count!=b.Skills.Count||a.Skills.Any(s=>!b.Skills.TryGetValue(s.Key,out var updated)||
                s.Value.BaseDamage!=updated.BaseDamage||s.Value.Gate!=updated.Gate||s.Value.Power!=updated.Power||
                s.Value.Recovery!=updated.Recovery||s.Value.Draw!=updated.Draw)||
                a.Threats.Count!=b.Threats.Count||a.Threats.Any(x=>!b.Threats.TryGetValue(x.Key,out var n)||n!=x.Value))return false;
            foreach(var card in b.State.Hand)
            {
                var id=card.InstanceId;
                if(a.Enchanted.Contains(id)!=b.Enchanted.Contains(id)||
                    !(a.Tags.GetValueOrDefault(id)??Array.Empty<string>()).SequenceEqual(b.Tags.GetValueOrDefault(id)??Array.Empty<string>())||
                    !(a.Numbers.GetValueOrDefault(id)??Array.Empty<string>()).SequenceEqual(b.Numbers.GetValueOrDefault(id)??Array.Empty<string>()))return false;
            }
            return true;
        }
        private string awaiting="";
        internal bool Searching=>search!=null||Comparing;
        internal bool UpgradeReady=>search?.IsCompleted==true||comparisonJob?.IsCompleted==true;
        internal void CancelAdvice()
        {
            Suspended=true;
            Advice.Reset();
        }
        internal void FreezeForConsultation(TacticalPlanner planner)
        {
            if(search==null)return;
            if(search.IsCompleted)Improve(planner);
            else StopSearch();
        }
        internal void BeginComparison(TacticalPlanner p,TacticalMove move)
        {
            StopSearch();Comparison=null;Preview=Array.Empty<RouteStep>();
            var token=(searchStop=new CancellationTokenSource()).Token;
            comparisonJob=Task.Run(()=>p.Search(token,move));
        }
        internal void StopSearch()
        {
            searchStop?.Cancel();searchStop?.Dispose();searchStop=null;search=null;comparisonJob=null;
        }
        internal void DropRoute()
        {
            StopSearch();Publish(Array.Empty<RouteStep>(),"","");Annotations=Array.Empty<BattleMark>();
            Strategy=Clue="";
            ChoiceWindow=0;Origin=awaiting=Choice=ChoiceType="";expected=null;originFrame=null;
        }
        internal int ChoiceWindow;
        internal bool NativePicker;
        internal Func<CombatCardView,bool>? Selection(string? play,string? source)
        {
            if(Choice==""||awaiting==""||play!=awaiting||originFrame==null||
                originalCard!=source||originFrame.State.Hand.FirstOrDefault(c=>c.InstanceId==Choice) is not {} wanted)return null;
            Choice=ChoiceType="";
            return card=>card.Zone==CardZone.Hand&&card.InstanceId==wanted.InstanceId&&card.NativeId==wanted.DefinitionId&&
                (!card.CurrentCost.HasValue||card.CurrentCost.Value==wanted.ChargedPower);
        }
        private string originalCard="";
        internal void TrackPlay(CardPlayReceipt receipt,string definition,string? target)
        {
            if(receipt.Status==CardPlayStatus.Delayed)
            {
                if(receipt.Settlement==CardSettlement.Pending)DropRoute();
                return;
            }
            StopSearch();Annotations=Array.Empty<BattleMark>();
            if(receipt.Settlement==CardSettlement.Pending)
            {
                var first=Route.FirstOrDefault();var m=first?.Move;
                if(m==null||m.Action.Kind!=AutoActionKind.PlayCard||receipt.InstanceId!=m.Action.Id||m.Action.Definition!=definition||
                    m.Action.Cost!=receipt.ActualDebit||m.Target!=null&&m.Target.InstanceId!=target||awaiting!="")
                {DropRoute();return;}
                NativePicker=originFrame?.Pickers.ContainsKey(receipt.InstanceId)==true;
                ChoiceWindow=0;Choice=m.PreferredCard;
                ChoiceType=m.Has(TacticalEffect.BurnOne)?"Burn":m.Has(TacticalEffect.DiscardOne)?"Throw":"";
                originalCard=receipt.InstanceId;awaiting=receipt.PlayId;expected=first!.After;Route=Route.Skip(1).ToArray();
                return;
            }
            if(awaiting!=receipt.PlayId||receipt.Settlement!=CardSettlement.Settled){DropRoute();return;}
            awaiting="";
        }
        internal void RefreshRoute(TacticalPlanner p)
        {
            Override=null;StopSearch();ClearOffers();PlanRequest=0;Annotations=Array.Empty<BattleMark>();StableSince=NowMs();SearchMs=-1;
            Comparison=null;Preview=Array.Empty<RouteStep>();
            var frame=p.Frame;
            if(Turn!=frame.Round)
            {
                Turn=frame.Round;TurnCalls=0;Suspended=false;LastRequest=LastThreat="";DropRoute();
            }
            if(!frame.State.CanPlay||frame.Brief.Busy||Notes.Pending)return;
            bool next=expected!=null;
            var previous=expected??AdvicePlan?.Frame.State;
            expected=null;
            bool compatible=Compatible(originFrame,frame);
            originFrame=frame;
            if(Route.Length>0&&previous!=null&&compatible&&RouteStep.Equivalent(previous,frame.State)&&
                (next||p.Choices.Count>0&&Route[0].Matches(p.Choices[0]))&&
                p.Choices.Any(m=>Route[0].Matches(m))&&
                p.FollowPrefix(string.Join(",",Route.Select(x=>p.Alias(x.Move))),out var checkedPath,out _)&&
                checkedPath.Length==Route.Length&&checkedPath.Zip(Route,(a,b)=>a.Matches(b.Move)&&
                    (a.After==null?b.After==null&&a.Stop==b.Stop:b.After!=null&&RouteStep.Equivalent(a.After,b.After))).All(v=>v))
            {
                Publish(checkedPath,Origin,next?"已核对结算，继续原计划":ChangeReason,p);
                if(next){Reused++;if(LastRequest!="")RememberGuidance(frame);}
                return;
            }
            string reason=Route.Length!=0||next?"战况已变化，已重新计算":"";
            Strategy="";Publish(p.FirstLine(),"本地",reason,p);
            if(Route.FirstOrDefault()?.After==null)return;
            var stop=(searchStop=new CancellationTokenSource()).Token;
            SearchStart=NowMs();search=Task.Run(()=>p.Search(stop));
        }
        internal void Improve(TacticalPlanner p)
        {
            if(comparisonJob?.IsCompleted==true)
            {
                if(comparisonJob.Status==TaskStatus.RanToCompletion&&comparisonJob.Result.Length>0&&Ready)
                {
                    Preview=comparisonJob.Result;
                    Comparison=p.Compare(Route,Preview);
                }
                else
                {
                    _ = comparisonJob.Exception;
                    ChangeReason="未能完成比较，已保留原计划。";
                }
                StopSearch();
            }
            if(search?.IsCompleted==true)
            {
                SearchMs=NowMs()-SearchStart;
                if(search.Status==TaskStatus.RanToCompletion&&search.Result.Length>0&&Route.Length>0&&
                    Route[0].Matches(search.Result[0].Move)&&
                    (search.Result.Length!=Route.Length||!Route.Zip(search.Result,(a,b)=>a.Matches(b.Move)).All(v=>v)))
                    Publish(search.Result,"本地推演",ChangeReason,p);
                else if(search.IsFaulted){_ = search.Exception;Timing="深入推演中断，保留即时建议。";}
                StopSearch();
            }
        }
        // Text and hints are scoped to this decision, never a new authority over the player's route.
        internal void CompleteStrategy(TacticalPlanner p,PlanProposal offer)
        {
            if(!Ready)return;
            if(offer.Strategy!="")Strategy=BriefAnswer(offer.Strategy,24);
            Suggested=Array.Empty<RouteStep>();Clue="";OptionOwner=new object();
            if(offer.Path.Length!=0&&p.Choices.Any(x=>offer.Path[0].Matches(x)))
            {
                if(offer.Path.Length>1&&!offer.Path.Select(s=>p.Alias(s.Move)).SequenceEqual(Route.Select(s=>p.Alias(s.Move))))
                    Suggested=offer.Path;
                else Clue=p.Alias(offer.Path[0].Move);
            }
            RememberGuidance(p.Frame);
            Annotations=offer.Marks.Where(m=>m.Ink!=BattleInk.Choose&&
                (m.Ink!=BattleInk.Keep||!Route.Any(x=>x.Move.Action.Id==m.Instance))).ToArray();
        }
        internal bool Settling=>Notes.Pending||AdvicePlan?.Frame.Brief.Busy==true;
        internal bool Ready=>AdvicePlan?.Frame.State.CanPlay==true&&!Settling;
        internal void RememberGuidance(TacticalFrame f)
        {
            LastThreat=Threat(f);LastRequest=LastState;
            KnownHand=f.State.Hand.Where(x=>x.Usable).Select(x=>(x.InstanceId,x.DefinitionId)).ToHashSet();
        }
        internal static string Threat(TacticalFrame f)=>string.Join("/",f.State.Units.Where(u=>u.Active)
            .Select(u=>u.InstanceId+"="+TacticalFrame.Percent(u)/25+"."+string.Join(",",u.Buffs.Select(b=>b.Id+"="+b.Stacks))))+
            "|"+string.Join("/",f.Brief.Get("intents"))+"|"+(TacticalPlanner.Incoming(f)>=f.Actor.Health+(long)f.Actor.Shield);
        internal string LocalStrategy(TacticalPlanner p)
        {
            if(Ready&&Strategy!="")return Strategy;
            var f=p.Frame;
            if(TacticalFrame.Percent(f.Actor)<=25)return "优先保住生命，再寻找反击机会";
            var first=Route.FirstOrDefault()?.Move;
            if(Ready&&first?.PotentialKill==true)return "优先集火，有机会击败目标";
            if(Ready&&first?.Has(TacticalEffect.Shield)==true&&Route.Skip(1).Any(x=>x.Move.Has(TacticalEffect.Attack)))
                return "先补护盾，再用剩余魔能进攻";
            if(Ready&&Route.FirstOrDefault()?.After?.Power>f.State.Power)return "先回复魔能，解锁后续出牌";
            if(f.Brief.Get("intents").Length>0)return "留意敌方意图，先处理眼前威胁";
            return f.State.Units.Count(x=>x.Active&&x.Side==VisibleSide.Enemy)>1?"集中火力，减少敌方行动":$"当前生命 {f.Actor.Health}/{f.Actor.MaxHealth} · 护盾 {f.Actor.Shield} · 魔能 {f.State.Power}";
        }
    }

    private void Guide(Encounter e,TacticalPlanner p,long now)
    {
        var cfg=options!;
        if(!cfg.Advisor||cfg.Guidance==AdvisorMode.Manual||e.Muted||e.Suspended||!e.Ready||p.Choices.Count<2||
            e.Advice.Pending!=null||cfg.AdviceModel<0||e.Calls>=cfg.BattleLimit||now-e.StableSince<220||now<e.NextRequest||
            e.TurnCalls>=(cfg.Guidance==AdvisorMode.Turn?1:cfg.TurnLimit)||e.LastRequest==e.LastState)return;

        var f=p.Frame;
        string threat=Encounter.Threat(f);
        if(e.LastRequest!=""&&(cfg.Guidance==AdvisorMode.Turn||
            threat==e.LastThreat&&!f.State.Hand.Any(c=>c.Usable&&!e.KnownHand.Contains((c.InstanceId,c.DefinitionId)))))return;
        e.RememberGuidance(f);e.NextRequest=now+1800;
        var start=Start(e,e.Advice,p,cfg.AdviceModel,"结合本场策略，解释本地路线的取舍，标出资源冲突与未覆盖联动。先提交方针，再简述何时需要重看。",false,e.LastState,guidance:true);
        if(start.IsSuccess){e.Calls++;e.TurnCalls++;}
        else e.Add(start.Error.Message);
    }
    private sealed partial class Encounter
    {
        internal HashSet<(string instance,string definition)> KnownHand=new();
    }
}
