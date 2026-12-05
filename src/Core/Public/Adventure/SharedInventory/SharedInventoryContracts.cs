using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Adventure.SharedInventory
{
    public enum SharedItemKind { Entitlement, NativeFood }
    public enum SharedClaimState { Reserved, AwaitingBeneficiary, Delivered, NeedsReconciliation, Rejected }

    /// <summary>An exact unit in a provider's offer. The identity is stable across reopening its source.</summary>
    public sealed class SharedItem
    {
        public string InstanceId { get; }
        public string DefinitionId { get; }
        public string Name { get; }
        public SharedItem(string instanceId,string definitionId,string name)
        { InstanceId=instanceId;DefinitionId=definitionId;Name=name; }
    }
    public sealed class SharedInventorySnapshot
    {
        public ScopeRef Adventure { get; }
        public string Stock { get; }
        public string Generation { get; }
        public Revision Revision { get; }
        public SharedItemKind Kind { get; }
        public IReadOnlyList<SharedItem> Items { get; }
        internal SharedInventorySnapshot(ScopeRef adventure,string stock,string generation,long revision,SharedItemKind kind,IEnumerable<SharedItem> items)
        {Adventure=adventure;Stock=stock;Generation=generation;Revision=new Revision(revision);Kind=kind;Items=Array.AsReadOnly(items.ToArray());}
    }
    public sealed class MealVitals
    {
        public int Health { get; }
        public int Maximum { get; }
        public bool Dead { get; }
        public MealVitals(int health,int maximum,bool dead){Health=health;Maximum=maximum;Dead=dead;}
    }
    public sealed class SharedClaimItem
    {
        public string InstanceId { get; }
        public string DefinitionId { get; }
        public SharedClaimState State { get; }
        public bool StockRemoved { get; }
        public string Reason { get; }
        public MealVitals? Before { get; }
        public MealVitals? After { get; }
        internal SharedClaimItem(string item,string definition,SharedClaimState state,bool removed,string reason,MealVitals? before,MealVitals? after)
        {InstanceId=item;DefinitionId=definition;State=state;StockRemoved=removed;Reason=reason;Before=before;After=after;}
    }
    public sealed class SharedClaim
    {
        public string ClaimId { get; }
        public string Stock { get; }
        public OwnerRef RequestedBy { get; }
        public OwnerRef Beneficiary { get; }
        public OperationId Operation { get; }
        public long AdmissionSequence { get; }
        public IReadOnlyList<SharedClaimItem> Items { get; }
        internal SharedClaim(string id,string stock,string actor,string recipient,OperationId operation,long sequence,IEnumerable<SharedClaimItem> items)
        {ClaimId=id;Stock=stock;RequestedBy=new OwnerRef(OwnerKind.Player,actor);Beneficiary=new OwnerRef(OwnerKind.Player,recipient);Operation=operation;AdmissionSequence=sequence;Items=Array.AsReadOnly(items.ToArray());}
    }
    public interface ISharedInventoryApi
    {
        /// <summary>Native rest stock, populated by the game's EnsureShareFoodCreated.</summary>
        const string NativeFood="Native/SharedFood";
        /// <summary>The host provider offers one assignable entitlement per instance. Equal declarations reuse their actual unclaimed balance.</summary>
        Result<SharedInventorySnapshot> RegisterStock(ScopeRef adventure,string localId,IReadOnlyList<SharedItem> items);
        Result<Unit> WithdrawStock(ScopeRef adventure,string localId);
        Result<SharedInventorySnapshot> UpdateStock(SharedInventorySnapshot current,string localId,IReadOnlyList<SharedItem> items);
        Result<IReadOnlyList<SharedInventorySnapshot>> GetInventories(ScopeRef adventure);
        Result<SharedInventorySnapshot> GetInventory(ScopeRef adventure,string stock);
        Result<IReadOnlyList<OwnerRef>> GetBeneficiaries(ScopeRef adventure);
        /// <summary>One host decision on the requested inventory revision. Room members can claim for themselves. Hosts can allocate to another present member.</summary>
        Result<NetworkTicket> Claim(SharedInventorySnapshot snapshot,IReadOnlyList<string> instanceIds,OwnerRef beneficiary,string intentId);
        /// <summary>The committed network receipt's JSON carries claimId. Re-read that identity for the separate, observed beneficiary settlement.</summary>
        Result<NetworkActionReceipt> GetResult(NetworkTicket ticket);
        Result<SharedClaim> GetClaim(ScopeRef adventure,string claimId);
        /// <summary>Original operations affecting this local player, including unresolved deliveries after an allowed native rejoin.</summary>
        Result<IReadOnlyList<SharedClaim>> GetMyClaims(ScopeRef adventure);
        Result<IDisposable> Observe(ScopeRef adventure,Action changed);
    }
}
