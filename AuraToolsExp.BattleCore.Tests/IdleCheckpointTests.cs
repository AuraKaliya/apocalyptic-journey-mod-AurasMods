using System.Text;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class IdleCheckpointTests
{
    internal static int Run()
    {
        var files = RuleArchive.MemberNames.ToDictionary(name => name,
            name => name.EndsWith(".jsonl", StringComparison.Ordinal) ? Array.Empty<byte>() : Encoding.UTF8.GetBytes("{}"));
        var rules = RuleArchive.ReadCandidate(RuleArchive.CreateCandidate("idle-checkpoint-fixture", files));
        var identity = new RuleIdentity(rules.UniverseHash, new string('a', 64), rules.ScenarioHash);
        var stamp = new ExecutionStamp("run", "battle", "control", 3);
        var empty = new Dictionary<string, StateValue>();
        var entities = new[]
        {
            new StateEntity(1, EntityKind.Adventure, "native:adventure", 0, StateLifetime.Adventure,
                new Dictionary<string, StateValue> { [NativeDifficultyPrograms.CultureField] = StateValue.Text("en-US") }),
            new StateEntity(2, EntityKind.Battle, "native:battle", 0, StateLifetime.Battle,
                new Dictionary<string, StateValue>
                {
                    ["flow/admitted"] = StateValue.Boolean(true), ["localPlayer"] = StateValue.Reference(5),
                    ["clock/frame"] = StateValue.Int32(10)
                }),
            new StateEntity(3, EntityKind.Interaction, "native:interaction", 0, StateLifetime.Continuation, empty),
            new StateEntity(4, EntityKind.ControlBudget, "native:control", 0, StateLifetime.Battle, empty),
            new StateEntity(5, EntityKind.Unit, "fixture:player", 0, StateLifetime.Battle, empty)
        };
        var start = new BattleSnapshot(identity, stamp, DecisionBoundary.Action, entities, Array.Empty<CardZone>(),
            Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var driver = new NativeBattleDriver(start, rules, new Dictionary<string, NativeDamageType>());
        var idle = start.Fork();
        idle.Entities[2] = idle.Entities[2].WithField("clock/frame", StateValue.Int32(11));
        var checkpoint = idle.Build();
        var resumed = driver.ForkAtIdleCheckpoint(checkpoint);
        if (ReferenceEquals(resumed, driver) || !ReferenceEquals(resumed.Snapshot, checkpoint) || !ReferenceEquals(driver.Snapshot, start))
            throw new InvalidOperationException("Restoring an idle checkpoint must preserve the source driver.");
        var checks = 1;
        void Reject<T>(Action<SnapshotBuilder> mutate) where T : Exception
        {
            var changed = checkpoint.Fork();
            mutate(changed);
            try { driver.ForkAtIdleCheckpoint(changed.Build()); }
            catch (T) when (ReferenceEquals(driver.Snapshot, start)) { checks++; return; }
            throw new InvalidOperationException("The original driver accepted a foreign or active checkpoint.");
        }
        Reject<InvalidOperationException>(state => state.Execution = new ExecutionStamp("run", "next-battle", "control", 3));
        Reject<InvalidOperationException>(state => state.Execution = new ExecutionStamp("run", "battle", "other-control", 3));
        Reject<InvalidOperationException>(state => state.Execution = new ExecutionStamp("run", "battle", "control", 2));
        Reject<InvalidOperationException>(state => state.Frames.Add(new ContinuationFrame(1, "fixture:active", 0, 5, "pending", empty, empty)));
        Reject<ArgumentException>(state => state.Rules = new RuleIdentity(rules.UniverseHash, new string('b', 64), rules.ScenarioHash));
        Reject<ArgumentException>(state => state.Entities[1] = state.Entities[1].WithField(NativeDifficultyPrograms.CultureField, StateValue.Text("zh-CN")));
        Reject<NotSupportedException>(state => state.Entities[2] = state.Entities[2].WithField("flow/admitted", StateValue.Boolean(false)));
        return checks;
    }
}
