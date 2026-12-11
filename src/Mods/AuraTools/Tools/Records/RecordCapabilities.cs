using Aura.Core.Api.Capabilities;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;

namespace AuraTools.Presentation;

internal static class RecordCapabilities
{
    internal static readonly CapabilityKey<ContributionSummary,string?> Score =
        new("AuraTools",CapabilityKind.Query,"Records.CalculateMvp");
    internal static readonly CapabilityDescriptor Ranking = new(Score,CapabilityDomain.Analysis,
        "按冒险贡献证据计算 MVP",CapabilityLevel.Business);

    internal static Result<CapabilityCall<ContributionSummary,string?>> Register(IBusinessCapabilities directory)
    {
        var registered=directory.RegisterRead<ContributionSummary,string?>(Ranking,
            summary=>Result<string?>.Success(DamageHistoryScore.Mvp(summary)));
        return registered.IsSuccess ? directory.Bind(Score) : Result<CapabilityCall<ContributionSummary,string?>>.Failure(registered.Error);
    }
}
