using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Adventure.Modes
{
    /// <summary>The native value is scaled before StatusManager and network status data sample it.
    /// Floor curves apply linear and quadratic growth, then the endless/cycle factor and soft cap, then pressure and encounter factors.</summary>
    public sealed class ExpeditionStatCurve
    {
        public double Linear {get;}
        public double Quadratic {get;}
        public double Endless {get;}
        public double Cycle {get;}
        public double Cap {get;}
        public double Overflow {get;}
        public double Pressure {get;}
        public double PressureCap {get;}
        public double Elite {get;}
        public double Boss {get;}
        public double EndlessBoss {get;}
        public ExpeditionStatCurve(double linear,double quadratic,double endless,double cycle,double cap,double overflow,double pressure,double pressureCap,double elite,double boss,double endlessBoss)
        {Linear=linear;Quadratic=quadratic;Endless=endless;Cycle=cycle;Cap=cap;Overflow=overflow;Pressure=pressure;PressureCap=pressureCap;Elite=elite;Boss=boss;EndlessBoss=endlessBoss;}
    }

    public sealed class ExpeditionVictoryReward
    {
        public int FirstFloor {get;}
        public bool? Boss {get;}
        public int CardChoices {get;}
        public int Blessings {get;}
        public IReadOnlyList<IReadOnlyList<int>> RelicRarities {get;}
        [RegistrationConstructor]
        public ExpeditionVictoryReward(int firstFloor,bool? boss,[RegistrationField(nameof(CardChoices))] int cards,
            int blessings,IEnumerable<IEnumerable<int>> relicRarities)
        {
            FirstFloor=firstFloor;Boss=boss;CardChoices=cards;Blessings=blessings;
            RelicRarities=Array.AsReadOnly(relicRarities.Select(g=>(IReadOnlyList<int>)Array.AsReadOnly(g.Distinct().OrderBy(r=>r).ToArray())).ToArray());
        }
    }

    public sealed class ExpeditionCombat
    {
        public int CycleFloors {get;}
        public ExpeditionStatCurve Health {get;}
        public ExpeditionStatCurve Attack {get;}
        public IReadOnlyList<ExpeditionVictoryReward> Rewards {get;}
        public ExpeditionCombat(int cycleFloors,ExpeditionStatCurve health,ExpeditionStatCurve attack,IEnumerable<ExpeditionVictoryReward> rewards)
        {CycleFloors=cycleFloors;Health=health;Attack=attack;Rewards=Array.AsReadOnly(rewards.ToArray());}
    }
}
