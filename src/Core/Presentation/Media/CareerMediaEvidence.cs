using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class MediaSkill
        {
            internal Active Active=null!;internal ScopeRef Scope;internal string Skill="",Actor="",Unit="",Operation="";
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
            if(proof==null)return;observingMediaSkill=proof.Previous;
            if(!returned||!Live(proof.Active)||!scopes.IsLive(proof.Scope)||!scopes.ProfileReady||scopes.LocalPlayer.Id!=proof.Actor||RoleTable.Instance==null)return;
            bool cooldown=RoleTable.Instance.SkillTime.TryGetValue(proof.Skill,out int current)&&current>proof.Cooldown;
            if(proof.Applied||cooldown){ConfirmedFormSkill(proof.FormUse);PublishMediaSkill(proof.Scope,proof.Actor,proof.Skill,proof.Operation);}
        }
        private void PublishMediaSkill(ScopeRef scope,string actor,string skill,string operation)
        {
            try{ConfirmedMediaSkill?.Invoke(scope,actor,skill,operation);}
            catch(Exception ex){Diag.For(log, "career.presentation-failed")?.Write(("reason", ex.GetBaseException()));}
        }
    }
}
