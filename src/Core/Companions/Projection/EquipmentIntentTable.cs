using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Companions;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Companions;

internal sealed partial class CompanionProjectionService
{
    private enum SetTrigger
    {
        AttackPower,ConsecutiveAttacks,SpendExtraEnergy,LongCooldown,AlternateTypes,LowHealth,HitPower,SpentEnergy,EquippedTypes,
        Recovery,AfterRecovery,WaitRecovery,AfterWait,ProtectOwner,WhenUnshielded,Interfere,DebuffedTarget,AlternateAttackAndSupport
    }
    private sealed class SetIntentRule
    {
        public string Key="",Set="";
        public SetTrigger Trigger;
        public int Pieces,Amount,Secondary,Maximum,SourceIndex;
        internal string Signature()=>Hash(Key,Set,Trigger.ToString(),Invariant(Pieces),Invariant(Amount),Invariant(Secondary),Invariant(Maximum),Invariant(SourceIndex));
    }
    private static readonly Dictionary<string,SetTrigger> SetTriggers=new(StringComparer.Ordinal)
    {
        ["intent.attack.damage-percent"]=SetTrigger.AttackPower,["intent.attack.triumph"]=SetTrigger.ConsecutiveAttacks,
        ["intent.attack.extra-cost"]=SetTrigger.SpendExtraEnergy,["intent.cooldown.numeric-percent"]=SetTrigger.LongCooldown,
        ["intent.alternating.variation"]=SetTrigger.AlternateTypes,["intent.low-health.damage-percent"]=SetTrigger.LowHealth,
        ["status.hit.hunt"]=SetTrigger.HitPower,["intent.cost.numeric-percent"]=SetTrigger.SpentEnergy,
        ["loadout.intent-diversity.numeric-percent"]=SetTrigger.EquippedTypes,["intent.recovery.heal-percent"]=SetTrigger.Recovery,
        ["intent.recovery.foam"]=SetTrigger.AfterRecovery,["wait.magic-recovery"]=SetTrigger.WaitRecovery,["wait.oath"]=SetTrigger.AfterWait,
        ["status.owner-hit.guard"]=SetTrigger.ProtectOwner,["turn.shield-cycle"]=SetTrigger.WhenUnshielded,
        ["intent.interference.debuff-stacks"]=SetTrigger.Interfere,["target.debuffed.damage-percent"]=SetTrigger.DebuffedTarget,
        ["intent.gale-alternation"]=SetTrigger.AlternateAttackAndSupport
    };
    private static void ReadSetIntentRules(DrawCatalog catalog,JObject data,string id,EquipmentBattlePlan plan)
    {
        var keys=new HashSet<string>(StringComparer.Ordinal);
        foreach(var set in List(data["sets"],1,128))
        {
            string setId=DrawKey(set["id"]);int slots=List(set["pieces"],1,128).Count;
            if(set["bonuses"]==null)continue;
            foreach(var threshold in List(set["bonuses"],0,128))
            {
                int pieces=Number(threshold["requiredPieces"],1,slots);
                foreach(var effect in List(threshold["effects"],1,128))
                {
                    string key=DrawKey(effect["id"]),handler=DrawKey(effect["handlerId"]);
                    if(!keys.Add(key))throw new InvalidDataException("同一装备原件内有重复效果 "+key);
                    if(plan.Sets.Any(s=>s.Set==setId&&s.Pieces==pieces&&s.Id==key))continue;
                    if(!SetTriggers.TryGetValue(handler,out var trigger))throw new InvalidDataException("装备意图处理尚未注册 "+handler);
                    catalog.SetActions.Add(new SetIntentRule{Key=id+"/"+key,Set=setId,Trigger=trigger,Pieces=pieces,
                        Amount=Number(effect["amount"],0,1000),Secondary=effect["secondaryAmount"]==null?0:Number(effect["secondaryAmount"],0,1000),
                        Maximum=effect["maximum"]==null?0:Number(effect["maximum"],0,1000),SourceIndex=catalog.SetActions.Count});
                    if(catalog.SetActions.Count>512)throw new InvalidDataException("同一发布表超过套装效果上限。");
                }
            }
        }
    }
}
