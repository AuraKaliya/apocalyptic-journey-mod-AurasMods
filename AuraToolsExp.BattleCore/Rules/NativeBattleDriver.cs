using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>
/// Serial external driver for the admitted battle world. Frame samples and player choices are inputs;
/// gameplay results always come from the frozen rules. Budget exhaustion preserves the current operation.
/// </summary>
public sealed class NativeBattleDriver
{
    private readonly RuleArchiveCandidate rules;
    private readonly IReadOnlyDictionary<string, NativeDamageType> damageTypes;
    private readonly NativeBattleEnvironment context;
    private BattleSnapshot world;
    private NativeActionSession? operation;
    public NativeBattleDriver(BattleSnapshot snapshot, RuleArchiveCandidate rules, IReadOnlyDictionary<string, NativeDamageType> damageTypes)
        : this(snapshot, rules, damageTypes, null) { }
    private NativeBattleDriver(BattleSnapshot snapshot, RuleArchiveCandidate rules, IReadOnlyDictionary<string, NativeDamageType> damageTypes, NativeBattleEnvironment? context)
    {
        if (snapshot.Rules.UniverseHash != rules.UniverseHash || snapshot.Rules.ScenarioHash != rules.ScenarioHash)
            throw new ArgumentException("The world and frozen rule package differ.");
        var battle = snapshot.Entities.Single(e => e.Kind == EntityKind.Battle);
        if (!battle.Fields.TryGetValue("flow/admitted", out var admitted) || !admitted.AsBoolean()) throw new NotSupportedException("Import the captured world before driving it.");
        this.rules = rules; this.damageTypes = new System.Collections.ObjectModel.ReadOnlyDictionary<string, NativeDamageType>(damageTypes.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal)); world = snapshot;
        this.context = context ?? new NativeBattleEnvironment(snapshot, rules, this.damageTypes);
        if (snapshot.Frames.Count != 0) operation = Environment().Restore(snapshot);
    }
    public bool HasActiveOperation => operation != null;
    public BattleSnapshot Snapshot => operation?.Snapshot() ?? world;
    public IReadOnlyList<NativeCoroutineChoice> Choices => NativeCoroutineState.Choices(Snapshot.Fork());
    public SelectionPrompt? ActiveChoice => operation?.PendingChoice;
    public NativeBattleDriver Fork() => new(SnapshotCodec.Decode(SnapshotCodec.Encode(Snapshot)), rules, damageTypes, context);

    /// <summary>Continue from a caller-computed idle checkpoint of the same battle using the parsed rules.</summary>
    public NativeBattleDriver ForkAtIdleCheckpoint(BattleSnapshot checkpoint)
    {
        RequireIdle();
        if (checkpoint.Frames.Count != 0 || !world.Execution.Matches(checkpoint.Execution))
            throw new InvalidOperationException("An idle checkpoint must retain the current execution stamp and have no active frames.");
        return new NativeBattleDriver(checkpoint, rules, damageTypes, context.WithSnapshot(checkpoint));
    }

    private NativeBattleEnvironment Environment() => context.WithSnapshot(world);
    private void RequireIdle()
    {
        if (operation != null) throw new InvalidOperationException("Continue or resolve the current operation before supplying another input.");
    }
    public void BeginPlay(long card, long target)
    {
        RequireIdle(); if (world.Boundary != DecisionBoundary.Action) throw new InvalidOperationException("The battle is not ready for a card action.");
        operation = Environment().Start(card, target);
    }
    public void BeginEndTurn()
    {
        RequireIdle(); operation = Environment().StartPlayerEndTurn(world);
    }
    public void BeginSkill(long skill, long target = 0)
    {
        RequireIdle(); if (world.Boundary != DecisionBoundary.Action) throw new InvalidOperationException("The battle is not ready for a skill.");
        operation = Environment().StartSkill(skill, target);
    }
    public void BeginFramePhase(string phase, NativeFrameClock clock)
    {
        RequireIdle(); var state = world.Fork(); var schedule = state.Entities[NativeFrameSchedule.Find(state)];
        operation = Environment().StartFramePhase(world, phase, checked(schedule.Fields["tick"].AsInt64() + 1), clock);
    }
    public void BeginChoice(long task, long prompt, SelectionEndReason reason, IEnumerable<long> selected)
    {
        RequireIdle(); operation = Environment().ResumeCoroutineChoice(world, task, prompt, reason, selected);
    }
    public void BeginChoiceView(long task, long prompt, long view)
    {
        RequireIdle(); operation = Environment().StartChoiceView(world, task, prompt, view);
    }
    public void BeginCloseChoice(long task, long prompt)
    {
        RequireIdle(); operation = Environment().StartCloseChoice(world, task, prompt);
    }
    public void ResumeActiveChoice(long prompt, SelectionEndReason reason, IEnumerable<long> selected)
    {
        if (operation?.PendingChoice == null) throw new InvalidOperationException("No synchronous selection owns the current operation.");
        operation.Resume(prompt, reason, selected);
    }
    public RuleAdvanceResult Advance(int instructionBudget, Func<bool>? deadline = null)
    {
        if (operation == null) throw new InvalidOperationException("Begin an operation before advancing it.");
        var progress = operation.Advance(instructionBudget, deadline);
        if (progress.Kind == RuleAdvanceKind.Completed) { world = operation.Snapshot(); operation = null; }
        return progress;
    }
}
