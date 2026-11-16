using System;
using System.Collections;
using System.Reflection;
using AuraToolsExp.Dll.Features.BattleCapture;
using HarmonyLib;

namespace AuraToolsBattleProbe;

/// <summary>Fixture-only observer at the server queue's actual pre-drain boundary.</summary>
internal sealed class NativeCommandCapture : IDisposable
{
    private static NativeCommandCapture? active;
    private readonly Harmony harmony = new("AuraToolsBattleProbe.CommandCapture");
    internal BattleCaptureResult? Result;
    internal Exception? Error;
    internal NativeCommandCapture()
    {
        if (active != null) throw new InvalidOperationException("A native command observation is already active.");
        active = this;
        harmony.Patch(typeof(FightManager).GetMethod("ProcessQueuedEvents", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public),
            prefix: new HarmonyMethod(typeof(NativeCommandCapture), nameof(Before)));
    }
    private static void Before(FightManager __instance)
    {
        var observer = active; if (observer == null || observer.Result != null || observer.Error != null) return;
        try
        {
            var queue = typeof(FightManager).GetField("eventList", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(__instance) as ICollection;
            if (queue?.Count > 0) observer.Result = BattleCaptureRuntime.Capture();
        }
        catch (Exception error) { observer.Error = error; }
    }
    public void Dispose() { harmony.UnpatchAll(harmony.Id); active = null; }
}
