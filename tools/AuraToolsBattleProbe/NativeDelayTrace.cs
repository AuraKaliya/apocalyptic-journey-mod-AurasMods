using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using Cysharp.Threading.Tasks;
using HarmonyLib;
using UnityEngine;

namespace AuraToolsBattleProbe;

internal sealed class NativeDelayTrace : IDisposable
{
    private static NativeDelayTrace? active;
    private readonly Harmony harmony = new Harmony("AuraToolsBattleProbe.DelayInputs");
    private readonly MethodInfo create, release;
    internal readonly List<object> Rows = new List<object>();
    internal NativeDelayTrace()
    {
        if (active != null) throw new InvalidOperationException("A delay trace is already active.");
        var type = typeof(UniTask).GetNestedType("DelayPromise", BindingFlags.NonPublic)!;
        create = type.GetMethod("Create", BindingFlags.Static | BindingFlags.Public)!;
        release = type.GetMethod("TryReturn", BindingFlags.Instance | BindingFlags.NonPublic)!;
        harmony.Patch(create, postfix: new HarmonyMethod(typeof(NativeDelayTrace), nameof(Created)));
        harmony.Patch(release, prefix: new HarmonyMethod(typeof(NativeDelayTrace), nameof(Returning)));
        active = this;
    }
    private static void Created(object __result) => Record("rent", __result);
    private static void Returning(object __instance) => Record("return", __instance);
    private static void Record(string operation, object instance)
    {
        var owner = active; if (owner == null || owner.Rows.Count >= 10000) return;
        var fields = BindingFlags.Instance | BindingFlags.NonPublic;
        var core = instance.GetType().GetField("core", fields)!.GetValue(instance)!;
        var version = core.GetType().GetProperty("Version")!.GetValue(core, null);
        owner.Rows.Add(new { operation, frame = Time.frameCount, instance = RuntimeHelpers.GetHashCode(instance), version,
            caller = string.Join("\n", new StackTrace().GetFrames().Select(f => f.GetMethod()).Where(m => m != null).Take(20).Select(m => m!.DeclaringType?.FullName + "." + m.Name)) });
    }
    public void Dispose() { if (active != this) return; active = null; harmony.Unpatch(create, HarmonyPatchType.Postfix, harmony.Id); harmony.Unpatch(release, HarmonyPatchType.Prefix, harmony.Id); }
}
