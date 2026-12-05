namespace Aura.Core.Api.Companions;

/// <summary>Combat benefits of a player's original run selection, on a confirmed hit against an enemy.</summary>
public enum FamiliarHitBenefit
{
    FirstHitAddsStatus,
    FirstHitEchoPercent,
    EchoByAttackerStatus
}

public sealed class FamiliarHitRule
{
    public string Plan {get;}
    public string EffectKind {get;}
    public string Version {get;}
    public FamiliarHitBenefit Benefit {get;}
    /// <summary>Native damage type for a damage echo. The status identifier and amount come from the chosen trait.</summary>
    public string DamageType {get;}
    public FamiliarHitRule(string plan,string effectKind,string version,FamiliarHitBenefit benefit,string damageType="")
    {Plan=plan;EffectKind=effectKind;Version=version;Benefit=benefit;DamageType=damageType;}
}
