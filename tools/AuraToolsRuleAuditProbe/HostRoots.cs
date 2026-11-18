using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAuditProbe;

internal static class HostRoots
{
    private static readonly byte[] Bytes = ReadContract();
    internal static readonly JObject Contract = JObject.Parse(System.Text.Encoding.UTF8.GetString(Bytes));
    internal static string ScopeRevision => (string)Contract["scopeRevision"]!;
    internal static string ContractHash { get { using var hash = SHA256.Create(); return BitConverter.ToString(hash.ComputeHash(Bytes)).Replace("-", "").ToLowerInvariant(); } }
    private static byte[] ReadContract()
    {
        using var input = typeof(HostRoots).Assembly.GetManifestResourceStream("AuraToolsRuleAudit.RootContract") ?? throw new InvalidDataException("Missing required-root contract.");
        using var buffer = new MemoryStream(); input.CopyTo(buffer); return buffer.ToArray();
    }
    internal static JArray Capture(Queue<MethodBase> queue, Func<MethodBase, string> key)
    {
        using var hash = SHA256.Create();
        var native = BitConverter.ToString(hash.ComputeHash(File.ReadAllBytes(typeof(GameApp).Assembly.Location))).Replace("-", "").ToLowerInvariant();
        if (native != (string?)Contract["nativeWitch"]) throw new NotSupportedException("The declared native root contract requires a reviewed host version.");
        var result = new JArray(); var ids = new HashSet<string>(StringComparer.Ordinal);
        const BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly;
        foreach (var declaration in ((JArray)Contract["roots"]!).Cast<JObject>())
        {
            var id = (string)declaration["id"]!; if (!ids.Add(id)) throw new InvalidDataException("Duplicate native operation root: " + id);
            var methods = new JArray(); var observed = new HashSet<string>(StringComparer.Ordinal);
            void Add(MethodBase method, string selector, string role)
            {
                var methodKey = key(method); if (!observed.Add(methodKey)) return; queue.Enqueue(method);
                methods.Add(new JObject { ["key"] = methodKey, ["selector"] = selector, ["role"] = role,
                    ["signature"] = method.DeclaringType!.FullName + "." + method.Name + "(" + string.Join(",", method.GetParameters().Select(p => p.ParameterType.FullName)) + ")",
                    ["ilHash"] = BitConverter.ToString(hash.ComputeHash(method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>())).Replace("-", "").ToLowerInvariant() });
            }
            var ownerName = (string)declaration["owner"]!;
            if (ownerName.Length != 0)
            {
                var owner = typeof(GameApp).Assembly.GetType(ownerName, true)!;
                foreach (var name in ((JArray)declaration["methods"]!).Values<string>())
                {
                    var matches = owner.GetMethods(flags).Where(m => m.Name == "$Rougamo_" + name).ToArray();
                    if (matches.Length == 0) matches = owner.GetMethods(flags).Where(m => m.Name == name).ToArray();
                    if (matches.Length == 0) throw new InvalidDataException("Required native entry is absent: " + ownerName + "." + name);
                    foreach (var method in matches.OrderBy(m => m.MetadataToken))
                    {
                        Add(method, name!, "entry");
                        foreach (var attribute in method.GetCustomAttributesData().Where(a => a.AttributeType.FullName == "System.Runtime.CompilerServices.IteratorStateMachineAttribute" || a.AttributeType.FullName == "System.Runtime.CompilerServices.AsyncStateMachineAttribute"))
                        {
                            var machine = (Type)attribute.ConstructorArguments.Single().Value!;
                            Add(machine.GetMethod("MoveNext", flags) ?? throw new InvalidDataException("Missing state-machine body."), name!, "state-machine-body");
                        }
                    }
                }
                if (declaration["callbacks"] is JArray callbacks)
                    foreach (var name in callbacks.Values<string>())
                    {
                        var method = owner.GetNestedTypes(flags).SelectMany(type => type.GetMethods(flags))
                            .Single(candidate => candidate.Name == name);
                        Add(method, name!, "registered-callback");
                    }
            }
            result.Add(new JObject { ["key"] = "root:" + id, ["need"] = declaration["need"], ["methods"] = methods,
                ["candidateTables"] = declaration["candidateTables"], ["externalOperations"] = declaration["externalOperations"],
                ["membershipResolved"] = false, ["contractSha256"] = ContractHash,
                ["reason"] = "Frozen declared operation entries; candidate tables and dynamic effects still require explicit membership/effect evidence." });
        }
        return result;
    }
}
