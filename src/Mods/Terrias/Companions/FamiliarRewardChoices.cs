using System;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Rewards;

namespace Terrias.Companions;

internal static class FamiliarRewardChoices
{
    private sealed class Choice
    {
        public int Slot;
        public string Reason="";
        public CoreErrorCode Code;
    }
    internal static Result<Unit> Register(ICoreSession session,ScopeRef runtime,IFamiliarTrainingApi training)
    {
        var hooks=session.GetService<IRegistrationApi>();if(!hooks.IsSuccess)return Result<Unit>.Failure(hooks.Error);
        var rewards=session.GetService<IRewardApi>();if(!rewards.IsSuccess)return Result<Unit>.Failure(rewards.Error);
        const string handler="FamiliarExtraCardChoice";
        var action=hooks.Value.RegisterHandler(new HandlerSpec<Choice>(handler,runtime,"1"),ctx=>
        {
            if(ctx.Args.Reason.Length!=0)return Result<Unit>.Failure(ctx.Args.Code,ctx.Args.Reason);
            var row=rewards.Value.AppendNativeCardChoice(ctx.Staging,"FamiliarVictoryChoice."+ctx.Args.Slot.ToString(CultureInfo.InvariantCulture));
            return row.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(row.Error);
        });
        if(!action.IsSuccess)return Result<Unit>.Failure(action.Error);
        var bound=hooks.Value.RegisterHook(new HookDeclaration("FamiliarVictoryOmen",runtime,handler,"1",new[]{RewardOrigin.Victory.ToString()}),
            BattleRewardPoints.EntriesReady,ctx=>
            {
                if(ctx.Fact.Origin!=RewardOrigin.Victory||ctx.Fact.Battle==null)return Result<StepPlan>.Success(StepPlan.Empty);
                var amount=training.GetRunEffectAmount(ctx.Fact.Adventure,"Terrias/Familiars","BattleRewardExtraChoice");
                var original=amount.IsSuccess?null:amount.Error;
                if(original==null&&amount.Value is <0 or >64)original=new CoreError(CoreErrorCode.InvalidInput,"原使魔奖励的战利品选牌数量超出范围。");
                if(original!=null)
                    return Result<StepPlan>.Success(new StepPlan(PlannedStep.Create("FamiliarChoiceRead",new HandlerRef(handler,"1"),new Choice{Reason=original.Message,Code=original.Code})));
                var steps=Enumerable.Range(1,amount.Value).Select(i=>PlannedStep.Create("FamiliarChoice."+i.ToString(CultureInfo.InvariantCulture),new HandlerRef(handler,"1"),new Choice{Slot=i}));
                return Result<StepPlan>.Success(new StepPlan(steps.ToArray()));
            });
        return bound.IsSuccess?Result<Unit>.Success(Unit.Value):Result<Unit>.Failure(bound.Error);
    }
}
