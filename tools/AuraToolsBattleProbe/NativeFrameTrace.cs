using System;
using System.Collections.Generic;
using System.Reflection;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace AuraToolsBattleProbe;

/// <summary>Observe engine inputs only, before each installed UniTask phase.</summary>
internal sealed class NativeFrameTrace : IDisposable
{
    internal sealed class Sample
    {
        public string phase = "";
        public int frame, deltaBits, unscaledBits, scaledTimeBits, unscaledTimeBits;
    }
    private static NativeFrameTrace? active;
    private readonly Harmony harmony = new Harmony("AuraToolsBattleProbe.FrameInputs");
    private readonly MethodInfo run;
    private readonly int limit;
    private readonly Dictionary<object, string> phases = new Dictionary<object, string>();
    internal readonly List<Sample> Samples = new List<Sample>();
    internal bool Overflowed { get; private set; }
    internal NativeFrameTrace(int limit = 20000)
    {
        if (active != null) throw new InvalidOperationException("A native frame trace is already active.");
        this.limit = limit;
        var type = typeof(UniTask).Assembly.GetType("Cysharp.Threading.Tasks.Internal.ContinuationQueue", true)!;
        run = type.GetMethod("Run")!;
        var queues = (Array)typeof(PlayerLoopHelper).GetField("yielders", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
        var timing = type.GetField("timing", BindingFlags.Instance | BindingFlags.NonPublic)!;
        foreach (var queue in queues) if (queue != null) phases.Add(queue, timing.GetValue(queue)!.ToString()!);
        harmony.Patch(run, prefix: new HarmonyMethod(typeof(NativeFrameTrace), nameof(BeforePhase)));
        active = this;
    }
    private static void BeforePhase(object __instance)
    {
        var trace = active;
        if (trace == null || !trace.phases.TryGetValue(__instance, out var phase)) return;
        if (trace.Samples.Count >= trace.limit) { trace.Overflowed = true; return; }
        int Bits(float value) => BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
        trace.Samples.Add(new Sample { phase = phase, frame = Time.frameCount, deltaBits = Bits(Time.deltaTime), unscaledBits = Bits(Time.unscaledDeltaTime),
            scaledTimeBits = Bits(Time.time), unscaledTimeBits = Bits(Time.unscaledTime) });
    }
    public void Dispose()
    {
        if (active != this) return;
        active = null;
        harmony.Unpatch(run, HarmonyPatchType.Prefix, harmony.Id);
    }
}
