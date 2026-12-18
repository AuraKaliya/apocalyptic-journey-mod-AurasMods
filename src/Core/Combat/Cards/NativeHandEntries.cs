#nullable enable
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;
using Witch.Core;
using Aura.Core.Registration;
using Witch.UI.Window;

namespace Aura.Core.Combat.Cards
{
    internal sealed partial class CombatCardService
    {
        internal sealed class NativeInput
        {
            internal Battle Battle=null!;
            internal HandEntryRequest Request=null!;
            internal OverflowPolicy Policy=null!;
            internal OperationId Operation;
            internal int Vacancies,FullDraws;
        }
        internal void RememberArrival(string physical,RuleLink? cause)
        {
            var scope=Current;
            if(scope.HasValue && battles.TryGetValue(scope.Value,out var battle))
            {
                if(cause!=null)battle.ArrivalCauses[physical]=cause;
                else battle.ArrivalCauses.Remove(physical);
            }
        }
        internal NativeInput? PlanNative(HandEntryRequest req)
        {
            var scope=Current;if(!scope.HasValue || Source is NativeCombatCards actual && !actual.IsLocalBattle(Player))return null;
            var match=Context(host,scope.Value,Player);if(!match.IsSuccess)return null;
            var b=match.Value;var board=Read(b);var op=new OperationId(Guid.NewGuid().ToString("N"));
            var p=Effective(b,board,op,req,new OverflowPolicy());if(!p.IsSuccess){Diag.For(Log, "combat.native-overflow-rejected")?.Write(("reason", p.Error.Message));return null;}
            if(NeedsIssuer(p.Value))return null; // No module owns the native request. Keep native overflow.
            return new NativeInput{Battle=b,Operation=op,Request=req,Policy=p.Value,Vacancies=board.Vacancies};
        }
        internal void CompleteOverflow(NativeInput input,int count,string? supplied)
        {
            var rows=new List<HandEntryLine>();
            for(int i=0;i<count;i++)rows.Add(ExecuteLine(input.Battle,Read(input.Battle),input.Operation,i,One(input.Request),input.Policy,supplied,observedFull:input.Request.Kind==HandEntryKind.Draw));
            input.Battle.Entries[input.Operation]=new HandEntryReceipt(input.Operation,rows);
            Diag.For(Log, "combat.native-overflow")?.Write(
                ("scope", input.Battle.Scope.InstanceId), ("operation", input.Operation), ("policy", input.Policy.Kind),
                ("rows", string.Join(",",rows.Select(r=>r.Outcome+"/"+r.Destination))));
        }
    }
    internal sealed partial class NativeCombatCards
    {
        private readonly Stack<CombatCardService.NativeInput?> numerics=new Stack<CombatCardService.NativeInput?>();
        private readonly Stack<(CombatCardService.NativeInput? input,DataConfig data,CardZone source,int position,bool fresh)> specifics=
            new Stack<(CombatCardService.NativeInput?,DataConfig,CardZone,int,bool)>();
        private readonly Dictionary<DataConfig,(CardZone zone,int position)> recentTakes=new Dictionary<DataConfig,(CardZone,int)>();
        private ObservableCollection<DataConfig>? observedDraw,observedDiscard;
        private void ObservePiles()
        {
            var deck=FightCardManager.Instance;
            if(!ReferenceEquals(observedDraw,deck.cardList))
            {if(observedDraw!=null)observedDraw.CollectionChanged-=Moved;observedDraw=deck.cardList;InitializeSlots(drawSlots,observedDraw);if(observedDraw!=null)observedDraw.CollectionChanged+=Moved;}
            if(!ReferenceEquals(observedDiscard,deck.usedCardList))
            {if(observedDiscard!=null)observedDiscard.CollectionChanged-=Moved;observedDiscard=deck.usedCardList;InitializeSlots(discardSlots,observedDiscard);if(observedDiscard!=null)observedDiscard.CollectionChanged+=Moved;}
        }
        private void StopObserving()
        {
            if(observedDraw!=null)observedDraw.CollectionChanged-=Moved;
            if(observedDiscard!=null)observedDiscard.CollectionChanged-=Moved;
            observedDraw=null;observedDiscard=null;recentTakes.Clear();
            drawSlots.Clear();discardSlots.Clear();roster.Clear();transit.Clear();queuedIds.Clear();leaving.Clear();removedInstances.Clear();
        }
        private void Moved(object sender,NotifyCollectionChangedEventArgs args)
        {
            if(sender is ObservableCollection<DataConfig> pile)TrackChange(ReferenceEquals(sender,observedDraw)?drawSlots:discardSlots,args,pile);
            if(managed!=0 || args.Action!=NotifyCollectionChangedAction.Remove || args.OldItems==null)return;
            // ScriptExecutor.GetCardFromDeck removes before invoking the hooked UI method.
            // The collection event preserves the exact old index before the native operation loses it.
            var stack=new System.Diagnostics.StackTrace().GetFrames();
            if(stack==null || !stack.Any(f=>f.GetMethod()?.DeclaringType==typeof(ScriptExecutor) && f.GetMethod()!.Name=="GetCardFromDeck"))return;
            foreach(var obj in args.OldItems)if(obj is DataConfig data)recentTakes[data]=(ReferenceEquals(sender,observedDraw)?CardZone.DrawPile:CardZone.Discard,args.OldStartingIndex);
        }
        private RuleLink? EntryCause=>RuleLink.Current??Active()?.Play?.Cause;
        private static void BeforeNativeEntry(ModHookContext c)=>Call(h=>
        {
            if(h.managed!=0 || c.Arguments.Length==0)return;
            if(c.Arguments[0] is int count)
            {h.numerics.Push(count>0?h.world.PlanNative(new HandEntryRequest(HandEntryKind.Draw,count:count)):null);return;}
            if(!(c.Arguments[0] is DataConfig d))return;
            h.recentTakes.TryGetValue(d,out var last);bool has=h.recentTakes.Remove(d);
            string incoming=h.Incoming(d);
            bool isDelivery=h.transit.TryGetValue(d,out var departed) && departed.Contains(incoming);
            if(isDelivery && (Control(d)!=null || UI!.createCardQueue.Contains(d)))
            {
                if(h.world.Current.HasValue && h.Read(h.world.Player).Vacancies>0)
                {
                    var copy=h.DistinctBinding(incoming,d);h.queuedIds[copy]=incoming;h.Receive(incoming,d);
                    h.Controlled(()=>UI!.CreateCardItem(copy));
                    if(UI!.createCardQueue.Contains(copy))h.world.RememberArrival(incoming,h.EntryCause);
                    h.specifics.Push((null,d,CardZone.Generated,0,false));return;
                }
            }
            if(isDelivery){h.queuedIds[d]=incoming;h.Receive(incoming,d);}
            if(h.numerics.Count!=0 || Control(d)!=null || UI!.createCardQueue.Contains(d))
            {h.specifics.Push((null,d,CardZone.Generated,0,!UI!.createCardQueue.Contains(d)));return;}
            var origin=has?last.zone:CardZone.Generated;
            var req=has?new HandEntryRequest(HandEntryKind.Take,incoming,source:origin):
                new HandEntryRequest(HandEntryKind.Generate,nativeId:Definition(d),source:CardZone.Generated);
            h.specifics.Push((h.world.PlanNative(req),d,origin,last.position,true));
        });
        // The count overload emits narration 21 only on its full-slot branch. Ignore other
        // speakers, nested script notifications and the private Play(bool,...) overload.
        private static void ObserveFullDraw(ModHookContext c)=>Call(h=>
        {
            if(h.managed!=0 || h.numerics.Count==0 || h.numerics.Peek() is not {} plan ||
                plan.Policy.Kind==OverflowKind.Native || c.Arguments.Length!=1 ||
                c.Arguments[0] is not int[] ids || ids.Length!=1 || ids[0]!=21)return;
            var caller=new System.Diagnostics.StackTrace().GetFrames()?.Select(f=>f.GetMethod())
                .SkipWhile(m=>m?.DeclaringType!=typeof(NarrationManager)||m.Name!="Play").Skip(1).FirstOrDefault();
            if(caller?.DeclaringType==typeof(FightUI) && caller.Name.EndsWith("CreateCardItem",StringComparison.Ordinal) &&
                caller.GetParameters().Length==1 && caller.GetParameters()[0].ParameterType==typeof(int))plan.FullDraws++;
            else Diag.For(h.world.Log,"combat.unattributed-full-draw")?.Write(("operation",plan.Operation));
        });
        private static void AfterNativeEntry(ModHookContext c)=>Call(h=>
        {
            if(h.managed!=0 || c.Arguments.Length==0)return;
            if(c.Arguments[0] is int count)
            {
                if(h.numerics.Count==0)return;var plan=h.numerics.Pop();
                if(plan==null || plan.Policy.Kind==OverflowKind.Native)return;
                if(plan.FullDraws>0 && plan.FullDraws<=count && h.world.Current.Equals(plan.Battle.Scope) && h.IsLocalBattle(h.world.Player))
                    h.world.CompleteOverflow(plan,plan.FullDraws,null);
                return;
            }
            if(h.specifics.Count==0 || !(c.Arguments[0] is DataConfig))return;
            var call=h.specifics.Pop();var p=call.input;
            // Full-hand generation bypasses CardItem.Init. Register only the native base set
            // for cards actually sent to the draw pile, leaving queued InitScript untouched.
            if(call.fresh&&call.source==CardZone.Generated&&FightCardManager.Instance is {} manager&&
                !manager.CardTags.ContainsKey(call.data)&&manager.cardList.Contains(call.data)&&call.data.Vars.ContainsKey("Tag"))
                manager.CardTagCheck(call.data);
            if(p==null || p.Vacancies>0)
            {
                if(call.fresh && UI?.createCardQueue.Contains(call.data)==true)h.world.RememberArrival(h.Incoming(call.data),h.EntryCause);
                return;
            }
            var deck=FightCardManager.Instance;var ui=UI!;
            bool wasQueued=ui.createCardQueue.Contains(call.data);
            if(p.Policy.Kind==OverflowKind.Native&&!wasQueued)
            {
                if(call.fresh&&deck.cardList.Contains(call.data))h.world.ReceivedInPile(h.Identity(call.data),Definition(call.data));
                return;
            }
            if(wasQueued)
            {
                // DrawScript can enter here while its last reserved slot is between dequeue and hand registration.
                var kept=ui.createCardQueue.Where(d=>!ReferenceEquals(d,call.data)).ToArray();ui.createCardQueue.Clear();
                foreach(var data in kept)ui.createCardQueue.Enqueue(data);
            }
            else if(!deck.cardList.Remove(call.data))return;
            string id=h.Identity(call.data);
            if(p.Policy.Kind==OverflowKind.Native)
            {
                deck.cardList.Add(call.data);
                if(call.source==CardZone.Generated&&call.data.Vars.ContainsKey("Tag"))deck.CardTagCheck(call.data);
                h.world.ReceivedInPile(id,Definition(call.data));return;
            }
            if(call.source!=CardZone.Generated)
            {
                var old=call.source==CardZone.Discard?deck.usedCardList:deck.cardList;
                old.Insert(Math.Max(0,Math.Min(call.position,old.Count)),call.data);
            }
            h.world.CompleteOverflow(p,1,id);
        });
    }
}
