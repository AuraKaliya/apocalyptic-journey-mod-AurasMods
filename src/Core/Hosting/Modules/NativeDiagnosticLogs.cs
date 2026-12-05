using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Aura.Core.Hosting.Modules;

internal sealed partial class RuntimeDiagnostics
{
    private const string LogPatch = "Aura.Core.Diagnostics.NativeCommand";
    [ThreadStatic] private static int emitting;
    private static RuntimeDiagnostics? native;
    private Harmony? logHooks;
    internal void AttachNativeLogs()
    {
        if (native == this) return;
        var patches = new Harmony(LogPatch);
        try
        {
            foreach (string name in new[] { "Log", "LogWarning", "LogError" })
                patches.Patch(AccessTools.Method(typeof(Commands), "$Rougamo_" + name, new[] { typeof(string), typeof(string) }),
                    prefix: new HarmonyMethod(typeof(RuntimeDiagnostics), nameof(EnterCommand)));
            logHooks = patches;
        }
        catch (Exception ex) { patches.UnpatchAll(LogPatch); Write("event=diagnostics.commands-unavailable reason=" + ex.GetBaseException().Message); }
        native = this;
        Application.logMessageReceivedThreaded += HearUnity;
    }
    private void DetachNativeLogs()
    {
        if (ReferenceEquals(native, this)) { Application.logMessageReceivedThreaded -= HearUnity; native = null; }
        logHooks?.UnpatchAll(LogPatch); logHooks = null; preferenceWatch?.Dispose(); preferenceWatch = null;
    }
    private static void EnterCommand(MethodBase __originalMethod, string __0, string __1)
    {
        var sink = native;
        if (sink == null || emitting > 0) return;
        var level = __originalMethod.Name.EndsWith("Error", StringComparison.Ordinal) ? Severity.Error :
            __originalMethod.Name.EndsWith("Warning", StringComparison.Ordinal) ? Severity.Warning : Severity.Info;
        lock (sink.gate)
        {
            var cfg = sink.options;
            if (!cfg.Enabled || !cfg.Commands || level < cfg.Minimum || cfg.Owner.Length == 0 || cfg.Exclude.Contains(__0 ?? "") ||
                cfg.Include.Count != 0 && !cfg.Include.Contains(__0 ?? "")) return;
            sink.PrivateEntry("Command", level, __0 ?? "", __1 ?? "", "");
        }
    }
    private void HearUnity(string message, string stack, LogType type)
    {
        if (emitting > 0) return;
        lock (gate)
        {
            var cfg = options;
            var severity = type == LogType.Log ? Severity.Info : type == LogType.Warning ? Severity.Warning : Severity.Error;
            if (!cfg.Enabled || !cfg.Unity || cfg.Owner.Length == 0 || severity < cfg.Minimum || !cfg.Types.Contains(type.ToString())) return;
            PrivateEntry("Unity", severity, type.ToString(), message, cfg.Stack == "All" || cfg.Stack == "ErrorsOnly" && severity == Severity.Error ? stack : "");
        }
    }
}
