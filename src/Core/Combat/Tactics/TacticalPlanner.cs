using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Simulation;
using Aura.Core.Simulation;

namespace Aura.Core.Combat.Tactics;

internal sealed partial class TacticalPlanner
{
    internal readonly TacticalFrame Frame;
    internal readonly TacticalRule[] Rules;
    internal readonly List<TacticalMove> Choices=new();
    internal readonly List<TacticalMove> Blocked=new();
    internal readonly List<string> Forecasts=new();
    private readonly List<(TacticalMove Root,BattleBranches.Branch Branch,int Gain)> routes=new();
    private readonly Dictionary<BattleBranches.Branch,TacticalMove> steps=new();
    internal readonly List<string> PrivateTrials=new();

    internal TacticalPlanner(TacticalFrame frame,TacticalRule[] rules)
    {Frame=frame;Rules=rules;}

    internal static TacticalEffect Meaning(SimEffect part)=>part.Kind switch
    {
        SimEffectKind.Shield=>TacticalEffect.Shield,SimEffectKind.Heal=>TacticalEffect.Heal,
        SimEffectKind.Damage or SimEffectKind.TrueDamage or SimEffectKind.Dot
            when part.Group!=SimGroup.One||part.Target!=SimulationTarget.Self=>TacticalEffect.Attack,
        _=>TacticalEffect.None
    };

    internal static TacticalKnowledge? Literal(VisibleHandCard card,CardRule rule)
    {
        if(rule.Gap!=null||rule.Effects.Length==0)return null;
        var flags=TacticalEffect.None;
        foreach(var part in rule.Effects)
        {
            flags|=Meaning(part);
            if(part.Group==SimGroup.Enemies&&Meaning(part)==TacticalEffect.Attack)flags|=TacticalEffect.AllEnemies;
        }
        return new TacticalKnowledge(card.DefinitionId,card.Name,"原生基础效果，实际数值受状态影响。",flags);
    }

    internal static AutoTargetUse SelectedPurpose(IEnumerable<SimEffect> effects,Func<string,CareerBuffPolarity> polarity)
    {
        var result=AutoTargetUse.Ordered;
        foreach(var effect in effects.Where(e=>e.Group==SimGroup.One&&e.Target==SimulationTarget.Selected))
        {
            var purpose=effect.Kind switch
            {
                SimEffectKind.Damage or SimEffectKind.TrueDamage or SimEffectKind.Dot=>AutoTargetUse.Offence,
                SimEffectKind.Shield or SimEffectKind.Heal=>AutoTargetUse.Support,
                SimEffectKind.Stack when polarity(effect.Status)==CareerBuffPolarity.Positive=>AutoTargetUse.Support,
                SimEffectKind.Stack when polarity(effect.Status)==CareerBuffPolarity.Negative=>AutoTargetUse.Offence,
                _=>AutoTargetUse.Ordered
            };
            if(purpose==AutoTargetUse.Ordered||result!=AutoTargetUse.Ordered&&result!=purpose)return AutoTargetUse.Ordered;
            result=purpose;
        }
        return result;
    }

    private static TacticalMove Card(TacticalFrame f,SimulationAction a,AutoCandidate? candidate=null)
    {
        var h=f.State.Hand.First(c=>c.InstanceId==a.CardInstance);
        var target=h.Target==SimulationTarget.Selected?f.State.Units.FirstOrDefault(t=>t.InstanceId==a.TargetInstance):null;
        return new TacticalMove(f,candidate??new AutoCandidate(h.InstanceId,AutoActionKind.PlayCard,h.DefinitionId,h.ChargedPower),target);
    }

    internal void Plan(IEnumerable<AutoCandidate> actions,int depth)
    {
        var map=actions.ToDictionary(a=>a.Id,StringComparer.Ordinal);
        void Add(TacticalMove m)
        {
            TacticalEvaluation.Evaluate(Frame,m,Rules);
            (m.Blocked.Length>0?Blocked:Choices).Add(m);
        }
        var state=Frame.State;
        if(!state.CanPlay)return;
        foreach(var a in new IsolatedBattle(state).Candidates())
            if(map.TryGetValue(a.CardInstance,out var card))Add(Card(Frame,a,card));
        foreach(var other in map.Values.Where(x=>x.Kind!=AutoActionKind.PlayCard))
        {
            if(Frame.SkillTargets.TryGetValue(other.Id,out var allowed))
            {
                foreach(var target in state.Units.Where(x=>x.Active&&allowed.Contains(x.InstanceId)))
                    Add(new TacticalMove(Frame,other,target));
            }
            else Add(new TacticalMove(Frame,other));
        }
        if(depth>0)Preview(depth);
        AssessRisk();
        OrderPreparations();
        var ordered=Choices.OrderByDescending(x=>x.Score).ToArray();
        Choices.Clear();Choices.AddRange(ordered);
    }

    private void Preview(int depth)
    {
        var paths=new Dictionary<BattleBranches.Branch,(TacticalMove root,int total,string sequence)>();
        var gains=new Dictionary<TacticalMove,int>();
        string Previous(BattleBranches.Branch? parent)=>parent==null?Frame.Previous:
            Frame.State.Hand.First(c=>c.InstanceId==parent.Action.CardInstance).DefinitionId;
        bool Allowed(BattleSnapshot snapshot,SimulationAction a,BattleBranches.Branch? parent)
        {
            if(ReferenceEquals(snapshot,Frame.State))return Choices.Any(m=>m.Action.Id==a.CardInstance&&
                (m.Target==null||m.Target.InstanceId==a.TargetInstance));
            var f=Frame.With(snapshot,Previous(parent));
            return TacticalEvaluation.Evaluate(f,Card(f,a),Rules).Blocked.Length==0;
        }
        int randomBudget=depth>=3?3:0;
        foreach(var b in BattleBranches.Explore(Frame.State,depth,depth>2?72:32,Allowed))
        {
            var before=b.Parent?.Result.Snapshot??Frame.State;
            var f=Frame.With(before,Previous(b.Parent));
            var step=TacticalEvaluation.Evaluate(f,Card(f,b.Action),Rules);
            if(step.Blocked.Length!=0||b.Parent!=null&&!paths.ContainsKey(b.Parent))continue;
            var root=b.Parent==null?Choices.First(x=>x.Action.Id==step.Action.Id&&x.Target==step.Target):paths[b.Parent].root;
            if(b.Result.FirstGap!=null)
            {
                if(b.Parent==null)Incomplete(root,b,ref randomBudget);
                continue;
            }
            int amount=0;
            foreach(var unit in b.Result.Snapshot.Units)
            {
                var old=before.Units.First(u=>u.InstanceId==unit.InstanceId);
                int net=(int)Math.Clamp(2L*(unit.Health-(long)old.Health)+unit.Shield-old.Shield,-100,100);
                amount+=unit.Side==VisibleSide.Enemy?-net:net;
            }
            if(step.PotentialKill&&b.Result.Snapshot.Units.Any(u=>u.InstanceId==step.Target?.InstanceId&&u.Health>0&&u.Active))
            {
                step.RemoveKillBonus();
                if(b.Parent==null)root.RemoveKillBonus();
            }
            if(b.Parent==null)
            {
                root.Observed=b.Result.Changes;
                string observed=ShowChanges(b.Result.Changes);
                if(observed.Length>0)root.Preview="试算 "+observed;
            }
            int total=(b.Parent==null?0:paths[b.Parent].total)+amount/b.Depth;
            string sequence=(b.Parent==null?"":paths[b.Parent].sequence+" → ")+step.Name;
            paths[b]=(root,total,sequence);
            steps[b]=step;
            routes.Add((root,b,total));
            if(Forecasts.Count<16)
            {
                var changes=b.Parent==null?b.Result.Changes:IsolatedBattle.Compare(Frame.State,b.Result.Snapshot);
                string impact=ShowChanges(changes);
                string outcome=(impact.Length>0?" · 全程净变化 "+impact:"")+" · 剩余魔能 "+b.Result.Snapshot.Power;
                Forecasts.Add(sequence+outcome);
                var labels=new Stack<string>();
                for(var n=b;n!=null;n=n.Parent)
                {
                    labels.Push(TrialLabel(n.Action));
                }
                PrivateTrials.Add(string.Join(" → ",labels)+outcome);
            }
            if(!gains.TryGetValue(root,out int best)||total>best)
                gains[root]=total;
        }
        foreach(var move in Choices)
            if(move.Action.Kind==AutoActionKind.PlayCard&&move.Observed==null&&move.Gap.Length==0)
            {
                move.Gap="这张牌不在本次试算范围内";
                move.RemoveKillBonus();
            }
        foreach(var row in gains)row.Key.Score+=Math.Clamp(row.Value,-50,50);
    }

    internal AutoCandidate? Follow(IReadOnlyList<AutoCandidate> options,TacticalMove? parent,TacticalSubject purpose)
    {
        if(parent!=null&&purpose==TacticalSubject.Any&&options.Any(x=>x.Kind==AutoActionKind.CardChoice))
        {
            if(parent.Has(TacticalEffect.BurnOne))purpose=TacticalSubject.BurnChoice;
            if(parent.Has(TacticalEffect.DiscardOne))purpose=TacticalSubject.DiscardChoice;
        }
        var valid=options.Select(a=>TacticalEvaluation.Evaluate(Frame,new TacticalMove(Frame,a,
            a.Kind==AutoActionKind.Target?Frame.State.Units.FirstOrDefault(x=>x.InstanceId==a.Id):null,
            a.Kind==AutoActionKind.CardChoice?purpose:TacticalSubject.Any),Rules))
            .Where(m=>m.Blocked.Length==0).OrderByDescending(m=>m.Score);
        if(parent?.Target!=null&&options.Any(a=>a.Kind==AutoActionKind.Target))
            return valid.FirstOrDefault(m=>m.Action.Id==parent.Target.InstanceId)?.Action;
        if(parent?.PreferredCard.Length>0&&valid.FirstOrDefault(m=>m.Action.Id==parent.PreferredCard) is {} intended)return intended.Action;
        return valid.FirstOrDefault()?.Action;
    }
}
