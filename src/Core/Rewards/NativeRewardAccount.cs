#nullable enable
using System;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Rewards;
using Data.Save;

namespace Aura.Core.Rewards
{
    internal sealed class NativeRewardAccount : IRewardAccount
    {
        private readonly RoleTable role;
        internal NativeRewardAccount(RoleTable role) => this.role=role;
        internal static IRewardAccount? Current() => RoleTable.Instance==null?null:new NativeRewardAccount(RoleTable.Instance);
        public string Save
        {
            get
            {
                if (!ReferenceEquals(role,RoleTable.Instance)) throw new InvalidOperationException("The original native role has closed.");
                var save=GameSaveManager.GetNowSave();
                if (save==null || string.IsNullOrEmpty(save.Name) || string.IsNullOrEmpty(save.CreatedTime))
                    throw new InvalidOperationException("Native adventure save identity unavailable.");
                return RewardGrantJournal.Key(save.Name,save.CreatedTime);
            }
        }
        public string Player=>role.Id;
        public int Wallet=>role.Money;
        public int CountInstance(RewardGrantKind kind,string id) => kind==RewardGrantKind.Card ?
            role.UnCardList.Concat(role.cardList).Count(c=>c?.InstanceID==id) :
            role.relicList.Concat(role.WithoutArmedRelicList).Count(c=>c?.InstanceID==id);
        internal int AfterMoney(int wallet,int amount)
        {
            long target=(long)wallet+amount;
            if(target>int.MaxValue)return int.MaxValue-1;
            long total=amount>0 ? wallet+(long)amount*role.MoneyMultiplier/100 : target;
            return (int)Math.Max(0,Math.Min(int.MaxValue-1L,total));
        }
    }
    internal sealed partial class NativeRewardSurface : IRewardGrantSource,IRewardMoneyQuote
    {
        public IRewardAccount Account=>new NativeRewardAccount(receiver);
        public int ExpectedGain(int raw)
        { var account=new NativeRewardAccount(receiver);int cash=account.Wallet;return account.AfterMoney(cash,raw)-cash; }
        public RewardGrantPlan? Describe(RewardRow row,RewardClaim claim)
        {
            var account=new NativeRewardAccount(receiver);
            if (claim.Slot>=0)
            {
                var card=visible[claim.Slot].Data;
                return new RewardGrantPlan(RewardGrantKind.Card,card.data["Id"],card.InstanceID,account.Wallet,row.Id,card.InstanceID);
            }
            if (row.Item.Kind==RewardEntryKind.Money)
                return new RewardGrantPlan(RewardGrantKind.Money,null,null,account.AfterMoney(account.Wallet,row.Item.Amount),row.Id){Amounts=new[]{row.Item.Amount}};
            if (row.Item.Kind!=RewardEntryKind.Relic) return null;
            var relic=rows[row].Relic!;
            return new RewardGrantPlan(RewardGrantKind.Relic,relic.data["Id"],relic.InstanceID,account.Wallet,row.Id,relic.InstanceID);
        }
        private RewardGrantRecord? exitRecord,priorExitGrant;
        private IDisposable? journalExit;
        internal void RecordSettlement(bool completed)
        {
            // The game's destructor must always run, including when a disk fails. A durable intent,
            // if already written, remains available for explicit reconciliation.
            try
            {
                if (completed)
                {
                    journalExit?.Dispose();journalExit=null;
                    if(exitRecord!=null&&ReferenceEquals(world.JournalGrant,exitRecord))world.JournalGrant=priorExitGrant;
                    world.CompleteGrant(Ledger,exitRecord);return;
                }
                var account=new NativeRewardAccount(receiver);
                int expected=account.Wallet;
                var amounts=window.RelicRewardList.Select(relic=>checked(70*int.Parse(relic.data["Rarity"]))).Concat(new[]{checked(Money+window.CardCount*10)}).ToArray();
                foreach(int amount in amounts)expected=account.AfterMoney(expected,amount);
                var affected=Ledger.Rows.Where(r=>r.State==RewardEntryState.Pending && r.Item.Kind!=RewardEntryKind.Blessing).Select(r=>r.Id)
                    .Concat(window.RelicRewardList.Select(r=>r.InstanceID)).ToArray();
                var plan=new RewardGrantPlan(RewardGrantKind.ExitConversion,null,null,expected,affected){Amounts=amounts};
                exitRecord=world.BeginGrant(Ledger,"ExitConversion","Game","BattleRewardsUI",Ledger.SettlementOperation,plan);
                if(exitRecord!=null)
                {
                    priorExitGrant=world.JournalGrant;world.JournalGrant=exitRecord;
                    journalExit=world.JourneyWindow?.Invoke(exitRecord.Player,exitRecord.Operation,"Reward.Delivered");
                }
            }
            catch(Exception ex){Diag.For(world.Log, "reward.settlement-reconciliation")?.Write(("scope", Ledger.Scope.InstanceId), ("reason", ex.GetBaseException()));}
        }
    }
}
