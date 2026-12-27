using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Aura.Core.Api.Combat;
using Aura.Core.Api.Combat.Cards;
using Aura.Foundation.Storage;
using Newtonsoft.Json;
using Aura.Core.Api.Simulation;
using Aura.Core.Combat.Cards;
using Aura.Core.Presentation;
using Aura.Core.Simulation;
using Witch.Core;

namespace Aura.Core.Combat.Tactics;

internal sealed class DeckCandidate
{
    internal readonly int Index,Price,Threshold;
    internal readonly string Id,Name,Definition,Tags;
    internal readonly CardRule Rule;
    internal readonly SimulationTarget Target;
    internal readonly bool Certain;
    internal DeckCandidate(int index,string id,string name,string definition,int price,SimulationTarget target,CardRule rule,bool certain,int? threshold=null,string tags="")
    {Index=index;Id=id;Name=name;Definition=definition;Price=price;Threshold=threshold??price;Tags=tags;Target=target;Rule=rule;Certain=certain;}
    internal static DeckCandidate Capture(NativeDeckOffer offer,int i,CardCostQuote? quote,string[]? effective)
    {
        var c=offer.Cards[i];var data=c.data;
        var target=c.Vars.GetValueOrDefault("BaseScript","")=="AttackCardItem"?SimulationTarget.Selected:SimulationTarget.Self;
        bool known=int.TryParse(data.GetValueOrDefault("Expend",""),out var price)&&price>=0;
        double factor=FightPlayer.Instance.Status.dynamicVariables.TryGetValue("CardCost",out var scale)?scale:1;
        int Extra(string key)=>int.TryParse(c.Vars.GetValueOrDefault(key,""),out var value)?value:0;
        var baseline=new CardRecord{Baseline=(int)(price*factor),Extra=Extra("OnceExCost")+Extra("ExCost")+Extra("TotalExCost")};
        int cost=quote?.Debit??baseline.NativeDebit;
        string tags=effective==null?c.Vars.GetValueOrDefault("Tag",data.GetValueOrDefault("Tag","")):string.Join(",",effective);
        var script=data.GetValueOrDefault("UseScript","");
        var rule=CardRule.Read(script,target,tags.Contains("Recycle"),1,null);
        bool clear=known&&offer.Ids[i]!=""&&quote!=null&&quote.InstanceId==offer.Ids[i]&&quote.Conflicts.Count==0&&
            rule.Gap==null&&rule.Effects.Length>0&&Extra("ExUseCount")==0&&
            string.IsNullOrWhiteSpace(data.GetValueOrDefault("DropScript",""))&&
            c.Vars.GetValueOrDefault("NeedRemove","")!="True"&&
            string.IsNullOrWhiteSpace(data.GetValueOrDefault("DrawScript",""))&&c.Vars.GetValueOrDefault("Usable","")!="0"&&
            !new[]{"Instant","Annihilation","Burnout","Combo","Fragmented","Ouroboros","Unusable"}.Any(tags.Contains)&&
            !string.IsNullOrEmpty(c.InstanceID)&&RoleTable.Instance.enchasedDict?.ContainsKey(c.InstanceID)!=true;
        return new DeckCandidate(i,offer.Ids[i]==""?"pending/"+i:offer.Ids[i],data.Localize("Name"),data["Id"],
            known?cost:-1,target,rule,clear,quote?.Threshold??baseline.NativeThreshold,tags);
    }
}

internal sealed class DeckPick
{
    internal readonly DeckCandidate Card;
    internal readonly int Score;
    internal readonly string Reason;
    internal readonly bool Verified;
    internal DeckPick(DeckCandidate card,int score,string reason,bool verified)
    {Card=card;Score=score;Reason=reason;Verified=verified;}
    // An estimate of a possible new hand, never a write or a claim that a draw trigger resolved.
    internal static DeckPick[] Rank(TacticalPlanner source,DeckCandidate[] cards,int[] selected,CancellationToken stop)
    {
        var frame=source.Frame;var state=frame.State;
        if(state.Boundary is not BattleRules rules||selected.Any(i=>(uint)i>=cards.Length))return Array.Empty<DeckPick>();
        var results=new List<DeckPick>();
        foreach(var c in cards.Where(c=>!selected.Contains(c.Index)))
        {
            if(stop.IsCancellationRequested)return Array.Empty<DeckPick>();
            var pool=selected.Select(i=>cards[i]).Append(c).ToArray();
            var nextRules=rules.Cards.ToDictionary(pair=>pair.Key,pair=>pair.Value);
            var hand=state.Hand.ToList();
            foreach(var pick in pool)
            {
                int price=Math.Max(0,pick.Price);
                nextRules[pick.Id]=pick.Rule;
                hand.Add(new VisibleHandCard(pick.Id,pick.Definition,pick.Name,pick.Threshold,price,pick.Price>=0&&Math.Max(price,pick.Threshold)<=state.Power,pick.Target,
                    legalTargets:pick.Target==SimulationTarget.Selected?state.Units.Where(u=>u.Active&&u.SelectableByCard==true&&u.Side==VisibleSide.Enemy).Select(u=>u.InstanceId):null)
                    {RecheckEnergy=pick.Price>=0});
            }
            var boundary=new BattleRules(rules.Issuer,rules.Strength,rules.Perceive,rules.FriendlyShieldFactor,nextRules,rules.Units,rules.WorkUseCount,rules.Work,rules.SeatPowerCap);
            var possible=new BattleSnapshot(state.Battle,state.Player,state.Revision,state.ActorUnitId,true,state.Power,
                Math.Max(0,state.DrawCount-pool.Length),state.DiscardCount,hand,state.Units,boundary);
            var p=new TacticalPlanner(frame.With(possible,frame.Previous),source.Rules);
            p.Plan(hand.Where(x=>x.Usable).Select(x=>new AutoCandidate(x.InstanceId,AutoActionKind.PlayCard,x.DefinitionId,x.ChargedPower)),2);
            var move=p.Choices.FirstOrDefault(x=>x.Action.Id==c.Id&&!x.NoBenefit);
            if(move==null&&p.Blocked.Any(x=>x.Action.Id==c.Id))continue;
            bool verified=move?.Observed!=null&&move.Gap==""&&pool.All(x=>x.Certain);
            int value=move==null?-1000-Math.Max(0,c.Price):move.Score+(verified?5:0);
            string reason=move==null?"入手后再核对使用条件":move.Reasons.FirstOrDefault()??
                (move.Has(TacticalEffect.Shield)?"补充护盾":move.Has(TacticalEffect.Attack)?"补充攻击":"可衔接当前手牌");
            results.Add(new DeckPick(c,value,TacticalService.Short(reason,22),verified));
        }
        return results.OrderByDescending(x=>x.Score).ThenBy(x=>x.Card.Index).ToArray();
    }
}

internal sealed partial class TacticalService
{
    internal Func<Aura.Core.Api.Hosting.ScopeRef,bool>? EnsurePickers;
    private void AttachPickers(Encounter e)
    {
        if(e.Observing||e.ObserverFailed||options?.Advisor!=true||EnsurePickers==null)return;
        try{e.Observing=EnsurePickers(e.Battle);}
        catch(Exception ex)
        {
            e.ObserverFailed=true;
            e.Trace?.Record("observer-error",e.PlanVersion,new{error=ex.GetType().Name});
        }
    }
    private sealed partial class Encounter
    {
        internal bool Observing,ObserverFailed;
        internal string Diagnostics=>ObserverFailed?"本场选牌提示未能加载，请手动确认选牌。":Trace?.Status??TraceFailure;
        internal NativeDeckOffer? Deck;
        internal DeckHints? DeckLayer;
        internal CancellationTokenSource? Ranking;
        internal Task<DeckPick[]>? Ranks;
        internal DeckPick[] Picks=Array.Empty<DeckPick>();
        internal string? DeckKey,DeckSelection;
        internal long CheckPicks;
        internal void EndDeck()
        {
            Ranking?.Cancel();Ranking?.Dispose();Ranking=null;Ranks=null;DeckKey=null;Deck=null;
            Picks=Array.Empty<DeckPick>();DeckLayer?.Dispose();DeckLayer=null;
        }
    }
    internal void ObserveDeck(NativeDeckOffer offer)
    {
        if(Watching(offer.Battle) is not {} e||e.Muted||offer.Actor!=profile)return;
        if(e.Piloting)
        {
            if(e.Order is {} order&&order.ExpectedCards==offer.Count&&!order.DeckOpened&&order.Step.Move.Action.Definition==offer.Source&&ReferenceEquals(offer.Executor,order.Executor))
                order.DeckOpened=true;
            else e.StopPilot("选牌来源已变化，请手动选择。");
        }
        e.EndDeck();e.Deck=offer;e.ClearMarks();nextTick=0;
        e.Trace?.Record("selection",e.PlanVersion,new{offer.Count,available=offer.Cards.Length},new{offer.Source});
    }
    internal Func<string[],(CardCostQuote? price,string[] tags)[]?>? SelectionFacts;
    private DeckCandidate[] CapturePicks(NativeDeckOffer offer)
    {
        var facts=SelectionFacts?.Invoke(offer.Ids);
        return Enumerable.Range(0,offer.Cards.Length).Select(i=>DeckCandidate.Capture(offer,i,facts?[i].price,facts?[i].tags)).ToArray();
    }
    private static string DeckStamp(Encounter e,NativeDeckOffer offer,DeckCandidate[] cards)=>
        e.LastState+"/"+AtomicFileStore.Key(JsonConvert.SerializeObject(new{
            selection=offer.Selected.Select(c=>Array.FindIndex(offer.Cards,v=>ReferenceEquals(c,v))),
            live=cards.Select(c=>new{c.Id,c.Definition,c.Price,c.Threshold,c.Certain,c.Rule.Script,c.Target,
                c.Tags})}));
    private void RefreshDeck(Encounter e)
    {
        var offer=e.Deck!;
        try
        {
            if(!offer.Live()||e.Muted||!e.Battle.Equals(offer.Battle)||options?.Advisor!=true)
            {
                var indices=offer.Selected.Select(c=>Array.FindIndex(offer.Cards,d=>ReferenceEquals(c,d))).ToArray();
                e.Trace?.Record("selection-closed",e.PlanVersion,new{selected=indices.Length,expected=offer.Count},new{indices});
                if(e.Order is {DeckOpened:true} order&&
                    (order.Retrieval.Count!=offer.Count||offer.Selected.Count!=offer.Count||
                    !order.Retrieval.Zip(offer.Selected,(a,b)=>ReferenceEquals(a,b)).All(x=>x)))
                    e.StopPilot("检索未完成，请手动确认。");
                e.EndDeck();nextTick=0;return;
            }
            if(e.AdvicePlan is not {} p)return;
            int[] selected=offer.Selected.Select(c=>Array.FindIndex(offer.Cards,d=>ReferenceEquals(d,c))).ToArray();
            var selection=e.LastState+"/"+string.Join(",",selected);
            if(e.DeckKey==null||e.DeckSelection!=selection||NowMs()>=e.CheckPicks)
            {
                e.CheckPicks=NowMs()+300;
                var candidates=CapturePicks(offer);
                string key=DeckStamp(e,offer,candidates);
                if(e.DeckKey!=key)
                {
                    e.EndDeck();e.Deck=offer;e.DeckKey=key;
                    e.Trace?.Record("selection-changed",e.PlanVersion,new{count=selected.Length},new{selected});
                    e.DeckSelection=selection;
                    var token=(e.Ranking=new CancellationTokenSource()).Token;
                    e.Ranks=Task.Run(()=>DeckPick.Rank(p,candidates,selected,token));
                }
            }
            if(e.Ranks is not {IsCompleted:true} task)return;
            e.Ranks=null;
            e.Picks=task.GetAwaiter().GetResult();
            e.Trace?.Record("rank",e.PlanVersion,new{remaining=offer.Count-selected.Length,count=e.Picks.Length},
                e.Picks.Select(x=>new{x.Card.Index,x.Card.Name,x.Score,x.Reason,x.Verified}).ToArray());
            if(options.Highlights!=GuidanceDisplay.Hidden&&e.Picks.Length>0)
                e.DeckLayer=new DeckHints(offer,e.Picks,options.Highlights==GuidanceDisplay.Next);
        }
        catch(Exception ex)
        {
            e.StopPilot("选牌尚未核实，请手动选择。");
            e.Trace?.Record("selection-failed",e.PlanVersion,new{error=ex.GetType().Name});e.EndDeck();
        }
    }
}
