using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Modes
{
    public enum ExpeditionEffect
    {
        RaisePressure, EvolveEnemies, LoseEquippedRelic, MarkRandomCards, GiveCards, GiveGold, RaiseMaxHealth, GiveOrigin,
        GiveBlessing, ChooseRelic, GivePackCard, RemoveCardTag, EnchantCard
    }
    public sealed class ExpeditionChoiceEffect
    {
        public ExpeditionEffect Kind {get;}
        public int Amount {get;}
        public string? Definition {get;}
        public int PressureIfNoTarget {get;}
        public IReadOnlyList<string> Fallbacks {get;}
        public ExpeditionChoiceEffect(ExpeditionEffect kind,int amount=1,string? definition=null,int pressureIfNoTarget=0,IEnumerable<string>? fallbacks=null)
        {Kind=kind;Amount=amount;Definition=definition;PressureIfNoTarget=pressureIfNoTarget;Fallbacks=Array.AsReadOnly((fallbacks??Array.Empty<string>()).ToArray());}
    }
    public sealed class ExpeditionOption
    {
        public string Id {get;}
        public string Title {get;}
        public IReadOnlyList<ExpeditionChoiceEffect> Effects {get;}
        public ExpeditionOption(string id,string title,params ExpeditionChoiceEffect[] effects)
        {Id=id;Title=title;Effects=Array.AsReadOnly(effects.ToArray());}
    }
    public sealed class ExpeditionChoices
    {
        public int InitialPressure {get;}
        public int PressureStep {get;}
        public int MaximumRequired {get;}
        public int EndlessPressureMinimum {get;}
        public int EndlessPressurePerVictory {get;}
        public int FirstMilestone {get;}
        public IReadOnlyList<ExpeditionOption> Hazards {get;}
        public IReadOnlyList<ExpeditionOption> Milestones {get;}
        public string? LegacyPrefix {get;private set;}
        public ExpeditionChoices WithLegacyPrefix(string prefix)
        {var copy=(ExpeditionChoices)MemberwiseClone();copy.LegacyPrefix=prefix;return copy;}
        public ExpeditionChoices(int initialPressure,int pressureStep,int maximumRequired,int endlessMinimum,int endlessGrowth,int firstMilestone,
            IEnumerable<ExpeditionOption> hazards,IEnumerable<ExpeditionOption> milestones)
        {
            InitialPressure=initialPressure;PressureStep=pressureStep;MaximumRequired=maximumRequired;EndlessPressureMinimum=endlessMinimum;
            EndlessPressurePerVictory=endlessGrowth;FirstMilestone=firstMilestone;
            Hazards=Array.AsReadOnly(hazards.ToArray());Milestones=Array.AsReadOnly(milestones.ToArray());
        }

        [RegistrationConstructor]
        private ExpeditionChoices(int initialPressure,int pressureStep,int maximumRequired,int endlessPressureMinimum,
            int endlessPressurePerVictory,int firstMilestone,IEnumerable<ExpeditionOption> hazards,
            IEnumerable<ExpeditionOption> milestones,string? legacyPrefix)
            : this(initialPressure,pressureStep,maximumRequired,endlessPressureMinimum,endlessPressurePerVictory,
                firstMilestone,hazards,milestones)
        {LegacyPrefix=legacyPrefix;}
    }
}
