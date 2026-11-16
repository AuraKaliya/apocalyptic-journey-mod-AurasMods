using System;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

// Shared deterministic cases run on .NET and in Unity Mono; actual host calls live in DifficultyCases.
public static class DifficultyScenario
{
    public static int Verify(BattleSnapshot source)
    {
        var count = 0;
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); count++; }
        var branch = source.Fork(); branch.Frames.Clear(); branch.Boundary = DecisionBoundary.Action;
        var adventure = branch.Entities.Values.Single(x => x.Kind == EntityKind.Adventure);
        var fields = adventure.Fields.Where(x => !x.Key.StartsWith(NativeDifficultyPrograms.GameVarPrefix, StringComparison.Ordinal)).ToDictionary(x => x.Key, x => x.Value);
        fields[NativeDifficultyPrograms.CultureField] = StateValue.Text("en-US");
        branch.Entities[adventure.Id] = new StateEntity(adventure.Id, adventure.Kind, adventure.Definition, adventure.OwnerId, adventure.Lifetime, fields);
        var initial = branch.Build();
        BattleSnapshot Run(IEnumerable<int> ids, BattleSnapshot start)
        {
            var entry = NativeDifficultyPrograms.ComposeUse(ids);
            var machine = RuleMachine.Start(start, NativeDifficultyPrograms.Programs.Concat(new[] { entry }), entry.Id, adventure.Id,
                new[] { StateValue.Reference(adventure.Id) }, "difficulty-test", NativeDifficultyPrograms.Primitives);
            var result = machine.Advance(4096);
            if (result.Kind != RuleAdvanceKind.Completed) throw new InvalidOperationException(result.Detail);
            return machine.Snapshot();
        }
        string Value(BattleSnapshot snapshot, string key) => snapshot.Entities.Single(x => x.Id == adventure.Id).Fields[NativeDifficultyPrograms.GameVarPrefix + key].AsText();
        var repeated = Run(new[] { 3, 3, 11, 11, 9, 9, 9 }, initial);
        Check(Value(repeated, "EXEnemyHp") == "20" && Value(repeated, "RefreshCount") == "3", "Difficulty instances increment or overwrite according to the actual script.");
        Check(Value(repeated, "普通") == "0.15" && Value(repeated, "普通事件") == "-0.15", "Native Single arithmetic uses Mono-compatible text formatting.");
        Check(!initial.Entities.Single(x => x.Id == adventure.Id).Fields.ContainsKey(NativeDifficultyPrograms.GameVarPrefix + "EXEnemyHp"), "Rule execution leaves the input adventure unchanged.");
        var french = initial.Fork(); french.Entities[adventure.Id] = french.Entities[adventure.Id].WithField(NativeDifficultyPrograms.CultureField, StateValue.Text("fr-FR"));
        Check(Value(Run(new[] { 9 }, french.Build()), "普通") == "0,05", "Numeric culture is state, not the trainer machine locale.");
        var overflow = initial.Fork(); overflow.Entities[adventure.Id] = overflow.Entities[adventure.Id].WithField(NativeDifficultyPrograms.GameVarPrefix + "EXEnemyHp", StateValue.Text("2147483647"));
        Check(Value(Run(new[] { 3 }, overflow.Build()), "EXEnemyHp") == "-2147483639", "Native unchecked integer overflow is retained.");
        var unknownRejected = false;
        try { NativeDifficultyPrograms.ComposeUse(new[] { 12 }); } catch (NotSupportedException) { unknownRejected = true; }
        Check(unknownRejected, "Missing difficulty is not treated as an empty script.");
        Check(!NativeDifficultyPrograms.Programs.Any(x => x.Id == NativeDifficultyPrograms.ProgramId(22, "FightScript")), "Unmapped Action/HP listener stays outside the executable registry.");
        foreach (var program in NativeDifficultyPrograms.Programs)
            Check(RuleProgramJson.Decode(RuleProgramJson.Encode(program)).Fingerprint == program.Fingerprint, "Native difficulty programs survive transport.");
        var enemy = NativeEnemyGrowth.Compute(7, 5, 11, 2, 1.3f, 1.2f, 18, 1, 30, 10, 100, 2);
        Check(enemy.Attack == 12 && enemy.Defence == 7 && enemy.MaxHp == 66 && enemy.Actions == 2, "Enemy creation retains intermediate integer truncation and late HP order.");
        Check(NativeEnemyGrowth.GrowthCount(12, 1) == 0 && NativeEnemyGrowth.GrowthCount(13, 1) == 1 && NativeEnemyGrowth.GrowthCount(25, 4) == 0,
            "Native growth changes after the 12-layer boundary and excludes printed level four.");
        var ties = NativeEnemyGrowth.Compute(1, 0, 10, 1, 1, 1, 1, 1, 0, 0, 0, 0, 2.5f, .25f);
        Check(ties.Attack == 2 && ties.MaxHp == 3, "Native final rounding uses midpoint-to-even.");
        return count;
    }
}
