using System;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Companions;
using Aura.Core.Combat.Careers;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class FamiliarSelectionService
{
    private static bool ValidOpeningOptions(FamiliarTraitBinding rule)
    {
        if(rule.Benefit!=FamiliarOpeningBenefit.RandomPersonal)return rule.Options.Count==0;
        return rule.Options.Count is >=1 and <=32&&rule.Options.All(o=>o!=null&&Enum.IsDefined(typeof(FamiliarPersonalBenefit),o.Benefit)&&
            o.Amount>0&&o.Amount<=100000&&(o.Benefit==FamiliarPersonalBenefit.Status?Key(o.Definition):o.Definition=="")&&
            (o.Benefit!=FamiliarPersonalBenefit.PercentHealing||o.Amount<=100));
    }
    private bool IssueOpening(FamiliarFight field,OriginalFamiliar owner,CareerRuleService.OriginalBody body,OpeningBinding binding,
        JToken effect,string definition,int amount,string order)
    {
        string Source(string id)=>owner.OpeningSources.TryGetValue((binding.Key,id),out var proof)?proof:"";
        switch(binding.Spec.Benefit)
        {
            case FamiliarOpeningBenefit.Status:return benefits.DeliverOpening(body,RankBenefit.Buff,definition,amount,order,Source(definition));
            case FamiliarOpeningBenefit.Shield:return benefits.DeliverOpening(body,RankBenefit.Shield,"",amount,order,"");
            case FamiliarOpeningBenefit.Healing:return benefits.DeliverOpening(body,RankBenefit.Healing,"",amount,order,"");
            case FamiliarOpeningBenefit.Draw:
                return benefits.OrderOpeningHand(body,order,"","",amount,Array.Empty<string>());
            case FamiliarOpeningBenefit.Generate:
            case FamiliarOpeningBenefit.GenerateTagged:
                if(!Key(definition)||Source(definition)=="")return false;
                var tags=binding.Spec.Benefit==FamiliarOpeningBenefit.GenerateTagged?
                    ((string?)effect["parameters"]?["runtimeTags"]??"").Split(',').Select(t=>t.Trim()).Distinct(StringComparer.Ordinal).ToArray():
                    Array.Empty<string>();
                if(tags.Length>16||tags.Any(t=>!TrainingCatalog.Name(t)))return false;
                return benefits.OrderOpeningHand(body,order,definition,Source(definition),amount,tags);
            case FamiliarOpeningBenefit.RandomPersonal:
                if(!owner.OpeningChoices.TryGetValue(order,out int selected))
                    owner.OpeningChoices[order]=selected=UnityEngine.Random.Range(0,binding.Spec.Options.Count);
                var option=binding.Spec.Options[selected];
                if(option.Benefit==FamiliarPersonalBenefit.Status)
                    return benefits.DeliverOpening(body,RankBenefit.Buff,option.Definition,option.Amount,order,Source(option.Definition));
                return benefits.OrderOpeningModifier(body,order,option.Benefit,option.Amount);
            case FamiliarOpeningBenefit.RandomEnemyStatus:
                if(!Key(definition)||Source(definition)==""||EnemyManager.Instance?.enemyList==null||field.Original.statuses==null)return false;
                var snapshot=battleEffects.Bind(host).GetCombatSnapshot(field.Scope);
                if(!snapshot.IsSuccess)return false;
                var eligible=snapshot.Value.Units.Where(u=>!u.Dead&&u.Team==CombatTeam.Enemies&&
                    controllers.RecordTargetSide(u.Unit,CombatTeam.Enemies)==CombatTeam.Enemies).ToDictionary(u=>u.Unit.InstanceId,u=>u.Unit,StringComparer.Ordinal);
                var enemies=EnemyManager.Instance.enemyList.Where(e=>e!=null).Select(e=>e.Status).OfType<StatusManager>()
                    .Where(t=>t.CurHp>0&&t.state!=IStatusManager.State.Dead&&field.Original.statuses.TryGetValue(t.InstanceId,out var real)&&
                        ReferenceEquals(t,real)&&eligible.ContainsKey(t.InstanceId)).Distinct().ToArray();
                if(enemies.Length==0)return false;
                var target=enemies[UnityEngine.Random.Range(0,enemies.Length)];
                var original=eligible[target.InstanceId];
                benefits.OrderOpeningEnemyStatus(body,order,target,definition,Source(definition),amount,
                    ()=>controllers.RecordTargetSide(original,CombatTeam.Enemies)==CombatTeam.Enemies);
                return true;
            default:return false;
        }
    }
}
