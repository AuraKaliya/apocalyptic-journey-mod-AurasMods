using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class NativeBuffDefinition
{
    public NativeBuffDefinition(string hash, IReadOnlyDictionary<string, string> fields, IReadOnlyDictionary<string, string> cachedMethods)
    {
        Hash = hash; Fields = new ReadOnlyDictionary<string, string>(fields.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
        CachedMethods = new ReadOnlyDictionary<string, string>(cachedMethods.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal));
    }
    public string Hash { get; }
    public string Id => Fields["Id"];
    public IReadOnlyDictionary<string, string> Fields { get; }
    public IReadOnlyDictionary<string, string> CachedMethods { get; }
}

public sealed class NativeBuffCatalogue
{
    public NativeBuffCatalogue(IEnumerable<NativeBuffDefinition> definitions) => Definitions = new ReadOnlyDictionary<string, NativeBuffDefinition>(definitions.ToDictionary(d => d.Id, StringComparer.Ordinal));
    public IReadOnlyDictionary<string, NativeBuffDefinition> Definitions { get; }
    public static NativeBuffCatalogue Read(RuleArchiveCandidate archive)
    {
        var rows = Encoding.UTF8.GetString(archive.Files["definitions.jsonl"].ToArray()).Split('\n').Where(s => s.Length != 0).Select(JObject.Parse).Where(d => (string?)d["type"] == "Buff");
        return new NativeBuffCatalogue(rows.Select(row => {
            if (row["cachedDefinition"]?.Value<bool>() != true || row["cacheCompiling"]?.Type != JTokenType.Boolean || row["cacheScripts"] is not JObject methods)
                throw new NotSupportedException("BUFF creation requires a frozen native config-cache export.");
            var cached = new Dictionary<string, string>(StringComparer.Ordinal);
            if (!(bool)row["cacheCompiling"]!) foreach (var pair in methods.Properties())
            {
                var method = (JObject)pair.Value;
                if ((string?)method["assembly"] != "AllScripts" || (string?)method["method"] != "Execute" || method["targetType"]?.Type != JTokenType.Null || (int?)method["invocationCount"] != 1)
                    throw new NotSupportedException("Unbound cached BUFF delegate: " + pair.Name);
                cached.Add(pair.Name, (string)method["type"]! + "." + (string)method["method"]!);
            }
            return new NativeBuffDefinition((string)row["hash"]!, ((JObject)row["fields"]!).Properties().ToDictionary(p => p.Name, p => (string)p.Value!, StringComparer.Ordinal), cached);
        }));
    }
    internal long CreateConfig(SnapshotBuilder state, NativeBuffDefinition definition, long owner)
    {
        var config = CilHeap.Next(state); var executor = CilHeap.Next(state); var list = CilHeap.Next(state);
        if (config > 0xffffffffffffL) throw new RuleBudgetExceededException();
        // Fresh native Guid identities are represented by fresh opaque symbols.
        // Qualification must compare identity/alias relations, never inject a future native Guid.
        var fields = new Dictionary<string, StateValue> { ["isCompiling"] = StateValue.Boolean(false), ["dataType"] = StateValue.Text("Buff"),
            ["definitionId"] = StateValue.Text(definition.Id), ["executor"] = StateValue.Reference(executor),
            ["vars/InstanceID"] = StateValue.Text("00000000-0000-4000-8000-" + config.ToString("x12")), ["vars/Id"] = StateValue.Text(definition.Id.Replace("*", "")),
            ["vars/DesVal1"] = StateValue.Text(""), ["vars/DesVal2"] = StateValue.Text(""), ["vars/DesVal3"] = StateValue.Text(""), ["vars/DesVal4"] = StateValue.Text(""),
            ["vars/ThisCount"] = StateValue.Text("0"), ["vars/layersExperienced"] = StateValue.Text("0") };
        state.Entities[config] = new StateEntity(config, EntityKind.StateBlock, definition.Hash, owner, StateLifetime.Instance, fields);
        if (definition.Fields.TryGetValue("Tag", out var tag)) NativeCilPrimitives.Write(state, config, "Tag", tag == null ? StateValue.Reference(0) : StateValue.Text(tag));
        var execution = new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(config), ["ObjectList"] = StateValue.Reference(list), ["Self"] = StateValue.Reference(0),
            ["Target"] = StateValue.Reference(0), ["status"] = StateValue.Reference(0), ["handlers/count"] = StateValue.Int32(0), ["handlers/items"] = StateValue.References(Array.Empty<long>()) };
        foreach (var pair in definition.CachedMethods)
        {
            var function = NativeScriptDelegate.GetOrCreate(state, pair.Value);
            execution["program/" + pair.Key] = StateValue.Reference(function);
        }
        state.Entities[executor] = new StateEntity(executor, EntityKind.StateBlock, "native:ScriptExecutor", config, StateLifetime.Instance, execution);
        state.Entities[list] = new StateEntity(list, EntityKind.StateBlock, NativeStatusLists.Definition, config, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["items"] = StateValue.References(Array.Empty<long>()), ["version"] = StateValue.Int32(0) });
        return config;
    }
}
