using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Cysharp.Threading.Tasks;

namespace AuraToolsBattleProbe;

/// <summary>Uses the installed UniTask core as the oracle, including its short-token rollover and late registration behavior.</summary>
public static class TaskCompletionScenario
{
    public static int Verify(BattleSnapshot source)
    {
        var rootIds = source.Entities.Where(e => e.Kind == EntityKind.Adventure || e.Kind == EntityKind.Battle || e.Kind == EntityKind.Interaction || e.Kind == EntityKind.ControlBudget).ToArray();
        source = new BattleSnapshot(source.Rules, source.Execution, DecisionBoundary.PostAction,
            rootIds.Select(e => new StateEntity(e.Id, e.Kind, e.Definition, 0, e.Lifetime, new Dictionary<string, StateValue>())),
            Array.Empty<CardZone>(), Array.Empty<RandomStreamState>(), Array.Empty<KeyValuePair<string, int>>(), Array.Empty<ContinuationFrame>());
        var owner = source.Entities.Single(e => e.Kind == EntityKind.Battle).Id;
        var coreType = typeof(UniTask).Assembly.GetType("Cysharp.Threading.Tasks.UniTaskCompletionSourceCore`1", true)!.MakeGenericType(typeof(int));
        var flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        var callbackProgram = new RuleProgram("test:task-core-callback", new[] { "owner" }, new[] { new RuleInstruction(RuleCode.Return) });
        var checks = 0;
        void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); checks++; }
        string Error(Action action)
        {
            try { action(); return ""; }
            catch (TargetInvocationException error) { return error.InnerException!.GetType().FullName!; }
            catch (Exception error) { return error.GetType().FullName!; }
        }
        foreach (var completion in new[] { NativeTaskStatus.Succeeded, NativeTaskStatus.Faulted, NativeTaskStatus.Cancelled })
        foreach (var registerFirst in new[] { false, true })
        foreach (var initialToken in new short[] { 0, short.MaxValue, -1 })
        {
            var state = source.Fork(); var native = Activator.CreateInstance(coreType)!;
            coreType.GetField("version", flags)!.SetValue(native, initialToken);
            object? Invoke(string name, params object?[] args) => coreType.GetMethod(name, flags)!.Invoke(native, args);
            NativeTaskCompletion.Initialize(state, owner, StateValue.Int32(0), initialToken);
            var callback = NativeTaskCompletion.CreateCallback(state, owner, callbackProgram);
            var nativeCallbacks = 0; var savedCallbacks = 0;
            void Drain(long invocation)
            {
                if (invocation == 0) return;
                Check(NativeTaskCompletion.BeginInvocation(state, invocation, _ => callbackProgram) == callback, "Invocation retains its registered callback identity");
                state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
                savedCallbacks++; NativeTaskCompletion.EndInvocation(state, invocation);
                Check(Error(() => NativeTaskCompletion.EndInvocation(state, invocation)) == typeof(InvalidOperationException).FullName, "Duplicate completion delivery is rejected");
            }
            void Compare()
            {
                state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
                var token = NativeTaskCompletion.Version(state, owner);
                var actual = Invoke("GetStatus", token)!.ToString();
                var expected = NativeTaskCompletion.Status(state, owner, token).ToString();
                Check(actual == (expected == "Cancelled" ? "Canceled" : expected), "Native completion status matches");
                foreach (var pair in new[] { "version", "completedCount", "hasUnhandledError" })
                {
                    var key = pair == "hasUnhandledError" ? "unhandled" : pair;
                    var value = state.Entities[owner].Fields[NativeTaskCompletion.Prefix + key];
                    var nativeValue = coreType.GetField(pair, flags)!.GetValue(native)!;
                    Check(pair == "hasUnhandledError" ? (bool)nativeValue == value.AsBoolean() : Convert.ToInt32(nativeValue) == value.AsInt32(), "Native completion field matches: " + pair);
                }
                Check(nativeCallbacks == savedCallbacks, "Native and saved completion callback counts match");
            }
            void Register()
            {
                var nativeError = Error(() => Invoke("OnCompleted", (Action<object>)(_ => nativeCallbacks++), null, initialToken));
                var savedError = Error(() => Drain(NativeTaskCompletion.OnCompleted(state, owner, initialToken, callback)));
                Check(nativeError == savedError, "Native registration result and fault type match"); Compare();
            }
            bool CompleteNative() => completion == NativeTaskStatus.Succeeded ? (bool)Invoke("TrySetResult", 42)!
                : completion == NativeTaskStatus.Faulted ? (bool)Invoke("TrySetException", new InvalidOperationException("native-task-fault"))!
                : (bool)Invoke("TrySetCanceled", new CancellationToken(true))!;
            Compare();
            if (registerFirst) Register();
            var accepted = CompleteNative();
            var completed = NativeTaskCompletion.TrySet(state, owner, completion, StateValue.Int32(42), typeof(InvalidOperationException).FullName!, "native-task-fault");
            Drain(completed.Invocation); Check(accepted == completed.Accepted, "Native first completion wins"); Compare();
            accepted = CompleteNative();
            completed = NativeTaskCompletion.TrySet(state, owner, completion, StateValue.Int32(99), typeof(InvalidOperationException).FullName!, "duplicate");
            Drain(completed.Invocation); Check(accepted == completed.Accepted, "Duplicate completion keeps the original result"); Compare();
            Register(); Register();
            object? nativeResult = null;
            var resultError = Error(() => nativeResult = Invoke("GetResult", initialToken));
            var savedResult = NativeTaskCompletion.GetResult(state, owner, initialToken);
            Check(resultError == savedResult.ErrorType, "Native GetResult preserves fault versus cancellation");
            if (resultError.Length == 0) Check((int)nativeResult! == savedResult.Value.AsInt32(), "Native GetResult returns the winning value");
            Compare();
            Invoke("Reset"); NativeTaskCompletion.Reset(state, owner); Compare();
            Check(Error(() => Invoke("GetStatus", initialToken)) == Error(() => NativeTaskCompletion.Status(state, owner, initialToken)), "Reset invalidates old awaiter tokens");
            Check(NativeTaskCompletion.Generation(state, owner) == 1, "Pool generation remains distinct from the wrapping short token");
        }
        return checks + Reentrant(source, owner, callbackProgram);
    }

    private static int Reentrant(BattleSnapshot source, long owner, RuleProgram noop)
    {
        var state = source.Fork(); NativeTaskCompletion.Initialize(state, owner, StateValue.Int32(0));
        var callback = NativeTaskCompletion.CreateCallback(state, owner, noop);
        NativeTaskCompletion.OnCompleted(state, owner, 0, callback);
        var old = NativeTaskCompletion.TrySet(state, owner, NativeTaskStatus.Succeeded, StateValue.Int32(1)).Invocation;
        NativeTaskCompletion.BeginInvocation(state, old, _ => noop);
        NativeTaskCompletion.GetResult(state, owner, 0); NativeTaskCompletion.Reset(state, owner);
        NativeTaskCompletion.OnCompleted(state, owner, 1, callback);
        var next = NativeTaskCompletion.TrySet(state, owner, NativeTaskStatus.Succeeded, StateValue.Int32(2)).Invocation;
        state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
        NativeSnapshotReachability.Collect(state);
        NativeTaskCompletion.EndInvocation(state, old);
        if (!NativeTaskCompletion.PendingInvocations(state).SequenceEqual(new[] { next }) || NativeTaskCompletion.GetResult(state, owner, 1).Value.AsInt32() != 2)
            throw new InvalidOperationException("Old callback completion erased a reentrantly reused task generation.");
        NativeTaskCompletion.BeginInvocation(state, next, _ => noop); NativeTaskCompletion.EndInvocation(state, next);
        if (NativeTaskCompletion.PendingInvocations(state).Count != 0) throw new InvalidOperationException("Callback ownership did not drain.");
        return 2;
    }
}
