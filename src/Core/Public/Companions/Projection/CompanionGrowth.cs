using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Companions
{
    /// <summary>Origins always use the order magic, spirit, luck, perception.</summary>
    public sealed class CompanionOrigins
    {
        public int Magic { get; }
        public int Spirit { get; }
        public int Luck { get; }
        public int Perception { get; }
        public CompanionOrigins(int magic,int spirit,int luck,int perception)
        { Magic=magic;Spirit=spirit;Luck=luck;Perception=perception; }
    }

    public sealed class OriginConversion
    {
        public double Basis { get; }
        public double Magic { get; }
        public double Spirit { get; }
        public double Luck { get; }
        public double Perception { get; }
        public OriginConversion(double basis,double magic=0,double spirit=0,double luck=0,double perception=0)
        {Basis=basis;Magic=magic;Spirit=spirit;Luck=luck;Perception=perception;}
    }

    /// <summary>One authored species or form. A literal variant takes precedence over a wildcard.</summary>
    public sealed class CompanionSpeciesGrowth
    {
        public string Id {get;}
        public string Definition {get;}
        public string Variant {get;}
        public CompanionOrigins Basis {get;}
        public CompanionOrigins Gain {get;}
        public double HealthScale {get;}
        public double AttackScale {get;}
        public double ArmorScale {get;}
        public double EnergyScale {get;}
        public CompanionSpeciesGrowth(string id,string definition,string variant,CompanionOrigins basis,CompanionOrigins gain,
            double healthScale=1,double attackScale=1,double armorScale=1,double energyScale=1)
        {Id=id;Definition=definition;Variant=variant;Basis=basis;Gain=gain;HealthScale=healthScale;AttackScale=attackScale;ArmorScale=armorScale;EnergyScale=energyScale;}
    }

    /// <summary>Attribute totals for previously unknown enemies, selected by observed native rarity. The capture owns the basis.</summary>
    public sealed class CapturedGrowthBudget
    {
        public int Basis { get; }
        public int Gain { get; }
        public CapturedGrowthBudget(int basis,int gain){Basis=basis;Gain=gain;}
    }

    /// <summary>A deployment-owned curve and its native victory rewards. The carried party is frozen on actual battle entry.</summary>
    public sealed class CompanionGrowthPlan
    {
        public int MaximumLevel {get;}
        public int BaseExperience {get;}
        public int LinearExperience {get;}
        public int QuadraticDivisor {get;}
        public double AptitudeMean {get;}
        public double AptitudeDeviation {get;}
        public int DefaultAptitude {get;}
        public double MinimumGrowth {get;}
        public double MaximumGrowth {get;}
        public OriginConversion Health {get;}
        public OriginConversion Attack {get;}
        public OriginConversion Armor {get;}
        public OriginConversion Energy {get;}
        public IReadOnlyList<CompanionSpeciesGrowth> Species {get;}
        public IReadOnlyList<int> VictoryExperienceByRarity {get;}
        public int ReserveDivisor {get;}
        public IReadOnlyList<CapturedGrowthBudget> CapturedBudgets {get;}
        public CompanionAscensionPolicy? Ascension {get;private set;}
        public CompanionGrowthPlan WithAscension(CompanionAscensionPolicy policy)
        {
            var result=(CompanionGrowthPlan)MemberwiseClone();result.Ascension=policy??throw new ArgumentNullException(nameof(policy));return result;
        }
        public CompanionGrowthPlan(int maximumLevel,int baseExperience,int linearExperience,int quadraticDivisor,double aptitudeMean,
            double aptitudeDeviation,int defaultAptitude,double minimumGrowth,double maximumGrowth,OriginConversion health,
            OriginConversion attack,OriginConversion armor,OriginConversion energy,IEnumerable<CompanionSpeciesGrowth> species,
            IEnumerable<int> victoryExperienceByRarity,int reserveDivisor,IEnumerable<CapturedGrowthBudget>? capturedBudgets=null)
        {
            MaximumLevel=maximumLevel;BaseExperience=baseExperience;LinearExperience=linearExperience;QuadraticDivisor=quadraticDivisor;
            AptitudeMean=aptitudeMean;AptitudeDeviation=aptitudeDeviation;DefaultAptitude=defaultAptitude;
            MinimumGrowth=minimumGrowth;MaximumGrowth=maximumGrowth;Health=health;Attack=attack;Armor=armor;Energy=energy;
            Species=Array.AsReadOnly((species??throw new ArgumentNullException(nameof(species))).OrderBy(s=>s?.Id,StringComparer.Ordinal).ToArray());
            VictoryExperienceByRarity=Array.AsReadOnly((victoryExperienceByRarity??throw new ArgumentNullException(nameof(victoryExperienceByRarity))).ToArray());
            ReserveDivisor=reserveDivisor;
            CapturedBudgets=Array.AsReadOnly((capturedBudgets??Array.Empty<CapturedGrowthBudget>()).ToArray());
        }
    }

    public sealed class CompanionGrowthSnapshot
    {
        public string Individual {get;}
        public string Profile {get;}
        public int Level {get;}
        public int Experience {get;}
        public int NextLevelExperience {get;}
        public int Aptitude {get;}
        public int EvaluatedLevel {get;}
        public CompanionOrigins Origins {get;}
        public CompanionAttributes Attributes {get;}
        public int IntentEnergy {get;}
        internal CapturedForm? OriginalForm {get;set;}
        internal int RankValue {get;set;}
        internal CompanionOrigins? RankAllocation {get;set;}
        internal CompanionGrowthSnapshot(string individual,string profile,int level,int experience,int needed,int aptitude,int evaluated,
            CompanionOrigins origins,CompanionAttributes attributes,int energy)
        {Individual=individual;Profile=profile;Level=level;Experience=experience;NextLevelExperience=needed;Aptitude=aptitude;
         EvaluatedLevel=evaluated;Origins=origins;Attributes=attributes;IntentEnergy=energy;}
    }

    public interface ICompanionGrowthApi
    {
        /// <summary>Reads only the caller's settled individual. A preview level changes the evaluation, never the saved creature.</summary>
        Result<CompanionGrowthSnapshot> GetGrowth(string collection,string individual,string deploymentRule,int? previewLevel=null);
    }
}
