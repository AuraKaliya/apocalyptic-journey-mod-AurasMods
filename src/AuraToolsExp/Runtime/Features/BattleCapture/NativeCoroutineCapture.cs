using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using AuraToolsExp.BattleCore.Rules;
using HarmonyLib;
using UnityEngine;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Observes native IEnumerator ownership from entry. Unity's opaque Coroutine handle alone cannot reconstruct an already suspended parent.</summary>
internal static class NativeCoroutineCapture
{
    private sealed class Entry
    {
        internal long Id, Parent;
        internal WeakReference Iterator = null!;
        internal WeakReference? Owner, Handle, Yielded;
        internal readonly List<WeakReference> Handles = new();
        internal string Method = "", State = "created";
        internal int FirstFrame, LastFrame, Calls;
        internal bool Active;
    }
    private static readonly ConditionalWeakTable<object, Entry> identities = new();
    private static readonly List<Entry> entries = new();
    private static readonly HashSet<Type> types = new();
    private static readonly List<string> blockers = new();
    private static readonly List<string> installed = new();
    [ThreadStatic] private static Stack<long>? active;
    private static long nextId;
    private static int mainThread, firstFrame;
    private static bool initialized;
    private const int MaximumEntries = 8192;
    private const BindingFlags InstanceFields = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    internal static object? ActiveHandSelection(FightUI owner,string operation)
    {
        if(!initialized||!MainThread())return null;
        var matches=entries.Where(e=>e.Active&&e.State=="suspended"&&e.Method.Contains("FightUI+<"+operation+">")&&ReferenceEquals(OwnerOf(e),owner)).Select(e=>e.Iterator.Target).Where(i=>i!=null).ToArray();
        return matches.Length==1?matches[0]:null;
    }

    internal static void Initialize()
    {
        if (initialized) return;
        initialized = true; mainThread = Thread.CurrentThread.ManagedThreadId; firstFrame = Time.frameCount;
        try
        {
            if (BattleCaptureRuntime.Hash(System.IO.File.ReadAllBytes(typeof(FightManager).Assembly.Location)) != "17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b")
            { Block("coroutine-game-assembly-mismatch"); return; }
            if (BattleCaptureRuntime.Hash(System.IO.File.ReadAllBytes(typeof(MonoBehaviour).Assembly.Location)) != "16a5dbde6c9cfe9a666d6869c39cb315992e0a4c503c24eb52aa8f6979b9313b")
            { Block("coroutine-unity-assembly-mismatch"); return; }
            var harmony = new Harmony("AuraToolsExp.BattleCapture.CoroutineOwnership");
            foreach (var root in new[] {
                (typeof(FightManager), "DOAllAction"), (typeof(FightManager), "DoAction"), (typeof(FightPlayer), "DoAction"), (typeof(OtherObj), "DoAction"),
                (typeof(FightUI), "TurnBtn"), (typeof(FightUI), "RemoveAllCardsAfterBurn"), (typeof(FightUI), "Wait"),
                (typeof(FightUI), "Burn"), (typeof(FightUI), "Throw"), (typeof(FightUI), "CardToAction"), (typeof(StatusManager), "PlayGraveAnimationState") })
            {
                var method = root.Item1.GetMethods(InstanceFields).SingleOrDefault(m => m.DeclaringType == root.Item1 && m.Name == root.Item2 && typeof(IEnumerator).IsAssignableFrom(m.ReturnType));
                var type = method?.GetCustomAttribute<IteratorStateMachineAttribute>()?.StateMachineType ?? root.Item1.GetNestedTypes(BindingFlags.Public | BindingFlags.NonPublic)
                    .SingleOrDefault(t => t.Name.StartsWith("<" + root.Item2 + ">d__", StringComparison.Ordinal));
                if (type == null) { Block("coroutine-entry-unavailable:" + root.Item1.FullName + "." + root.Item2); continue; }
                InstallIterator(harmony, type);
            }
            var uniTask = AppDomain.CurrentDomain.GetAssemblies().SingleOrDefault(a => a.GetName().Name == "UniTask");
            if (uniTask != null && BattleCaptureRuntime.Hash(System.IO.File.ReadAllBytes(uniTask.Location)) == NativePlayerLoop.AssemblyHash)
            {
                var adapter = uniTask.GetType("Cysharp.Threading.Tasks.UniTaskExtensions+ToCoroutineEnumerator");
                if (adapter != null) InstallIterator(harmony, adapter); else Block("coroutine-UniTask-adapter-unavailable");
            }
            else Block("coroutine-UniTask-assembly-unavailable");
            Patch(harmony, typeof(MonoBehaviour).GetMethod("StartCoroutine", new[] { typeof(IEnumerator) }), null, nameof(Started));
            Patch(harmony, typeof(MonoBehaviour).GetMethod("StopCoroutine", new[] { typeof(IEnumerator) }), null, nameof(StoppedIterator));
            Patch(harmony, typeof(MonoBehaviour).GetMethod("StopCoroutine", new[] { typeof(Coroutine) }), null, nameof(StoppedHandle));
            Patch(harmony, typeof(MonoBehaviour).GetMethod("StopAllCoroutines", Type.EmptyTypes), null, nameof(StoppedOwner));
        }
        catch (Exception error) { Block("coroutine-instrumentation:" + error.GetType().Name + ":" + error.Message); }
    }
    private static void InstallIterator(Harmony harmony, Type type)
    {
        if (types.Contains(type)) return;
        var method = type.GetMethods(InstanceFields).SingleOrDefault(m => m.ReturnType == typeof(bool) && m.GetParameters().Length == 0 && (m.Name == "MoveNext" || m.Name.EndsWith(".MoveNext", StringComparison.Ordinal)));
        if (method == null || method.GetMethodBody() == null) { Block("coroutine-movenext-unavailable:" + type.FullName); return; }
        harmony.Patch(method, prefix: Hook(nameof(Entering)), postfix: Hook(nameof(Exited)), finalizer: Hook(nameof(Faulted)));
        types.Add(type); installed.Add(type.FullName + ".MoveNext");
    }
    private static HarmonyMethod Hook(string name) => new(typeof(NativeCoroutineCapture).GetMethod(name, BindingFlags.Static | BindingFlags.NonPublic)!);
    private static void Patch(Harmony harmony, MethodInfo? method, string? prefix, string? postfix)
    {
        if (method == null || method.GetMethodBody() == null) { Block("coroutine-Unity-wrapper-unavailable:" + method?.Name); return; }
        harmony.Patch(method, prefix: prefix == null ? null : Hook(prefix), postfix: postfix == null ? null : Hook(postfix));
        installed.Add(method.DeclaringType?.FullName + "." + method.Name + "(" + string.Join(",", method.GetParameters().Select(p => p.ParameterType.Name)) + ")");
    }
    private static void Block(string value) { lock (blockers) if (blockers.Count < 128 && !blockers.Contains(value)) blockers.Add(value); }
    private static bool MainThread()
    {
        if (Thread.CurrentThread.ManagedThreadId == mainThread) return true;
        // Observe nothing off-thread. The presence of an unsupported caller remains visible.
        lock (blockers) Block("coroutine-off-main-thread"); return false;
    }
    private static Entry? Get(object iterator)
    {
        if (!types.Contains(iterator.GetType())) return null;
        if (identities.TryGetValue(iterator, out var existing)) return existing;
        if (entries.Count >= MaximumEntries)
        {
            entries.RemoveAll(entry => !entry.Iterator.IsAlive);
            if (entries.Count >= MaximumEntries) { Block("coroutine-owner-limit"); return null; }
        }
        var entry = new Entry { Id = ++nextId, Iterator = new WeakReference(iterator), Method = iterator.GetType().FullName ?? iterator.GetType().Name,
            FirstFrame = Time.frameCount, LastFrame = Time.frameCount, Parent = active != null && active.Count != 0 ? active.Peek() : 0 };
        entries.Add(entry); identities.Add(iterator, entry); return entry;
    }
    private static void Entering(object __instance, ref long __state)
    {
        __state = 0;
        try
        {
            if (!MainThread()) return;
            var entry = Get(__instance); if (entry == null) return;
            entry.Active = true; entry.State = "running"; entry.LastFrame = Time.frameCount; entry.Calls++;
            active ??= new Stack<long>(); active.Push(entry.Id); __state = entry.Id;
        }
        catch (Exception error) { Block("coroutine-entry-observer:" + error.GetType().Name); }
    }
    private static void Leave(long id)
    {
        if (id == 0) return;
        if (active == null || active.Count == 0 || active.Peek() != id) { Block("coroutine-observer-stack-mismatch"); active?.Clear(); }
        else active.Pop();
    }
    private static void Exited(object __instance, bool __result, long __state)
    {
        if (__state == 0) return;
        try
        {
            var entry = identities.GetValue(__instance, _ => throw new InvalidOperationException("Missing observed coroutine."));
            entry.Active = __result; entry.State = __result ? "suspended" : "completed"; entry.LastFrame = Time.frameCount;
            if (NativeFieldReader.TryRead(__instance, "<>2__current", out var current) && current != null)
            {
                entry.Yielded = new WeakReference(current);
                if (current is IEnumerator) { var child = Get(current); if (child != null && child.Parent == 0) child.Parent = entry.Id; }
            }
            else entry.Yielded = null;
        }
        catch (Exception error) { Block("coroutine-exit-observer:" + error.GetType().Name); }
        finally { Leave(__state); }
    }
    private static Exception? Faulted(Exception? __exception, object __instance, long __state)
    {
        if (__exception == null || __state == 0) return __exception;
        try { if (identities.TryGetValue(__instance, out var entry)) { entry.Active = false; entry.State = "faulted:" + __exception.GetType().FullName; entry.LastFrame = Time.frameCount; } }
        catch (Exception error) { Block("coroutine-fault-observer:" + error.GetType().Name); }
        finally { Leave(__state); }
        return __exception;
    }
    private static void Started(MonoBehaviour __instance, IEnumerator __0, Coroutine __result)
    {
        try
        {
            if (!MainThread() || __0 == null) return;
            var entry = Get(__0); if (entry == null) return;
            if (entry.Owner?.Target != null && !ReferenceEquals(entry.Owner.Target, __instance)) Block("coroutine-shared-iterator-has-multiple-hosts:" + entry.Id);
            entry.Owner = new WeakReference(__instance);
            if (__result != null)
            {
                entry.Handle = new WeakReference(__result);
                if (!entry.Handles.Any(handle => ReferenceEquals(handle.Target, __result))) entry.Handles.Add(entry.Handle);
                if (entry.Handles.Count > 1) Block("coroutine-shared-iterator-handle-lifetimes-unbound:" + entry.Id);
            }
        }
        catch (Exception error) { Block("coroutine-start-owner:" + error.GetType().Name); }
    }
    private static void StoppedIterator(IEnumerator __0)
    {
        try { if (MainThread() && __0 != null && identities.TryGetValue(__0, out var entry)) Stop(entry); }
        catch (Exception error) { Block("coroutine-stop-iterator:" + error.GetType().Name); }
    }
    private static void StoppedHandle(Coroutine __0)
    {
        try
        {
            if (MainThread() && __0 != null) foreach (var entry in entries.Where(e => e.Handles.Any(handle => ReferenceEquals(handle.Target, __0))))
            { if (entry.Handles.Count == 1) Stop(entry); else entry.State = "ambiguous-shared-handle-stop"; }
        }
        catch (Exception error) { Block("coroutine-stop-handle:" + error.GetType().Name); }
    }
    private static void StoppedOwner(MonoBehaviour __instance)
    {
        try { if (MainThread()) foreach (var entry in entries.Where(e => ReferenceEquals(OwnerOf(e), __instance))) Stop(entry); }
        catch (Exception error) { Block("coroutine-stop-owner:" + error.GetType().Name); }
    }
    private static object? OwnerOf(Entry entry)
    {
        var seen = new HashSet<long>(); var current = entry;
        while (seen.Add(current.Id))
        {
            if (current.Owner?.Target is object owner) return owner;
            var parent = current.Parent; var next = entries.FirstOrDefault(e => e.Id == parent);
            if (next == null) break;
            current = next;
        }
        return null;
    }
    private static void Stop(Entry entry)
    {
        var pending = new Queue<Entry>(); var seen = new HashSet<long>(); pending.Enqueue(entry);
        while (pending.Count != 0)
        {
            var current = pending.Dequeue(); if (!seen.Add(current.Id)) continue;
            current.Active = false; current.State = "stopped"; current.LastFrame = Time.frameCount;
            foreach (var child in entries.Where(e => e.Parent == current.Id && e.Handles.Count == 0)) pending.Enqueue(child);
        }
    }
    internal static NativeCoroutineInventory Capture(NativeAsyncGraph graph)
    {
        var result = new NativeCoroutineInventory { Initialized = initialized, FirstObservedFrame = firstFrame };
        if (!initialized || !MainThread()) { result.Blockers.Add("coroutine-observer-not-ready"); return result; }
        lock (blockers) result.Blockers.AddRange(blockers);
        result.InstalledMethods.AddRange(installed);
        if (active != null && active.Count != 0) result.Blockers.Add("coroutine-native-locals-in-flight");
        foreach (var entry in entries)
        {
            var iterator = entry.Iterator.Target; if (iterator == null) continue;
            result.Entries.Add(new NativeCoroutineInventoryEntry { Id = entry.Id, Parent = entry.Parent, State = entry.State, Active = entry.Active,
                FirstFrame = entry.FirstFrame, LastFrame = entry.LastFrame, MoveNextCalls = entry.Calls, Method = entry.Method,
                Iterator = graph.Reference(iterator), Owner = graph.Reference(OwnerOf(entry)), Handle = graph.Reference(entry.Handle?.Target), Handles = entry.Handles.Select(handle => graph.Reference(handle.Target)).ToArray(), Yielded = graph.Reference(entry.Yielded?.Target) });
        }
        result.Blockers.Add("coroutine-observation-does-not-certify-executable-state-machine-bindings");
        result.Blockers.Add("coroutine-observer-covers-declared-game-iterators-only");
        result.Blockers.Add("coroutine-implicit-owner-disable-and-destroy-need-lifecycle-binding");
        return result;
    }
}

public sealed class NativeCoroutineInventory
{
    public int Version { get; set; } = 1;
    public bool Initialized { get; set; }
    public int FirstObservedFrame { get; set; }
    public List<string> InstalledMethods { get; set; } = new();
    public List<string> Blockers { get; set; } = new();
    public List<NativeCoroutineInventoryEntry> Entries { get; set; } = new();
}
public sealed class NativeCoroutineInventoryEntry
{
    public long Id { get; set; }
    public long Parent { get; set; }
    public string Method { get; set; } = "";
    public string State { get; set; } = "";
    public bool Active { get; set; }
    public int FirstFrame { get; set; }
    public int LastFrame { get; set; }
    public int MoveNextCalls { get; set; }
    public int Iterator { get; set; }
    public int Owner { get; set; }
    public int Handle { get; set; }
    public int[] Handles { get; set; } = Array.Empty<int>();
    public int Yielded { get; set; }
}
