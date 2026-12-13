using Aura.Core.Api.Capabilities;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Operations;

namespace Terrias.Roles;

internal sealed partial class LoneerMorning
{
    private static readonly CapabilityKey<CombatCardView,bool> Eligible =
        new("Terrias",CapabilityKind.Condition,"Guidance.CanGuide");
    private static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> Candidates =
        new("Terrias",CapabilityKind.Query,"Guidance.GetCandidates");

    internal static readonly CapabilityDescriptor Eligibility = new(Eligible,CapabilityDomain.Careers,
        "判断实牌能否指引",CapabilityLevel.Mechanism);
    internal static readonly CapabilityDescriptor CandidateQuery = new(Candidates,CapabilityDomain.Careers,
        "获取可指引实牌（本人抽牌堆与弃牌堆的所有合法实牌）",CapabilityLevel.Business,ImplementationKind.Composite,source:GameCapabilities.Cards.GetZones);

    // Both projections and the live choice router use CanGuide. The legal pool is every real card in this
    // player's draw pile and discard pile; derived, guidance, overture and witch star score cards are not
    // excluded. Never replace the router's refreshable offer, cancellation policy or actor-specific snapshot
    // with a precomputed list.
    private static Result<Unit> PublishGuidance(IBusinessCapabilities directory)
    {
        var condition=directory.RegisterRead<CombatCardView,bool>(Eligibility,c=>Result<bool>.Success(CanGuide(c)));
        if(!condition.IsSuccess)return Result<Unit>.Failure(condition.Error);
        var candidates=directory.Project<CardZoneInput,CardZoneSnapshot,CardSelectionSnapshot>(CandidateQuery,GameCapabilities.Cards.GetZones,FilterCandidates);
        return candidates.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(candidates.Error);
    }

    private static Result<CardSelectionSnapshot> FilterCandidates(CardZoneSnapshot zones) =>
        Result<CardSelectionSnapshot>.Success(CardSelectionSnapshot.FromZones(zones,CanGuide));
}
