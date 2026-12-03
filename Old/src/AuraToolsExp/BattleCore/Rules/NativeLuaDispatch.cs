using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Observed Lua function dispatch. Unknown function origins and nonempty chunks remain explicit gaps.</summary>
public static class NativeLuaDispatch
{
    public const string FunctionDefinition = "native:LuaFunction/v1", EnvironmentDefinition = "native:LuaEnvironment/v1";
    public static bool Verify(JToken? evidence, string phase)
    {
        if (evidence is not JObject source || (string?)source["schema"] != "aura.lua-dispatch-source.v1" ||
            (string?)source["origin"] != "observed-load-string-result" || (bool?)source["wrapperVerified"] != true ||
            (bool?)source["disposed"] != false || (string?)source["chunkName"] != phase || source["source"]?.Type != JTokenType.String) return false;
        using var sha = SHA256.Create();
        var hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes((string)source["source"]!))).Replace("-", "").ToLowerInvariant();
        return hash == (string?)source["sourceSha256"];
    }
    public static CilCompilation Compile(string id, string phase, JToken? evidence)
    {
        if (!Verify(evidence, phase)) return CilRuleCompiler.Reject("lua-function-source-unproven");
        // Whitespace-only chunks have no Lua instructions with gameplay effects.
        // Do not mistake comments/returns/other expressions for an empty body.
        if (!string.IsNullOrWhiteSpace((string)evidence!["source"]!)) return CilRuleCompiler.Reject("lua-nonempty-environment-dispatch-unbound");
        var instructions = new[] {
            new RuleInstruction(RuleCode.Constant, "phase", value: StateValue.Text(phase)),
            new RuleInstruction(RuleCode.Constant, "sourceHash", value: StateValue.Text((string)evidence["sourceSha256"]!)),
            new RuleInstruction(RuleCode.Invoke, key: "native.lua.dispatch-empty", arguments: new[] { "config", "phase", "sourceHash" }),
            new RuleInstruction(RuleCode.Return) };
        return new CilCompilation(new RuleProgram(id, new[] { "config" }, instructions), Array.Empty<string>(), 0, 0);
    }
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new Dictionary<string, RulePrimitive> {
        ["native.lua.dispatch-empty"] = (s, a) => {
            var executor = s.Entities[s.Entities[a[0].AsReference()].Fields["executor"].AsReference()];
            if (!executor.Fields.TryGetValue("lua/environment", out var env) || env.AsReference() == 0)
                throw new NotSupportedException("Lua environment initialization requires its own captured transition.");
            if (!executor.Fields.TryGetValue("lua/function/" + a[1].AsText(), out var reference))
                throw new NotSupportedException("The effective Lua delegate was not captured.");
            var function = s.Entities[reference.AsReference()];
            if (function.Definition != FunctionDefinition || function.Fields["sourceSha256"].AsText() != a[2].AsText() ||
                function.Fields["disposed"].AsBoolean() || s.Entities[env.AsReference()].Definition != EnvironmentDefinition || s.Entities[env.AsReference()].Fields["disposed"].AsBoolean())
                throw new InvalidDataException("Lua function/environment identity differs from the compiled dispatch.");
            s.Entities[function.Id] = function.WithField("environment", env); return null;
        }
    };
}
