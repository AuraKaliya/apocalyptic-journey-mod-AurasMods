using System;
using System.Collections;
using System.Collections.Generic;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using XLua;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long CaptureLuaEnvironment(LuaTable? environment)
    {
        if (environment == null) return 0;
        var id = identities.Get(environment);
        if (!entities.ContainsKey(id)) entities[id] = new StateEntity(id, EntityKind.StateBlock, NativeLuaDispatch.EnvironmentDefinition, 0, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["disposed"] = StateValue.Boolean((bool)(ReadField(environment, "disposed") ?? true)) });
        return id;
    }
    private long CaptureLuaExecutor(VisualScriptExecutor executor, long id, long owner)
    {
        var fields = new Dictionary<string, StateValue> {
            ["lua/environment"] = StateValue.Reference(CaptureLuaEnvironment(ReadField(executor, "scriptExecutorEnv") as LuaTable)) };
        var config = ReadField(executor, "dataConfig");
        if (config != null) fields["config"] = StateValue.Reference(Data(config, EntityKind.StateBlock, owner));
        if (ReadField(executor, "ScriptDict") is IDictionary scripts)
            foreach (DictionaryEntry pair in scripts)
            {
                if (pair.Key is not string phase || pair.Value is not Delegate callback) { Gap("invalid-lua-dispatch", "entity/" + id, "Unexpected Lua dispatch entry."); continue; }
                var source = NativeLuaSourceObserver.Describe(callback); var function = NativeLuaSourceObserver.Function(callback);
                if (function == null || !NativeLuaDispatch.Verify(source, phase)) { Gap("unproved-lua-function", "entity/" + id + "/" + phase, "Actual Lua function source is unavailable."); continue; }
                var functionId = identities.Get(function);
                entities[functionId] = new StateEntity(functionId, EntityKind.StateBlock, NativeLuaDispatch.FunctionDefinition, 0, StateLifetime.Instance,
                    new Dictionary<string, StateValue> {
                        ["sourceSha256"] = StateValue.Text((string)source!["sourceSha256"]!),
                        ["disposed"] = StateValue.Boolean((bool)source["disposed"]!),
                        ["environment"] = StateValue.Reference(CaptureLuaEnvironment(NativeLuaSourceObserver.Environment(function))) });
                fields["lua/function/" + phase] = StateValue.Reference(functionId);
                if (!string.IsNullOrWhiteSpace((string)source["source"]!)) Gap("unbound-lua-environment-effects", "entity/" + id + "/" + phase, "Nonempty Lua globals/calls require semantic bindings.");
            }
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:VisualScriptExecutor", owner, StateLifetime.Instance, fields);
        return id;
    }
}
