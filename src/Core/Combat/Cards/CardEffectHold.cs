using System;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Cards;

internal sealed partial class NativeCombatCards
{
    internal CombatCardService.PlayAttempt? OriginalPaidEffect(ScriptExecutor executor)
    {
        if(originalDelayed is {} late&&ReferenceEquals(late.Script,executor))return late.Paid;
        var current=Active();
        return current?.Item!=null&&ReferenceEquals(current.Item.scriptExecutor,executor)?current.Play:null;
    }
}

internal sealed partial class CombatCardService
{
    private CardEffectHold? resumingEffect;
    internal sealed class CardEffectHold
    {
        private readonly CombatCardService world;
        internal readonly PlayAttempt Paid;
        internal readonly string Step;
        internal readonly int Number;
        internal readonly ScriptExecutor Executor;
        private bool returned;
        internal CardEffectHold(CombatCardService world,PlayAttempt paid,string step,int number,ScriptExecutor executor)
        {this.world=world;Paid=paid;Step=step;Number=number;Executor=executor;}
        internal bool IsActive=>!returned&&world.Current.Equals(Paid.Battle.Scope)&&Paid.PreludeFailure==null;
        internal void Run(Action run)
        {
            if(!IsActive)
                throw new InvalidOperationException("原付款牌效或战斗已结束。");
            var prior=world.resumingEffect;var previous=(executingPlay,executingStep);
            using var cause=Paid.Cause.Enter();
            try{world.resumingEffect=this;world.EndEffect((Paid.Play,Step));run();}
            finally{world.EndEffect(previous);world.resumingEffect=prior;}
        }
        internal void Return(string? failure=null)
        {
            if(returned)return;
            returned=true;
            world.ReturnOriginalEffect(this,failure);
        }
    }
    internal CardEffectHold? HoldOriginalEffect(ScopeRef battle,OwnerRef player,ScriptExecutor executor,string definition)
    {
        if(CurrentEffectStep is not string step)return null;
        var paid=resumingEffect is {} parent&&parent.Step==step&&ReferenceEquals(parent.Executor,executor)?
            parent.Paid:(Source as NativeCombatCards)?.OriginalPaidEffect(executor);
        if(paid==null||!paid.Paid||paid.Settled||paid.PreludeFailure!=null||paid.Definition!=definition||paid.Play!=CurrentPlayId||
            !paid.Battle.Scope.Equals(battle)||!paid.Battle.Owner.Equals(player))return null;
        int number=paid.Steps.IndexOf(step)+1;
        if(number==0)return null;
        paid.Continuations.TryGetValue(step,out int count);
        paid.Continuations[step]=count+1;
        return new CardEffectHold(this,paid,step,number,executor);
    }
    private void ReturnOriginalEffect(CardEffectHold hold,string? failure)
    {
        var paid=hold.Paid;string step=hold.Step;
        int count=paid.Continuations[step]-1;
        if(count==0)paid.Continuations.Remove(step);else paid.Continuations[step]=count;
        if(!Current.Equals(paid.Battle.Scope))return;
        if(failure!=null)
        {
            paid.DelayedFault=true;
            CancelPaidAction(paid,failure);
        }
        if(count==0&&paid.PreludeFailure==null&&paid.Successful.Contains(hold.Number))
        {
            var prior=(executingPlay,executingStep);
            try{EndEffect((paid.Play,step));ReportEffectReturn(paid,step);}
            finally{EndEffect(prior);}
        }
        Settle(paid);
    }
}
