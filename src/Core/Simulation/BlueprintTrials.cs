using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Simulation;
using Aura.Core.Api.Workshop;
using Aura.Core.Workshop;
using Aura.Core.Workshop.Graph;

namespace Aura.Core.Simulation;

internal sealed class TrialSource
{
    internal readonly string Provider;
    internal readonly Dictionary<string,WorkDraft> Cards=new(StringComparer.Ordinal);
    internal int Serial;
    internal TrialSource(string provider)=>Provider=provider;
    internal TrialSource(TrialSource source)
    {
        Provider=source.Provider;Serial=source.Serial;
        foreach(var pair in source.Cards)Cards.Add(pair.Key,pair.Value);
    }
    internal static WorkDraft Freeze(WorkDraft card)=>new(card.Kind,card.LocalId,card.Resource,card.Revision,
        WorkFormat.ReadContent(WorkFormat.WriteContent(card.Content),card.Kind),card.HasImportOriginal);
}

internal sealed partial class BlueprintPreview
{
    // A replay gets a fresh execution frame and piles. The only resumable input is the checked choice prefix.
    internal sealed class Recording
    {
        internal readonly TrialPosition Start;
        internal readonly TrialSource Source;
        internal readonly List<TrialStep> Steps=new();
        internal readonly List<TrialChoice> Taken=new();
        internal readonly List<VisibleHandCard> Deck, Discard;
        internal readonly IReadOnlyList<TrialChoice> Answers;
        internal readonly Random? Dice;
        internal readonly string? Hand;
        internal TrialChoice? Pending;
        internal Action? OnSelection;
        internal Dictionary<string,double> Values=new();
        internal Recording(TrialPosition start,IReadOnlyList<TrialChoice> answers,bool auto,string? hand)
        {Start=start;Source=new((TrialSource)start.Source);Deck=new(start.Deck);Discard=new(start.Discard);Answers=answers;Dice=auto?new Random():null;Hand=hand;}
    }
    private Recording? recording;
    private int iteration;
    internal static TrialReport Trial(TrialPosition start,WorkDraft card,WorkCompilation program,WorkTrigger trigger,string? target,
        IReadOnlyList<TrialChoice> answers,bool automatic,string? hand)
    {
        var track=new Recording(start,answers,automatic,hand);
        var rules=(BattleRules)start.Snapshot.Boundary;
        if(trigger==WorkTrigger.Use&&rules.WorkUseCount.HasValue&&rules.Work?.BaseWorkPrices!=true)
            return new TrialReport{Position=start,Outcome=TrialOutcome.Partial,Reason="当前职业或改费规则无法确认本牌的实际费用。"};
        var result=Run(card,program,start.Snapshot,trigger,target,Array.Empty<string>(),track);
        if(!result.IsSuccess)return new TrialReport{Position=start,Outcome=TrialOutcome.Blocked,Reason=result.Error.Message,
            Node=card.Content.Blueprint!.Nodes.FirstOrDefault(n=>n.TypeId=="entry."+trigger)?.Id??""};
        var step=result.Value;
        return new TrialReport
        {
            Position=new TrialPosition(step.Snapshot,start.MaxPower,track.Source,start.Practice,track.Deck.ToArray(),track.Discard.ToArray()),
            Outcome=track.Pending!=null?TrialOutcome.Waiting:step.FirstGap!=null?TrialOutcome.Partial:TrialOutcome.Complete,
            Reason=step.FirstGap?.Reason??"", Node=step.FirstGap?.Operation??"", Changes=step.Changes,
            Pending=track.Pending,Choices=track.Taken.AsReadOnly(),Steps=track.Steps.AsReadOnly()
        };
    }

    private void Record(string id,BattleSnapshot prior,string detail,string output="next",string target="")
    {
        if(recording is not {} r)return;
        r.Steps.Add(new TrialStep{Node=id,Output=output,Target=target,Iteration=iteration,After=state,
            Changes=ReferenceEquals(prior,state)?Array.Empty<SimulationDelta>():IsolatedBattle.Compare(prior,state),
            Detail=detail,Values=new ReadOnlyDictionary<string,double>(r.Values)});
        r.Values=new();
    }
    private string[] Ask(string id,TrialChoiceKind kind,string[] options,int count)
    {
        var r=recording!;
        int index=r.Taken.Count;
        var prompt=new TrialChoice(id,kind,options,count,Array.Empty<string>());
        var answer=index<r.Answers.Count?r.Answers[index]:null;
        if(answer!=null && answer.Node==id && answer.Kind==kind && answer.Count==count && answer.Candidates.SequenceEqual(options)
            && answer.Selected.Count==count&&answer.Selected.Distinct().Count()==count&&answer.Selected.All(options.Contains))
        {
            r.Taken.Add(answer);
            return answer.Selected.ToArray();
        }
        if(answer==null&&kind==TrialChoiceKind.Random&&r.Dice!=null)
        {
            var chosen=prompt.Choose(options[r.Dice.Next(options.Length)]);
            r.Taken.Add(chosen);
            return chosen.Selected.ToArray();
        }
        r.Pending=prompt;
        throw new Missing(id,answer!=null?"候选或所需数量有变化，请重新选择。":
            kind==TrialChoiceKind.Random?"请选择本次随机目标。":"请从当前牌区选择 "+count+" 张牌。");
    }

    private string MoveCards(CardRuleBlock block,int amount)
    {
        var r=recording!;
        var kind=block.Effect switch
        {
            CardEffectKind.Discard=>TrialChoiceKind.Discard,CardEffectKind.Burn=>TrialChoiceKind.Burn,
            CardEffectKind.SelectFromDiscard=>TrialChoiceKind.FromDiscard,_=>TrialChoiceKind.FromDeck
        };
        bool draw=block.Effect==CardEffectKind.Draw;
        var hand=state.Hand.ToList();
        var from=kind==TrialChoiceKind.FromDeck?r.Deck:kind==TrialChoiceKind.FromDiscard?r.Discard:hand;
        if(!r.Start.Practice)throw new Missing(block.Id,draw?"快照中看不到接下来的牌和抽到效果。":"需要原生牌区和移牌回执，真实战斗不会受试算影响。");
        if(draw&&amount>from.Count&&r.Discard.Count!=0)
            throw new Missing(block.Id,"抽牌前需要重洗，无法确定顺序。");
        if(draw&&hand.Count>=10)return "手牌已满，未继续抽牌";
        if(draw)amount=Math.Min(amount,10-hand.Count);
        bool reshuffle=draw&&amount>from.Count;
        int count=Math.Min(from.Count,amount);
        if(count==0&&reshuffle)throw new Missing(block.Id,"抽牌堆不足，无法确定重洗顺序。");
        if(count==0)return "没有可选卡牌";
        string[] ids=draw?from.Take(count).Select(c=>c.InstanceId).ToArray():Ask(block.Id,kind,from.Select(c=>c.InstanceId).ToArray(),count);
        if(r.OnSelection is {} commit){r.OnSelection=null;commit();}
        var selectedCards=ids.Select(id=>from.First(c=>c.InstanceId==id)).ToArray();
        var catalog=r.Source.Cards;
        foreach(var picked in selectedCards)
        {
            if(!catalog.TryGetValue(picked.DefinitionId,out var saved))
                throw new Missing(block.Id,"此牌包含未冻结的入口，请改用已保存的练习卡。");
            if(kind==TrialChoiceKind.Burn)continue;
            bool leaving=kind==TrialChoiceKind.Discard;
            if(!leaving&&hand.Count>=10)
            {
                from.Remove(picked);r.Deck.Insert(0,picked);
                state=Copy(hand:hand,draw:r.Deck.Count,discard:r.Discard.Count);
                continue;
            }
            var action=leaving?WorkTrigger.Discard:WorkTrigger.Draw;
            if(saved.Content.Blueprint==null||saved.Content.Blueprint.Nodes.Any(n=>n.TypeId=="entry."+action&&
                saved.Content.Blueprint.Edges.Any(e=>e.From==n.Id)))
                throw new Missing(block.Id,"「"+picked.Name+"」有额外的"+(action==WorkTrigger.Draw?"抽到":"丢弃")+"效果，需要原生续步。");
            from.Remove(picked);
            if(leaving)r.Discard.Add(picked);
            else if(!leaving)hand.Add(picked);
            state=Copy(hand:hand,draw:r.Deck.Count,discard:r.Discard.Count);
        }
        if(kind==TrialChoiceKind.Burn)
        {
            hand.RemoveAll(c=>ids.Contains(c.InstanceId));
            state=Copy(hand:hand);
        }
        if(reshuffle)throw new Missing(block.Id,"已抽取已知的 "+count+" 张牌，无法确认原生重洗后的顺序。");
        return "已移区 "+count+" 张 · "+string.Join("、",selectedCards.Take(3).Select(c=>c.Name));
    }
}
