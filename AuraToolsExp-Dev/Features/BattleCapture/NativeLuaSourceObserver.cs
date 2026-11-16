using System;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using Newtonsoft.Json.Linq;
using XLua;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Records actual LoadString results without executing a chunk or resolving a Lua global.</summary>
internal static class NativeLuaSourceObserver
{
    private const string Owner = "AuraToolsExp.BattleCapture.LuaSources";
    private sealed class Source
    {
        internal string Text = "", Name = "";
        internal LuaTable Environment = null!;
    }
    private static readonly ConditionalWeakTable<LuaFunction, Source> Sources = new();
    private static bool initialized;
    internal static void Initialize()
    {
        if (initialized) return;
        var harmony = new Harmony(Owner);
        harmony.Patch(typeof(LuaEnv).GetMethods().Single(m => m.Name == "LoadString" && !m.IsGenericMethod),
            postfix: new HarmonyMethod(typeof(NativeLuaSourceObserver).GetMethod(nameof(Loaded), BindingFlags.Static | BindingFlags.NonPublic)!));
        harmony.Patch(typeof(LuaFunction).GetMethod("SetEnv")!,
            postfix: new HarmonyMethod(typeof(NativeLuaSourceObserver).GetMethod(nameof(Rebound), BindingFlags.Static | BindingFlags.NonPublic)!));
        initialized = true;
    }
    private static void Loaded(LuaEnv __instance, string chunk, string chunkName, LuaTable env, LuaFunction __result)
    {
        if (__result == null) return;
        Sources.Remove(__result);
        Sources.Add(__result, new Source { Text = chunk, Name = chunkName, Environment = env ?? __instance.Global });
    }
    private static void Rebound(LuaFunction __instance, LuaTable env)
    { if (Sources.TryGetValue(__instance, out var source)) source.Environment = env; }

    internal static JObject? Describe(Delegate callback)
    {
        var function = Function(callback);
        if (function == null || !Sources.TryGetValue(function, out var source)) return null;
        return new JObject { ["schema"] = "aura.lua-dispatch-source.v1", ["source"] = source.Text,
            ["sourceSha256"] = BattleCaptureRuntime.HashText(source.Text), ["chunkName"] = source.Name,
            ["origin"] = "observed-load-string-result", ["wrapperVerified"] = true,
            ["disposed"] = (bool)(BattleCaptureRuntime.Raw(function, "disposed") ?? true) };
    }
    internal static LuaTable? Environment(LuaFunction function) => Sources.TryGetValue(function, out var source) ? source.Environment : null;
    internal static LuaFunction? Function(Delegate callback)
    {
        if (!initialized || callback.Target == null || callback.GetInvocationList().Length != 1 || callback.Method.Module.Assembly != typeof(VisualScriptExecutor).Assembly) return null;
        var method = callback.Method; var il = method.GetMethodBody()?.GetILAsByteArray();
        // Exact wrapper: executor.CallLuaFunc(this.<function>); discard object[]; return.
        if (il == null || il.Length != 14 || il[0] != 0x03 || il[1] != 0x02 || il[2] != 0x7b || (il[7] != 0x28 && il[7] != 0x6f) || il[12] != 0x26 || il[13] != 0x2a) return null;
        var field = method.Module.ResolveField(BitConverter.ToInt32(il, 3));
        var called = method.Module.ResolveMethod(BitConverter.ToInt32(il, 8));
        if (field.FieldType != typeof(LuaFunction) || called.DeclaringType != typeof(VisualScriptExecutor) || called.Name != "CallLuaFunc") return null;
        // Another patch can replace the returned function or the wrapper's behavior.
        var observed = typeof(LuaEnv).GetMethods().Where(m => m.Name == "LoadString").Cast<MethodBase>()
            .Concat(new MethodBase[] { method, called, typeof(LuaFunction).GetMethod("SetEnv")! });
        if (observed.Any(m => Harmony.GetPatchInfo(m)?.Owners.Any(owner => owner != Owner) == true)) return null;
        return field.GetValue(callback.Target) as LuaFunction;
    }
}
