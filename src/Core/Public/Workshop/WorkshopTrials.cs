using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Content;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Api.Workshop;

/// <summary>Personal exercise data. Only IDs of the local author's saved designs can be placed in the three zones.</summary>
public sealed class PracticeScene
{
    public string Name {get;set;}="基础练习";
    public int Power {get;set;}=3;
    public int MaxPower {get;set;}=3;
    public List<PracticeActor> Actors {get;set;}=new();
    public int Target {get;set;}=1;
    public List<string> Hand {get;set;}=new();
    public List<string> Deck {get;set;}=new();
    public List<string> Discard {get;set;}=new();
}

public sealed class PracticeActor
{
    public string Name {get;set;}="";
    public VisibleSide Side {get;set;}
    public int Health {get;set;}=10;
    public int MaxHealth {get;set;}=10;
    public int Shield {get;set;}
    public Dictionary<string,int> Status {get;set;}=new();
}

public enum TrialChoiceKind { Random, Discard, Burn, FromDeck, FromDiscard }
public enum TrialOutcome { Complete, Waiting, Partial, Blocked }
public sealed class TrialChoice
{
    public string Node {get;}
    public TrialChoiceKind Kind {get;}
    public IReadOnlyList<string> Candidates {get;}
    public int Count {get;}
    public IReadOnlyList<string> Selected {get;}
    internal TrialChoice(string node,TrialChoiceKind kind,string[] options,int count,string[] selected)
    {Node=node;Kind=kind;Candidates=Array.AsReadOnly(options);Count=count;Selected=Array.AsReadOnly(selected);}
    public TrialChoice Choose(params string[] ids)=>new(Node,Kind,new List<string>(Candidates).ToArray(),Count,(string[])ids.Clone());
}

public sealed class TrialStep
{
    public string Node {get;internal set;}="";
    public string Output {get;internal set;}="";
    public string Detail {get;internal set;}="";
    public string Target {get;internal set;}="";
    public int Iteration {get;internal set;}
    public IReadOnlyList<SimulationDelta> Changes {get;internal set;}=Array.Empty<SimulationDelta>();
    public IReadOnlyDictionary<string,double> Values {get;internal set;}=new Dictionary<string,double>();
    public BattleSnapshot After {get;internal set;}=null!;
}

/// <summary>Immutable starting state for one play. Private pile contents are never reconstructed from battle counts.</summary>
public sealed class TrialPosition
{
    public BattleSnapshot Snapshot {get;}
    public bool Practice {get;}
    public int MaxPower {get;}
    public IReadOnlyList<VisibleHandCard> Deck {get;}
    public IReadOnlyList<VisibleHandCard> Discard {get;}
    internal object Source {get;}
    internal TrialPosition(BattleSnapshot state,int maxPower,object source,bool practice,VisibleHandCard[] deck,VisibleHandCard[] discard)
    {Snapshot=state;MaxPower=maxPower;Source=source;Practice=practice;Deck=Array.AsReadOnly(deck);Discard=Array.AsReadOnly(discard);}
}

public sealed class TrialReport
{
    public TrialOutcome Outcome {get;internal set;}
    public TrialPosition Position {get;internal set;}=null!;
    public string Reason {get;internal set;}="";
    public string Node {get;internal set;}="";
    public TrialChoice? Pending {get;internal set;}
    public IReadOnlyList<TrialChoice> Choices {get;internal set;}=Array.Empty<TrialChoice>();
    public IReadOnlyList<TrialStep> Steps {get;internal set;}=Array.Empty<TrialStep>();
    public IReadOnlyList<SimulationDelta> Changes {get;internal set;}=Array.Empty<SimulationDelta>();
}

public sealed class BlueprintInspection
{
    public int ExecutableCount {get;internal set;}
    public int Depth {get;internal set;}
    public int LargestRepeat {get;internal set;}
    public IReadOnlyList<WorkDiagnostic> Errors {get;internal set;}=Array.Empty<WorkDiagnostic>();
    public IReadOnlyList<WorkDiagnostic> Warnings {get;internal set;}=Array.Empty<WorkDiagnostic>();
    public IReadOnlyList<WorkDiagnostic> Hints {get;internal set;}=Array.Empty<WorkDiagnostic>();
}

public sealed class WorkshopStatus
{
    public ContentSnapshot Item {get;}
    public ArtworkOrigin Origin {get;}
    public string Icon {get;}
    internal WorkshopStatus(ContentSnapshot item,ArtworkOrigin origin,string icon)
    { Item=item;Origin=origin;Icon=icon; }
}

public interface IWorkshopTrialApi
{
    Result<IReadOnlyList<WorkshopStatus>> StatusCatalog(string locale);
    Result<BlueprintInspection> InspectBlueprint(WorkDraft draft);
    Result<TrialPosition> CreatePractice(PracticeScene scene);
    Result<TrialPosition> Freeze(BattleSnapshot snapshot);
    /// <summary>Read an independent copy of the definition frozen for a visible practice instance.</summary>
    Result<WorkDraft> PracticeCard(TrialPosition position,string instanceId);
    Result<IReadOnlyList<PracticeScene>> ListPractices();
    Result<Unit> SavePractice(PracticeScene scene,bool replace);
    Result<Unit> DeletePractice(string name);
    /// <summary>Re-evaluates from an immutable position. Reuse a choice only for the same node, action and ordered candidates.</summary>
    Result<TrialReport> TryCard(TrialPosition start,WorkDraft card,WorkTrigger trigger,string? target,
        IReadOnlyList<TrialChoice> choices,bool autoRandom=false,string? handInstance=null);
}
