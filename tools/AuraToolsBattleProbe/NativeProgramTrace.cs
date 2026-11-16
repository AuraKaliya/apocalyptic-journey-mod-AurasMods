using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace AuraToolsBattleProbe;

/// <summary>Fixture-only observer. It never invokes a game getter, action or callback.</summary>
internal sealed class NativeProgramTrace : IDisposable
{
    private readonly Harmony harmony = new("AuraToolsBattleProbe.ProgramTrace");
    private static NativeProgramTrace? active;
    public List<string> Entries { get; } = new();
    public bool Overflow { get; private set; }
    public string? Error { get; private set; }
    public NativeProgramTrace()
    {
        if (active != null) throw new InvalidOperationException("Trace already active.");
        active = this;
        harmony.Patch(typeof(ScriptExecutor).GetMethod("RunScript", new[] { typeof(string) }),
            prefix: new HarmonyMethod(typeof(NativeProgramTrace), nameof(Before)));
    }
    private static void Before(ScriptExecutor __instance, string ScriptsName)
    {
        var trace = active; if (trace == null) return;
        try
        {
            if (trace.Entries.Count >= 16384) { trace.Overflow = true; return; }
            var data = Read(__instance, "dataConfig");
            var values = data == null ? null : Read(data, "_Vars") as IDictionary<string, string>;
            trace.Entries.Add((values != null && values.TryGetValue("Id", out var id) ? id : "unknown") + "/" + ScriptsName);
        }
        catch (Exception error) { trace.Error = error.GetType().FullName; }
    }
    private static object? Read(object value, string name)
    {
        for (var type = value.GetType(); type != null; type = type.BaseType)
        {
            var flags = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.DeclaredOnly;
            var field = type.GetField(name, flags) ?? type.GetField("<" + name + ">k__BackingField", flags);
            if (field != null) return field.GetValue(value);
        }
        return null;
    }
    public void Dispose() { harmony.UnpatchAll(harmony.Id); active = null; }
}
