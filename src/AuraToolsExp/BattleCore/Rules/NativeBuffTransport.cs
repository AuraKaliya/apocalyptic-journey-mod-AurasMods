using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Native AddBuff transport into the captured local receiver. Other clients require their own world.</summary>
public sealed class NativeBuffTransport
{
    public const string CommandPrefix = "Fight.ObjTarget.ObjTargetBase/";
    private readonly IReadOnlyDictionary<string, string> definitions;
    public NativeBuffTransport(IReadOnlyDictionary<string, string> canonicalDefinitions) => definitions = canonicalDefinitions.ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
    public static NativeBuffTransport Read(RuleArchiveCandidate archive) => new(Encoding.UTF8.GetString(archive.Files["definitions.jsonl"].ToArray()).Split('\n').Where(s => s.Length > 0)
        .Select(JObject.Parse).Where(d => (bool?)d["declaredNativeId"] == true).GroupBy(d => (string)d["id"]!, StringComparer.Ordinal).ToDictionary(g => g.Key, g => JsonConvert.SerializeObject(new SortedDictionary<string, string>(
            ((JObject)g.Single()["fields"]!).Properties().ToDictionary(p => p.Name, p => (string)p.Value!), StringComparer.Ordinal)), StringComparer.Ordinal));
    private static string Key(string name) => CommandPrefix + name;
    private static StateValue Required(StateEntity entity, string key) => entity.Fields.TryGetValue(key, out var value) ? value : throw new NotSupportedException("Missing transport capture field: " + key);
    private static StateEntity Battle(SnapshotBuilder state) => state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
    private static void SetQueue(SnapshotBuilder state, string queue, IEnumerable<long> items)
    {
        var ids = items.ToArray(); var battle = Battle(state);
        state.Entities[battle.Id] = battle.WithField("pending/" + queue + "/records", StateValue.References(ids)).WithField("pending/" + queue + "/count", StateValue.Int32(ids.Length));
    }
    private static IReadOnlyList<long> Queue(SnapshotBuilder state, string queue)
    {
        var battle = Battle(state); var ids = Required(battle, "pending/" + queue + "/records").AsReferences();
        if (ids.Count != Required(battle, "pending/" + queue + "/count").AsInt32()) throw new InvalidOperationException("Native transport queue count differs."); return ids;
    }
    public void Send(SnapshotBuilder state, long executor, string buff, string level)
    {
        var target = state.Entities[state.Entities[executor].Fields["status"].AsReference()]; var source = state.Entities[state.Entities[executor].Fields["Self"].AsReference()];
        var config = state.Entities[state.Entities[executor].Fields["config"].AsReference()]; var battle = Battle(state);
        if (!definitions.ContainsKey(config.Fields["definitionId"].AsText())) throw new NotSupportedException("Transport of non-native effective configurations is unbound.");
        var count = Required(target, "transport/receiverCount").AsInt32(); if (count < 0 || count > 16) throw new InvalidOperationException("Invalid receiver inventory.");
        for (var i = 0; i < count; i++) if (!Required(target, "transport/receiver/" + i + "/local").AsBoolean()) throw new NotSupportedException("Transport receiver world is not captured.");
        for (var i = 0; i < count; i++)
        {
            var id = CilHeap.Next(state);
            state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, "native:CommandRecord", battle.Id, StateLifetime.Battle, new Dictionary<string, StateValue> {
                ["type"] = StateValue.Text("Fight.ObjTarget.ObjTargetAction"), [Key("Type")] = StateValue.Text("Fight.ObjTarget.ObjTargetAction"),
                [Key("<Value>k__BackingField/isNull")] = StateValue.Boolean(true), [Key("<InstanceId>k__BackingField")] = target.Fields["unit/InstanceId"],
                [Key("<SourceInstanceId>k__BackingField")] = source.Fields["unit/InstanceId"], [Key("<From>k__BackingField")] = Required(battle, "transport/sender"),
                [Key("FromDataConfigId")] = config.Fields["definitionId"], [Key("ToAction")] = StateValue.Text("AddBuff"), [Key("theData/isNull")] = StateValue.Boolean(true),
                [Key("<Identity>k__BackingField")] = StateValue.Boolean(true), [Key("isExecuted")] = StateValue.Boolean(false),
                [Key("ThisVars/0")] = StateValue.Text(buff), [Key("ThisVars/1")] = StateValue.Text(level), [Key("ThisVars/capturedCount")] = StateValue.Int32(2)
            });
            SetQueue(state, "targetList", Queue(state, "targetList").Concat(new[] { id }));
        }
    }
    public IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new Dictionary<string, RulePrimitive> {
        ["native.buff.transport-begin"] = (s, a) => {
            if (Queue(s, "eventList").Count != 0 || Queue(s, "processingEventList").Count != 0) throw new NotSupportedException("Client commands must run before target commands.");
            SetQueue(s, "processingTargetList", Queue(s, "processingTargetList").Concat(Queue(s, "targetList"))); SetQueue(s, "targetList", Array.Empty<long>()); return StateValue.Reference(Battle(s).Id); },
        ["native.buff.transport-next"] = (s, a) => {
            var ids = Queue(s, "processingTargetList"); if (ids.Count == 0) return StateValue.Reference(0);
            var id = ids[0]; SetQueue(s, "processingTargetList", ids.Skip(1)); return StateValue.Reference(id); },
        ["native.buff.transport-prepare"] = (s, a) => Prepare(s, a[0].AsReference()),
        ["native.buff.transport-bind"] = (s, a) => {
            var executor = a[0].AsReference(); var command = s.Entities[a[1].AsReference()]; var target = Find(s, command.Fields[Key("<InstanceId>k__BackingField")].AsText());
            s.Entities[executor] = s.Entities[executor].WithField("status", StateValue.Reference(target));
            NativeStatusLists.ReplaceContents(s, NativeStatusLists.ObjectList(s, executor), new[] { target }); return null; },
        ["native.buff.transport-restore"] = (s, a) => {
            var executor = a[0].AsReference(); s.Entities[executor] = s.Entities[executor].WithField("status", a[1]);
            NativeStatusLists.ReplaceContents(s, NativeStatusLists.ObjectList(s, executor), a[2].AsReferences()); return null; }
    };
    private static long Find(SnapshotBuilder state, string instance) => Required(Battle(state), "statusOrder").AsReferences().FirstOrDefault(id => state.Entities[id].Fields["unit/InstanceId"].AsText() == instance);
    private StateValue Prepare(SnapshotBuilder state, long id)
    {
        var command = state.Entities[id];
        foreach (var field in new[] { "ToAction", "ThisVars/capturedCount", "<InstanceId>k__BackingField", "<SourceInstanceId>k__BackingField", "isExecuted", "<Identity>k__BackingField", "FromDataConfigId" }) _ = Required(command, Key(field));
        if (command.Definition != "native:CommandRecord" || command.Fields["type"].AsText() != "Fight.ObjTarget.ObjTargetAction" || command.Fields[Key("ToAction")].AsText() != "AddBuff" ||
            command.Fields[Key("ThisVars/capturedCount")].AsInt32() != 2) throw new NotSupportedException("Unbound native target command.");
        var target = Find(state, command.Fields[Key("<InstanceId>k__BackingField")].AsText());
        if (target == 0 || command.Fields[Key("isExecuted")].AsBoolean()) return StateValue.Reference(0);
        state.Entities[id] = command.WithField(Key("isExecuted"), StateValue.Boolean(true));
        if (!command.Fields[Key("<Identity>k__BackingField")].AsBoolean() || state.Entities[target].Fields["status/isNull"].AsBoolean()) return StateValue.Reference(0);
        var source = Find(state, command.Fields[Key("<SourceInstanceId>k__BackingField")].AsText());
        var configId = source == 0 ? 0 : Required(state.Entities[source], "status/mirrorConfig").AsReference();
        if (configId == 0) configId = Required(state.Entities[target], "status/mirrorConfig").AsReference();
        if (configId == 0) return StateValue.Reference(0);
        var config = state.Entities[configId]; var executor = config.Fields["executor"].AsReference(); if (executor == 0) return StateValue.Reference(0);
        var definition = command.Fields[Key("FromDataConfigId")].AsText();
        if (!definitions.TryGetValue(definition, out var json)) throw new NotSupportedException("Receiver configuration is not a frozen native definition.");
        using var sha = SHA256.Create(); var hash = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(config.Fields["dataType"].AsText() + "\n" + json))).Replace("-", "").ToLowerInvariant();
        state.Entities[configId] = new StateEntity(configId, config.Kind, hash, config.OwnerId, config.Lifetime, config.WithField("definitionId", StateValue.Text(definition)).Fields);
        return StateValue.Reference(executor);
    }
}
