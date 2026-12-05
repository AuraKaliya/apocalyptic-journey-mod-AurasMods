using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.Adventure.Modes
{
    /// <summary>A native buff table entry with an integer selection weight and the number of stacks for one draw.</summary>
    public sealed class ExpeditionBuff
    {
        public string Definition {get;}
        public int Amount {get;}
        public int Weight {get;}
        public ExpeditionBuff(string definition,int amount=1,int weight=1){Definition=definition;Amount=amount;Weight=weight;}
    }

    /// <summary>The host freezes these native sources with the original map node. Opening pressure applies to each original
    /// enemy body. Each actual personal turn reads the surviving stacks. Endless reinforcements use the original enemy tables.</summary>
    public sealed class ExpeditionEnemies
    {
        public string PressureBuff {get;}
        public IReadOnlyList<ExpeditionBuff> TurnPool {get;}
        public IReadOnlyList<ExpeditionBuff> EvolutionPool {get;}
        public bool ReinforceEndless {get;}
        public IReadOnlyList<ModeEncounter> EncounterPrograms {get;}
        public ExpeditionEnemies(string pressureBuff,IEnumerable<ExpeditionBuff> turnPool,IEnumerable<ExpeditionBuff> evolutionPool,
            bool reinforceEndless=false,IEnumerable<ModeEncounter>? encounterPrograms=null)
        {
            PressureBuff=pressureBuff;TurnPool=Array.AsReadOnly(turnPool.ToArray());EvolutionPool=Array.AsReadOnly(evolutionPool.ToArray());
            ReinforceEndless=reinforceEndless;EncounterPrograms=Array.AsReadOnly((encounterPrograms??Array.Empty<ModeEncounter>()).ToArray());
        }
    }
}
