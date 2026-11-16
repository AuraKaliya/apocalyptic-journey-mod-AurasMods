using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Cysharp.Threading.Tasks;

namespace AuraToolsBattleProbe;

public static class TaskPoolScenario
{
    public static int Verify(BattleSnapshot original)
    {
        var source = new BattleSnapshot(original.Rules, original.Execution, DecisionBoundary.PostAction,
            original.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget)
                .Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var owner = source.Entities.Single(e => e.Kind == EntityKind.Battle).Id;
        var type = typeof(UniTask).GetNestedType("WaitUntilPromise", BindingFlags.NonPublic)!;
        var poolType = typeof(UniTask).Assembly.GetType("Cysharp.Threading.Tasks.TaskPool`1", true)!.MakeGenericType(type);
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var maximum = (int)typeof(UniTask).Assembly.GetType("Cysharp.Threading.Tasks.TaskPool", true)!.GetField("MaxPoolSize", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;
        var state = source.Fork(); var pool = NativeTaskPool.Create(state, owner, "WaitUntil", maximum);
        var nativePool = Activator.CreateInstance(poolType)!;
        var natives = Enumerable.Range(0, 3).Select(_ => Activator.CreateInstance(type, true)!).ToArray();
        var ids = new long[3];
        var predicate = new RuleProgram("test:pool-predicate", new[] { "owner" }, new[] {
            new RuleInstruction(RuleCode.Constant, "ready", value: StateValue.Boolean(true)), new RuleInstruction(RuleCode.Return, input: "ready") });
        for (var i = 0; i < ids.Length; i++) ids[i] = NativeWaitPromise.Create(state, owner, predicate);
        var checks = 0;
        void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); checks++; }
        long NativeId(object? value) => value == null ? 0 : ids[Array.FindIndex(natives, candidate => ReferenceEquals(candidate, value))];
        void Compare()
        {
            state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
            Check((int)poolType.GetField("size", flags)!.GetValue(nativePool)! == state.Entities[pool].Fields["size"].AsInt32(), "Physical task pool size matches native");
            Check(NativeId(poolType.GetField("root", flags)!.GetValue(nativePool)) == state.Entities[pool].Fields["root"].AsReference(), "Task pool head has the same physical identity");
            for (var i = 0; i < ids.Length; i++)
                Check(NativeId(type.GetField("nextNode", flags)!.GetValue(natives[i])) == (state.Entities[ids[i]].Fields.TryGetValue("task/poolNext", out var next) ? next.AsReference() : 0), "Native pool next-node links survive restoration");
        }
        void Push(int index)
        {
            var expected = (bool)poolType.GetMethod("TryPush")!.Invoke(nativePool, new[] { natives[index] })!;
            Check(expected == NativeTaskPool.TryPush(state, pool, ids[index]), "Pool push gate and capacity match native"); Compare();
        }
        void Pop()
        {
            var args = new object?[] { null }; var expected = (bool)poolType.GetMethod("TryPop")!.Invoke(nativePool, args)!;
            var actual = NativeTaskPool.TryPop(state, pool);
            Check(expected == (actual != 0) && NativeId(args[0]) == actual, "Pool pop reuses the same physical node"); Compare();
        }
        Pop(); Push(0); Push(1); Push(2); Pop(); Pop(); Push(1); Pop(); Pop(); Pop();
        poolType.GetField("gate", flags)!.SetValue(nativePool, 1); state.Entities[pool] = state.Entities[pool].WithField("gate", StateValue.Int32(1));
        Push(0); Pop();
        poolType.GetField("gate", flags)!.SetValue(nativePool, 0); state.Entities[pool] = state.Entities[pool].WithField("gate", StateValue.Int32(0));
        poolType.GetField("size", flags)!.SetValue(nativePool, maximum); state.Entities[pool] = state.Entities[pool].WithField("size", StateValue.Int32(maximum)); Push(0);

        // Product lifetime: the old invocation must drain after GetResult resets and a subsequent rent reuses its object.
        state = source.Fork(); pool = NativeTaskPool.Create(state, owner, "Delay:Frames", 2);
        var task = NativePromiseLifetime.RentDelay(state, owner, pool, NativeDelayKind.Frames, 10);
        var callback = NativeTaskCompletion.CreateCallback(state, owner, new RuleProgram("test:pool-complete", new[] { "owner" }, new[] { new RuleInstruction(RuleCode.Return) }));
        NativeTaskCompletion.OnCompleted(state, task, 0, callback);
        var invocation = NativeTaskCompletion.TrySet(state, task, NativeTaskStatus.Succeeded, StateValue.Int32(0)).Invocation;
        Check(NativePromiseLifetime.GetResult(state, task, 0).Status == NativeTaskStatus.Succeeded && NativeTaskCompletion.Version(state, task) == 1, "Promise finally resets its core before pool return");
        var reused = NativePromiseLifetime.RentDelay(state, owner, pool, NativeDelayKind.Frames, 11, frames: 2);
        Check(reused == task && NativeTaskCompletion.PendingInvocations(state).Contains(invocation), "Rent preserves physical identity without deleting the old invocation");
        Check(NativeDelayPromise.MoveNext(state, reused, new NativeFrameClock(11, .1f, .1f), false) == NativeDelayResult.Waiting, "Reused delay uses its new creation frame");
        return checks;
    }
}
