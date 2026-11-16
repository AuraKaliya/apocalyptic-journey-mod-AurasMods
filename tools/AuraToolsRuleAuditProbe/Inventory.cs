using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Aura.Testing;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;
using Witch;
using Witch.Core;
using Witch.Mod;

namespace AuraToolsRuleAuditProbe;

internal static class Inventory
{
    private const BindingFlags RawFlags = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)).ToDictionary(c => c.Value);

    internal static JObject Capture(string mode)
    {
        var manager = Singleton<GameConfigManager>.Instance;
        var tables = (IDictionary)Raw(manager, "_tables")!;
        var cache = (IDictionary)Raw(typeof(Globals), "DataConfigCache")!;
        var registry = (IDictionary)Raw(typeof(ScriptExecutor), "AllScriptDict")!;
        var native = (HashSet<string>)Raw(manager, "NativeIds")!;
        var definitions = new JArray(); var bindings = new JArray(); var methods = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
        var methodQueue = new Queue<MethodBase>(); var compiled = new JArray();
        var mapping = JObject.Parse(File.ReadAllText(Path.Combine(Directory.GetParent(Application.dataPath)!.FullName, "acceptance-fixture.json")));
        foreach (var name in new[] { "Witch.dll", "Witch.Core.dll", "AllScripts.dll" })
            if (AuraToolsModIsolation.Hash(Path.Combine(Application.dataPath, "Managed", name)) !=
                AuraToolsModIsolation.Hash(Path.Combine((string)mapping["sourceGameData"]!, "Managed", name))) throw new InvalidDataException("Native assembly was modified: " + name);
        var tableEntries = new List<DictionaryEntry>(); foreach (DictionaryEntry pair in tables) tableEntries.Add(pair);
        foreach (var table in tableEntries.OrderBy(t => t.Key.ToString(), StringComparer.Ordinal))
        {
            var kind = table.Key.ToString()!; var rows = (IDictionary)Raw(table.Value, "dataDic")!;
            var locked = (HashSet<string>)Raw(table.Value, "LockedIds")!; var ordinal = 0;
            foreach (DictionaryEntry pair in rows)
            {
                var id = (string)pair.Key; var original = (IDictionary<string, string>)pair.Value;
                var config = cache[id]; var effective = (IDictionary<string, string>?)Raw(config, "_data") ?? original;
                var fields = new SortedDictionary<string, string>(effective, StringComparer.Ordinal);
                var executor = Raw(config, "scriptExecutor"); var cached = (IDictionary?)Raw(executor, "ScriptDict");
                var owner = manager.TryGetModDataConfigOwner(id, out var ownerMod) ? ownerMod.ModId : null;
                var key = "definition:" + kind + "/" + id;
                var row = new JObject { ["key"] = key, ["type"] = kind, ["id"] = id, ["ordinal"] = ordinal++,
                    ["fields"] = JObject.FromObject(fields), ["tableFields"] = JObject.FromObject(new SortedDictionary<string, string>(original, StringComparer.Ordinal)),
                    ["hash"] = HashText(kind + "\n" + JsonConvert.SerializeObject(fields)), ["locked"] = locked.Contains(id),
                    ["declaredNativeId"] = native.Contains(id), ["nativeOwner"] = owner, ["cached"] = config != null };
                definitions.Add(row);
                foreach (var field in fields.Where(f => f.Key.EndsWith("Script", StringComparison.OrdinalIgnoreCase)))
                {
                    var compiledKey = SafeIdentifier(id) + "_" + SafeIdentifier(field.Key);
                    var registered = registry[compiledKey] as Delegate;
                    var callback = (cached?[field.Key] as Delegate) ?? registered;
                    var chain = callback?.GetInvocationList().Select(item => DescribeDelegate(item, methodQueue)).ToArray() ?? Array.Empty<JObject>();
                    bindings.Add(new JObject { ["key"] = "binding:" + kind + "/" + id + "/" + field.Key, ["definition"] = key,
                        ["field"] = field.Key, ["text"] = field.Value, ["textHash"] = HashText(field.Value), ["definitionHash"] = (string)row["hash"]!,
                        ["dispatch"] = cached?[field.Key] != null ? "cached-delegate" : registered != null ? "compiled" : field.Value.Length == 0 ? "empty" : "unresolved-lua",
                        ["delegates"] = new JArray(chain), ["targetEnvironmentResolved"] = callback == null || chain.All(c => c["targetType"]!.Type == JTokenType.Null) });
                }
            }
        }
        foreach (DictionaryEntry pair in registry)
        {
            var callback = (Delegate)pair.Value;
            compiled.Add(new JObject { ["key"] = "compiled:" + pair.Key, ["delegates"] = new JArray(callback.GetInvocationList().Select(item => DescribeDelegate(item, methodQueue))) });
        }
        var roots = HostRoots.Capture(methodQueue, MethodKey);
        var hooks = new JArray();
        foreach (var phase in new[] { "Before", "After" })
        {
            var map = (IDictionary)Raw(typeof(ModHookRegistry), phase)!;
            foreach (DictionaryEntry pair in map)
                hooks.Add(new JObject { ["key"] = phase + ":" + pair.Key, ["delegates"] = new JArray(((IEnumerable)pair.Value).Cast<Delegate>().Select(d => DescribeDelegate(d, methodQueue))), ["mechanicalImpact"] = "unreviewed" });
        }
        while (methodQueue.Count > 0)
        {
            var method = methodQueue.Dequeue(); var key = MethodKey(method);
            if (methods.ContainsKey(key)) continue;
            methods.Add(key, ScanMethod(method, methodQueue));
        }
        var lua = new JArray(); var luaRoot = Path.Combine(Application.streamingAssetsPath, "LuaSource");
        if (Directory.Exists(luaRoot))
            foreach (var path in Directory.GetFiles(luaRoot, "*", SearchOption.AllDirectories).OrderBy(x => x, StringComparer.Ordinal))
                lua.Add(new JObject { ["path"] = path.Substring(luaRoot.Length + 1).Replace('\\', '/'), ["sha256"] = AuraToolsModIsolation.Hash(path) });
        return new JObject { ["schema"] = "aura.rule-provenance-inventory.v1", ["mode"] = mode, ["boundary"] = "main-menu-after-native-precompile-empty-profile",
            ["trainingEligible"] = false, ["nativeAssemblies"] = Assemblies(), ["definitions"] = definitions,
            ["bindings"] = bindings, ["compiled"] = new JArray(compiled.OrderBy(x => (string)x["key"]!, StringComparer.Ordinal)),
            ["methods"] = new JArray(methods.Values), ["luaSources"] = lua, ["patches"] = Patches(), ["nativeModHooks"] = hooks,
            ["scopeRevision"] = HostRoots.ScopeRevision, ["rootContractSha256"] = HostRoots.ContractHash, ["roots"] = roots,
            ["dependencyAnalysis"] = "CIL static references and string clues only; dynamic and effect semantics remain unresolved" };
    }

    private static JObject DescribeDelegate(Delegate callback, Queue<MethodBase> queue)
    {
        queue.Enqueue(callback.Method);
        var target = callback.Target;
        var fields = new JArray();
        if (target != null)
            foreach (var field in target.GetType().GetFields(RawFlags).Where(f => !f.IsStatic).OrderBy(f => f.Name, StringComparer.Ordinal))
            {
                var value = field.GetValue(target);
                // Do not invoke properties, Lua functions or ToString on opaque host objects.
                fields.Add(new JObject { ["name"] = field.Name, ["type"] = field.FieldType.FullName,
                    ["value"] = value == null ? JValue.CreateNull() : value is string || value is bool || value is int ? JToken.FromObject(value) : new JValue("opaque:" + value.GetType().FullName) });
            }
        return new JObject { ["method"] = MethodKey(callback.Method), ["ilHash"] = Hash(callback.Method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>()),
            ["targetType"] = target?.GetType().FullName, ["targetFields"] = fields };
    }

    private static JObject ScanMethod(MethodBase method, Queue<MethodBase> queue)
    {
        var body = method.GetMethodBody(); var bytes = body?.GetILAsByteArray() ?? Array.Empty<byte>();
        var instructions = new JArray(); var strings = new JArray(); var references = new JArray(); var unresolved = new JArray();
        var offset = 0;
        while (offset < bytes.Length)
        {
            var start = offset; short value = bytes[offset++]; if (value == 0xfe) value = unchecked((short)(0xfe00 | bytes[offset++]));
            if (!Codes.TryGetValue(value, out var code)) throw new InvalidDataException("Unknown CIL opcode.");
            var item = new JObject { ["offset"] = start, ["opcode"] = code.Name };
            var size = OperandSize(code.OperandType, bytes, offset);
            if (offset + size > bytes.Length) throw new InvalidDataException("Truncated CIL operand.");
            if (code.OperandType == OperandType.InlineString)
            { var text = method.Module.ResolveString(BitConverter.ToInt32(bytes, offset)); item["string"] = text; strings.Add(text); }
            else if (code.OperandType == OperandType.InlineMethod || code.OperandType == OperandType.InlineField || code.OperandType == OperandType.InlineType || code.OperandType == OperandType.InlineTok)
            {
                var token = BitConverter.ToInt32(bytes, offset);
                try
                {
                    var member = method.Module.ResolveMember(token, method.DeclaringType?.GetGenericArguments(), method.IsGenericMethod ? method.GetGenericArguments() : null);
                    var memberKey = member is MethodBase m ? MethodKey(m) : member is Type resolvedType ? TypeKey(resolvedType)
                        : member.Module.Assembly.GetName().Name + ":" + member.MetadataToken.ToString("X8") + ":" + member.DeclaringType?.FullName + "::" + member.Name;
                    item["member"] = memberKey; item["memberName"] = member.DeclaringType?.FullName + "::" + member.Name;
                    references.Add(new JObject { ["offset"] = start, ["opcode"] = code.Name, ["member"] = memberKey, ["kind"] = member.MemberType.ToString() });
                    if (member is MethodBase nested && nested.Module.Assembly.GetName().Name == "AllScripts") queue.Enqueue(nested);
                }
                catch (Exception error) { unresolved.Add(new JObject { ["offset"] = start, ["token"] = token, ["error"] = error.GetType().Name }); }
            }
            else if (code.OperandType == OperandType.ShortInlineBrTarget) item["target"] = offset + 1 + unchecked((sbyte)bytes[offset]);
            else if (code.OperandType == OperandType.InlineBrTarget) item["target"] = offset + 4 + BitConverter.ToInt32(bytes, offset);
            else if (code.OperandType == OperandType.InlineSwitch)
            {
                var count = BitConverter.ToInt32(bytes, offset); var targets = new JArray();
                for (var i = 0; i < count; i++) targets.Add(offset + size + BitConverter.ToInt32(bytes, offset + 4 + 4 * i));
                item["targets"] = targets;
            }
            offset += size; instructions.Add(item);
        }
        return new JObject { ["key"] = MethodKey(method), ["assembly"] = method.Module.Assembly.GetName().Name,
            ["type"] = method.DeclaringType?.FullName, ["name"] = method.Name, ["token"] = method.MetadataToken, ["ilHash"] = Hash(bytes),
            ["initLocals"] = body?.InitLocals, ["exceptionRegions"] = body?.ExceptionHandlingClauses.Count ?? 0,
            ["instructions"] = instructions, ["strings"] = strings, ["references"] = references, ["unresolved"] = unresolved,
            ["semanticDependenciesComplete"] = false };
    }

    private static int OperandSize(OperandType kind, byte[] bytes, int offset)
    {
        switch (kind)
        {
            case OperandType.InlineNone: return 0;
            case OperandType.ShortInlineBrTarget: case OperandType.ShortInlineI: case OperandType.ShortInlineVar: return 1;
            case OperandType.InlineVar: return 2;
            case OperandType.InlineI8: case OperandType.InlineR: return 8;
            case OperandType.InlineSwitch: return checked(4 + 4 * BitConverter.ToInt32(bytes, offset));
            default: return 4;
        }
    }

    internal static JArray Assemblies() => new(AppDomain.CurrentDomain.GetAssemblies().Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location) &&
        new[] { "Witch", "Witch.Core", "AllScripts", "Loxodon.Framework.Obfuscation", "mscorlib" }.Contains(a.GetName().Name))
        .OrderBy(a => a.GetName().Name, StringComparer.Ordinal).Select(a => new JObject { ["name"] = a.GetName().Name,
            ["sha256"] = AuraToolsModIsolation.Hash(a.Location), ["mvid"] = a.ManifestModule.ModuleVersionId.ToString() }));

    private static JArray Patches()
    {
        var type = AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("HarmonyLib.Harmony", false)).FirstOrDefault(t => t != null);
        if (type == null) return new JArray();
        var methods = ((IEnumerable)type.GetMethod("GetAllPatchedMethods")!.Invoke(null, null)).Cast<MethodBase>();
        var result = new JArray();
        foreach (var method in methods.OrderBy(MethodKey, StringComparer.Ordinal))
        {
            var info = type.GetMethod("GetPatchInfo")!.Invoke(null, new object[] { method });
            var patches = new JArray();
            foreach (var kind in new[] { "Prefixes", "Postfixes", "Transpilers", "Finalizers" })
            {
                var list = info!.GetType().GetField(kind)?.GetValue(info) ?? info.GetType().GetProperty(kind)?.GetValue(info);
                if (list == null) continue;
                foreach (var patch in (IEnumerable)list)
                {
                    var owner = patch.GetType().GetField("owner")!.GetValue(patch)?.ToString();
                    var patchMethod = patch.GetType().GetProperty("PatchMethod")!.GetValue(patch) as MethodInfo;
                    patches.Add(new JObject { ["kind"] = kind, ["owner"] = owner, ["method"] = patchMethod == null ? null : MethodKey(patchMethod) });
                }
            }
            result.Add(new JObject { ["method"] = MethodKey(method), ["patches"] = patches, ["mechanicalImpact"] = "unreviewed" });
        }
        return result;
    }

    private static object? Raw(object? owner, string field) => owner == null ? null :
        (owner as Type ?? owner.GetType()).GetField(field, RawFlags)?.GetValue(owner is Type ? null : owner);
    private static string MethodKey(MethodBase method) => method.Module.Assembly.GetName().Name + ":" + method.MetadataToken.ToString("X8") + ":" + method.DeclaringType?.FullName + "::" + method.Name
        + (method.IsGenericMethod ? "<" + string.Join(",", method.GetGenericArguments().Select(TypeKey)) + ">" : "");
    private static string TypeKey(Type type) => type.Assembly.GetName().Name + ":type:" + (type.FullName ?? type.Name);
    private static string SafeIdentifier(string value) { var result = Regex.Replace(value, "[^\\w_]", "_"); return char.IsDigit(result[0]) ? "_" + result : result; }
    internal static string HashText(string text) => Hash(Encoding.UTF8.GetBytes(text));
    private static string Hash(byte[] bytes) { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
}
