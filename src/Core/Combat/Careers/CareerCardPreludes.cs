using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Combat.Cards;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    // The callback owns one reference while it runs. Each nested selection owns another
    // until its business result is written and the original input request has retired.
    internal sealed class EffectWait
    {
        private Action<bool>? returned;
        private int pending=1;
        internal EffectWait(Action<bool> returned)=>this.returned=returned;
        internal Action<bool> Hold()
        {
            if(returned==null)throw new InvalidOperationException("The original effect has ended.");
            pending++;
            bool released=false;
            return success=>
            {
                if(released)return;
                released=true;
                Return(success);
            };
        }
        internal void Return(bool success)
        {
            if(returned==null||success&&--pending>0)return;
            var signal=returned;
            returned=null;
            signal(success);
        }
        internal bool Active=>returned!=null;
    }

    private bool HasPaidPrelude(CombatCardService.PlayAttempt play) =>
        paidActions.TryGetValue((play.Battle.Scope,play.Battle.Owner.Id,play.Play),out var action)&&action.Actors.Any(a=>a.HandlesPrelude);

    private void CancelPaidAction(Aura.Core.Api.Hosting.ScopeRef scope,Aura.Core.Api.Hosting.OwnerRef owner,string play) =>
        paidActions.Remove((scope,owner.Id,play));

    private bool BeforeCardEffects(CombatCardService.PlayAttempt play,Func<bool> originalLive,Action<bool> complete)
    {
        var scope=play.Battle.Scope;
        var player=play.Battle.Owner;
        if(!paidActions.TryGetValue((scope,player.Id,play.Play),out var action))return false;
        var actors=action.Actors.Where(a=>a.HandlesPrelude).OrderBy(a=>a.Rule.Rule.Provider,StringComparer.Ordinal)
            .ThenBy(a=>a.Rule.Rule.Spec.Career,StringComparer.Ordinal).ToArray();
        if(actors.Length==0)return false;
        bool Original()=>originalLive()&&scopes.IsLive(scope)&&scopes.LocalPlayer.Equals(player)&&
            ReferenceEquals(action.Role,RoleTable.Instance)&&ReferenceEquals(action.Fight,FightManager.Instance)&&
            ReferenceEquals(action.Body,FightPlayer.Instance?.Status)&&action.Physical==play.Cost.InstanceId;
        int index=0;
        bool finished=false,success=false;
        void Advance(bool valid)
        {
            if(finished)return;
            if(!valid||!Original()||index==actors.Length)
            {
                finished=true;
                success=valid&&index==actors.Length&&Original();
                complete(success);
                return;
            }
            var actor=actors[index++];
            bool Live()=>Original()&&!actor.Rule.Ended&&actor.Source.IsActive&&
                ReferenceEquals(actor.Executor.Self,action.Body)&&ReferenceEquals(actor.Executor.dataConfig,action.Role.Career);
            if(!Live()){Advance(false);return;}
            var wait=new EffectWait(Advance);
            var turn=new Turn(this,actor.Rule,actor.Executor,CareerMoment.BeforeCardEffects,action.Definition,action.Debit,
                action.Tags,actor.Source,()=>wait.Active&&Live()){OriginalCareer=actor.OriginalCareer,PaidRound=action.PlayerTurn,Prelude=wait,
                    frozenTradeAction=play.Play,frozenTradePhysical=play.Cost.InstanceId,PreludeQuote=play.Cost};
            bool applied=false;
            try { using var cause=play.Cause.Enter(); actor.Run(turn); applied=true; }
            catch(Exception error)
            {
                Diag.For(log,"career.card-prelude-failed")?.Write(("play",play.Play),("provider",actor.Rule.Rule.Provider),
                    ("reason",error.GetBaseException()));
            }
            finally { turn.Closed=true; }
            wait.Return(applied);
        }
        Advance(true);
        return !finished||!success;
    }
}
