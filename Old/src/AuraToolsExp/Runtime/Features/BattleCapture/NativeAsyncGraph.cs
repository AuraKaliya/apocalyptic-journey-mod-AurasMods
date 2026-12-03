using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Read-only identity graph behind task completions, awaiters and cancellation registrations. Never executes getters or MoveNext.</summary>
public sealed class NativeAsyncGraph
{
    public int Version { get; set; } = 1;
    public List<NativeAsyncGraphNode> Nodes { get; set; } = new();
    public List<string> Blockers { get; set; } = new();
    private readonly Dictionary<object, int> identities = new(new IdentityComparer());
    private const int MaximumNodes = 8192;
    private const int MaximumArrayLength = 65536;
    internal Func<object, long>? WorldEntityResolver { get; set; }
    internal int Reference(object? value)
    {
        if (value == null) return 0;
        if (identities.TryGetValue(value, out var known)) return known;
        if (Nodes.Count >= MaximumNodes) { Blockers.Add("async-graph-node-limit:" + value.GetType().FullName); return -1; }
        var id = Nodes.Count + 1; identities.Add(value, id);
        var type = value.GetType(); var node = new NativeAsyncGraphNode { Id = id, Type = type.FullName ?? type.Name, WorldEntity = WorldEntityResolver?.Invoke(value) ?? 0 };
        Nodes.Add(node);
        if (value is Delegate callback)
        {
            foreach (var part in callback.GetInvocationList())
                node.Callbacks.Add(new NativeAsyncGraphCallback { Method = part.Method.DeclaringType?.FullName + "." + part.Method.Name,
                    Assembly = part.Method.Module.Assembly.GetName().Name ?? "", ModuleMvid = part.Method.Module.ModuleVersionId.ToString("N"),
                    MetadataToken = part.Method.MetadataToken, Target = Reference(part.Target) });
            return id;
        }
        if (value is Array array)
        {
            if (array.Rank != 1 || array.GetLowerBound(0) != 0 || array.Length > MaximumArrayLength)
            { node.Opaque = true; Blockers.Add("async-graph-array-shape:" + id); return id; }
            node.Fields["length"] = array.Length;
            for (var i = 0; i < array.Length; i++) Value(node, "item/" + i, array.GetValue(i), 0);
            return id;
        }
        if (!Supported(type))
        {
            node.Opaque = true;
            Blockers.Add("async-external-anchor:" + id + ":" + node.Type);
            return id;
        }
        Fields(node, "", value, 0); return id;
    }
    private static bool Supported(Type type)
    {
        var assembly = type.Assembly.GetName().Name; var name = type.FullName ?? "";
        return assembly == "UniTask" || assembly == "DOTween" ||
            assembly == "UnityEngine.CoreModule" && (name == "UnityEngine.WaitForSeconds" || name == "UnityEngine.WaitForSecondsRealtime" || name == "UnityEngine.WaitUntil" || name == "UnityEngine.WaitWhile") ||
            (assembly == "mscorlib" || assembly == "System.Collections.Immutable") && (name.StartsWith("System.Collections.Generic.List`", StringComparison.Ordinal) || name.StartsWith("System.Collections.Immutable.ImmutableList", StringComparison.Ordinal)) ||
            (assembly == "Witch" || assembly == "Witch.Core" || assembly == "AllScripts") && type.IsDefined(typeof(CompilerGeneratedAttribute), false) ||
            name.StartsWith("System.Threading.Cancellation", StringComparison.Ordinal) || name.StartsWith("System.Threading.SparselyPopulated", StringComparison.Ordinal) ||
            name.StartsWith("System.Runtime.ExceptionServices.ExceptionDispatchInfo", StringComparison.Ordinal) || typeof(Exception).IsAssignableFrom(type);
    }
    private void Fields(NativeAsyncGraphNode node, string prefix, object value, int depth)
    {
        if (depth > 32) { node.Opaque = true; Blockers.Add("async-value-depth:" + node.Id + ":" + prefix); return; }
        for (var type = value.GetType(); type != null && type != typeof(object) && type != typeof(ValueType); type = type.BaseType)
        {
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(f => f.MetadataToken))
            {
                var key = prefix + (type.FullName ?? type.Name) + "/" + field.Name;
                try { Value(node, key, field.GetValue(value), depth + 1); }
                catch (Exception error)
                { node.Opaque = true; Blockers.Add("async-unreadable-field:" + node.Id + ":" + key + ":" + error.GetType().Name); }
            }
        }
    }
    private void Value(NativeAsyncGraphNode node, string key, object? value, int depth)
    {
        if (value == null) { node.References[key] = 0; return; }
        if (value is string || value is bool || value is byte || value is sbyte || value is short || value is ushort || value is int || value is uint || value is long || value is ulong)
        { node.Fields[key] = value; return; }
        if (value is float number) { node.Fields[key + "/f32bits"] = BitConverter.ToInt32(BitConverter.GetBytes(number), 0); return; }
        if (value is double number64) { node.Fields[key + "/f64bits"] = BitConverter.DoubleToInt64Bits(number64); return; }
        if (value is Enum enumeration) { node.Fields[key + "/enumType"] = enumeration.GetType().FullName; node.Fields[key + "/value"] = Convert.ToInt64(enumeration); return; }
        if (value.GetType().IsValueType)
        {
            if (value is IntPtr || value is UIntPtr || value.GetType().IsPointer)
            { node.Opaque = true; Blockers.Add("async-native-handle:" + node.Id + ":" + key); return; }
            Fields(node, key + "/", value, depth); return;
        }
        node.References[key] = Reference(value);
    }
    private sealed class IdentityComparer : IEqualityComparer<object>
    {
        public new bool Equals(object? left, object? right) => ReferenceEquals(left, right);
        public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
    }
}

public sealed class NativeAsyncGraphNode
{
    public int Id { get; set; }
    public long WorldEntity { get; set; }
    public string Type { get; set; } = "";
    public bool Opaque { get; set; }
    public SortedDictionary<string, object?> Fields { get; set; } = new(StringComparer.Ordinal);
    public SortedDictionary<string, int> References { get; set; } = new(StringComparer.Ordinal);
    public List<NativeAsyncGraphCallback> Callbacks { get; set; } = new();
}
public sealed class NativeAsyncGraphCallback
{
    public string Method { get; set; } = "";
    public string Assembly { get; set; } = "";
    public string ModuleMvid { get; set; } = "";
    public int MetadataToken { get; set; }
    public int Target { get; set; }
}
