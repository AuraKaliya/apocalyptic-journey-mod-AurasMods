using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions;

/// <summary>Once per original player turn, a committed physical card admits a roll from the player's enabled packs.</summary>
public sealed class FamiliarPaidHandRule
{
    public string Plan { get; }
    public string EffectKind { get; }
    public string Version { get; }
    public string Marker { get; }
    public string MatchTag { get; }
    public int MaximumCostOffset { get; }
    public int MinimumRarity { get; }
    public int MaximumRarity { get; }
    public string ExcludedTag { get; }
    public string GrantedTag { get; }
    public int GrantedCost { get; }

    public FamiliarPaidHandRule(string plan, string effectKind, string version, string marker, string matchTag,
        int maximumCostOffset, int minimumRarity, int maximumRarity, string excludedTag, string grantedTag, int grantedCost)
    {
        Plan = plan; EffectKind = effectKind; Version = version; Marker = marker; MatchTag = matchTag;
        MaximumCostOffset = maximumCostOffset; MinimumRarity = minimumRarity; MaximumRarity = maximumRarity;
        ExcludedTag = excludedTag; GrantedTag = grantedTag; GrantedCost = grantedCost;
    }
}

public interface IFamiliarPaidHandApi
{
    Result<Revision> RegisterPaidHand(FamiliarPaidHandRule rule, Revision? expected = null);
    Result<Unit> WithdrawPaidHand(string plan, string effectKind, Revision expected);
}
