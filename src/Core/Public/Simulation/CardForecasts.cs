using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Simulation;

/// <summary>Read-only, single-card estimates for provider effects requiring native continuations.</summary>
public enum ForecastTarget { Self, Selected, Enemies }
public enum ForecastEffect { Damage, Shield, Heal, AddStatus, ClearStatus, Power }
public sealed class ForecastInstruction
{
    public ForecastEffect Effect {get;}
    public ForecastTarget Target {get;}
    public int BaseValue {get;}
    public string Status {get;}
    public int Limit {get;}
    public string SourceStatus {get;}
    public string SecondStatus {get;}
    public bool FromSelected {get;}
    public int Divisor {get;}
    /// <summary>Base value plus the sum of the source stacks divided by the positive divisor, rounded down.</summary>
    public ForecastInstruction(ForecastEffect effect,ForecastTarget target,int baseValue=0,string status="",int limit=0,
        string sourceStatus="",string secondStatus="",bool fromSelected=false,int divisor=1)
    {
        Effect=effect;Target=target;BaseValue=baseValue;Status=status;Limit=limit;
        SourceStatus=sourceStatus;SecondStatus=secondStatus;FromSelected=fromSelected;Divisor=divisor;
    }
}

public sealed class CardForecast
{
    public string Definition {get;}
    public string Note {get;}
    public IReadOnlyList<ForecastInstruction> Instructions {get;}
    public CardForecast(string definition,string note,params ForecastInstruction[] instructions)
    {
        Definition=definition;Note=note;
        Instructions=Array.AsReadOnly(instructions.ToArray());
    }
}

public interface ICardForecastApi
{
    Result<Unit> Register(string version,IReadOnlyList<CardForecast> cards);
}

/// <summary>Estimated changes only. This cannot be used to fork a simulation or as an action receipt.</summary>
public sealed class SimulationEstimate
{
    public string Source {get;}
    public string Note {get;}
    public IReadOnlyList<SimulationDelta> Changes {get;}
    internal SimulationEstimate(string source,string note,IReadOnlyList<SimulationDelta> changes)
    {Source=source;Note=note;Changes=changes;}
}
