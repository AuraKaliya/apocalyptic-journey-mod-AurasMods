using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        // Either the handler or its selected queue item may finish first. Both belong to one invocation.
        internal sealed class SkillCompletion
        {
            private bool returned,closed,completed,settled;
            internal bool Deferred { get; private set; }
            internal bool Defer()
            {
                if(Deferred||closed)return false;
                return Deferred=true;
            }
            internal bool Return(bool success,bool immediateEvidence)
            {
                if(closed)return false;
                closed=true;returned=success;
                return returned&&(Deferred?completed:immediateEvidence);
            }
            internal bool Settle(bool success)
            {
                if(!Deferred||settled)return false;
                settled=true;completed=success;
                return completed&&returned;
            }
        }
        private sealed class MediaSkill
        {
            internal Active Active=null!;internal ScopeRef Scope;internal string Skill="",Actor="",Unit="",Operation="";
            internal readonly SkillCompletion Completion=new();
            internal int Cooldown;internal bool Applied;internal MediaSkill? Previous;internal FormSkillUse? FormUse;
        }
        private MediaSkill? observingMediaSkill;
        internal event Action<ScopeRef,string,string,string>? ConfirmedMediaSkill;
        internal bool HandlesMediaSkill(string skill)=>declarations.Values.Any(d=>d.Spec.Skills.Contains(skill));
        private MediaSkill? BeginMediaSkill(Active actor,CareerMoment moment,string skill)
        {
            var scope=actor.Battle??cards.Current;
            if(ConfirmedMediaSkill==null||moment!=CareerMoment.Skill||actor.Rule.Spec.PartyHandSkill==skill||!scope.HasValue||!scopes.ProfileReady||RoleTable.Instance==null)return null;
            var proof=new MediaSkill{Scope=scope.Value,Actor=scopes.LocalPlayer.Id,Unit=actor.Unit.InstanceId,Skill=skill,Active=actor,Previous=observingMediaSkill,
                Cooldown=RoleTable.Instance.SkillTime.TryGetValue(skill,out int current)?current:0,Operation="career-skill/"+Guid.NewGuid().ToString("N"),
                FormUse=OriginalFormSkill(scope.Value,scopes.LocalPlayer.Id,skill)};
            observingMediaSkill=proof;return proof;
        }
        internal void ObserveMediaSettlement(CombatSettlement receipt)
        {
            var proof=observingMediaSkill;
            if(proof!=null&&OriginalSkillEffect(receipt,proof.Scope,proof.Skill,proof.Unit))proof.Applied=true;
        }
        internal static bool OriginalSkillEffect(CombatSettlement effect,ScopeRef scope,string skill,string unit)=>
            effect.Outcome==CombatOutcome.Applied&&effect.Target.Battle.Equals(scope)&&effect.Source.Executor?.InstanceId==unit&&
            effect.Source.DefinitionId==skill&&(effect.HealthLost>0||effect.ShieldAbsorbed>0||effect.EffectiveHeal>0||effect.ShieldGained>0||effect.BuffDelta!=0);
        private void EndMediaSkill(MediaSkill? proof,bool returned)
        {
            if(proof==null)return;
            observingMediaSkill=proof.Previous;proof.Previous=null;
            bool cooldown=!proof.Completion.Deferred&&RoleTable.Instance!=null&&
                RoleTable.Instance.SkillTime.TryGetValue(proof.Skill,out int current)&&current>proof.Cooldown;
            if(proof.Completion.Return(returned,proof.Applied||cooldown))ConfirmOriginalSkill(proof);
        }
        private void ConfirmOriginalSkill(MediaSkill proof)
        {
            if(!Live(proof.Active)||!scopes.IsLive(proof.Scope)||!scopes.ProfileReady||
               scopes.LocalPlayer.Id!=proof.Actor||RoleTable.Instance==null||proof.Active.Unit.InstanceId!=proof.Unit)return;
            ConfirmedFormSkill(proof.FormUse);
            PublishMediaSkill(proof.Scope,proof.Actor,proof.Skill,proof.Operation);
        }
        private void PublishMediaSkill(ScopeRef scope,string actor,string skill,string operation)
        {
            try{ConfirmedMediaSkill?.Invoke(scope,actor,skill,operation);}
            catch(Exception ex){Diag.For(log, "career.presentation-failed")?.Write(("reason", ex.GetBaseException()));}
        }
    }
}
