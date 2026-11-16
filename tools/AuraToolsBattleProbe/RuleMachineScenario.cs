using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

public static class RuleMachineScenario
{
    public static int Verify(BattleSnapshot input)
    {
        var assertions = 0;
        void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); assertions++; }
        var originalHash = SnapshotCodec.SemanticFingerprint(input);
        var working = input.Fork(); working.Frames.Clear(); working.Boundary = DecisionBoundary.PostAction;
        working.Entities[1] = working.Entities[1].WithField("ruleFixture/cooldown", StateValue.Int32(0));
        var cards = working.Entities.Values.Where(x => x.Kind == EntityKind.Card).Take(2).Select(x => x.Id).ToArray();
        if (cards.Length != 2) throw new InvalidOperationException("Rule interpreter fixture requires two captured cards.");
        var state = working.Build();
        var program = new RuleProgram("fixture:paid-choice", new[] { "owner", "cards" }, new[]
        {
            new RuleInstruction(RuleCode.Constant, output:"one", value:StateValue.Int32(1)),
            new RuleInstruction(RuleCode.ReadField, output:"old", input:"owner", key:"ruleFixture/cooldown"),
            new RuleInstruction(RuleCode.AddInt32, output:"paid", input:"old", other:"one"),
            new RuleInstruction(RuleCode.WriteField, input:"owner", other:"paid", key:"ruleFixture/cooldown"),
            new RuleInstruction(RuleCode.RecordCommitted, input:"one", key:"cooldown-paid"),
            new RuleInstruction(RuleCode.Choice, input:"cards", minimum:1, maximum:1, canCancel:true),
            new RuleInstruction(RuleCode.SelectionCancelled, output:"cancelled"),
            new RuleInstruction(RuleCode.Branch, input:"cancelled", target:11),
            new RuleInstruction(RuleCode.SelectionValues, output:"selected"),
            new RuleInstruction(RuleCode.WriteField, input:"owner", other:"selected", key:"ruleFixture/selected"),
            new RuleInstruction(RuleCode.Return),
            new RuleInstruction(RuleCode.WriteField, input:"owner", other:"old", key:"ruleFixture/cooldown"),
            new RuleInstruction(RuleCode.Return)
        });
        var arguments = new[] { StateValue.Reference(1), StateValue.References(cards) };
        var machine = RuleMachine.Start(state, new[] { program }, program.Id, 1, arguments, "fixture-action");
        Check(machine.Advance(3).Kind == RuleAdvanceKind.BudgetIncomplete && machine.Snapshot().Entities.Single(x => x.Id == 1).Fields["ruleFixture/cooldown"].AsInt32() == 0,
            "An instruction-limited prefix is resumable and cannot be a completed leaf.");
        Check(machine.Advance(20).Kind == RuleAdvanceKind.AwaitingSelection && machine.Snapshot().Entities.Single(x => x.Id == 1).Fields["ruleFixture/cooldown"].AsInt32() == 1,
            "Selection suspends after committing the cost.");
        var pending = machine.Snapshot();
        Check(pending.Frames.Single().CommittedEffects["cooldown-paid"].AsInt32() == 1, "Committed ledger survives a choice boundary.");
        var restored = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(pending)), new[] { program });
        Check(SnapshotDiff.Compare(pending, restored.Snapshot()).Count == 0, "Serialized continuation restores program, locals, order and payment exactly.");
        var cancelled = restored.Fork(); var confirmed = restored.Fork();
        cancelled.Resume(cancelled.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>());
        confirmed.Resume(confirmed.PendingChoice!.Id, SelectionEndReason.Confirmed, new[] { cards[1] });
        Check(cancelled.Advance(100).Kind == RuleAdvanceKind.Completed && cancelled.Snapshot().Entities.Single(x => x.Id == 1).Fields["ruleFixture/cooldown"].AsInt32() == 0,
            "Cancellation follows its explicit refund program.");
        Check(confirmed.Advance(100).Kind == RuleAdvanceKind.Completed && confirmed.Snapshot().Entities.Single(x => x.Id == 1).Fields["ruleFixture/selected"].AsReferences().Single() == cards[1],
            "Confirmed branch stores the selected physical identity.");
        Check(restored.PendingChoice != null && restored.Snapshot().Entities.Single(x => x.Id == 1).Fields["ruleFixture/cooldown"].AsInt32() == 1 &&
            SnapshotCodec.SemanticFingerprint(input) == originalHash, "Search branches cannot mutate their parent or the captured native input.");
        var changedInstructions = program.Instructions.ToArray(); changedInstructions[0] = new RuleInstruction(RuleCode.Constant, output:"one", value:StateValue.Int32(2));
        var changedProgram = new RuleProgram(program.Id, program.Parameters, changedInstructions);
        var rejected = false;
        try { RuleMachine.Restore(pending, new[] { changedProgram }); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "Same program ID with changed code cannot resume an old continuation.");
        var unknown = new RuleProgram("fixture:unknown", Array.Empty<string>(), new[] { new RuleInstruction(RuleCode.Unsupported, key:"missing-trigger"), new RuleInstruction(RuleCode.Return) });
        var blocked = RuleMachine.Start(state, new[] { unknown }, unknown.Id, 1, Array.Empty<StateValue>(), "unknown-action");
        Check(blocked.Advance(100).Kind == RuleAdvanceKind.Unsupported, "Unknown effects do not execute as no-ops.");
        Check(RuleMachine.Restore(blocked.Snapshot(), new[] { unknown }).Advance(100).Kind == RuleAdvanceKind.Unsupported, "Saving and restoring cannot bypass an unsupported instruction.");
        var loop = new RuleProgram("fixture:loop", Array.Empty<string>(), new[] { new RuleInstruction(RuleCode.Jump, target:0), new RuleInstruction(RuleCode.Return) });
        Check(RuleMachine.Start(state, new[] { loop }, loop.Id, 1, Array.Empty<StateValue>(), "loop-action").Advance(13).Kind == RuleAdvanceKind.BudgetIncomplete,
            "An infinite rule branch returns budget-incomplete instead of hanging or losing the adventure.");
        var atomic = new RuleProgram("fixture:atomic", Array.Empty<string>(), new[] { new RuleInstruction(RuleCode.Invoke, key:"incomplete"), new RuleInstruction(RuleCode.Return) });
        var primitives = new Dictionary<string, RulePrimitive> { ["incomplete"] = (branch, _) =>
        { branch.Entities[1] = branch.Entities[1].WithField("ruleFixture/cooldown", StateValue.Int32(999)); throw new RuleBudgetExceededException(); } };
        var transaction = RuleMachine.Start(state, new[] { atomic }, atomic.Id, 1, Array.Empty<StateValue>(), "atomic-action", primitives);
        Check(transaction.Advance(10).Kind == RuleAdvanceKind.BudgetIncomplete && transaction.Snapshot().Entities.Single(x => x.Id == 1).Fields["ruleFixture/cooldown"].AsInt32() == 0,
            "An incomplete primitive cannot partially commit and charge twice on retry.");
        var child = new RuleProgram("fixture:child", new[] { "cards" }, new[]
        {
            new RuleInstruction(RuleCode.Choice, input:"cards", canCancel:false),
            new RuleInstruction(RuleCode.SelectionValues, output:"selected"), new RuleInstruction(RuleCode.Return, input:"selected")
        });
        var parent = new RuleProgram("fixture:parent", new[] { "owner", "cards" }, new[]
        {
            new RuleInstruction(RuleCode.Call, output:"picked", key:child.Id, arguments:new[] { "cards" }),
            new RuleInstruction(RuleCode.WriteField, input:"owner", other:"picked", key:"ruleFixture/selected"), new RuleInstruction(RuleCode.Return)
        });
        var nested = RuleMachine.Start(state, new[] { parent, child }, parent.Id, 1, arguments, "nested-action");
        Check(nested.Advance(20).Kind == RuleAdvanceKind.AwaitingSelection && nested.Snapshot().Frames.Count == 2,
            "A selection inside a call preserves the complete caller stack.");
        nested = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(nested.Snapshot())), new[] { parent, child });
        rejected = false;
        try { nested.Resume(nested.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>()); } catch (InvalidOperationException) { rejected = true; }
        Check(rejected && nested.PendingChoice != null, "Rejected cancellation does not consume the continuation.");
        nested.Resume(nested.PendingChoice!.Id, SelectionEndReason.Confirmed, new[] { cards[0] });
        Check(nested.Advance(20).Kind == RuleAdvanceKind.Completed && nested.Snapshot().Entities.Single(x => x.Id == 1).Fields["ruleFixture/selected"].AsReferences().Single() == cards[0],
            "Restored child returns its physical selection to the original caller.");
        var deadline = RuleMachine.Start(state, new[] { parent, child }, parent.Id, 1, arguments, "deadline-action");
        var expiration = deadline.Advance(100, () => true);
        Check(expiration.Kind == RuleAdvanceKind.BudgetIncomplete && expiration.Instructions == 0, "Expired rule work does not start another instruction.");
        var faulty = new Dictionary<string, RulePrimitive> { ["incomplete"] = (_, __) => throw new NativeRuleFaultException("native fault") };
        var failed = RuleMachine.Start(state, new[] { atomic }, atomic.Id, 1, Array.Empty<StateValue>(), "fault-action", faulty);
        Check(failed.Advance(100).Kind == RuleAdvanceKind.Faulted && RuleMachine.Restore(failed.Snapshot(), new[] { atomic }, faulty).Advance(100).Kind == RuleAdvanceKind.Faulted,
            "A saved callback fault cannot be bypassed by restoring past the failing instruction.");
        var noValue = new RuleProgram("fixture:no-return-value", Array.Empty<string>(), new[] { new RuleInstruction(RuleCode.Return) });
        var wantsValue = new RuleProgram("fixture:expects-value", Array.Empty<string>(), new[]
        { new RuleInstruction(RuleCode.Call, output: "value", key: noValue.Id), new RuleInstruction(RuleCode.Return) });
        var badReturn = RuleMachine.Start(state, new[] { noValue, wantsValue }, wantsValue.Id, 1, Array.Empty<StateValue>(), "bad-return");
        Check(badReturn.Advance(20).Kind == RuleAdvanceKind.Faulted && badReturn.Snapshot().Frames.Count == 2 &&
            RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(badReturn.Snapshot())), new[] { noValue, wantsValue }).Advance(20).Kind == RuleAdvanceKind.Faulted,
            "A missing return value retains a valid halted child frame across transport.");
        return assertions;
    }
}
