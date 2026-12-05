using Aura.Core.Api.Companions;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;

namespace Terrias.Companions;

internal static class SpiritCapture
{
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
    {
        var collections=session.GetService<ICompanionCollectionApi>();var captures=session.GetService<ICompanionCaptureApi>();
        var content=session.GetService<IContentApi>();var rewards=session.GetService<IRewardApi>();var hooks=session.GetService<IRegistrationApi>();
        if(!collections.IsSuccess)return Result<Unit>.Failure(collections.Error);
        if(!captures.IsSuccess)return Result<Unit>.Failure(captures.Error);
        if(!content.IsSuccess)return Result<Unit>.Failure(content.Error);
        if(!rewards.IsSuccess)return Result<Unit>.Failure(rewards.Error);
        if(!hooks.IsSuccess)return Result<Unit>.Failure(hooks.Error);
        // The historic warehouse has no separate hard cap on the number of stored individuals.
        var collection=collections.Value.RegisterCollection(new CompanionCollectionDefinition("Spirits",int.MaxValue,6));
        if(!collection.IsSuccess)return Result<Unit>.Failure(collection.Error);
        var card=content.Value.RegisterContent(new ContentDefinition("SpiritBall",ContentKind.Card,packageRow:new NativeTableRow("SpiritBall","Ball")));
        if(!card.IsSuccess)
        {
            var table=content.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
            if(card.Error.Code==CoreErrorCode.SourceUnavailable&&table.IsSuccess&&table.Value.Rows.Count==0)return Result<Unit>.Success(Unit.Value);
            return Result<Unit>.Failure(card.Error);
        }
        var definition=content.Value.ResolveContent(new DefinitionId(session.Provider,ContentKind.Card,"SpiritBall"),runtime);
        if(!definition.IsSuccess)return Result<Unit>.Failure(definition.Error);
        var native=definition.Value.NativeId;if(string.IsNullOrEmpty(native))return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"The native Spirit Ball card is unavailable.");
        foreach(var enemy in new[]{"enemy_10001","enemy_10002","enemy_10003","enemy_10004","enemy_10005","enemy_10008"})
        {
            var rule=captures.Value.RegisterPolicy(new CapturePolicy("SpiritBall."+enemy,collection.Value.Collection,enemy,1000,8000,requiredCard:native));
            if(!rule.IsSuccess)return Result<Unit>.Failure(rule.Error);
        }
        var pool=rewards.Value.RegisterRewardPool(runtime,new RewardPoolSpec("SpiritBall",new[]{new WeightedRewardCard(native!,1)}));
        if(!pool.IsSuccess)return Result<Unit>.Failure(pool.Error);
        var handler=hooks.Value.RegisterHandler(new HandlerSpec<string>("OfferSpiritBall",runtime,"1"),ctx=>
        {
            var entry=rewards.Value.AppendReward(ctx.Staging,"SpiritBall",new RewardEntrySpec(RewardEntryKind.CardChoice,poolId:"SpiritBall",label:"精灵球 · Terrias"));
            return entry.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(entry.Error);
        });
        if(!handler.IsSuccess)return Result<Unit>.Failure(handler.Error);
        var registered=hooks.Value.RegisterHook(new HookDeclaration("VictorySpiritBall",runtime,"OfferSpiritBall","1",new[]{RewardOrigin.Victory.ToString()}),BattleRewardPoints.EntriesReady,
            ctx=>Result<StepPlan>.Success(ctx.Fact.Origin==RewardOrigin.Victory?new StepPlan(PlannedStep.Create("SpiritBall",new HandlerRef("OfferSpiritBall","1"),"SpiritBall")):StepPlan.Empty));
        return registered.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(registered.Error);
    }
}
