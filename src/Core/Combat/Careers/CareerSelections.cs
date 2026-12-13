using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed partial class Turn : ICardSelectionTurn
    {
        internal EffectWait? Prelude;
        public bool IsChoosing(string channel){CheckRead();return active.PendingSelections.Contains(channel);}
        public void ChooseCards(CardSelectionRequest request,Func<CombatCardView,bool> eligible,Action<ICareerBoardTurn,CardSelectionResult> complete,
            bool requireOriginalTarget=false,Func<IReadOnlyList<CombatCardView>,IEnumerable<string>>? automatic=null)
        {
            Check();
            if(ActorFrame!=null)
            {
                var frame=ActorFrame;
                bool Current()=>frame.Live()&&(!requireOriginalTarget||frame.Target is {CurHp:>0} actorTarget&&
                    FightManager.Instance.statuses.TryGetValue(actorTarget.InstanceId,out var current)&&ReferenceEquals(current,actorTarget));
                if(!Current())return;
                CardSelectionResult? outcome;
                using(ExecutionGuard.Restrict(source))outcome=ChooseSeatCards(frame.Cards,frame.Pick,request,eligible,automatic,Current);
                if(outcome==null||!Current())return;
                complete(this,outcome);
                host.choiceRouter.RecordSelection(source,frame.Battle,frame.Deployment+"/"+frame.Action+"/"+frame.Step+"/"+Guid.NewGuid().ToString("N"),
                    request.Title,outcome.Candidates.Count==0?"Empty":"Automatic",outcome);
                return;
            }
            var battle=Battle;var player=Player;var room=host.network.CurrentMembership.RoomId;var target=executor.Target;var generation=host.network.CurrentMembership.Generation;
            var wait=Prelude;
            var channel=request.Channel;
            if(channel.Length!=0&&!active.PendingSelections.Add(channel))
            {
                if(wait!=null||IndependentEffect)throw new InvalidOperationException("This effect already has a pending selection.");
                return;
            }
            var effect=IndependentEffect?null:host.cards.HoldOriginalEffect(battle,player,executor,Definition);
            bool Live()=>!active.Ended&&(NamedCall==null||!NamedCall.Finished&&NamedCall.Open())&&(effect==null||effect.IsActive)&&(wait==null||wait.Active&&(originalWindow?.Invoke()??true))&&
                host.network.CurrentMembership.Generation==generation&&OriginalBoard(battle,player,room)&&executor.Self.CurHp>0&&
                (!requireOriginalTarget||target!=null&&target.CurHp>0&&FightManager.Instance.statuses.TryGetValue(target.InstanceId,out var live)&&ReferenceEquals(live,target));
            var returnSelection=wait?.Hold();
            bool channelHeld=true,applied=false,opening=true,released=false;
            void ReleaseChannel()
            {
                if(channelHeld&&channel.Length!=0)active.PendingSelections.Remove(channel);
                channelHeld=false;
            }
            void Finish(CardSelectionResult result)
            {
                if(!Live())return;
                ReleaseChannel();
                var previous=executor.Target;executor.Target=target;
                var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Live)
                    {NamedCall=NamedCall,Queue=Queue,OriginalCareer=OriginalCareer,PaidRound=PaidRound,Prelude=wait,
                        frozenTradeAction=frozenTradeAction,frozenTradePhysical=frozenTradePhysical,PreludeQuote=PreludeQuote};
                try
                {
                    if(effect==null)complete(next,result);
                    else effect.Run(()=>complete(next,result));
                    applied=true;
                }
                finally{next.Closed=true;executor.Target=previous;}
            }
            void Release()
            {
                ReleaseChannel();
                if(!applied)ReleaseInterruptedEffect();
                if(released||effect==null&&returnSelection==null)return;
                released=true;
                void Return()
                {
                    try{returnSelection?.Invoke(applied);}
                    finally{effect?.Return(applied?null:"原牌选牌请求已失效或未完成。");}
                }
                if(opening)Return();
                else host.choiceRouter.AfterCardsReleased(Return);
            }
            try
            {
                var opened=host.choiceRouter.RequestCards(source,battle,request,eligible,Finish,Live,Release);
                if(!opened.IsSuccess)throw new InvalidOperationException(opened.Error.Message);
            }
            catch{Release();throw;}
            finally{opening=false;}
        }
    }

    internal static CardSelectionResult? ChooseSeatCards(Func<IReadOnlyList<CombatCardView>> cards,
        Func<IReadOnlyList<CombatCardView>,int,int,IEnumerable<string>>? pick,CardSelectionRequest spec,
        Func<CombatCardView,bool> eligible,Func<IReadOnlyList<CombatCardView>,IEnumerable<string>>? automatic,Func<bool> live)
    {
        var shown=cards().Where(eligible).ToArray();
        var original=shown.Select(c=>(c.InstanceId,c.NativeId)).ToHashSet();
        var chosen=new List<(string Instance,string Definition)>();
        // Keep valid answers, and repeat only the unfilled part of this request.
        // A changing pool never grants permission to replay its issuing card.
        for(int attempt=0;attempt<Math.Min(128L,2L+spec.Maximum)&&live();attempt++)
        {
            var available=shown.Where(c=>!chosen.Contains((c.InstanceId,c.NativeId))).ToArray();
            int min=Math.Clamp(spec.Minimum-chosen.Count,0,available.Length);
            int max=Math.Min(spec.Maximum-chosen.Count,available.Length);
            if(max>0)
            {
                var pool=Array.AsReadOnly(available);
                var byId=available.ToDictionary(c=>c.InstanceId,StringComparer.Ordinal);
                var selected=pick?.Invoke(pool,min,max)??automatic?.Invoke(pool)??Array.Empty<string>();
                foreach(string id in selected.Take(max))
                    if(id!=null&&byId.Remove(id,out var item))chosen.Add((id,item.NativeId));
            }
            if(!live())return null;
            var current=cards().Where(c=>(spec.RefreshPool||original.Contains((c.InstanceId,c.NativeId)))&&eligible(c)).ToArray();
            var lookup=current.ToDictionary(c=>(c.InstanceId,c.NativeId));
            chosen.RemoveAll(c=>!lookup.ContainsKey(c));
            if(chosen.Count>=Math.Min(spec.Minimum,current.Length))
                return new CardSelectionResult(false,chosen.Select(c=>lookup[c]).ToArray(),current,
                    current.Where(c=>original.Contains((c.InstanceId,c.NativeId))).ToArray());
            // A bad provider answer with an unchanged, nonempty pool is not an
            // empty-pool result, and must not quietly pick a different physical card.
            if(current.Length==shown.Length&&shown.All(x=>lookup.ContainsKey((x.InstanceId,x.NativeId))))break;
            shown=current;
        }
        if(!live())return null;
        throw new InvalidOperationException("原自动选择未能完成必要数量的有效选牌。");
    }
}
