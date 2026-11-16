using System;
using System.Linq;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Native identity gate for the single typed CIL frontend. No legacy linear compiler remains.</summary>
public static class NativeValueProgramLowerer
{
    public static CilCompilation Analyze(string programId, Delegate callback)
    {
        var method = callback.Method;
        if (callback.Target != null || callback.GetInvocationList().Length != 1 || !method.IsStatic || method.ReturnType != typeof(void) ||
            method.Name != "Execute" || method.DeclaringType?.FullName?.StartsWith("AllScripts.AllScripts+", StringComparison.Ordinal) != true ||
            method.Module.Assembly.GetName().Name != "AllScripts" || method.GetParameters().Length != 1 || method.GetParameters()[0].ParameterType != typeof(ScriptExecutor))
            return CilRuleCompiler.Reject("not-a-native-static-script");
        var bindings = new CilClosureBindings(NativeCilBindings.Instance, type =>
            type.Module.Assembly.GetName().Name == "AllScripts" && type.FullName?.StartsWith("AllScripts.AllScripts+", StringComparison.Ordinal) == true &&
            (type.Name.StartsWith("<>c__DisplayClass", StringComparison.Ordinal) || CilClosureBindings.IsStatelessSingleton(type)) && type.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false),
            local => local.DeclaringType == method.DeclaringType && local.Name.Contains(">g__") &&
                local.IsDefined(typeof(System.Runtime.CompilerServices.CompilerGeneratedAttribute), false));
        var result = CilRuleCompiler.Compile(method, programId, new[] { "config" }, bindings, new[] { new[] { "executor" } });
        var dependencies = bindings.Programs;
        if (result.Program != null && dependencies.Append(result.Program).SelectMany(p => p.Instructions).Any(i => i.Code == RuleCode.Call && i.Key.StartsWith(NativeSkillEffectsPrograms.Prefix, StringComparison.Ordinal)))
            dependencies = dependencies.Concat(NativeSkillEffectsPrograms.Framework).Concat(NativeRoleWatchers.Programs).GroupBy(p => p.Id, StringComparer.Ordinal).Select(g => g.First()).ToArray();
        if (result.Program != null && dependencies.Append(result.Program).SelectMany(p => p.Instructions).Any(i => i.Code == RuleCode.Call && i.Key.StartsWith(NativeBuffPrograms.Prefix, StringComparison.Ordinal) || i.Code == RuleCode.Event && (i.Key == "native-add" || i.Key == "native-add-temporary")))
            dependencies = dependencies.Concat(NativeBuffPrograms.All).ToArray();
        if (result.Program != null && dependencies.Append(result.Program).SelectMany(p => p.Instructions).Any(i => i.Code == RuleCode.Invoke && i.Key.StartsWith("native.watchers.", StringComparison.Ordinal)))
            dependencies = dependencies.Concat(NativeRoleWatchers.Programs).ToArray();
        if (result.Program != null && dependencies.Append(result.Program).SelectMany(p => p.Instructions).Any(i => i.Code == RuleCode.Call && i.Key.StartsWith(NativeVitalPrograms.Prefix, StringComparison.Ordinal)))
            dependencies = dependencies.Concat(NativeVitalPrograms.All).Concat(NativeRoleWatchers.Programs).GroupBy(p => p.Id, StringComparer.Ordinal).Select(g => g.First()).ToArray();
        if (result.Program != null && dependencies.Append(result.Program).SelectMany(p => p.Instructions).Any(i => i.Code == RuleCode.Call && i.Key.StartsWith(NativeLifecyclePrograms.Prefix, StringComparison.Ordinal)))
            dependencies = dependencies.Concat(NativeLifecyclePrograms.All).Concat(NativeVitalPrograms.All).Concat(NativeBuffPrograms.All).Concat(NativeRoleWatchers.Programs).GroupBy(p => p.Id, StringComparer.Ordinal).Select(g => g.First()).ToArray();
        return result.WithDependencies(dependencies);
    }
    public static bool TryLower(string programId, Delegate callback, out RuleProgram? program, out string reason)
    {
        var result = Analyze(programId, callback); program = result.Program; reason = string.Join("; ", result.Issues);
        return program != null;
    }
}
