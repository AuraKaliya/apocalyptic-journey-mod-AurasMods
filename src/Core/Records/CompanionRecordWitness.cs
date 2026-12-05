using System;
using System.Linq;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Companions
{
    internal sealed partial class CompanionProjectionService
    {
        internal event Action<ScopeRef,string>? OriginalRecordSlot;
        internal event Action<ScopeRef,string,string,CompanionActionFact>? VerifiedDamageOwner;
        internal void ConfirmDamageOwner(ScopeRef battle,string operation,string step,CompanionActionFact action)
            =>VerifiedDamageOwner?.Invoke(battle,operation,step,action);
        internal static CompanionActionFact? SendingRecordAction(string instance)=>
            currentAction?.Unit.InstanceId==instance?currentAction:null;

        internal CombatTeam RecordTargetSide(CombatUnitRef target,CombatTeam nativeSide)
        {
            if(activeCall?.Sides!=null&&FightManager.Instance?.statuses!=null&&
                FightManager.Instance.statuses.TryGetValue(target.InstanceId,out var status)&&activeCall.Sides.TryGetValue(status,out var side))return side;
            return actors.TryGetValue((target.Battle,target.InstanceId),out var row)&&Same(row.Unit,target)&&!row.Data.Retired
                ?row.Data.Side:nativeSide;
        }
        internal bool RequiresOriginalAction(CombatUnitRef unit)=>
            actors.TryGetValue((unit.Battle,unit.InstanceId),out var actor)&&Same(actor.Unit,unit)||
            actions.Values.Any(f=>Same(f.Unit,unit));

        internal CompanionActionFact? ConfirmedRecordAction(CombatUnitRef unit,string action,string executor,string card,string roomId,long generation)
        {
            var key=(unit.Battle,action);
            if(!expectedReports.TryGetValue(key,out var witness)||witness.Room!=roomId||witness.Membership!=generation||
                witness.Native!=unit.InstanceId||witness.Executor!=executor||witness.Card!=card||
                !reports.TryGetValue(key,out var report)||report.Skipped||report.Token!=witness.Token||report.Slot!=witness.Slot||
                !actions.TryGetValue(key,out var fact)||!Same(fact.Unit,unit))return null;
            return fact;
        }
    }
}
