using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    public enum CaptureStatus { CheckingCollection, AwaitingIndividual, AwaitingRetirement, ReleasingSlot, RollFailed, Rejected, Captured, NeedsReconciliation }

    /// <summary>An explicitly supported enemy form. Its native death script is bypassed. Additional attempt points belong to this player, policy and battle.</summary>
    public sealed class CapturePolicy
    {
        public string LocalId { get; }
        public string Collection { get; }
        public string Enemy { get; }
        public string Variant { get; }
        public int BaseChance { get; }
        public int MissingHpBonus { get; }
        public int AttemptPoints { get; }
        public int SuccessCost { get; }
        public int FailureCost { get; }
        public string? RequiredCard { get; }
        public CapturePolicy(string localId,string collection,string enemy,int baseChance,int missingHpBonus=0,string? variant=null,
            int attemptPoints=0,int successCost=0,int failureCost=0,string? requiredCard=null)
        {LocalId=localId;Collection=collection;Enemy=enemy;Variant=variant??enemy;BaseChance=baseChance;MissingHpBonus=missingHpBonus;
         AttemptPoints=attemptPoints;SuccessCost=successCost;FailureCost=failureCost;RequiredCard=requiredCard;}
    }

    public sealed class CaptureOffer
    {
        public string Policy { get; }
        public string Collection { get; }
        public string Target { get; }
        public string NativeInstance { get; }
        public string Species { get; }
        public string Name { get; }
        public int ChanceBasisPoints { get; }
        public int RemainingPoints { get; }
        public bool Reserved { get; }
        internal string Signature { get; }
        internal string Save { get; }
        internal ScopeRef Battle { get; }
        internal CaptureOffer(ScopeRef battle,string save,string rule,string signature,string collection,string token,string unit,string species,string name,int chance,int points,bool reserved)
        {Battle=battle;Save=save;Policy=rule;Signature=signature;Collection=collection;Target=token;NativeInstance=unit;Species=species;Name=name;
         ChanceBasisPoints=chance;RemainingPoints=points;Reserved=reserved;}
    }

    public sealed class CaptureRequestReceipt
    {
        public string CaptureId { get; }
        public NetworkTicket Ticket { get; }
        internal CaptureRequestReceipt(string capture,NetworkTicket ticket){CaptureId=capture;Ticket=ticket;}
    }

    public sealed class CaptureReceipt
    {
        public string CaptureId { get; }
        public OperationId Operation { get; }
        public string Policy { get; }
        public string Collection { get; }
        public string Target { get; }
        public string Individual { get; }
        public CaptureStatus Status { get; }
        public int ChanceBasisPoints { get; }
        public int? RollBasisPoints { get; }
        public int AttemptCost { get; }
        public string? OriginalPlay { get; }
        public long AdmissionSequence { get; }
        public long FileRevision { get; }
        public bool NextWave { get; }
        public bool VictoryRequested { get; }
        public string Reason { get; }
        internal CaptureReceipt(string id,string op,string policy,string collection,string target,string individual,CaptureStatus status,int chance,int? roll,int cost,
            string? play,long admission,long revision,bool wave,bool win,string reason)
        {CaptureId=id;Operation=new OperationId(op);Policy=policy;Collection=collection;Target=target;Individual=individual;Status=status;ChanceBasisPoints=chance;
         RollBasisPoints=roll;AttemptCost=cost;OriginalPlay=play;AdmissionSequence=admission;FileRevision=revision;NextWave=wave;VictoryRequested=win;Reason=reason;}
    }

    public interface ICompanionCaptureApi
    {
        Result<string> RegisterPolicy(CapturePolicy policy);
        Result<Unit> WithdrawPolicy(string qualifiedPolicy);
        Result<IReadOnlyList<CaptureOffer>> PreviewCapture(ScopeRef battle,string qualifiedPolicy);
        /// <summary>The local owner is bound from the current connection. Reuse the intent for retransmission. The ticket reports initial admission only.</summary>
        Result<CaptureRequestReceipt> RequestCapture(CaptureOffer target,Revision expectedCollection,string intentId,string? originalPlay=null);
        Result<CaptureReceipt> GetCapture(string captureId);
        Result<IReadOnlyList<CaptureReceipt>> ListCaptures();
    }
}
