using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Companions;

public enum FamiliarRecoveryKind { UnusedAtOpening, AfterRevival }

/// <summary>Uses the real local player's departure, native revival or opening and original body. The opening option checks the real role field and original status.</summary>
public sealed class FamiliarRecoveryRule
{
    public string Plan {get;}
    public string EffectKind {get;}
    public string Version {get;}
    public FamiliarRecoveryKind Kind {get;}
    public string SourceStatus {get;}
    public string ConsumedField {get;}
    public string ConsumedValue {get;}
    public IReadOnlyList<string> ProtectedStatuses {get;}
    public string SourceBlessing {get;}
    public string OriginalGrant {get;}
    public int OriginalAmount {get;}
    public FamiliarRecoveryRule(string plan,string effectKind,string version,FamiliarRecoveryKind kind,string sourceStatus="",string consumedField="",string consumedValue="",IEnumerable<string>? protectedStatuses=null,
        string sourceBlessing="",string originalGrant="",int originalAmount=0)
    {
        Plan=plan;EffectKind=effectKind;Version=version;Kind=kind;SourceStatus=sourceStatus;ConsumedField=consumedField;ConsumedValue=consumedValue;
        ProtectedStatuses=Array.AsReadOnly((protectedStatuses??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(s=>s,StringComparer.Ordinal).ToArray());
        SourceBlessing=sourceBlessing;OriginalGrant=originalGrant;OriginalAmount=originalAmount;
    }
}
