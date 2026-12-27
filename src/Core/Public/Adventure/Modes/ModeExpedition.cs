using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Modes
{
    public sealed class ExpeditionTheme
    {
        public string Option {get;}
        public string Title {get;}
        public string? RequiredPack {get;}
        public IReadOnlyList<string> Cards {get;}=Array.Empty<string>();
        public bool ShouldSerializeCards()=>Cards.Count!=0;
        public ExpeditionTheme(string option,string title,string? requiredPack=null)
        {Option=option;Title=title;RequiredPack=requiredPack;}
        /// <summary>An ordered first-map deck. Repeated definitions denote separate physical copies.</summary>
        [RegistrationConstructor]
        public ExpeditionTheme(string option,string title,string? requiredPack,IEnumerable<string>? cards)
            :this(option,title,requiredPack){Cards=Array.AsReadOnly(cards?.ToArray()??Array.Empty<string>());}
    }

    /// <summary>A repeating six-node native map. The host owns the floor, eight offers and the two locked positions.
    /// The middle positions and their first entry continue to use the native map selection protocol.</summary>
    public sealed class ModeExpedition
    {
        public int FirstEliteFloor { get; }
        public int EndlessFloor { get; }
        public IReadOnlyList<string> EarlyBossEnemies { get; }
        public IReadOnlyList<string> LateBossEnemies { get; }
        public int LateBossFloor { get; }
        public IReadOnlyList<ExpeditionTheme> Themes {get;private set;}=Array.Empty<ExpeditionTheme>();
        public int MinimumOriginCap {get;private set;}
        public bool ShouldSerializeMinimumOriginCap()=>MinimumOriginCap>0;
        public ModeExpedition WithMinimumOriginCap(int value)
        {var copy=(ModeExpedition)MemberwiseClone();copy.MinimumOriginCap=value;return copy;}
        public ExpeditionCombat? Combat {get;private set;}
        public ExpeditionChoices? Choices {get;private set;}
        public ExpeditionEnemies? Enemies {get;private set;}
        public bool ShouldSerializeEnemies()=>Enemies!=null;
        public ModeExpedition WithEnemies(ExpeditionEnemies value)
        {var copy=(ModeExpedition)MemberwiseClone();copy.Enemies=value??throw new ArgumentNullException(nameof(value));return copy;}
        public ExpeditionCardRules? CardRules {get;private set;}
        public bool ShouldSerializeCardRules()=>CardRules!=null;
        public ModeExpedition WithCardRules(ExpeditionCardRules rules)
        {var copy=(ModeExpedition)MemberwiseClone();copy.CardRules=rules??throw new ArgumentNullException(nameof(rules));return copy;}
        public bool ShouldSerializeCombat()=>Combat!=null;
        public bool ShouldSerializeChoices()=>Choices!=null;
        public ModeExpedition WithChoices(ExpeditionChoices choices)
        {var copy=(ModeExpedition)MemberwiseClone();copy.Choices=choices??throw new ArgumentNullException(nameof(choices));return copy;}
        public ModeExpedition WithCombat(ExpeditionCombat combat)
        {var copy=(ModeExpedition)MemberwiseClone();copy.Combat=combat??throw new ArgumentNullException(nameof(combat));return copy;}
        public ModeExpedition WithThemes(IEnumerable<ExpeditionTheme> themes)
        {var copy=(ModeExpedition)MemberwiseClone();copy.Themes=Array.AsReadOnly(themes.ToArray());return copy;}
        public ModeExpedition(int firstEliteFloor,int endlessFloor,int lateBossFloor,
            IEnumerable<string>? earlyBossEnemies=null,IEnumerable<string>? lateBossEnemies=null)
        {
            FirstEliteFloor=firstEliteFloor;EndlessFloor=endlessFloor;LateBossFloor=lateBossFloor;
            EarlyBossEnemies=Array.AsReadOnly((earlyBossEnemies??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray());
            LateBossEnemies=Array.AsReadOnly((lateBossEnemies??Array.Empty<string>()).Distinct(StringComparer.Ordinal).OrderBy(id=>id,StringComparer.Ordinal).ToArray());
        }

        [RegistrationConstructor]
        private ModeExpedition(int firstEliteFloor,int endlessFloor,int lateBossFloor,IEnumerable<string>? earlyBossEnemies,
            IEnumerable<string>? lateBossEnemies,IEnumerable<ExpeditionTheme>? themes,
            ExpeditionCombat? combat,ExpeditionChoices? choices,ExpeditionEnemies? enemies,ExpeditionCardRules? cardRules,int minimumOriginCap=0)
            : this(firstEliteFloor,endlessFloor,lateBossFloor,earlyBossEnemies,lateBossEnemies)
        {
            Themes=Array.AsReadOnly((themes??Array.Empty<ExpeditionTheme>()).ToArray());
            Combat=combat;Choices=choices;Enemies=enemies;CardRules=cardRules;MinimumOriginCap=minimumOriginCap;
        }
    }

    public sealed partial class ModeSpec
    {
        public ModeExpedition? Expedition {get;private set;}
        public bool ShouldSerializeExpedition()=>Expedition!=null;
        public ModeSpec WithExpedition(ModeExpedition expedition)
        {var copy=(ModeSpec)MemberwiseClone();copy.Expedition=expedition??throw new ArgumentNullException(nameof(expedition));return copy;}
    }

    public sealed partial class ModePlan
    {
        public ModeExpedition? Expedition=>Spec.Expedition;
    }
}
