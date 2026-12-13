using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Adventure.Wallets;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Networking.Commands;
using Aura.Core.Combat.Cards;
using Witch.UI;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class TradeQuote
        {
            public string Id="",Provider="",Rule="",Signature="",Card="",Origin="",Room="",Seat="",Player="";
            public long Members;
            public int Turn,Before,Balance,Credit,Amount;
            internal string Key()=>WalletOrder.Hash(new[]{Provider,Rule,Player,Seat,Origin});
            internal string Witness()=>WalletOrder.Hash(new[]{Key(),Signature,Card,Before.ToString(CultureInfo.InvariantCulture),
                Balance.ToString(CultureInfo.InvariantCulture),Credit.ToString(CultureInfo.InvariantCulture),Amount.ToString(CultureInfo.InvariantCulture)});
        }
        private sealed class TradeContinuation
        {
            internal ScopeRef Battle;
            internal TradeQuote Quote=null!;
            internal RoleTable Role=null!;
            internal Func<bool> Original=null!,Ready=null!;
            internal Action<CareerGoldChange> Apply=null!;
            internal NetworkTicket? Ticket;
            internal int Attempt;
            internal long Sequence;
            internal Action Freeze=null!;
            internal bool Frozen;
            internal double Retry,Deadline;
        }
        private readonly Dictionary<string,TradeContinuation> tradeWait=new Dictionary<string,TradeContinuation>(StringComparer.Ordinal);
        private readonly HashSet<(ScopeRef Battle,string Id)> originalTrades=new HashSet<(ScopeRef,string)>();
        private long tradeSequence;
        private readonly Dictionary<Active,Fight_PlayerTurn> settlingDraws=new();
        private readonly Dictionary<string,TradeContinuation> uncertainTrades=new(StringComparer.Ordinal);
        private bool SettlementPending()=>OpeningPending||settlingDraws.Count>0||tradeWait.Count>0;
        private bool QueueRoundSettlement(Active owner)
        {
            if(FightManager.Instance is not {} fight||NativeTurn.GetValue(fight) is not Fight_PlayerTurn turn||
                !owner.Rule.Spec.DrawSettlementStatuses.Any(id=>owner.Unit.GetBuff(id)?.buffConfig?.Level>0))return false;
            settlingDraws[owner]=turn;
            return true;
        }
        private void TickDrawSettlement()
        {
            if(settlingDraws.Count==0)return;
            foreach(var pair in settlingDraws.ToArray())
            {
                var actor=pair.Key;
                if(!Live(actor)||FightManager.Instance is not {} fight||!ReferenceEquals(pair.Value,NativeTurn.GetValue(fight)))
                {settlingDraws.Remove(actor);continue;}
                if(actor.Battle is not {} scope){settlingDraws.Remove(actor);continue;}
                if(cards.Source is NativeCombatCards { DrawingHand:true }||choiceRouter.HasBattleInput(scope))continue;
                if(uncertainTrades.Values.Any(t=>actor.Battle.Equals(t.Battle)&&t.Quote.Origin.StartsWith("round/",StringComparison.Ordinal)))
                {settlingDraws.Remove(actor);continue;}
                settlingDraws.Remove(actor);
                Send(actor,CareerMoment.RoundDrawn,actor.Rule.Spec.Career);
            }
        }
        private readonly Dictionary<(ScopeRef Battle,string Signature),ReactionEntry> priorTrades=new Dictionary<(ScopeRef,string),ReactionEntry>();
        private readonly Dictionary<(ScopeRef Battle,string Actor,string Play,string Provider,string Rule),ReactionEntry> paidTrades=
            new Dictionary<(ScopeRef,string,string,string,string),ReactionEntry>();
        private void KeepTrade(ReactionEntry entry)
        {
            if(entry.Rule is CareerGoldTrade)foreach(var battle in scopes.OfKind(ScopeKind.Battle))priorTrades[(battle,entry.Signature)]=entry;
        }
        private string[] CaptureTrades(ScopeRef battle,OwnerRef actor,string play,string id)
        {
            var found=reactions.Values.Where(e=>e.Live&&e.Rule is CareerGoldTrade t&&t.Card==id).ToArray();
            foreach(var rule in found)paidTrades[(battle,actor.Id,play,rule.Provider,rule.Rule.LocalId)]=rule;
            return found.Select(r=>r.Signature).ToArray();
        }
        private ReactionEntry? SourceForTrade(ScopeRef battle,TradeQuote quote)
        {
            if(reactions.TryGetValue((quote.Provider,quote.Rule),out var activeRule)&&activeRule.Signature==quote.Signature&&activeRule.Live)return activeRule;
            return priorTrades.TryGetValue((battle,quote.Signature),out var past)&&past.Provider==quote.Provider&&past.Rule.LocalId==quote.Rule?past:null;
        }

        private static string TradeWitness(string id)=>"Aura.Career.TradeOffer/"+id;
        private bool CanWriteTrade(string id)=>tradeWait.TryGetValue(id,out var entry)&&entry.Original()&&entry.Ready();
        private void ConfigureTradeCommands()
        {
            cards.CaptureTradeSources=CaptureTrades;
            var registered=commands.RegisterNetworkAction<TradeQuote>(new NetworkActionSpec("OriginalCareerTrade",1,ScopeKind.Battle,NetworkInitiator.RoomMember,
                "Trade.OriginalNativeStep.v1","Trade.AdmitSignedWallet.v1","Trade.DurableOrder.v1"),ValidateTrade,(stage,ctx)=>
            {
                var quote=ctx.Payload;
                var frozen=SourceForTrade(ctx.Scope,quote)??throw new InvalidOperationException("Original wallet rule unavailable.");
                var step=transactions.StageNativeStep(system,stage,"career/trade/"+quote.Id,()=>ValidateTrade(ctx),()=>
                    dividendWallet.AdmitTrade(ctx.Scope,ctx.Player.Id,quote.Provider,quote.Rule,frozen.Rule.Version,quote.Card,quote.Origin,quote.Id,quote.Before,quote.Amount));
                return step.IsSuccess?NetworkCommandWire.TextReceipt(quote.Id):Result<string>.Failure(step.Error);
            });
            if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        }

        private Result<Unit> ValidateTrade(NetworkActionContext<TradeQuote> c)=>CheckTrade(c.Scope,c.Player.Id,c.Payload,c.IntentId);

        private Result<Unit> CheckTrade(ScopeRef scope,string player,TradeQuote q,string intent)
        {
            var m=network.CurrentMembership;
            if(q==null||!IsFieldAuthority||!scopes.IsLive(scope)||scope.Kind!=ScopeKind.Battle||!cards.Current.Equals(scope)||FightManager.Instance?.IsFake!=false||
                q.Player!=player||q.Room!=m.RoomId||q.Members!=m.Generation||FieldSlot(scope).Nonce!=q.Seat||!WalletNative.Digest(q.Id)||q.Id!=q.Key()||
                !intent.StartsWith("trade/"+q.Id+"/",StringComparison.Ordinal)||!ValidId(q.Provider)||!ValidId(q.Rule)||!ValidId(q.Origin))
                return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"这笔交易不属于原房间、玩家或战斗。");
            if(SourceForTrade(scope,q)?.Rule is not CareerGoldTrade rule||
                q.Before<0||q.Balance<0||q.Credit<0||q.Amount!=rule.Quote(q.Before,q.Balance,q.Credit)||(long)q.Before+q.Amount<0)
                return Result<Unit>.Failure(CoreErrorCode.Conflict,"交易报价与原声明或可用金额不符。");
            var role=WalletNative.HostRole(player);
            if(role==null||!role.SpecialVarMap.TryGetValue(TradeWitness(q.Id),out var proof)||proof!=q.Witness())
                return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"等待原玩家的具名钱包报价。");
            if(rule.Card==null)
            {
                if(q.Card!=rule.Career||q.Turn<1||q.Origin!="round/"+q.Turn.ToString(CultureInfo.InvariantCulture)||OwnerTurn(scope,player)!=q.Turn)
                    return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原抽牌回合已经结束。");
            }
            else
            {
                var parts=q.Origin.Split('/');
                if(q.Card!=rule.Card||parts.Length!=2||!Guid.TryParseExact(parts[0],"N",out _)||!int.TryParse(parts[1],out int step)||step<=0)
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"原出牌实效步身份无效。");
                var published=cards.Bind(system).GetPublishedPlays(scope);
                if(!published.IsSuccess||!published.Value.Any(p=>p.NativeAdventure&&p.Player.Id==player&&p.PlayId==parts[0]&&p.Definition==rule.Card&&p.SuccessfulEffectSteps.Contains(step)&&p.WalletSources.Contains(q.Signature)))
                    return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"等待原生扣费和实际成功的原牌步骤。");
            }
            return Result<Unit>.Success(Unit.Value);
        }

        private sealed partial class Turn
        {
            internal string? frozenTradeAction,frozenTradePhysical;
            public Result<Unit> SettleGold(string localId,Action<ICareerTradeTurn,CareerGoldChange> after)
            {
                Check();
                ReactionEntry? entry=null;
                if(ActorFrame==null&&Moment==CareerMoment.Card&&CombatCardService.CurrentPlayId is string paid)
                    host.paidTrades.TryGetValue((Battle,Player.Id,paid,source.Provider.Value,localId),out entry);
                else if(host.reactions.TryGetValue((source.Provider.Value,localId),out var live)&&live.Sessions.Contains(source))entry=live;
                if(after==null||!ValidId(localId)||entry?.Rule is not CareerGoldTrade rule||rule.Career!=active.Rule.Spec.Career||rule.Card!=null&&(Moment!=CareerMoment.Card||rule.Card!=Definition)||
                    rule.Card==null&&Moment!=CareerMoment.RoundDrawn)return Result<Unit>.Failure(CoreErrorCode.InvalidInput,"这个付款步骤不属于本次原牌或抽牌回合。");
                if(ActorFrame!=null)
                {
                    var seat=ActorFrame;
                    if(!host.IsFieldAuthority||!seat.Live()||string.IsNullOrEmpty(seat.Action)||seat.Effect?.Invoke() is not {} memory)
                        return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"投影的原结算步骤不可用。");
                    string key="seat-trade/"+TradeIdentity(localId);
                    int before=seat.ReadGold(),balance=Stacks(rule.BalanceStatus),credit=Stacks(rule.CreditStatus);
                    int requested=rule.Quote(before,balance,credit);
                    if((long)before+requested<0)return Result<Unit>.Failure(CoreErrorCode.Conflict,"投影的战斗金币不足。");
                    if(!host.originalTrades.Add((Battle,key)))return Result<Unit>.Success(Unit.Value);
                    int final=host.SeatGoldAfter(memory.Career,memory.Values,before,requested,seat.MoneyMultiplier);
                    seat.WriteGold(final);
                    after(this,new CareerGoldChange(key,requested,before,final,balance,credit));
                    return Result<Unit>.Success(Unit.Value);
                }
                var room=host.network.CurrentMembership;
                var slot=host.IsFieldAuthority?host.FieldSlot(Battle):(host.fieldSlots.TryGetValue(Battle,out var found)?found:null);
                if(slot==null||slot.Room!=room.RoomId||slot.Membership!=room.Generation)return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"等待原战斗的钱包身份。");
                var role=RoleTable.Instance;
                if(role==null||role.Id!=Player.Id||!ReferenceEquals(executor.Self,FightPlayer.Instance?.Status)||FightManager.Instance?.IsFake!=false)
                    return Result<Unit>.Failure(CoreErrorCode.NotAuthorized,"这笔钱必须由原玩家的钱包结算。");
                int turns=host.IsFieldAuthority?host.OwnerTurn(Battle,Player.Id):host.TurnNumber(Battle);
                int Stacks(string? id)=>id==null?0:Math.Max(0,active.Unit.GetBuff(id)?.buffConfig?.Level??0);
                var q=new TradeQuote{Provider=entry.Provider,Rule=rule.LocalId,Signature=entry.Signature,Room=room.RoomId,Members=room.Generation,Player=Player.Id,Seat=slot.Nonce,
                    Card=rule.Card??rule.Career,Origin=rule.Card==null?"round/"+turns.ToString(CultureInfo.InvariantCulture):OriginalAction,
                    Turn=turns,Before=role.Money,Balance=Stacks(rule.BalanceStatus),Credit=Stacks(rule.CreditStatus)};
                q.Amount=rule.Quote(q.Before,q.Balance,q.Credit);q.Id=q.Key();
                var battle=Battle;
                if(host.originalTrades.Contains((battle,q.Id)))return Result<Unit>.Success(Unit.Value);

                string? physical=OriginalCard;var original=executor.Target is {} target&&selectedUnits.ContainsKey(target.InstanceId)?target:null;var own=active.Unit;
                var selected=selectedUnits.ToArray();var action=q.Origin;
                var originalData=role.Career;var player=Player;
                var originalRound=NativeTurn.GetValue(FightManager.Instance);
                bool SamePlayerRound()=>FightManager.Instance is FightManager f&&f.fightType==FightType.Player&&
                    originalRound is Fight_PlayerTurn&&ReferenceEquals(NativeTurn.GetValue(f),originalRound)&&
                    (host.IsFieldAuthority?host.OwnerTurn(battle,player.Id):host.TurnNumber(battle))==turns;
                bool Original()=>host.scopes.IsLive(battle)&&host.cards.Current.Equals(battle)&&host.network.CurrentMembership.RoomId==q.Room&&
                    host.network.CurrentMembership.Generation==q.Members&&ReferenceEquals(RoleTable.Instance,role)&&ReferenceEquals(role.Career,originalData)&&
                    ReferenceEquals(FightPlayer.Instance?.Status,own)&&source.IsActive&&FightManager.Instance?.IsFake==false;
                bool Ready()=>Original()&&Stacks(rule.BalanceStatus)==q.Balance&&Stacks(rule.CreditStatus)==q.Credit&&
                    (rule.Card!=null||(host.IsFieldAuthority?host.OwnerTurn(battle,player.Id):host.TurnNumber(battle))==q.Turn)&&
                    (original==null||FightManager.Instance?.statuses.TryGetValue(original.InstanceId,out var live)==true&&ReferenceEquals(original,live)&&live.CurHp>0);
                var pending=new TradeContinuation{Battle=battle,Role=role,Quote=q,Original=Original,Ready=Ready,Sequence=++host.tradeSequence};
                pending.Freeze=()=>
                {
                    q.Before=role.Money;q.Balance=Stacks(rule.BalanceStatus);q.Credit=Stacks(rule.CreditStatus);q.Amount=rule.Quote(q.Before,q.Balance,q.Credit);
                    role.SpecialVarMap[TradeWitness(q.Id)]=q.Witness();
                    if(!host.IsFieldAuthority)PlayerManager.Instance?.CmdSyncRoleTable(role);
                };
                pending.Apply=change=>
                {
                    var next=new Turn(host,active,executor,Moment,Definition,Debit,CardTags,source,Original){frozenTradeAction=action,frozenTradePhysical=physical,originalPlayerTurn=SamePlayerRound};
                    foreach(var unit in selected)next.selectedUnits[unit.Key]=unit.Value;
                    try{after(next,change);}finally{next.Closed=true;}
                };
                host.originalTrades.Add((battle,q.Id));host.tradeWait.Add(q.Id,pending);
                return Result<Unit>.Success(Unit.Value);
            }
        }
        private void TickGoldTrades()
        {
            foreach(var held in uncertainTrades.Values.ToArray())
            {
                if(!held.Original()){uncertainTrades.Remove(held.Quote.Id);continue;}
                var proof=dividendWallet.OwnTrade(held.Quote.Id);
                if(proof?.State is not (CardWalletStatus.Completed or CardWalletStatus.Cancelled))continue;
                uncertainTrades.Remove(held.Quote.Id);
                if(proof.Value.State==CardWalletStatus.Completed)
                {
                    var offer=held.Quote;
                    try{held.Apply(new CareerGoldChange(offer.Id,offer.Amount,proof.Value.Before,proof.Value.After,offer.Balance,offer.Credit));}
                    catch(Exception error)
                    {
                        paidActions.Remove((held.Battle,offer.Player,offer.Origin.Split('/')[0]));
                        Diag.For(log,"career.trade-recovery-failed")?.Write(("id",offer.Id),("reason",error.GetBaseException()));
                    }
                }
            }
            foreach(var row in tradeWait.Values.OrderBy(item=>item.Sequence).GroupBy(item=>(item.Battle,item.Quote.Player)).Select(group=>group.First()).ToArray())
            {
                var q=row.Quote;
                void Stop(string reason)
                {
                    tradeWait.Remove(q.Id);
                    // 已受理而尚无最终实值的操作不可重付，也不可执行依赖该回执的出牌后效。
                    var key=(row.Battle,q.Player,q.Origin.Split('/')[0]);
                    // 已冻结报价和已经开始扣款是两个阶段。只有本人钱包存在落账证据才需要等待恢复。
                    if(row.Frozen&&row.Original()&&dividendWallet.OwnTrade(q.Id) is {} proof&&
                        proof.State is not (CardWalletStatus.Completed or CardWalletStatus.Cancelled))uncertainTrades[q.Id]=row;
                    if(!q.Origin.StartsWith("round/",StringComparison.Ordinal))
                    {
                        foreach(var later in tradeWait.Values.Where(x=>x.Battle.Equals(row.Battle)&&x.Quote.Player==q.Player&&
                            x.Quote.Origin.StartsWith(key.Item3+"/",StringComparison.Ordinal)&&!x.Frozen).ToArray())
                            tradeWait.Remove(later.Quote.Id);
                        if(!uncertainTrades.ContainsKey(q.Id))paidActions.Remove(key);
                    }
                    Diag.For(log,"career.trade-needs-reconciliation")?.Write(("id",q.Id),("reason",reason));
                    UIManager.Instance?.ShowTip("本次金币结算未确认，已停止后续效果。");
                }
                try
                {
                    double started=UnityEngine.Time.realtimeSinceStartupAsDouble;
                    if(row.Deadline==0)row.Deadline=started+20;
                    if(!row.Original()){Stop("原玩家或战斗已结束");continue;}
                    var receipt=dividendWallet.OwnTrade(q.Id);
                    if(started>=row.Deadline&&receipt?.State!=CardWalletStatus.Completed){Stop("等待原钱包回执超时");continue;}
                    if(receipt.HasValue)
                    {
                        if(receipt.Value.State==CardWalletStatus.Completed)
                        {
                            tradeWait.Remove(q.Id);
                            if(!row.Original()){Diag.For(log, "career.trade-followup-cancelled")?.Write(("id", q.Id), ("reason", "original-battle-ended"));continue;}
                            row.Apply(new CareerGoldChange(q.Id,q.Amount,receipt.Value.Before,receipt.Value.After,q.Balance,q.Credit));
                        }
                        else if(receipt.Value.State==CardWalletStatus.NeedsReconciliation)Stop(receipt.Value.Reason);
                        else if(receipt.Value.State==CardWalletStatus.Cancelled)
                        {tradeWait.Remove(q.Id);UIManager.Instance?.ShowTip(receipt.Value.Reason);}
                        continue;
                    }
                    if(row.Original()&&!row.Frozen)
                    {
                        row.Freeze();row.Frozen=true;
                        if((long)q.Before+q.Amount<0){tradeWait.Remove(q.Id);UIManager.Instance?.ShowTip("原出牌的钱包余额不足。");continue;}
                    }
                    if(!row.Original()||!row.Ready()){tradeWait.Remove(q.Id);Diag.For(log, "career.trade-cancelled")?.Write(("id", q.Id), ("reason", "original-input-changed"));UIManager.Instance?.ShowTip("原付款所需的战斗状态已改变。");continue;}
                    double now=UnityEngine.Time.realtimeSinceStartupAsDouble;
                    if(now<row.Retry)continue;row.Retry=now+0.4;
                    string intent="trade/"+q.Id+"/"+row.Attempt.ToString(CultureInfo.InvariantCulture);
                    if(IsFieldAuthority)
                    {
                        var allowed=CheckTrade(row.Battle,q.Player,q,intent);
                        if(allowed.IsSuccess)dividendWallet.AdmitTrade(row.Battle,q.Player,q.Provider,q.Rule,SourceForTrade(row.Battle,q)!.Rule.Version,q.Card,q.Origin,q.Id,q.Before,q.Amount);
                        else if(allowed.Error.Code!=CoreErrorCode.SourceUnavailable){tradeWait.Remove(q.Id);UIManager.Instance?.ShowTip(allowed.Error.Message);}
                        continue;
                    }
                    if(row.Ticket!=null)
                    {
                        var state=commands.GetNetworkResult(row.Ticket);
                        if(!state.IsSuccess||state.Value.Status==OperationStatus.Accepted||state.Value.Status==OperationStatus.Committed)continue;
                        if(state.Value.Error?.Code!=CoreErrorCode.SourceUnavailable){tradeWait.Remove(q.Id);UIManager.Instance?.ShowTip(state.Value.Error?.Message??"原付款未受理。");continue;}
                        row.Ticket=null;row.Attempt++;continue;
                    }
                    PlayerManager.Instance?.CmdSyncRoleTable(row.Role);
                    var sent=commands.SubmitNetworkAction(new NetworkActionRequest<TradeQuote>(system.Provider.Value+"/OriginalCareerTrade",1,row.Battle,intent,q));
                    if(sent.IsSuccess)row.Ticket=sent.Value;
                }
                catch(Exception error){Stop(error.GetBaseException().Message);}
            }
        }
        private void ReleaseGoldTrades(ScopeRef scope)
        {
            foreach(var held in uncertainTrades.Values.Where(x=>x.Battle.Equals(scope)).ToArray())uncertainTrades.Remove(held.Quote.Id);
            foreach(var actor in settlingDraws.Keys.Where(a=>a.Battle.Equals(scope)).ToArray())settlingDraws.Remove(actor);
            foreach(var row in tradeWait.Values.Where(v=>v.Battle.Equals(scope)).ToArray())
            {tradeWait.Remove(row.Quote.Id);Diag.For(log, "career.trade-followup-cancelled")?.Write(("id", row.Quote.Id), ("reason", "original-battle-closed"));}
            originalTrades.RemoveWhere(v=>v.Battle.Equals(scope));
            foreach(var key in priorTrades.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())priorTrades.Remove(key);
            foreach(var key in paidTrades.Keys.Where(k=>k.Battle.Equals(scope)).ToArray())paidTrades.Remove(key);
        }
    }
}
