namespace Aura.Core.Api.Companions;

public enum FamiliarStatusReactionKind
{
    MultiplyOriginalGrant, FirstResolutionEachTurn, TransferAtDefeat
}

/// <summary>Maps a selected departure effect to an original enemy status resolution or a confirmed native defeat.</summary>
public sealed class FamiliarStatusReaction
{
    public string Plan {get;}
    public string EffectKind {get;}
    public string Version {get;}
    public FamiliarStatusReactionKind Rule {get;}
    public string ObservedStatus {get;}
    public string GrantedStatus {get;}
    public string OriginalGrant {get;}
    public FamiliarStatusReaction(string plan,string effectKind,string version,FamiliarStatusReactionKind rule,string observedStatus,string grantedStatus,string originalGrant="")
    {Plan=plan;EffectKind=effectKind;Version=version;Rule=rule;ObservedStatus=observedStatus;GrantedStatus=grantedStatus;OriginalGrant=originalGrant;}
}
