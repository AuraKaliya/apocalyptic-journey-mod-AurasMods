using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Combat.Careers;

internal sealed partial class CareerRuleService
{
    internal sealed class ActorCardFrame
    {
        internal ScopeRef Battle;
        internal string Action = "", Deployment = "";
        internal int Step;
        internal ScriptExecutor Executor = null!;
        internal IStatusManager Actor = null!;
        internal IStatusManager[] Allies = Array.Empty<IStatusManager>(), Enemies = Array.Empty<IStatusManager>();
        internal IStatusManager? Target;
        internal Func<bool> Live = null!;
        internal Func<IReadOnlyList<CombatCardView>> Cards = null!;
        internal Func<string,bool,bool> Move = null!;
        internal FieldApplication? Field;
    }
    internal sealed class ActorProgram
    {
        internal string Signature = "";
        internal IReadOnlyList<CareerTargets> ResultTargets=Array.Empty<CareerTargets>();
        internal Func<bool> Available = null!;
        internal Action<ActorCardFrame,CareerMoment> Run = null!;
    }

    internal ActorProgram? CaptureActorCard(string id)
    {
        var rule = declarations.Values.FirstOrDefault(d => d.Spec.ProjectionCards.Contains(id));
        if(rule == null)return null;
        var holders = rule.ActorCards.Where(h => h.Key.IsActive).ToArray();
        if(holders.Length == 0)return null;
        var trigger = FindTrigger(id,false);
        var fieldHolders = trigger?.Rule.Holders.Where(s=>s.IsActive).ToArray();
        bool Available() => holders.Any(h=>h.Key.IsActive) && (fieldHolders == null || fieldHolders.Any(s => s.IsActive));
        void Run(ActorCardFrame frame,CareerMoment moment)
        {
            bool Live() => Available() && frame.Live() && scopes.IsLive(frame.Battle) && ReferenceEquals(frame.Executor.Self,frame.Actor);
            if(!Live())throw new InvalidOperationException("原投影牌的身体、场地或提供者已失效。");
            var active = new Active {Rule=rule,Executor=frame.Executor,Unit=frame.Actor,Battle=frame.Battle};
            var targets = new FieldTargets {Card=frame.Executor,Source=frame.Actor,Selected=frame.Target,
                All=frame.Allies.Concat(frame.Enemies).Distinct().ToArray(),Enemies=frame.Enemies};
            void Dispatch(CareerMoment phase)
            {
                var handler=holders.FirstOrDefault(h=>h.Key.IsActive);
                if(handler.Value==null)throw new InvalidOperationException("原职业牌的执行提供者已经退出。");
                var turn = new Turn(this,active,frame.Executor,phase,id,0,null,handler.Key,Live){ActorFrame=frame,OriginalFieldTargets=targets};
                try { handler.Value(new CareerActorCard(turn)); }
                finally { turn.Closed=true; }
            }
            Dispatch(moment);
            if(moment!=CareerMoment.Card || trigger==null)return;
            if(!Live() || !IsFieldAuthority)throw new InvalidOperationException("原场地写入权已失效。");
            var slot=FieldSlot(frame.Battle);
            var before=slot.State;
            var disposition=FieldChange(before,trigger.Value.Rule,trigger.Value.Trigger,out var after);
            slot.State=after;
            frame.Field=new FieldApplication(frame.Action,frame.Step,id,before,after,disposition,after.Revision);
            if(!ReferenceEquals(before,after)){fieldDirty.Add(frame.Battle);network.ProjectionsChanged();}
            Dispatch(CareerMoment.FieldResolved);
        }
        return new ActorProgram {ResultTargets=rule.Spec.ProjectionResultTargets,Signature=rule.Provider+"/"+rule.Spec.Career+"/"+rule.Spec.Version+"/"+rule.Revision.Value+"/"+trigger?.Rule.Signature+"/"+trigger?.Rule.Version,Available=Available,Run=Run};
    }

    private sealed partial class Turn
    {
        internal ActorCardFrame? ActorFrame;
        private void CheckActorResults(IEnumerable<IStatusManager> units)
        {
            if(ActorFrame!=null&&units.Any(u=>!Aura.Core.Companions.NativeCompanions.IsRoleWriter(u)))
                throw new InvalidOperationException("投影效果需要原身体的即时实值。");
        }
    }
}
