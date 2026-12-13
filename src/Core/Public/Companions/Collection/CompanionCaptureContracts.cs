using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    public enum CaptureStatus { CheckingCollection, AwaitingIndividual, AwaitingRetirement, ReleasingSlot, RollFailed, Rejected, Captured, NeedsReconciliation }

    public enum CaptureRetirementMode { RemoveOriginal, GuardedNativeDeath, AdaptedNativeDeath, Captured }

    /// <summary>Captured retires one living unit without invoking death or revival. The encounter owns the next wave and victory.</summary>
    public sealed class CaptureTerminalProfile
    {
        public string Enemy {get;}
        public string Variant {get;}
        public CaptureRetirementMode Mode {get;}
        public IReadOnlyList<string> SuppressSuccessors {get;}
        public string? DictionaryEntry {get; private set;}
        public CaptureTerminalProfile WithDictionaryEntry(string entry)=>
            new CaptureTerminalProfile(Enemy,Variant,Mode,SuppressSuccessors){DictionaryEntry=entry};
        public CaptureTerminalProfile(string enemy,string variant,CaptureRetirementMode mode,IEnumerable<string>? suppressSuccessors=null)
        {Enemy=enemy;Variant=variant;Mode=mode;SuppressSuccessors=Array.AsReadOnly((suppressSuccessors??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(x=>x,StringComparer.Ordinal).ToArray());}
    }
    /// <summary>With no terminal profiles the original explicitly named form uses the ordinary removal path. Additional attempt points belong to this player, policy and battle.</summary>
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
        public IReadOnlyList<CaptureTerminalProfile> TerminalProfiles {get; private set;}=Array.Empty<CaptureTerminalProfile>();
        public bool RequireOriginalArtwork {get; private set;}
        public bool RequireOwnerDictionaryUnlock {get; private set;}
        public CapturePolicy(string localId,string collection,string enemy,int baseChance,int missingHpBonus=0,string? variant=null,
            int attemptPoints=0,int successCost=0,int failureCost=0,string? requiredCard=null)
        {LocalId=localId;Collection=collection;Enemy=enemy;Variant=variant??enemy;BaseChance=baseChance;MissingHpBonus=missingHpBonus;
         AttemptPoints=attemptPoints;SuccessCost=successCost;FailureCost=failureCost;RequiredCard=requiredCard;}
        public CapturePolicy WithTerminalProfiles(IEnumerable<CaptureTerminalProfile> profiles,bool requireOriginalArtwork=true,bool requireOwnerDictionaryUnlock=true)
        {
            return new CapturePolicy(LocalId,Collection,Enemy,BaseChance,MissingHpBonus,Variant,AttemptPoints,SuccessCost,FailureCost,RequiredCard)
            {TerminalProfiles=Array.AsReadOnly(profiles.OrderBy(p=>p?.Enemy,StringComparer.Ordinal).ThenBy(p=>p?.Variant,StringComparer.Ordinal).ToArray()),RequireOriginalArtwork=requireOriginalArtwork,RequireOwnerDictionaryUnlock=requireOwnerDictionaryUnlock};
        }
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
        public int? OriginalEffectStep {get;}
        public int? AdmissionHp {get;}
        public int? AdmissionMaxHp {get;}
        public long AdmissionSequence { get; }
        public long FileRevision { get; }
        public bool NextWave { get; }
        public bool VictoryRequested { get; }
        public string Reason { get; }
        internal CaptureReceipt(string id,string op,string policy,string collection,string target,string individual,CaptureStatus status,int chance,int? roll,int cost,
            string? play,long admission,long revision,bool wave,bool win,string reason,int? effect=null,int? hp=null,int? maxHp=null)
        {CaptureId=id;Operation=new OperationId(op);Policy=policy;Collection=collection;Target=target;Individual=individual;Status=status;ChanceBasisPoints=chance;
         RollBasisPoints=roll;AttemptCost=cost;OriginalPlay=play;AdmissionSequence=admission;FileRevision=revision;NextWave=wave;VictoryRequested=win;Reason=reason;
         OriginalEffectStep=effect;AdmissionHp=hp;AdmissionMaxHp=maxHp;}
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
    public interface ICapturePolicyUpdates
    {
        Result<string> UpdatePolicy(CapturePolicy original,CapturePolicy current);
    }
    public static class CapturePolicyUpdates
    {
        public static Result<string> UpdatePolicy(this ICompanionCaptureApi api,CapturePolicy original,CapturePolicy current)
            =>api is ICapturePolicyUpdates updates?updates.UpdatePolicy(original,current):Result<string>.Failure(CoreErrorCode.CapabilityUnavailable,"当前运行时未提供捕获声明更新。");
    }
}
