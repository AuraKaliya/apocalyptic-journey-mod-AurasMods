#nullable enable
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;

namespace Terrias.Rewards
{
    internal static class FieldNotesReward
    {
        internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime)
        {
            var content = session.GetService<IContentApi>();
            var rewards = session.GetService<IRewardApi>();
            var hooks = session.GetService<IRegistrationApi>();
            if (!content.IsSuccess) return Result<Unit>.Failure(content.Error);
            if (!rewards.IsSuccess) return Result<Unit>.Failure(rewards.Error);
            if (!hooks.IsSuccess) return Result<Unit>.Failure(hooks.Error);
            var added = content.Value.RegisterContent(new ContentDefinition("Survey",ContentKind.Card,
                packageRow:new NativeTableRow("FieldNotes","Survey")));
            if (!added.IsSuccess)
            {
                // The headless Core has no native tables. A running game with tables reports a missing published row.
                var table = content.Value.GetCardTable(new ContentQuery(runtime,ContentKind.Card));
                if (added.Error.Code == CoreErrorCode.SourceUnavailable && table.IsSuccess && table.Value.Rows.Count == 0)
                    return Result<Unit>.Success(Unit.Value);
                return Result<Unit>.Failure(added.Error);
            }
            var card = content.Value.ResolveContent(new DefinitionId(session.Provider,ContentKind.Card,"Survey"),runtime);
            if (!card.IsSuccess) return Result<Unit>.Failure(card.Error);
            if (card.Value.NativeId == null) return Result<Unit>.Failure(CoreErrorCode.SourceUnavailable,"Field notes has no native card identity.");
            var pool = rewards.Value.RegisterRewardPool(runtime,new RewardPoolSpec("FieldNotes",
                new[] {new WeightedRewardCard(card.Value.NativeId,1)},refreshes:1));
            if (!pool.IsSuccess) return Result<Unit>.Failure(pool.Error);
            var handler = hooks.Value.RegisterHandler(new HandlerSpec<string>("OfferFieldNotes",runtime,"1"),ctx =>
            {
                var row = rewards.Value.AppendReward(ctx.Staging,"FieldNotes",new RewardEntrySpec(RewardEntryKind.CardChoice,
                    poolId:"FieldNotes",label:"战地手记 · Terrias"));
                return row.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(row.Error);
            });
            if (!handler.IsSuccess) return Result<Unit>.Failure(handler.Error);
            var contribution = hooks.Value.RegisterHook(new HookDeclaration("VictoryFieldNotes",runtime,"OfferFieldNotes","1",
                new[]{RewardOrigin.Victory.ToString()}),BattleRewardPoints.EntriesReady,ctx =>
                Result<StepPlan>.Success(ctx.Fact.Origin == RewardOrigin.Victory ?
                    new StepPlan(PlannedStep.Create("FieldNotes",new HandlerRef("OfferFieldNotes","1"),"FieldNotes")) : StepPlan.Empty));
            return contribution.IsSuccess ? Result<Unit>.Success(Unit.Value) : Result<Unit>.Failure(contribution.Error);
        }
    }
}
