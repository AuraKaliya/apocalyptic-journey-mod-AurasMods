using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed class RouteStep
{
    internal readonly TacticalMove Move;
    internal readonly BattleSnapshot? After;
    internal readonly string Stop;
    internal RouteStep(TacticalMove move,BattleSnapshot? after,string stop="")
    {Move=move;After=after;Stop=stop;}
    internal TacticalStep Display(TacticalPlanner planner)
    {
        var f=planner.Frame;
        return new TacticalStep
        {
            Action=(Move.Action.Kind==AutoActionKind.PlayCard&&f.State.Hand.Count(c=>c.Name==Move.ActionTitle)>1?
                "手牌 "+f.Slot(Move.Action.Id)+" · ":"")+Move.ActionTitle,HandInstance=Move.Action.Kind==AutoActionKind.PlayCard?Move.Action.Id:"",
            Target=Move.Target==null?"":planner.Subject(Move.Target),Condition=Stop,
            Cost=Move.Action.Kind==AutoActionKind.UseSkill?f.Skills.GetValueOrDefault(Move.Action.Definition)?.Power:Move.Action.Cost,
            RemainingPower=After?.Power
        };
    }
    internal bool Matches(TacticalMove m)=>m.Action.Kind==Move.Action.Kind&&m.Action.Id==Move.Action.Id&&
        Move.Action.Definition==m.Action.Definition&&Move.Action.Cost==m.Action.Cost&&m.Target?.InstanceId==Move.Target?.InstanceId&&
        Move.PreferredCard==m.PreferredCard;

    // Ignore UI order, not identities. Payment or disappearance alone is never a successful continuation.
    internal static bool Equivalent(BattleSnapshot a,BattleSnapshot b)
    {
        if(!a.Battle.Equals(b.Battle)||a.ActorUnitId!=b.ActorUnitId||!a.Player.Equals(b.Player)||a.CanPlay!=b.CanPlay||a.Power!=b.Power||a.DrawCount!=b.DrawCount||
            a.DiscardCount!=b.DiscardCount||a.Hand.Count!=b.Hand.Count||a.Units.Count!=b.Units.Count)return false;
        foreach(var h in a.Hand)
            if(!b.Hand.Any(c=>h.InstanceId==c.InstanceId&&h.DefinitionId==c.DefinitionId&&c.RequiredPower==h.RequiredPower&&
                c.ChargedPower==h.ChargedPower&&c.UnavailableReason==h.UnavailableReason&&c.Usable==h.Usable&&c.Target==h.Target&&c.RecheckEnergy==h.RecheckEnergy&&
                (h.LegalTargets==null?c.LegalTargets==null:c.LegalTargets!=null&&c.LegalTargets.SequenceEqual(h.LegalTargets))))return false;
        foreach(var u in a.Units)
            if(!b.Units.Any(v=>v.InstanceId==u.InstanceId&&u.Active==v.Active&&v.Side==u.Side&&u.Health==v.Health&&
                u.SelectableByCard==v.SelectableByCard&&u.MaxHealth==v.MaxHealth&&u.Shield==v.Shield&&u.Buffs.Select(x=>(x.Id,x.Stacks)).SequenceEqual(v.Buffs.Select(x=>(x.Id,x.Stacks)))))return false;
        return true;
    }
}

internal sealed partial class TacticalPlanner
{
    internal BattleBrief PreparePages(RouteStep[] route)
    {
        var f=Frame;var s=f.State;
        var b=new BattleBrief{Events=f.Brief.Events};
        foreach(var entry in f.Brief.Pages)b.Pages[entry.Key]=entry.Value;
        b.Pages["player"]=new[]{$"{f.CareerName} · 魔能 {s.Power} · 生命 {f.Actor.Health}/{f.Actor.MaxHealth} · 护盾 {f.Actor.Shield}"}
            .Concat(f.Clock.Select((p,i)=>$"S{i+1} · {f.Label(p.Key)} · 冷却 {p.Value} "+f.Skills.GetValueOrDefault(p.Key)?.Gate)).ToArray();
        b.Pages["units"]=s.Units.Where(x=>x.Active).Select((u,i)=>$"U{i+1} · {BattleBrief.Unit(f,u.InstanceId)} · 生命 {u.Health}/{u.MaxHealth} · 护盾 {u.Shield} "+
            string.Join("、",u.Buffs.Select(v=>f.Label(v.Id)+" × "+v.Stacks))).ToArray();
        b.Pages["relics"]=f.Relics.Select((r,i)=>"R"+(i+1)+" · "+r.Split('\n')[0]).ToArray();
        b.Pages["statuses"]=BattleBrief.Statuses(f).Select((r,i)=>"B"+(i+1)+" · "+r.label).ToArray();
        b.Pages["hand"]=s.Hand.Select((x,i)=>$"H{i+1} · {x.Name} · 门槛 {x.RequiredPower} · 实扣 {x.ChargedPower} · "+
            (x.UnavailableReason!=null?"资格待核实":x.Usable?"可用":"暂不可用")+(f.Enchanted.Contains(x.InstanceId)?" · 有附魔":"")+
            (f.Numbers.TryGetValue(x.InstanceId,out var n)?" · 牌面 "+string.Join("、",n.Where(v=>v!="")):"")).ToArray();
        b.Pages["plan"]=new[]{DescribePath(route)}.Concat(PrivateTrials).ToArray();
        b.Pages["risk"]=Choices.Where(m=>m.Gap!=""||m.Caveat!="").Select(m=>Alias(m)+" · "+m.Gap+" "+m.Caveat)
            .Concat(Blocked.Select(m=>m.ActionTitle+" · "+m.Blocked)).ToArray();
        return b;
    }
    internal string NoChoice=>Frame.UnknownEligibility?"部分手牌的使用条件尚未核实，请在战场确认。":"目前没有符合当前战术风格的行动。";
    internal string Price(TacticalMove m)=>m.Action.Kind==AutoActionKind.UseSkill?
        Frame.Skills.GetValueOrDefault(m.Action.Definition)?.Power?.ToString()??"未知":m.Action.Cost.ToString();
    internal string Alias(TacticalMove move)
    {
        string id=move.Action.Kind switch
        {
            AutoActionKind.EndTurn=>"END",
            AutoActionKind.UseSkill=>"S"+(Frame.Clock.Keys.ToList().IndexOf(move.Action.Definition)+1),
            _=>"H"+Frame.Slot(move.Action.Id)
        };
        return id+(move.Target==null?"":"@U"+(Frame.State.Units.Where(u=>u.Active).ToList().FindIndex(x=>x.InstanceId==move.Target.InstanceId)+1));
    }
    private IEnumerable<TacticalMove> Available(TacticalFrame f)
    {
        if(ReferenceEquals(f,Frame))return Choices;
        if(!f.State.Units.Any(x=>x.Active&&x.Side==VisibleSide.Enemy))return Array.Empty<TacticalMove>();
        var cards=new IsolatedBattle(f.State).Candidates().Select(a=>TacticalEvaluation.Evaluate(f,Card(f,a),Rules));
        var end=Choices.Where(m=>m.Action.Kind==AutoActionKind.EndTurn)
            .Select(m=>TacticalEvaluation.Evaluate(f,new TacticalMove(f,m.Action),Rules));
        return cards.Concat(end).Where(m=>m.Blocked.Length==0).OrderByDescending(m=>m.Score);
    }
    private RouteStep Advance(TacticalFrame f,TacticalMove move)
    {
        if(move.Action.Kind==AutoActionKind.EndTurn)return new RouteStep(move,null);
        if(move.Action.Kind==AutoActionKind.UseSkill)return new RouteStep(move,null,"技能结算后再看");
        if(f.Skippable.Contains(move.Action.Id))return new RouteStep(move,null,"可不选牌直接确认，保留手牌");
        if(move.PreferredCard!="")
        {
            var pick=f.State.Hand.FirstOrDefault(h=>h.InstanceId==move.PreferredCard);
            string verb=move.Has(TacticalEffect.BurnOne)?"焚毁":"弃掉";
            return new RouteStep(move,null,pick==null?"选牌后再看":
                $"建议{verb}第 {f.Slot(pick.InstanceId)} 张【{pick.Name}】（{pick.ChargedPower} 费），选牌后再看");
        }
        var copy=new IsolatedBattle(f.State);
        var action=copy.Candidates().FirstOrDefault(a=>a.CardInstance==move.Action.Id&&
            (move.Target==null||a.TargetInstance==move.Target.InstanceId));
        if(action!=null)
        {
            try
            {
                var result=copy.Step(action,Array.Empty<string>());
                if(result.IsSuccess&&result.Value.FirstGap==null)return new RouteStep(move,result.Value.Snapshot);
            }
            catch(OverflowException){}
        }
        return new RouteStep(move,null,move.Gap==""?"结算后再看":move.Gap);
    }
    internal RouteStep[] FirstLine()
    {
        var first=Choices.FirstOrDefault(m=>!m.NoBenefit);
        if(first==null)return Array.Empty<RouteStep>();
        var route=routes.Where(r=>r.Root==first).OrderByDescending(r=>r.Gain).ThenByDescending(r=>r.Branch.Depth).FirstOrDefault();
        if(route.Branch==null||first.PreferredCard!="")return new[]{Advance(Frame,first)};
        return Path(route.Branch).Select((n,i)=>new RouteStep(i==0?first:steps[n],n.Result.Snapshot)).ToArray();
    }
    internal bool FollowPrefix(string route,out RouteStep[] steps,out TacticalFrame after)
    {
        steps=Array.Empty<RouteStep>();after=Frame;
        if(route.Length==0)return true;
        string[] tokens=route.Split(',');
        if(tokens.Length>6)return false;
        var path=new List<RouteStep>();
        foreach(string token in tokens)
        {
            var move=Available(after).FirstOrDefault(m=>Alias(m)==token.Trim());
            if(move==null)return false;
            var step=Advance(after,move);
            path.Add(step);
            if(step.After==null)
            {
                if(path.Count!=tokens.Length)return false;
                break;
            }
            after=Frame.With(step.After,move.Action.Definition);
        }
        steps=path.ToArray();
        return true;
    }
    internal string DescribePath(RouteStep[] path)=>string.Join(" → ",path.Select(s=>Alias(s.Move)+" "+s.Move.ActionTitle+
        (s.Stop==""?"":"（"+s.Stop+"）")))+(path.LastOrDefault()?.After is {} end?
        " · 全程净变化 "+ShowChanges(IsolatedBattle.Compare(Frame.State,end))+" · 剩余魔能 "+end.Power:"");
    internal string More(string prefix,int page)
    {
        if(!FollowPrefix(prefix,out var path,out var end))return "该顺序中的实牌、费用或目标已不适用。";
        if(path.Length!=0&&path.Last().After==null)return DescribePath(path)+" · 需现场结算。";
        return "当前魔能 "+end.State.Power+(path.Length==0?"":" · 仅续算已覆盖的手牌和结束行动，技能须在实际结算后复核")+"\n"+
            KnowledgeDirectory.Page(Available(end).Select(m=>Alias(m)+" · "+m.ActionTitle+" · 费用 "+Price(m)+" · "+string.Join("、",m.AgentReasons)),page);
    }

    // Work on immutable rule and battle copies only. Bound breadth, time and loops independently.
    internal RouteStep[] Search(CancellationToken stop,TacticalMove? fixedFirst=null)
    {
        var best=fixedFirst==null?FirstLine():new[]{Advance(Frame,fixedFirst)};
        if(best.Length==0||best[0].Move.Action.Kind!=AutoActionKind.PlayCard||best[0].After==null)return best;
        var budget=Stopwatch.StartNew();
        var frontier=new List<(TacticalFrame f,RouteStep[] path,double score)>{(Frame,Array.Empty<RouteStep>(),0)};
        double high=0;int nodes=0;
        for(int depth=0;depth<6&&frontier.Count>0;depth++)
        {
            var expanded=new List<(TacticalFrame f,RouteStep[] path,double score)>();
            foreach(var node in frontier)
            {
                if(stop.IsCancellationRequested||budget.ElapsedMilliseconds>=85)return best;
                // Keep the displayed first action. Give each distinct card a turn before duplicate targets.
                var moves=depth==0?new[]{best[0].Move}:Diverse(Available(node.f));
                foreach(var m in moves)
                {
                    if(stop.IsCancellationRequested||++nodes>256||budget.ElapsedMilliseconds>=85)return best;
                    var step=Advance(node.f,m);
                    if(m.Score<0)continue;
                    if(step.After is not {} next)
                    {
                        if(node.path.Length>0&&m.Priority>=0&&node.score>0&&node.score+1>high)
                        {best=node.path.Append(step).ToArray();high=node.score+1;}
                        continue;
                    }
                    if(RouteStep.Equivalent(node.f.State,next))continue;
                    if(node.path.Any(x=>x.After!=null&&RouteStep.Equivalent(x.After,next)))continue;
                    double value=0;
                    foreach(var u in next.Units)
                    {
                        var old=node.f.State.Units.First(v=>v.InstanceId==u.InstanceId);
                        double gain=2.0*(u.Health-old.Health)+u.Shield-old.Shield;
                        value+=u.Side==VisibleSide.Enemy?-gain:gain;
                    }
                    // Root ranking includes the user's preferences and the immediate lookahead.
                    double score=node.score+(depth==0?m.Score:(m.Priority+Math.Min(12,m.Score)*0.2))+
                        value/(1+depth*0.12);
                    var path=node.path.Append(step).ToArray();
                    if(score>high){best=path;high=score;}
                    if(next.Units.Any(u=>u.Active&&u.Side==VisibleSide.Enemy))
                        expanded.Add((Frame.With(next,m.Action.Definition),path,score));
                }
            }
            frontier=expanded.OrderByDescending(x=>x.score).Take(6).ToList();
        }
        return best;
    }
    private static IEnumerable<TacticalMove> Diverse(IEnumerable<TacticalMove> moves)
    {
        var groups=moves.Where(m=>m.Action.Kind==AutoActionKind.PlayCard)
            .GroupBy(m=>m.Action.Id).Select(g=>g.ToArray()).ToArray();
        int left=16;
        for(int i=0;left>0&&groups.Any(g=>g.Length>i);i++)
            foreach(var g in groups)
                if(i<g.Length){yield return g[i];if(--left==0)yield break;}
    }
}
