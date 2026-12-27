using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Adventure.Modes;
using Aura.Core.Api.Operations;

namespace Aura.Core.Adventure.Modes
{
    internal sealed partial class AdventureModeService
    {
        private static Result<Unit> ValidateExpeditionChoices(ModeExpedition expedition)
        {
            var v=expedition.Choices;if(v==null)return Ok();
            bool Good(IEnumerable<ExpeditionOption> options,bool hazard)
            {
                var all=options.ToArray();
                return all.Length>=3&&all.Length<=32&&all.All(o=>o!=null&&Id(o.Id)&&!string.IsNullOrWhiteSpace(o.Title)&&o.Title.Length<=240&&
                    o.Effects.Count(e=>e!=null&&(e.Kind==ExpeditionEffect.ChooseRelic||e.Kind==ExpeditionEffect.RemoveCardTag||e.Kind==ExpeditionEffect.EnchantCard))<=1&&
                    o.Effects.Count>=1&&o.Effects.Count<=8&&o.Effects.All(e=>e!=null&&Enum.IsDefined(typeof(ExpeditionEffect),e.Kind)&&
                        (!e.IndependentPack||!hazard&&e.Kind==ExpeditionEffect.GivePackCard)&&e.Amount>=1&&e.Amount<=100000&&e.PressureIfNoTarget>=0&&e.PressureIfNoTarget<=100&&
                        (e.Kind==ExpeditionEffect.GiveGold||e.Kind==ExpeditionEffect.RaiseMaxHealth||e.Amount<=32)&&
                        (e.Definition==null||Id(e.Definition))&&
                        (e.Kind!=ExpeditionEffect.MarkRandomCards&&e.Kind!=ExpeditionEffect.RemoveCardTag&&e.Kind!=ExpeditionEffect.EnchantCard&&e.Kind!=ExpeditionEffect.GivePackCard||!string.IsNullOrEmpty(e.Definition))&&
                        (hazard?e.Kind!=ExpeditionEffect.ChooseRelic&&e.Kind!=ExpeditionEffect.RemoveCardTag&&e.Kind!=ExpeditionEffect.EnchantCard:
                            e.Kind!=ExpeditionEffect.RaisePressure&&e.Kind!=ExpeditionEffect.EvolveEnemies&&e.PressureIfNoTarget==0)))&&
                    all.Select(o=>o.Id).Distinct(StringComparer.Ordinal).Count()==all.Length;
            }
            return expedition.Combat!=null&&v.InitialPressure>=1&&v.PressureStep>=1&&v.MaximumRequired>=1&&v.MaximumRequired<=3&&
                v.EndlessPressureMinimum>=1&&v.EndlessPressurePerVictory>=0&&v.FirstMilestone>=1&&
                Good(v.Hazards,true)&&Good(v.Milestones,false)?Ok():No(CoreErrorCode.InvalidInput,"压力分段或候选效果无效。");
        }
    }
}
