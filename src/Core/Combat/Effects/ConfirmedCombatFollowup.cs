using System;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Effects;

internal sealed partial class CombatEffectsService
{
    internal Result<CombatSettlement> RunConfirmedFollowup(CombatSettlement parent,string original,CombatEffectKind kind,
        string source,string type,int amount)
    {
        var scope=parent.Target.Battle;
        if(!core.IsAuthority||!CurrentBattle.Equals(scope)||parent.Source.Executor==null||!battles.TryGetValue(scope,out var battle)||
            !battle.Results.TryGetValue(parent.Operation,out var roots)||!roots.Contains(parent))
            return Fail<CombatSettlement>(CoreErrorCode.ScopeClosed,"房主的原结算或双方身体已经结束。");
        var order=new OperationId(original);var step=new StepId(original+"/effect");
        if(battle.Results.TryGetValue(order,out var prior)&&prior.FirstOrDefault(s=>s.Step.Equals(step)) is CombatSettlement complete)
            return Result<CombatSettlement>.Success(complete);
        var request=new CombatEffectRequest(kind,parent.Source.Executor,parent.Target,source,amount,type,parent.Operation.Value+"/"+parent.Step.Value);
        var allowed=Validate(battle,request);
        if(!allowed.IsSuccess)return Result<CombatSettlement>.Failure(allowed.Error);
        Run(battle,order,new[]{new Planned(request,step,parent.Step,Array.Empty<string>())});
        if(battle.Results.TryGetValue(order,out var outcome)&&outcome.FirstOrDefault(s=>s.Step.Equals(step)) is CombatSettlement result)
            return Result<CombatSettlement>.Success(result);
        return Fail<CombatSettlement>(CoreErrorCode.NeedsReconciliation,"该具名原伤害续步尚缺实际结果。");
    }
}
