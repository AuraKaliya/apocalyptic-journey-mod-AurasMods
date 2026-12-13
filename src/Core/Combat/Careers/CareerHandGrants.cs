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
    internal static int HandRarity(DataConfig data)
    {
        if(data.Vars.TryGetValue("Rarity",out var value)&&int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out int tier))return tier;
        return data.data.TryGetValue("Rarity",out value)&&int.TryParse(value,NumberStyles.Integer,CultureInfo.InvariantCulture,out tier)?tier:1;
    }
    private sealed partial class Turn : ICareerHandEntryTurn
    {
        public bool TryBurnHandCard(string instance,string definition,Func<CombatCardView,bool> eligible,out int rarity)
        {
            Check();
            rarity=0;
            if(eligible==null)throw new ArgumentNullException(nameof(eligible));
            if(ActorFrame!=null)
            {
                var held=ActorFrame.Cards().SingleOrDefault(c=>c.InstanceId==instance&&c.Zone==CardZone.Hand&&c.NativeId==definition);
                if(held==null||!eligible(held))return false;
                rarity=ActorFrame.Rarity(instance);return ActorFrame.Move(instance,true);
            }
            if(host.cards.Source is not NativeCombatCards native)return false;
            var card=Cards().FirstOrDefault(c=>c.InstanceId==instance&&c.Zone==CardZone.Hand&&c.NativeId==definition);
            if(card==null||card.Tags.Contains("Froze")||native.OriginalPhysicalCard(instance) is not DataConfig data)return false;
            using(ExecutionGuard.Restrict(source)){if(!eligible(card))return false;}
            int tier=HandRarity(data);
            if(!native.BurnEncounterCard(instance,CardZone.Hand))return false;
            rarity=tier;
            return true;
        }

        public void GenerateToHand(string definition,string? tag,Action<ICareerBoardTurn,HandEntryLine> settled)
        {
            Check();
            if(ActorFrame!=null){settled(this,ActorFrame.Grant(definition,tag,null,null,null));return;}
            if(!ValidId(definition)||tag!=null&&!ValidId(tag)||settled==null)
                throw new ArgumentException("需要原玩家的卡牌定义、有效的可选实牌标记和回执处理器。");
            var battle=Battle;
            var player=Player;
            var room=host.network.CurrentMembership;
            var fight=FightManager.Instance;
            var wait=Prelude;
            CombatCardService.CardEffectHold? effect=null;
            bool Live()=>!active.Ended&&(NamedCall==null||!NamedCall.Finished&&NamedCall.Open())&&(effect==null||effect.IsActive)&&host.network.CurrentMembership.Generation==room.Generation&&ReferenceEquals(FightManager.Instance,fight)&&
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
            effect=IndependentEffect?null:host.cards.HoldOriginalEffect(battle,player,executor,Definition);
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
                    ReleaseInterruptedEffect();
                    Return("原生成请求的玩家或战斗已结束。");
                    return true;
                }
                var line=binding.Line??failure??Failure(EntryOutcome.NeedsReconciliation,"原操作缺少实牌去向回执。");
                if(line.Outcome is EntryOutcome.Waiting or EntryOutcome.Queued)return false;
                if((line.Outcome is EntryOutcome.Entered or EntryOutcome.Replaced or EntryOutcome.Routed)&&!host.cards.HandEntryReturned(battle,op))return false;
                finished=true;
                binding.Close();
                var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Live)
                    {NamedCall=NamedCall,Queue=Queue,OriginalCareer=OriginalCareer,PaidRound=PaidRound,Prelude=wait,PreludeQuote=PreludeQuote,
                        frozenTradeAction=origin,frozenTradePhysical=frozenTradePhysical};
                string? reason=line.Outcome==EntryOutcome.NeedsReconciliation?line.Reason:null;
                try
                {
                    if(reason!=null)Diag.For(host.log,"career.hand-grant-uncertain")?.Write(("operation",op.Value),("definition",definition),("reason",reason));
                    if(effect==null)settled(next,line);
                    else effect.Run(()=>settled(next,line));
                }
                catch(Exception e){ReleaseInterruptedEffect();reason=e.GetBaseException().Message;throw;}
                finally{next.Closed=true;Return(reason);}
                return true;
            }
            if(!Resume())host.waitingForHand.Add(Resume);
        }

        // Same managed hand-entry structure as GenerateToHand, but the accepted physical card is the prepared
        // instance created from a guidance snapshot instead of a definition generated a second time. The native
        // layer only binds and reports this instance; it never regenerates it, so one copy can be granted once.
        internal void GeneratePreparedToHand(string physical,string definition,Action<ICareerBoardTurn,HandEntryLine> settled,Action interrupted)
        {
            Check();
            if(ActorFrame!=null||string.IsNullOrEmpty(physical)||!ValidId(definition)||settled==null)
                throw new ArgumentException("需要原玩家的预建实牌、原定义和回执处理器。");
            var battle=Battle;
            var player=Player;
            var room=host.network.CurrentMembership;
            var fight=FightManager.Instance;
            var wait=Prelude;
            CombatCardService.CardEffectHold? effect=null;
            bool Live()=>!active.Ended&&(NamedCall==null||!NamedCall.Finished&&NamedCall.Open())&&(effect==null||effect.IsActive)&&host.network.CurrentMembership.Generation==room.Generation&&ReferenceEquals(FightManager.Instance,fight)&&
                fight!=null&&!fight.IsFake&&!Witch.UI.Window.FightUI.IsReset&&OriginalBoard(battle,player,room.RoomId)&&executor.Self.CurHp>0&&
                (wait==null||wait.Active&&(originalWindow?.Invoke()??true));
            // A prepared copy already exists when this method is called. Every early rejection therefore reports a
            // definitive failure even after the original player or battle ended, so the caller can keep its previous
            // guidance and let the next guidance call start. An interrupted in-flight write cannot safely be retried.
            if(!Live()){settled(this,Failure(EntryOutcome.Rejected,"原取得请求的玩家或战斗已结束。"));return;}
            HandEntryLine Failure(EntryOutcome outcome,string reason)=>new(physical,definition,CardZone.Generated,CardZone.Generated,outcome,reason);
            var cardApi=host.cards.Bind(source);
            var req=new HandEntryRequest(HandEntryKind.Generate,nativeId:definition);
            var policy=new OverflowPolicy();
            var preview=cardApi.PreviewHandEntry(battle,player,req,policy);
            if(!preview.IsSuccess){settled(this,Failure(EntryOutcome.Rejected,preview.Error.Message));return;}
            var operations=host.transactions.Bind(source);
            var begin=operations.BeginOperation(new OperationRequest(battle,Guid.NewGuid().ToString("N"),player,"career.hand.prepared"));
            if(!begin.IsSuccess){settled(this,Failure(EntryOutcome.Rejected,begin.Error.Message));return;}
            var op=begin.Value.Operation;
            var tx=begin.Value.Transaction;
            // A reused receipt identity is unknown for a live request, but a request whose battle has ended can no
            // longer be reconciled: report the definitive failure so the guidance queue is released.
            if(tx==null){settled(this,Failure(Live()?EntryOutcome.NeedsReconciliation:EntryOutcome.Rejected,"原操作已有回执。"));return;}
            var stage=host.cards.RequestPreparedHandEntry(source,tx,player,preview.Value.Zones.Revision,physical,definition,policy);
            if(!stage.IsSuccess)
            {
                operations.Cancel(tx,CancelReason.PrerequisiteLost);
                settled(this,Failure(EntryOutcome.Rejected,stage.Error.Message));
                return;
            }
            string origin=OriginalAction;
            if(origin.Length==0)origin=Guid.NewGuid().ToString("N");
            var returned=wait?.Hold();
            effect=IndependentEffect?null:host.cards.HoldOriginalEffect(battle,player,executor,Definition);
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
                    interrupted();
                    ReleaseInterruptedEffect();
                    Return("原取得请求的玩家或战斗已结束。");
                    return true;
                }
                var receipt=cardApi.GetHandEntry(battle,player,op);
                var line=receipt.IsSuccess&&receipt.Value.Lines.Count==1?receipt.Value.Lines[0]:
                    failure??Failure(EntryOutcome.NeedsReconciliation,"原操作缺少实牌去向回执。");
                if(line.Outcome is EntryOutcome.Waiting or EntryOutcome.Queued)return false;
                if((line.Outcome is EntryOutcome.Entered or EntryOutcome.Replaced or EntryOutcome.Routed)&&!host.cards.HandEntryReturned(battle,op))return false;
                finished=true;
                var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Live)
                    {NamedCall=NamedCall,Queue=Queue,OriginalCareer=OriginalCareer,PaidRound=PaidRound,Prelude=wait,PreludeQuote=PreludeQuote,
                        frozenTradeAction=origin,frozenTradePhysical=frozenTradePhysical};
                string? reason=line.Outcome==EntryOutcome.NeedsReconciliation?line.Reason:null;
                try
                {
                    if(reason!=null)Diag.For(host.log,"career.hand-grant-uncertain")?.Write(("operation",op.Value),("physical",physical),("definition",definition),("reason",reason));
                    if(effect==null)settled(next,line);
                    else effect.Run(()=>settled(next,line));
                }
                catch(Exception e){ReleaseInterruptedEffect();reason=e.GetBaseException().Message;throw;}
                finally{next.Closed=true;Return(reason);}
                return true;
            }
            if(!Resume())host.waitingForHand.Add(Resume);
        }
    }
}
