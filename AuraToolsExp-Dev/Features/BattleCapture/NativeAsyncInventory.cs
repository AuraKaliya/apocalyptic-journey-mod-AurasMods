using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AuraToolsExp.BattleCore.Rules;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Read-only dependency evidence. This inventory is not an executable coroutine snapshot.</summary>
public sealed class NativeAsyncInventory
{
    public int Version { get; set; } = 4;
    public bool Executable { get; set; }
    public int Frame { get; set; }
    public int DeltaTimeBits { get; set; }
    public int UnscaledDeltaTimeBits { get; set; }
    public string AssemblyHash { get; set; } = "";
    public List<NativeAsyncRunner> Runners { get; set; } = new();
    public List<NativeAsyncYielder> Yielders { get; set; } = new();
    public List<NativeAsyncTask> Tasks { get; set; } = new();
    public List<string> Blockers { get; set; } = new();
    public NativeAsyncGraph Graph { get; set; } = new();
    public NativeCoroutineInventory? Coroutines { get; set; }
    public int CancellationBucketCount { get; set; }
    public int MainThreadCancellationBucket { get; set; }
    public int TaskPoolMaximum { get; set; }
    public int ConfigCancellationGraphRoot { get; set; }
    public List<NativeAsyncPoolInventory> Pools { get; set; } = new();
    public int[] TweenGraphRoots { get; set; } = Array.Empty<int>();
    public Dictionary<string, int> SelectionGraphRoots { get; set; } = new(StringComparer.Ordinal);

    internal static NativeAsyncInventory Capture(string assemblyHash, Func<object, long>? worldEntity = null, IReadOnlyDictionary<string, object>? selectionRoots = null)
    {
        var result = new NativeAsyncInventory { AssemblyHash = assemblyHash, Frame = Time.frameCount,
            DeltaTimeBits = Bits(Time.deltaTime), UnscaledDeltaTimeBits = Bits(Time.unscaledDeltaTime) };
        result.Graph.WorldEntityResolver = worldEntity;
        result.CancellationBucketCount = (int)(typeof(System.Threading.CancellationTokenSource).GetField("s_nLists", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null) ?? 0);
        if (result.CancellationBucketCount > 0) result.MainThreadCancellationBucket = Environment.CurrentManagedThreadId % result.CancellationBucketCount;
        if (assemblyHash != NativePlayerLoop.AssemblyHash) { result.Blockers.Add("scheduler-assembly-mismatch"); return result; }
        var assembly = AppDomain.CurrentDomain.GetAssemblies().Single(a => a.GetName().Name == "UniTask");
        result.TaskPoolMaximum = (int)(assembly.GetType("Cysharp.Threading.Tasks.TaskPool")?.GetField("MaxPoolSize", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null) ?? throw new NotSupportedException("Unknown task pool limit."));
        var configuration = BattleCaptureRuntime.Raw(typeof(Singleton<GameConfigManager>), "Instance");
        if (configuration != null) result.ConfigCancellationGraphRoot = result.Graph.Reference(BattleCaptureRuntime.Raw(configuration, "cts"));
        var helper = assembly.GetType("Cysharp.Threading.Tasks.PlayerLoopHelper", true)!;
        if (Read(helper, "runners") is not Array runners) { result.Blockers.Add("runner-array-unavailable"); return result; }
        var identities = new Dictionary<object, int>(new IdentityComparer());
        int TaskId(object? task)
        {
            if (task == null) return 0;
            if (identities.TryGetValue(task, out var existing)) return existing;
            var id = identities.Count + 1; identities.Add(task, id);
            var row = new NativeAsyncTask { Id = id, Type = task.GetType().FullName ?? task.GetType().Name, GraphRoot = result.Graph.Reference(task) };
            if (task is Delegate action) row.Callbacks["invoke"] = Describe(action);
            foreach (var field in task.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var value = field.GetValue(task);
                if (value is float f) row.Fields[field.Name + "/f32bits"] = Bits(f);
                else if (value == null || value is bool || value is int || value is short || value is long || value is string) row.Fields[field.Name] = value;
                else if (value is Delegate callback) row.Callbacks[field.Name] = Describe(callback);
                else if (field.Name == "core" && field.FieldType.FullName?.StartsWith("Cysharp.Threading.Tasks.UniTaskCompletionSourceCore`", StringComparison.Ordinal) == true)
                {
                    foreach (var name in new[] { "version", "completedCount", "hasUnhandledError" }) row.Fields["core/" + name] = Read(value, name);
                    if (Read(value, "continuation") is Delegate continuation) row.Callbacks["core/continuation"] = Describe(continuation);
                    row.Fields["core/continuationStateType"] = Read(value, "continuationState")?.GetType().FullName;
                }
                else row.Fields[field.Name + "/type"] = value.GetType().FullName;
            }
            result.Tasks.Add(row); return id;
        }
        for (var i = 0; i < runners.Length; i++)
        {
            var runner = runners.GetValue(i); if (runner == null) continue;
            NativeAsyncRunner row;
            // Capture runs on the Unity thread; no other RunCore may enter here.
            // Lock the native AddAction gates while copying slot/queue topology.
            lock (Read(runner, "runningAndQueueLock")!) lock (Read(runner, "arrayLock")!)
            {
                row = new NativeAsyncRunner { Timing = i, Running = (bool)Read(runner, "running")!, Tail = (int)Read(runner, "tail")! };
                row.Slots = ((Array)Read(runner, "loopItems")!).Cast<object?>().Select(TaskId).ToArray();
                var queue = Read(runner, "waitQueue")!; var values = (Array)Read(queue, "array")!;
                var head = (int)Read(queue, "head")!; var size = (int)Read(queue, "size")!;
                row.WaitQueue = Enumerable.Range(0, size).Select(n => TaskId(values.GetValue((head + n) % values.Length))).ToArray();
            }
            result.Runners.Add(row);
            if (row.Running) result.Blockers.Add("active-runner-locals-unavailable:" + i);
        }
        if (Read(helper, "yielders") is Array yielders)
            for (var i = 0; i < yielders.Length; i++)
            {
                var queue = yielders.GetValue(i); if (queue == null) continue;
                result.Yielders.Add(new NativeAsyncYielder { Timing = i, Running = (bool)Read(queue, "dequing")!,
                    ActionCount = (int)Read(queue, "actionListCount")!, WaitingCount = (int)Read(queue, "waitingListCount")!,
                    Actions = ((Array)Read(queue, "actionList")!).Cast<object?>().Select(TaskId).ToArray(),
                    Waiting = ((Array)Read(queue, "waitingList")!).Cast<object?>().Select(TaskId).ToArray() });
            }
        result.Coroutines = NativeCoroutineCapture.Capture(result.Graph);
        if (selectionRoots != null) foreach (var root in selectionRoots) result.SelectionGraphRoots.Add(root.Key, result.Graph.Reference(root.Value));
        foreach (var typeName in new[] { "Cysharp.Threading.Tasks.UniTask+DelayPromise", "Cysharp.Threading.Tasks.UniTask+DelayIgnoreTimeScalePromise", "Cysharp.Threading.Tasks.UniTask+DelayFramePromise", "Cysharp.Threading.Tasks.UniTask+NextFramePromise", "Cysharp.Threading.Tasks.UniTask+WaitUntilPromise", "Cysharp.Threading.Tasks.AutoResetUniTaskCompletionSource" })
        {
            var type = assembly.GetType(typeName); var pool = type?.GetField("pool", BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null);
            if (pool == null) { result.Blockers.Add("native-pool-unavailable:" + typeName); continue; }
            result.Pools.Add(new NativeAsyncPoolInventory { Type = typeName, GraphRoot = result.Graph.Reference(pool) });
        }
        var tweenAssembly = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a => a.GetName().Name == "DOTween");
        var manager = tweenAssembly?.GetType("DG.Tweening.Core.TweenManager");
        if (manager != null && NativeFieldReader.TryRead(manager, "_activeTweens", out var activeTweens) && activeTweens is Array tweens)
            result.TweenGraphRoots = tweens.Cast<object?>().Where(t => t != null).Select(result.Graph.Reference).ToArray();
        // These are distinct scheduling domains, not empty aliases of PlayerLoopRunner.
        result.Blockers.Add("diagnostic-inventory-requires-explicit-world-admission");
        result.Blockers.Add("cross-thread-promise-and-yielder-capture-not-atomic");
        result.Blockers.Add("active-yield-delegates-require-a-declared-continuation-recipe");
        result.Blockers.Add("arbitrary-coroutine-and-tween-callbacks-require-a-declared-recipe");
        return result;
    }
    private static int Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
    private static object? Read(object target, string name) => NativeFieldReader.TryRead(target, name, out var value) ? value : throw new NotSupportedException("Unknown native scheduler field: " + name);
    private static string[] Describe(Delegate callback) => callback.GetInvocationList().Select(d => (d.Method.DeclaringType?.FullName ?? "") + "." + d.Method.Name + " -> " + (d.Target?.GetType().FullName ?? "static")).ToArray();
    private sealed class IdentityComparer : IEqualityComparer<object>
    {
        public new bool Equals(object? a, object? b) => ReferenceEquals(a, b);
        public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
    }
}

public sealed class NativeAsyncPoolInventory
{
    public string Type { get; set; } = "";
    public int GraphRoot { get; set; }
}

public sealed class NativeAsyncRunner
{
    public int Timing { get; set; }
    public bool Running { get; set; }
    public int Tail { get; set; }
    public int[] Slots { get; set; } = Array.Empty<int>();
    public int[] WaitQueue { get; set; } = Array.Empty<int>();
}
public sealed class NativeAsyncTask
{
    public int Id { get; set; }
    public int GraphRoot { get; set; }
    public string Type { get; set; } = "";
    public SortedDictionary<string, object?> Fields { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, string[]> Callbacks { get; set; } = new(StringComparer.Ordinal);
}

public sealed class NativeAsyncYielder
{
    public int Timing { get; set; }
    public bool Running { get; set; }
    public int ActionCount { get; set; }
    public int WaitingCount { get; set; }
    public int[] Actions { get; set; } = Array.Empty<int>();
    public int[] Waiting { get; set; } = Array.Empty<int>();
}
