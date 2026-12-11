using System;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Operations;
using Aura.Core.Combat.Cards;
using Aura.Core.Hosting.Modules;
using EntryOutcome=Aura.Core.Api.Combat.Cards.HandOutcome;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    private sealed partial class Turn : ICareerHandEntryTurn
    {
        public bool TryBurnHandCard(string instance,string definition,Func<CombatCardView,bool> eligible,out int rarity)
        {
            Check();
            rarity=0;
            if(eligible==null)throw new ArgumentNullException(nameof(eligible));
            if(ActorFrame!=null||host.cards.Source is not NativeCombatCards native)return false;
            var card=Cards().FirstOrDefault(c=>c.InstanceId==instance&&c.Zone==CardZone.Hand&&c.NativeId==definition);
            if(card==null||card.Tags.Contains("Froze")||native.OriginalPhysicalCard(instance) is not DataConfig data)return false;
            using(ExecutionGuard.Restrict(source)){if(!eligible(card))return false;}
            if(!int.TryParse(Field(data.Vars,"Rarity"),NumberStyles.Integer,CultureInfo.InvariantCulture,out int tier)&&
                !int.TryParse(Field(data.data,"Rarity"),NumberStyles.Integer,CultureInfo.InvariantCulture,out tier))tier=1;
            if(!native.BurnEncounterCard(instance,CardZone.Hand))return false;
            rarity=tier;
            return true;
        }

        public void GenerateToHand(string definition,string? tag,Action<ICareerBoardTurn,HandEntryLine> settled)
        {
            Check();
            if(ActorFrame!=null||!ValidId(definition)||tag!=null&&!ValidId(tag)||settled==null)
                throw new ArgumentException("需要原玩家的卡牌定义、有效的可选实牌标记和回执处理器。");
            var battle=Battle;
            var player=Player;
            var room=host.network.CurrentMembership;
            var fight=FightManager.Instance;
            var wait=Prelude;
            CombatCardService.CardEffectHold? effect=null;
            bool Live()=>!active.Ended&&(effect==null||effect.IsActive)&&host.network.CurrentMembership.Generation==room.Generation&&ReferenceEquals(FightManager.Instance,fight)&&
                fight!=null&&!fight.IsFake&&!Witch.UI.Window.FightUI.IsReset&&OriginalBoard(battle,player,room.RoomId)&&executor.Self.CurHp>0&&
                (wait==null||wait.Active&&(originalWindow?.Invoke()??true));
            if(!Live())return;
            HandEntryLine Failure(EntryOutcome outcome,string reason)=>new(null,definition,CardZone.Generated,CardZone.Generated,outcome,reason);
            var cardApi=host.cards.Bind(source);
            var req=new HandEntryRequest(HandEntryKind.Generate,nativeId:definition);
            var policy=new OverflowPolicy();
            var preview=cardApi.PreviewHandEntry(battle,player,req,policy);
            if(!preview.IsSuccess){if(Live())settled(this,Failure(EntryOutcome.Rejected,preview.Error.Message));return;}
            var operations=host.transactions.Bind(source);
            var begin=operations.BeginOperation(new OperationRequest(battle,Guid.NewGuid().ToString("N"),player,"career.hand.generate"));
            if(!begin.IsSuccess){if(Live())settled(this,Failure(EntryOutcome.Rejected,begin.Error.Message));return;}
            var op=begin.Value.Operation;
            var tx=begin.Value.Transaction;
            if(tx==null){if(Live())settled(this,Failure(EntryOutcome.NeedsReconciliation,"原操作已有回执。"));return;}
            var stage=cardApi.RequestHandEntry(tx,player,preview.Value.Zones.Revision,req,policy);
            if(!stage.IsSuccess)
            {
                operations.Cancel(tx,CancelReason.PrerequisiteLost);
                if(Live())settled(this,Failure(EntryOutcome.Rejected,stage.Error.Message));
                return;
            }
            string origin=OriginalAction;
            if(origin.Length==0)origin=Guid.NewGuid().ToString("N");
            var binding=host.cards.TrackGeneration(battle,op,Live,tag==null?null:physical=>host.StagePhysicalTag(battle,physical,tag,active.Rule.Provider));
            var returned=wait?.Hold();
            effect=host.cards.HoldOriginalEffect(battle,player,executor,Definition);
            void Return(string? reason)
            {
                try{returned?.Invoke(reason==null);}
                finally{effect?.Return(reason);}
            }
            HandEntryLine? failure=null;
            try
            {
                var commit=operations.Commit(tx);
                if(!commit.IsSuccess)failure=Failure(EntryOutcome.NeedsReconciliation,commit.Error.Message);
                else if(commit.Value.Status!=OperationStatus.Committed)
                {
                    bool unwritten=(commit.Value.Status is OperationStatus.Rejected or OperationStatus.Cancelled)&&
                        !commit.Value.Steps.Any(s=>s.Applied);
                    failure=Failure(unwritten?EntryOutcome.Rejected:EntryOutcome.NeedsReconciliation,commit.Value.Reason);
                }
            }
            catch(Exception e){failure=Failure(EntryOutcome.NeedsReconciliation,e.GetBaseException().Message);}
            bool finished=false;
            bool Resume()
            {
                if(finished)return true;
                if(!Live())
                {
                    finished=true;
                    binding.Close();
                    Return("原生成请求的玩家或战斗已结束。");
                    return true;
                }
                var line=binding.Line??failure??Failure(EntryOutcome.NeedsReconciliation,"原操作缺少实牌去向回执。");
                if(line.Outcome is EntryOutcome.Waiting or EntryOutcome.Queued)return false;
                if((line.Outcome is EntryOutcome.Entered or EntryOutcome.Replaced)&&!host.cards.HandEntryReturned(battle,op))return false;
                finished=true;
                binding.Close();
                var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Live)
                    {OriginalCareer=OriginalCareer,PaidRound=PaidRound,Prelude=wait,PreludeQuote=PreludeQuote,
                        frozenTradeAction=origin,frozenTradePhysical=frozenTradePhysical};
                string? reason=line.Outcome==EntryOutcome.NeedsReconciliation?line.Reason:null;
                try
                {
                    if(reason!=null)Diag.For(host.log,"career.hand-grant-uncertain")?.Write(("operation",op.Value),("definition",definition),("reason",reason));
                    if(effect==null)settled(next,line);
                    else effect.Run(()=>settled(next,line));
                }
                catch(Exception e){reason=e.GetBaseException().Message;throw;}
                finally{next.Closed=true;Return(reason);}
                return true;
            }
            if(!Resume())host.waitingForHand.Add(Resume);
        }
    }
}
