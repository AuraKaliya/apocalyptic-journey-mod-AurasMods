using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.Hosting;
using Aura.Core.Combat.Cards;

namespace Aura.Core.Combat.Careers
{
    internal sealed partial class CareerRuleService
    {
        private sealed class FieldTargets
        {
            internal ScriptExecutor Card = null!;
            internal IStatusManager Source = null!;
            internal IStatusManager[] All = Array.Empty<IStatusManager>();
            internal IStatusManager[] Enemies = Array.Empty<IStatusManager>();
            internal IStatusManager? Selected;
            internal IEnumerable<IStatusManager> Get(CareerTargets group)
            {
                IEnumerable<IStatusManager> groupAtSource = group switch
                {
                    CareerTargets.Self => new[] { Source },
                    CareerTargets.Selected => Selected == null ? Array.Empty<IStatusManager>() : new[] { Selected },
                    CareerTargets.All => All,
                    CareerTargets.Enemies => Enemies,
                    CareerTargets.Allies => All.Except(Enemies),
                    _ => throw new ArgumentOutOfRangeException(nameof(group))
                };
                return groupAtSource.Where(unit => unit != null && unit.CurHp > 0 && unit.state != IStatusManager.State.Dead &&
                    FightManager.Instance?.statuses.TryGetValue(unit.InstanceId, out var current) == true && ReferenceEquals(current,unit));
            }
        }
        private readonly Dictionary<(ScopeRef Battle,string Effect),FieldTargets> fieldTargets = new Dictionary<(ScopeRef,string),FieldTargets>();
        private void CaptureOriginalFieldTargets(ScriptExecutor card)
        {
            if(cards.Current is not ScopeRef battle || CombatCardService.CurrentEffectStep is not string effect ||
                CombatCardService.CurrentPlayId is not string play || fieldTargets.ContainsKey((battle,effect)) ||
                !fieldOwners.TryGetValue((battle,play),out var original) || !original.RequiresOriginalCardTargets || original.Definition!=card.Id)
                return;
            var before=card.Object.ToArray();
            var originalStatus=card.status;
            var originalTarget=card.Target;
            try
            {
                var captured=new FieldTargets {Card=card,Source=card.Self,Selected=originalTarget};
                captured.All=card.SetStatus("All").Where(unit=>unit!=null).Distinct().ToArray();
                captured.Enemies=card.SetStatus("AllTarget").Where(unit=>unit!=null).Distinct().ToArray();
                fieldTargets.Add((battle,effect),captured);
            }
            finally {card.status=originalStatus;card.Target=originalTarget;card.Object.Clear();card.Object.AddRange(before);}
        }
        private FieldTargets? TakeFieldTargets(ScopeRef battle,FieldApplication application)
        {
            var key=(battle,application.Action+"/"+application.Step.ToString(CultureInfo.InvariantCulture));
            if(!fieldTargets.TryGetValue(key,out var captured))return null;
            fieldTargets.Remove(key);return captured;
        }
        private void ReleaseFieldTargets(ScopeRef battle)
        {
            foreach(var key in fieldTargets.Keys.Where(key=>key.Battle.Equals(battle)).ToArray())fieldTargets.Remove(key);
        }
        private sealed partial class Turn
        {
            internal FieldTargets? OriginalFieldTargets;
        }
    }
}
