using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;

namespace Terrias.Companions;

internal static class SpiritVictoryRewards
{
    internal const string Pack="Terrias_terrias_cardpack_more_dimensions";

    internal static Result<StepPlan> Offer(IContentApi content,RewardSnapshot reward,string entry,string handler)
    {
        if(reward.Origin!=RewardOrigin.Victory)return Result<StepPlan>.Success(StepPlan.Empty);
        var pack=content.ResolveNative(ContentKind.CardPack,Pack,reward.Scope);
        if(!pack.IsSuccess||pack.Value.IsLocalPackEnabled!=true)return Result<StepPlan>.Success(StepPlan.Empty);
        return Result<StepPlan>.Success(new StepPlan(PlannedStep.Create(entry,new HandlerRef(handler,"1"),entry)));
    }
}
