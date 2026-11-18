using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Drives the shared saved world across external player choices. It has no native UI writer.</summary>
public sealed class NativeAdventureDriver
{
    private readonly RuleArchiveCandidate rules;
    private readonly IReadOnlyDictionary<string,NativeDamageType> damageTypes;
    private readonly NativeBattleEnvironment context;
    private BattleSnapshot world;
    private NativeActionSession? operation;
    public NativeAdventureDriver(BattleSnapshot snapshot,RuleArchiveCandidate rules,IReadOnlyDictionary<string,NativeDamageType> damageTypes)
        : this(snapshot,rules,damageTypes,null) { }
    private NativeAdventureDriver(BattleSnapshot snapshot,RuleArchiveCandidate rules,IReadOnlyDictionary<string,NativeDamageType> damageTypes,NativeBattleEnvironment? context)
    {
        if(snapshot.Rules.UniverseHash!=rules.UniverseHash||snapshot.Rules.ScenarioHash!=rules.ScenarioHash)throw new ArgumentException("Adventure and frozen rules differ.");
        var role=snapshot.Entities.Single(e=>e.Kind==EntityKind.Adventure);if(!role.Fields.TryGetValue(NativeAdventureContract.Admitted,out var admitted)||!admitted.AsBoolean())throw new NotSupportedException("Import the ordinary adventure before driving it.");
        this.rules=rules;this.damageTypes=new System.Collections.ObjectModel.ReadOnlyDictionary<string,NativeDamageType>(damageTypes.ToDictionary(p=>p.Key,p=>p.Value));world=snapshot;
        this.context=context??new NativeBattleEnvironment(snapshot,rules,this.damageTypes);
        if(snapshot.Frames.Count!=0)operation=Environment().Restore(snapshot);
    }
    private NativeBattleEnvironment Environment()=>context.WithSnapshot(world);
    public BattleSnapshot Snapshot=>operation?.Snapshot()??world;
    public bool HasActiveOperation=>operation!=null;
    public IReadOnlyList<NativeAdventureChoice> Choices=>NativeAdventureContract.Choices(Snapshot);
    public IReadOnlyList<NativeCoroutineChoice> PendingSelections=>NativeCoroutineState.Choices(Snapshot.Fork());
    public NativeAdventureDriver Fork()=>new(SnapshotCodec.Decode(SnapshotCodec.Encode(Snapshot)),rules,damageTypes,context);
    public byte[] Checkpoint()=>NativeAdventureCheckpoint.Encode(Snapshot);
    public static NativeAdventureDriver Restore(byte[] bytes,RuleArchiveCandidate rules,IReadOnlyDictionary<string,NativeDamageType> damageTypes)=>new(NativeAdventureCheckpoint.Decode(bytes,rules),rules,damageTypes);
    private void Idle(){if(operation!=null)throw new InvalidOperationException("Continue the owned operation before providing another input.");}
    public void BeginChoice(NativeAdventureChoice choice,ExternalChoiceAuthority authority)
    {
        Idle();var state=world.Fork();var receipt=NativeAdventureContract.Accept(state,choice,authority);world=state.Build();operation=Environment().StartAdventure(world,"choose",receipt);
    }
    public void BeginProgress(){Idle();operation=Environment().StartAdventure(world,"progress",world.Entities.Single(e=>e.Kind==EntityKind.Adventure).Id);}
    private void BattleAction(){Idle();if(world.Boundary!=DecisionBoundary.Action||world.Entities.Single(e=>e.Kind==EntityKind.Adventure).Fields[NativeAdventureContract.Stage].AsText()!="battle")throw new InvalidOperationException("Automatic battle actions cannot operate an adventure panel.");}
    public void BeginPlay(long card,long target){BattleAction();operation=Environment().Start(card,target);}
    public void BeginSkill(long skill,long target=0){BattleAction();operation=Environment().StartSkill(skill,target);}
    public void BeginEndTurn(){BattleAction();operation=Environment().StartPlayerEndTurn(world);}
    public void BeginSelection(long task,long prompt,SelectionEndReason reason,IEnumerable<long> selected,ExternalChoiceAuthority authority)
    {
        Idle();if(!Enum.IsDefined(typeof(ExternalChoiceAuthority),authority))throw new ArgumentOutOfRangeException(nameof(authority));
        var choices=NativeCoroutineState.Choices(world.Fork());if(!choices.Any(choice=>choice.Task==task&&choice.Prompt.Id==prompt))throw new InvalidOperationException("The selection receipt is stale.");operation=Environment().ResumeCoroutineChoice(world,task,prompt,reason,selected);
    }
    public void BeginSelectionView(long task,long prompt,long view,ExternalChoiceAuthority authority)
    {Idle();if(!Enum.IsDefined(typeof(ExternalChoiceAuthority),authority))throw new ArgumentOutOfRangeException(nameof(authority));operation=Environment().StartChoiceView(world,task,prompt,view);}
    public void BeginBattleSettlement(){Idle();operation=Environment().StartAdventure(world,"battle-settlement",world.Entities.Single(e=>e.Kind==EntityKind.Battle).Id);}
    /// <summary>Admits an authoritative native ReadyToInit command observed at the map boundary.</summary>
    public void BeginObservedEncounter(string definition)
    {
        Idle();
        var role = world.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        if (role.Fields[NativeAdventureContract.Stage].AsText() is not ("map-ready" or "map-layout"))
            throw new InvalidOperationException("An observed encounter requires a prepared map.");
        operation = Environment().StartObservedEncounter(world, definition);
    }
    public void ProvideEntropy(long request,ExecutionStamp stamp,IEnumerable<Guid> samples,string provenance)
    {Idle();world=NativeAdventureEntropy.Provide(world,request,stamp,samples,provenance);}
    public void ProvideRandomSeed(long request,ExecutionStamp stamp,int seed,string provenance)
    {Idle();world=NativeAdventureEntropy.ProvideSeed(world,request,stamp,seed,provenance);}
    public void ProvideInitialSystemRandom(long request, ExecutionStamp stamp, IReadOnlyList<int> values)
    {Idle();world=NativeAdventureEntropy.ProvideInitialSystemRandom(world,request,stamp,values);}
    public void BeginFramePhase(string phase,NativeFrameClock clock)
    {Idle();var state=world.Fork();var schedule=state.Entities[NativeFrameSchedule.Find(state)];operation=Environment().StartFramePhase(world,phase,checked(schedule.Fields["tick"].AsInt64()+1),clock);}
    public RuleAdvanceResult Advance(int budget,Func<bool>? deadline=null)
    {
        if(operation==null)throw new InvalidOperationException("Begin an adventure operation first.");var result=operation.Advance(budget,deadline);
        if(result.Kind==RuleAdvanceKind.Completed){var state=operation.Snapshot().Fork();NativeAdventureCheckpoint.RebindBattleEpoch(state);state.Execution=new ExecutionStamp(state.Execution.RunId,state.Execution.BattleId,state.Execution.ControlSessionId,checked(state.Execution.Revision+1));state.Boundary=NativeAdventureContract.Boundary(state);world=state.Build();operation=null;}return result;
    }
}
