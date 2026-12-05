#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Rewards
{
    public enum RewardGrantKind { Money, Relic, Card, ExitConversion }
    public enum RewardGrantStatus { Observed, VerifiedAfterReopen, NeedsReconciliation }

    /// <summary>Evidence of the native asset write and the current observation for the same save and beneficiary.</summary>
    public sealed class RewardGrantReceipt
    {
        public OperationId Operation { get; }
        public string SaveId { get; }
        public OwnerRef Receiver { get; }
        public string Provider { get; }
        public string CallerProvider { get; }
        public string CallerModule { get; }
        public string RewardInstance { get; }
        public string EntryId { get; }
        public RewardGrantKind Kind { get; }
        public RewardGrantStatus Status { get; }
        public string? NativeId { get; }
        public string? InstanceId { get; }
        public IReadOnlyList<string> Affected { get; }
        public int WalletBefore { get; }
        /// <summary>The original native completion observation, absent if interrupted before it was recorded.</summary>
        public int? WalletAfter { get; }
        public int WalletNow { get; }
        public int ExpectedWallet { get; }
        /// <summary>Individual raw native wallet adjustments, in host application order, before multiplier and clamping.</summary>
        public IReadOnlyList<int> NativeAmounts { get; }
        public int? InstancesBefore { get; }
        public int? InstancesAfter { get; }
        public int? InstancesNow { get; }
        public string Reason { get; }
        internal RewardGrantReceipt(OperationId operation,string save,OwnerRef receiver,string provider,string callerProvider,string callerModule,string reward,string entry,
            RewardGrantKind kind,RewardGrantStatus status,string? nativeId,string? instanceId,IEnumerable<string> affected,
            int walletBefore,int? walletAfter,int walletNow,int expectedWallet,IEnumerable<int> nativeAmounts,int? instancesBefore,int? instancesAfter,int? instancesNow,string reason)
        { Operation=operation; SaveId=save; Receiver=receiver; Provider=provider; CallerProvider=callerProvider; CallerModule=callerModule; RewardInstance=reward; EntryId=entry; Kind=kind;
          Status=status; NativeId=nativeId; InstanceId=instanceId; Affected=Array.AsReadOnly(affected.ToArray());
          WalletBefore=walletBefore; WalletAfter=walletAfter; WalletNow=walletNow; ExpectedWallet=expectedWallet;
          NativeAmounts=Array.AsReadOnly(nativeAmounts.ToArray()); InstancesBefore=instancesBefore; InstancesAfter=instancesAfter; InstancesNow=instancesNow; Reason=reason; }
    }
}
