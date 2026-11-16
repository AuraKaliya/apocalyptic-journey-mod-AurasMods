using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

public static class RetrievalProgramScenario
{
    public static int Verify(BattleSnapshot source)
    {
        var count = 0;
        void Check(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); count++; }
        var fork = source.Fork(); fork.Frames.Clear(); fork.Boundary = DecisionBoundary.Action;
        var adventure = fork.Entities.Values.Single(x => x.Kind == EntityKind.Adventure).Id;
        var battle = fork.Entities.Values.Single(x => x.Kind == EntityKind.Battle).Id;
        var player = fork.Entities.Values.First(x => x.Kind == EntityKind.Unit).Id;
        var card = fork.Entities.Values.First(x => x.Kind == EntityKind.Card).Id;
        var executor = fork.Entities.Keys.Max() + 1;
        fork.Entities[executor] = new StateEntity(executor, EntityKind.StateBlock, "native:ScriptExecutor", card, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["Self"] = StateValue.Reference(player), ["ObjectList"] = StateValue.Reference(executor+1) });
        fork.Entities[executor+1] = new StateEntity(executor+1, EntityKind.StateBlock, NativeStatusLists.Definition, card, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["items"] = StateValue.References(Array.Empty<long>()),["version"]=StateValue.Int32(0) });
        fork.Entities[adventure] = fork.Entities[adventure].WithField(NativeRetrievalProgram.Cooldown, StateValue.Int32(3));
        fork.Entities[battle] = fork.Entities[battle].WithField("handCapacity", StateValue.Int32(10));
        fork.Zones.Clear();
        foreach (var kind in new[] { CardZoneKind.Draw, CardZoneKind.Discard, CardZoneKind.Hand, CardZoneKind.PendingCreation })
            fork.Zones.Add(new CardZone(player, kind, kind == CardZoneKind.Draw ? new[] { card } : Array.Empty<long>()));
        var state = fork.Build();
        RuleMachine Start(BattleSnapshot input, bool canShow) => RuleMachine.Start(input, new[] { NativeRetrievalProgram.Program }, NativeRetrievalProgram.Program.Id, player,
            new[] { StateValue.Reference(adventure), StateValue.Reference(battle), StateValue.Reference(player), StateValue.Reference(executor), StateValue.Boolean(canShow) },
            "retrieval-rule-test", NativeRetrievalProgram.Primitives);
        int Cooldown(RuleMachine machine) => machine.Snapshot().Entities.Single(x => x.Id == adventure).Fields[NativeRetrievalProgram.Cooldown].AsInt32();
        var hidden = Start(state, false);
        Check(hidden.Advance(100).Kind == RuleAdvanceKind.Completed && Cooldown(hidden) == 4 && hidden.PendingChoice == null,
            "An unopened native selection does not execute the cancellation callback or refund.");
        var running = Start(state, true);
        Check(running.Advance(100).Kind == RuleAdvanceKind.AwaitingSelection && Cooldown(running) == 4 &&
            running.Snapshot().Frames.Single().CommittedEffects["skillCooldownIncrement"].AsInt32() == 1, "Retrieval pays before persisting its choice.");
        var cancelled = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(running.Snapshot())), new[] { NativeRetrievalProgram.Program }, NativeRetrievalProgram.Primitives);
        cancelled.Resume(cancelled.PendingChoice!.Id, SelectionEndReason.UserCancelled, Array.Empty<long>());
        Check(cancelled.Advance(100).Kind == RuleAdvanceKind.Completed && Cooldown(cancelled) == 0, "Native retrieval cancellation resets all cooldown, not only the last increment.");
        running.Resume(running.PendingChoice!.Id, SelectionEndReason.Confirmed, new[] { card });
        Check(running.Advance(100).Kind == RuleAdvanceKind.Completed && running.Snapshot().Zones.Single(x => x.Kind == CardZoneKind.PendingCreation).Cards.Single() == card &&
            running.Snapshot().Zones.Single(x => x.Kind == CardZoneKind.Hand).Cards.Count == 0,
            "Retrieval completion queues the instance without inventing completed Init/Draw/event effects.");
        var full = state.Fork(); full.Entities[battle] = full.Entities[battle].WithField("handCapacity", StateValue.Int32(0));
        var blocked = Start(full.Build(), true);
        Check(blocked.Advance(100).Kind == RuleAdvanceKind.Completed && Cooldown(blocked) == 3, "A full hand blocks payment.");
        var overflow = state.Fork(); overflow.Entities[battle] = overflow.Entities[battle].WithField("handCapacity", StateValue.Int32(0));
        overflow.Zones[0] = new CardZone(player, CardZoneKind.Draw, Array.Empty<long>());
        NativeRetrievalProgram.RequestCreation(overflow, battle, player, card);
        Check(overflow.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.Single() == card, "Creation overflow appends the same instance to draw.");
        NativeRetrievalProgram.RequestCreation(overflow, battle, player, card);
        NativeRetrievalProgram.RequestCreation(overflow, battle, player, card);
        Check(overflow.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(new[] { card, card, card }), "Overflow preserves repeated occurrences of one object.");
        var repeated = overflow.Build().Fork(); repeated.Entities[battle] = repeated.Entities[battle].WithField("handCapacity", StateValue.Int32(10));
        var aliasChoice = Start(repeated.Build(), true);
        Check(aliasChoice.Advance(100).Kind == RuleAdvanceKind.AwaitingSelection && aliasChoice.PendingChoice!.Candidates.Single() == card,
            "Single-choice aliases retain one physical action without discarding pile occurrences.");
        aliasChoice.Resume(aliasChoice.PendingChoice!.Id, SelectionEndReason.Confirmed, new[] { card });
        Check(aliasChoice.Advance(100).Kind == RuleAdvanceKind.Completed && aliasChoice.Snapshot().Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.Count == 2,
            "Retrieval removes only the first occurrence from the native pile.");
        Check(state.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.Single() == card && state.Entities.Single(x => x.Id == adventure).Fields[NativeRetrievalProgram.Cooldown].AsInt32() == 3,
            "Cancelled, confirmed and overflow branches leave the source untouched.");
        return count;
    }
}
