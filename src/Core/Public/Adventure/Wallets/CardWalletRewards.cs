using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Adventure.Wallets
{
    public sealed class CardWalletRewardDefinition
    {
        public string LocalId { get; }
        public string NativeCard { get; }
        public string Version { get; }
        public int Gold { get; }
        public int Truth { get; }
        public CardWalletRewardDefinition(string localId,string nativeCard,string version,int gold,int truth)
        {LocalId=localId;NativeCard=nativeCard;Version=version;Gold=gold;Truth=truth;}
    }
    public enum CardWalletStatus { AwaitingOwner, GoldAuthorized, SavingGold, GoldSealed, Completed, NeedsReconciliation, Cancelled }
    public sealed class CardWalletReceipt
    {
        public string Operation {get;}
        public string Player {get;}
        public string Save {get;}
        public string Play {get;}
        public int Step {get;}
        public string Definition {get;}
        public CardWalletStatus Status {get;}
        public int RequestedGold {get;}
        public int RequestedTruth {get;}
        public int? ActualGold {get;}
        public int? GoldBefore {get;}
        public int? CalculatedGoldBalance {get;}
        public int? GoldBalanceAfterCallbacks {get;}
        public int? ActualTruth {get;}
        public string Reason {get;}
        public string SettlementOperation {get;}
        public string SettlementStep {get;}
        internal CardWalletReceipt(string op,string player,string save,string play,int step,string definition,CardWalletStatus status,
            int gold,int truth,int? before,int? calculated,int? actualGold,int? afterCallbacks,int? actualTruth,string reason,string settlementOperation="",string settlementStep="")
        {Operation=op;Player=player;Save=save;Play=play;Step=step;Definition=definition;Status=status;RequestedGold=gold;RequestedTruth=truth;GoldBefore=before;CalculatedGoldBalance=calculated;ActualGold=actualGold;GoldBalanceAfterCallbacks=afterCallbacks;ActualTruth=actualTruth;Reason=reason;SettlementOperation=settlementOperation;SettlementStep=settlementStep;}
    }
    public interface ICardWalletRewardApi
    {
        Result<Revision> Register(CardWalletRewardDefinition definition);
        Result<Revision> Update(CardWalletRewardDefinition definition,Revision expected);
        Result<Unit> Withdraw(string localId,Revision expected);
        Result<IReadOnlyList<CardWalletReceipt>> ReadOwn(ScopeRef adventure);
    }
}
