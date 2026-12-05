namespace Aura.Core.Api.Companions;

/// <summary>Maps one named effect in the provider's training catalogue to the original battle winner's adventure gold.</summary>
public sealed class FamiliarVictoryGoldRule
{
    public string Plan {get;}
    public string EffectKind {get;}
    public string Version {get;}
    public FamiliarVictoryGoldRule(string plan,string effectKind,string version){Plan=plan;EffectKind=effectKind;Version=version;}
}
