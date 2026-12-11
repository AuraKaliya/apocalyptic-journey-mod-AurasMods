using System;
using Aura.Core.Api.Diagnostics;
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
    internal static Action<string>? NativeSink => native == null ? null : native.Write;
    internal void AttachNativeLogs()
    {
        if (native == this) return;
        native = this;
        Application.quitting += Close;
        UpdateNativeCapture();
    }
    private bool unityAttached, commandAttempted;
    internal void UpdateNativeCapture()
    {
        if (!ReferenceEquals(native,this)) return;
        bool player = options.Enabled && options.Owner.Length!=0;
        bool unity = player && options.Unity;
        if (unity != unityAttached)
        {
            if(unity) Application.logMessageReceivedThreaded += HearUnity;
            else Application.logMessageReceivedThreaded -= HearUnity;
            unityAttached = unity;
        }
        if (!player || !options.Commands)
        {
            if (logHooks != null) ReleaseHooks();
            commandAttempted = false;
            return;
        }
        if (commandAttempted) return;
        commandAttempted = true;
        logHooks = new Harmony(LogPatch);
        try
        {
            foreach (string name in new[] { "Log", "LogWarning", "LogError" })
                logHooks.Patch(AccessTools.Method(typeof(Commands), "$Rougamo_" + name, new[] { typeof(string), typeof(string) }),
                    prefix: new HarmonyMethod(typeof(RuntimeDiagnostics), nameof(EnterCommand)));
        }
        catch (Exception ex)
        {
            ReleaseHooks();
            Diag.For(Write,"diagnostics.commands-unavailable")?.Write(("reason",ex));
        }
    }
    private void ReleaseHooks()
    {
        try { logHooks?.UnpatchAll(LogPatch); }
        catch(Exception ex) { WriterFault(ex); }
        logHooks = null;
    }
    private void DetachNativeLogs()
    {
        if (ReferenceEquals(native,this))
        {
            if (unityAttached) Application.logMessageReceivedThreaded -= HearUnity;
            Application.quitting -= Close;
            native = null;
        }
        ReleaseHooks();
        preferenceWatch?.Dispose(); preferenceWatch = null;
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
            try { sink.PrivateEntry("Command", level, __0 ?? "", __1 ?? "", ""); } catch(Exception e) { sink.WriterFault(e); }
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
            try { PrivateEntry("Unity", severity, type.ToString(), message, cfg.Stack == "All" || cfg.Stack == "ErrorsOnly" && severity == Severity.Error ? stack : ""); } catch(Exception e) { WriterFault(e); }
        }
    }
}
