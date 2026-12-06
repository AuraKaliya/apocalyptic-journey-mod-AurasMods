using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Registration;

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

    /// <summary>An original enemy action adds individual permanent cards using the game's deck and reserve capacities.</summary>
    public sealed class ExpeditionDeckIntent
    {
        public string Intent {get;}
        public string Card {get;}
        public int Copies {get;}
        public ExpeditionCardHealth? CardHealth {get;private set;}
        public bool ShouldSerializeCardHealth()=>CardHealth!=null;
        public ExpeditionDeckIntent WithCardHealth(ExpeditionCardHealth health)
        {
            var copy=(ExpeditionDeckIntent)MemberwiseClone();copy.CardHealth=health??throw new ArgumentNullException(nameof(health));return copy;
        }
        public ExpeditionDeckIntent(string intent,string card,int copies)
        {Intent=intent;Card=card;Copies=copies;}
        [RegistrationConstructor]
        private ExpeditionDeckIntent(string intent,string card,int copies,ExpeditionCardHealth? cardHealth)
            : this(intent,card,copies)
        {CardHealth=cardHealth;}
    }
    /// <summary>At a real draw or discard the holder loses a percentage of maximum health, down to one HP.
    /// Drawing also increases the original living enemies' maximum and current health through their native setters.</summary>
    public sealed class ExpeditionCardHealth
    {
        public int DrawLossPercent {get;}
        public int DiscardLossPercent {get;}
        public int EnemyGrowthPercent {get;}
        public ExpeditionCardHealth(int drawLossPercent,int discardLossPercent,int enemyGrowthPercent)
        {DrawLossPercent=drawLossPercent;DiscardLossPercent=discardLossPercent;EnemyGrowthPercent=enemyGrowthPercent;}
    }
    public sealed class ExpeditionEnemies
    {
        public string PressureBuff {get;}
        public IReadOnlyList<ExpeditionBuff> TurnPool {get;}
        public IReadOnlyList<ExpeditionBuff> EvolutionPool {get;}
        public bool ReinforceEndless {get;}
        public IReadOnlyList<ModeEncounter> EncounterPrograms {get;}
        public IReadOnlyList<ExpeditionDeckIntent> DeckIntents {get;}
        public bool ShouldSerializeDeckIntents()=>DeckIntents.Count!=0;
        public ExpeditionEnemies WithDeckIntents(IEnumerable<ExpeditionDeckIntent> intents)
            =>new ExpeditionEnemies(PressureBuff,TurnPool,EvolutionPool,ReinforceEndless,EncounterPrograms,intents);
        public ExpeditionEnemies(string pressureBuff,IEnumerable<ExpeditionBuff> turnPool,IEnumerable<ExpeditionBuff> evolutionPool,
            bool reinforceEndless=false,IEnumerable<ModeEncounter>? encounterPrograms=null)
            :this(pressureBuff,turnPool,evolutionPool,reinforceEndless,encounterPrograms,Array.Empty<ExpeditionDeckIntent>()){}
        [RegistrationConstructor]
        private ExpeditionEnemies(string pressureBuff,IEnumerable<ExpeditionBuff> turnPool,IEnumerable<ExpeditionBuff> evolutionPool,
            bool reinforceEndless,IEnumerable<ModeEncounter>? encounterPrograms,IEnumerable<ExpeditionDeckIntent>? deckIntents)
        {
            DeckIntents=Array.AsReadOnly((deckIntents??Array.Empty<ExpeditionDeckIntent>()).ToArray());
            PressureBuff=pressureBuff;TurnPool=Array.AsReadOnly(turnPool.ToArray());EvolutionPool=Array.AsReadOnly(evolutionPool.ToArray());
            ReinforceEndless=reinforceEndless;EncounterPrograms=Array.AsReadOnly((encounterPrograms??Array.Empty<ModeEncounter>()).ToArray());
        }
    }
}
