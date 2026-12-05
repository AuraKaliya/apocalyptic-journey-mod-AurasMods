using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Effects;

namespace Aura.Core.Combat.Effects
{
    /// <summary>A single call from an original status script to the actual native direct-health consumer.</summary>
    internal sealed class OriginalStatusResolution
    {
        internal readonly CombatSettlement Settlement;
        internal readonly StatusManager Holder;
        internal readonly int Stacks;
        private readonly List<Action> complete=new List<Action>();
        private readonly Action<string> log;
        internal OriginalStatusResolution(CombatSettlement settlement,StatusManager holder,int stacks,Action<string> log)
        {Settlement=settlement;Holder=holder;Stacks=stacks;this.log=log;}
        internal void WhenCompleted(Action continuation)=>complete.Add(continuation);
        internal void Complete()
        {
            foreach(var action in complete)
            {
                try{action();}
                catch(Exception error){log("event=combat.status-followup-unavailable operation="+Settlement.Operation.Value+" reason="+error.GetBaseException().Message);}
            }
            complete.Clear();
        }
    }

    internal sealed partial class CombatEffectsService
    {
        internal event Func<CombatHostUnit,Action<CombatSettlement>?>? OriginalEnemyRetiring;
        internal Action<CombatSettlement>? CaptureEnemyDefeat(CombatHostUnit before)
        {
            var observers=OriginalEnemyRetiring;if(observers==null)return null;
            var confirmed=new List<Action<CombatSettlement>>();
            foreach(Func<CombatHostUnit,Action<CombatSettlement>?> watch in observers.GetInvocationList())
                try{var finish=watch(before);if(finish!=null)confirmed.Add(finish);}
                catch(Exception ex){log("event=combat.enemy-before-removal-observer-failed reason="+ex.GetBaseException().Message);}
            return result=>{foreach(var finish in confirmed)try{finish(result);}catch(Exception ex){log("event=combat.enemy-after-removal-observer-failed original="+result.Operation+" reason="+ex.GetBaseException().Message);}};
        }
        internal event Action<OriginalStatusResolution>? OriginalStatusStarted;
        internal OriginalStatusResolution? ObserveOriginalStatus(ScriptExecutor executor,StatusManager holder,CombatSettlement settlement)
        {
            if(OriginalStatusStarted==null||holder==null||string.IsNullOrEmpty(settlement.Source.DefinitionId))return null;
            var buff=holder.GetBuff(settlement.Source.DefinitionId);
            if(buff?.buffConfig==null||buff.buffConfig.Level<1||!ReferenceEquals(buff.scriptExecutor,executor))return null;
            var observation=new OriginalStatusResolution(settlement,holder,buff.buffConfig.Level,log);
            foreach(Action<OriginalStatusResolution> handler in OriginalStatusStarted.GetInvocationList())
            {
                try{handler(observation);}
                catch(Exception error){log("event=combat.status-observer-unavailable operation="+settlement.Operation.Value+" reason="+error.GetBaseException().Message);}
            }
            return observation;
        }
    }
}
