using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Inventory
{
    public enum InventoryContainer { Deck, UnequippedCards, EquippedRelics, UnequippedRelics, VaultCards, VaultRelics, LocalFood }
    public enum InventoryChangeStatus { Applied, Rejected, NeedsReconciliation }
    public enum VaultMoneyAction { Deposit, Withdraw }

    public sealed class InventoryItem
    {
        public string InstanceId { get; }
        public string DefinitionId { get; }
        public string Name { get; }
        public InventoryContainer Container { get; }
        public bool PendingVaultDeposit { get; }
        internal InventoryItem(string instanceId, string definitionId, string name, InventoryContainer container, bool pendingVaultDeposit)
        {
            InstanceId = instanceId; DefinitionId = definitionId; Name = name;
            Container = container; PendingVaultDeposit = pendingVaultDeposit;
        }
    }

    public sealed class InventoryBalances
    {
        public int Wallet { get; }
        public int VaultMoney { get; }
        public int Health { get; }
        public int MaxHealth { get; }
        public bool IsDead { get; }
        public int CardDepositsUsed { get; }
        public int RelicDepositsUsed { get; }
        public bool TookVaultCard { get; }
        public bool TookVaultRelic { get; }
        public int MoneyDepositsLeft { get; }
        public int MoneyWithdrawalsLeft { get; }
        public InventoryBalances(int wallet, int vaultMoney, int health, int maxHealth, bool isDead,
            int cardDepositsUsed, int relicDepositsUsed, bool tookVaultCard, bool tookVaultRelic,
            int moneyDepositsLeft, int moneyWithdrawalsLeft)
        {
            Wallet = wallet; VaultMoney = vaultMoney; Health = health; MaxHealth = maxHealth; IsDead = isDead;
            CardDepositsUsed = cardDepositsUsed; RelicDepositsUsed = relicDepositsUsed;
            TookVaultCard = tookVaultCard; TookVaultRelic = tookVaultRelic;
            MoneyDepositsLeft = moneyDepositsLeft; MoneyWithdrawalsLeft = moneyWithdrawalsLeft;
        }
    }

    public sealed class InventorySnapshot
    {
        public ScopeRef Adventure { get; }
        public OwnerRef Owner { get; }
        public Revision Revision { get; }
        public IReadOnlyList<InventoryItem> Items { get; }
        public InventoryBalances Balances { get; }
        public bool VaultOpen { get; }
        internal InventorySnapshot(ScopeRef adventure, OwnerRef owner, Revision revision,
            IEnumerable<InventoryItem> items, InventoryBalances balances, bool vaultOpen)
        {
            Adventure = adventure; Owner = owner; Revision = revision;
            Items = Array.AsReadOnly(items.ToArray()); Balances = balances; VaultOpen = vaultOpen;
        }
    }

    public sealed class InventoryChange
    {
        public string InstanceId { get; }
        /// <summary>The identity at To. The original game assigns a fresh ID when resetting a deposited item's variables.</summary>
        public string? DestinationInstanceId { get; }
        public InventoryContainer? From { get; }
        public InventoryContainer? To { get; }
        public InventoryChangeStatus Status { get; }
        public string Reason { get; }
        public InventoryBalances Before { get; }
        public InventoryBalances After { get; }
        public bool AfterObserved { get; }
        public InventoryChange(string instanceId, InventoryContainer? from, InventoryContainer? to,
            InventoryChangeStatus status, string reason, InventoryBalances before, InventoryBalances after, bool afterObserved = true,
            string? destinationInstanceId = null)
        {
            InstanceId = instanceId; From = from; To = to; Status = status;
            Reason = reason; Before = before; After = after; AfterObserved = afterObserved; DestinationInstanceId = destinationInstanceId;
        }
    }

    /// <summary>Ordered, observed results for this player's original intent, including partial batches.</summary>
    public sealed class InventoryReceipt
    {
        public OperationId Operation { get; }
        public OwnerRef Beneficiary { get; }
        public IReadOnlyList<InventoryChange> Changes { get; }
        internal InventoryReceipt(OperationId operation, OwnerRef beneficiary, IEnumerable<InventoryChange> changes)
        { Operation = operation; Beneficiary = beneficiary; Changes = Array.AsReadOnly(changes.ToArray()); }
    }

    /// <summary>Read-only explanation for the map shortcut. Opening always rechecks the live role.</summary>
    public interface IMapVaultAvailability
    {
        string MapVaultDisabledReason(ScopeRef adventure);
    }
    /// <summary>Opens the local native vault from the original adventure map bar. Reading and actual transfers use IInventoryApi.</summary>
    public interface IMapVaultApi
    {
        Result<Unit> OpenMapVault(ScopeRef adventure);
    }

    /// <summary>Optional on IInventoryApi. After a native local bite, return the maximum
    /// number of additional portions to eat in this rest, or zero to leave them untouched.
    /// The provider's policy is rechecked before each slice. Shared stock has its own authority.</summary>
    public interface ILocalMealBatchApi
    {
        Result<IDisposable> RegisterLocalMealBatch(Func<ScopeRef,int> remainingLimit);
    }

    public interface IInventoryApi
    {
        Result<InventorySnapshot> GetInventory(ScopeRef adventure, OwnerRef owner);
        /// <summary>Moves one concrete item through the open native vault. Withdrawal uses the destination actually selected by the game.</summary>
        Result<InventoryReceipt> TransferItem(InventorySnapshot snapshot, InventoryContainer from, string instanceId, string intentId);
        Result<InventoryReceipt> TransferMoney(InventorySnapshot snapshot, VaultMoneyAction action, string intentId);
        /// <summary>Consumes these local scene instances in order for the snapshot owner. Each entry has its own outcome and vitals.</summary>
        Result<InventoryReceipt> ConsumeFood(InventorySnapshot snapshot, IReadOnlyList<string> instanceIds, string intentId);
        Result<StepId> TransferItem(IStagingContext write, InventorySnapshot snapshot, InventoryContainer from, string instanceId);
        Result<StepId> TransferMoney(IStagingContext write, InventorySnapshot snapshot, VaultMoneyAction action);
        Result<StepId> ConsumeFood(IStagingContext write, InventorySnapshot snapshot, IReadOnlyList<string> instanceIds);
        Result<InventoryReceipt> GetReceipt(ScopeRef adventure, OwnerRef owner, OperationId operation);
        /// <summary>Reconciles the stored intent for its original save, player and provider. Uncertain native effects are never repeated.</summary>
        Result<InventoryReceipt> Reconcile(ScopeRef adventure, OwnerRef owner, OperationId operation);
    }
}
