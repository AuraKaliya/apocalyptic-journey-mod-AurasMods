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
                var frame=ActorFrame;var all=frame.Cards();
                CombatCardView[] pool,chosen;
                using(ExecutionGuard.Restrict(source))
                {
                    pool=all.Where(eligible).ToArray();
                    var byId=pool.ToDictionary(c=>c.InstanceId,StringComparer.Ordinal);
                    var ids=automatic?.Invoke(Array.AsReadOnly(pool))??pool.Select(c=>c.InstanceId);
                    chosen=ids.Distinct().Where(byId.ContainsKey).Take(request.Maximum).Select(id=>byId[id]).ToArray();
                    if(chosen.Length<Math.Min(request.Minimum,pool.Length))chosen=pool.Take(request.Minimum).ToArray();
                }
                if(frame.Live()&&(!requireOriginalTarget||frame.Target is {CurHp:>0} actorTarget&&
                    FightManager.Instance.statuses.TryGetValue(actorTarget.InstanceId,out var current)&&ReferenceEquals(current,actorTarget)))
                {
                    var outcome=new CardSelectionResult(false,chosen,pool,pool);
                    complete(this,outcome);
                    host.choiceRouter.RecordSelection(source,frame.Battle,frame.Deployment+"/"+frame.Action+"/"+frame.Step+"/"+Guid.NewGuid().ToString("N"),
                        request.Title,"Automatic",outcome);
                }
                return;
            }
            var battle=Battle;var player=Player;var room=host.network.CurrentMembership.RoomId;var target=executor.Target;var generation=host.network.CurrentMembership.Generation;
            var wait=Prelude;
            var channel=request.Channel;
            if(channel.Length!=0&&!active.PendingSelections.Add(channel))
            {
                if(wait!=null)throw new InvalidOperationException("This effect already has a pending selection.");
                return;
            }
            var effect=host.cards.HoldOriginalEffect(battle,player,executor,Definition);
            bool Live()=>!active.Ended&&(effect==null||effect.IsActive)&&(wait==null||wait.Active&&(originalWindow?.Invoke()??true))&&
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
                    {OriginalCareer=OriginalCareer,PaidRound=PaidRound,Prelude=wait,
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
}
