using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class OrderedEventKernel
{
    public const int MaximumContinuationBytes = 16 * 1024 * 1024;
    private static JObject Fields(IReadOnlyDictionary<string, StateValue> fields) => new(fields.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new JProperty(p.Key, RuleProgramJson.EncodeValue(p.Value))));
    private static Dictionary<string, StateValue> Fields(JToken token) => (token as JObject ?? throw new InvalidDataException("Invalid event fields."))
        .Properties().ToDictionary(p => p.Name, p => RuleProgramJson.DecodeValue(p.Value as JObject ?? throw new InvalidDataException("Invalid event value.")), StringComparer.Ordinal);
    private static JObject BodyJson(RuleEventBody body) => new() { ["id"] = body.Id, ["program"] = body.Program, ["disposal"] = body.Disposal,
        ["argumentType"] = body.ArgumentType == null ? JValue.CreateNull() : new JValue(body.ArgumentType), ["locals"] = Fields(body.Locals) };
    private static RuleEventBody BodyJson(JObject body)
    {
        RuleProgramJson.Keys(body, "id", "program", "disposal", "argumentType", "locals");
        return new RuleEventBody(RuleProgramJson.Integer(body, "id"), RuleProgramJson.Text(body, "program"), RuleProgramJson.Int32(body, "disposal"),
            body["argumentType"]!.Type == JTokenType.Null ? null : RuleProgramJson.Text(body, "argumentType"), Fields(body["locals"]!));
    }
    private static JToken PayloadJson(RuleEventPayload? payload) => payload == null ? JValue.CreateNull() : new JObject {
        ["type"] = payload.Type, ["assignable"] = new JArray(payload.AssignableTypes), ["fields"] = Fields(payload.Fields), ["identity"] = payload.Identity };
    private static RuleEventPayload? PayloadJson(JToken token)
    {
        if (token.Type == JTokenType.Null) return null;
        var value = token as JObject ?? throw new InvalidDataException("Invalid event payload.");
        RuleProgramJson.Keys(value, "type", "assignable", "fields", "identity");
        return new RuleEventPayload(RuleProgramJson.Text(value, "type"), Strings(value, "assignable"), Fields(value["fields"]!), RuleProgramJson.Integer(value, "identity"));
    }
    private static bool Bool(JObject value, string key) => value[key]?.Type == JTokenType.Boolean ? (bool)value[key]! : throw new InvalidDataException("Invalid event boolean.");
    private static string[] Strings(JObject value, string key) => RuleProgramJson.Array(value, key).Select(v => v.Type == JTokenType.String ? (string)v! : throw new InvalidDataException("Invalid event string.")).ToArray();
    private static long[] Numbers(JObject value, string key) => RuleProgramJson.Array(value, key).Select(v => v.Type == JTokenType.Integer ? (long)v : throw new InvalidDataException("Invalid event integer.")).ToArray();

    public byte[] CaptureContinuation()
    {
        var entries = groups.Values.SelectMany(g => g.Slots).Concat(dispatch.Select(f => f.Entry)).Where(e => e != null).Cast<OwnerEntry>().Distinct().OrderBy(e => e.Identity);
        var root = new JObject { ["schema"] = "aura.event-continuation.v1", ["onTrigger"] = onTriggerDisposal, ["maximumDepth"] = maximumDepth, ["nextEntry"] = nextEntry,
            ["groups"] = new JArray(groups.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new JObject { ["name"] = p.Key, ["slots"] = new JArray(p.Value.Slots.Select(e => e?.Identity ?? 0)), ["free"] = new JArray(p.Value.Free.ToArray()) })),
            ["entries"] = new JArray(entries.Select(e => new JObject { ["id"] = e.Identity, ["owner"] = e.Owner, ["executing"] = e.Executing,
                ["bodies"] = new JArray(e.Bodies.Select(b => new JObject { ["body"] = BodyJson(b.Definition), ["disposed"] = b.Disposed })) })),
            ["frames"] = new JArray(dispatch.Select(f => new JObject { ["name"] = f.Name, ["owners"] = new JArray(f.Owners), ["ownerIndex"] = f.OwnerIndex, ["bodyIndex"] = f.BodyIndex,
                ["targeted"] = f.Targeted, ["entry"] = f.Entry?.Identity ?? 0, ["stage"] = f.Stage.ToString(), ["payload"] = PayloadJson(f.Payload),
                ["pending"] = f.Pending == null ? JValue.CreateNull() : BodyJson(f.Pending), ["fault"] = f.Fault == null ? JValue.CreateNull() : new JValue(f.Fault) })),
            ["effects"] = new JArray(scriptEffects.OrderBy(p => p.Key).Select(p => new JObject { ["owner"] = p.Key, ["event"] = p.Value })),
            ["destroyed"] = new JArray(destroyed.OrderBy(x => x)), ["faults"] = new JArray(faults), ["knownGroups"] = new JArray(KnownGroups) };
        var bytes = Encoding.UTF8.GetBytes(root.ToString(Formatting.None));
        if (bytes.Length > MaximumContinuationBytes) throw new RuleBudgetExceededException();
        return bytes;
    }
    public static OrderedEventKernel RestoreContinuation(byte[] bytes, Action<OrderedEventKernel, RuleEventInvocation> execute)
    {
        var root = RuleProgramJson.StrictObject(bytes, MaximumContinuationBytes);
        RuleProgramJson.Keys(root, "schema", "onTrigger", "maximumDepth", "nextEntry", "groups", "entries", "frames", "effects", "destroyed", "faults", "knownGroups");
        if (RuleProgramJson.Text(root, "schema") != "aura.event-continuation.v1") throw new InvalidDataException("Unknown event continuation version.");
        var kernel = new OrderedEventKernel(execute, RuleProgramJson.Int32(root, "onTrigger"), RuleProgramJson.Int32(root, "maximumDepth")) { nextEntry = RuleProgramJson.Integer(root, "nextEntry") };
        var entries = new Dictionary<long, OwnerEntry>();
        foreach (var token in RuleProgramJson.Array(root, "entries"))
        {
            var value = token as JObject ?? throw new InvalidDataException("Invalid event entry.");
            RuleProgramJson.Keys(value, "id", "owner", "executing", "bodies");
            var entry = new OwnerEntry { Identity = RuleProgramJson.Integer(value, "id"), Owner = RuleProgramJson.Integer(value, "owner"), Executing = Bool(value, "executing") };
            if (entry.Identity <= 0 || entry.Owner <= 0 || entry.Identity >= kernel.nextEntry) throw new InvalidDataException("Invalid event entry identity.");
            foreach (var bodyToken in RuleProgramJson.Array(value, "bodies"))
            {
                var body = bodyToken as JObject ?? throw new InvalidDataException("Invalid event body."); RuleProgramJson.Keys(body, "body", "disposed");
                entry.Bodies.Add(new Body { Definition = BodyJson(body["body"] as JObject ?? throw new InvalidDataException("Invalid event body descriptor.")), Disposed = Bool(body, "disposed") });
            }
            entries.Add(entry.Identity, entry);
        }
        if (entries.Count > 65536 || kernel.nextEntry <= 0) throw new InvalidDataException("Event entry budget exceeded.");
        var registered = new HashSet<long>();
        foreach (var token in RuleProgramJson.Array(root, "groups"))
        {
            var value = token as JObject ?? throw new InvalidDataException("Invalid event group."); RuleProgramJson.Keys(value, "name", "slots", "free");
            var name = RuleProgramJson.Text(value, "name"); var group = new Group();
            foreach (var id in Numbers(value, "slots"))
            {
                if (id == 0) { group.Slots.Add(null); continue; }
                if (!registered.Add(id) || !entries.TryGetValue(id, out var entry)) throw new InvalidDataException("Invalid event entry alias.");
                group.Index.Add(entry.Owner, group.Slots.Count); group.Slots.Add(entry);
            }
            var free = Numbers(value, "free").Select(n => checked((int)n)).ToArray();
            _ = new EventGroupState(name, group.Slots.Select(e => e == null ? null : new EventOwnerState(e.Owner, e.Executing, e.Bodies.Select(b => new EventBodyState(b.Definition, b.Disposed)))), free);
            group.Free = new Stack<int>(free.Reverse()); kernel.groups.Add(name, group);
        }
        foreach (var token in RuleProgramJson.Array(root, "frames"))
        {
            var value = token as JObject ?? throw new InvalidDataException("Invalid dispatch frame.");
            RuleProgramJson.Keys(value, "name", "owners", "ownerIndex", "bodyIndex", "targeted", "entry", "stage", "payload", "pending", "fault");
            if (!Enum.TryParse<DispatchStage>(RuleProgramJson.Text(value, "stage"), out var stage) || !Enum.IsDefined(typeof(DispatchStage), stage) || stage.ToString() != RuleProgramJson.Text(value, "stage")) throw new InvalidDataException("Invalid event stage.");
            var id = RuleProgramJson.Integer(value, "entry");
            var frame = new DispatchFrame { Name = Require.Text(RuleProgramJson.Text(value, "name"), "event"), Owners = Numbers(value, "owners"),
                OwnerIndex = RuleProgramJson.Int32(value, "ownerIndex"), BodyIndex = RuleProgramJson.Int32(value, "bodyIndex"), Targeted = Bool(value, "targeted"),
                Entry = id == 0 ? null : entries.TryGetValue(id, out var found) ? found : throw new InvalidDataException("Missing active event entry."), Stage = stage,
                Payload = PayloadJson(value["payload"]!), Pending = value["pending"]!.Type == JTokenType.Null ? null : BodyJson((JObject)value["pending"]!),
                Fault = value["fault"]!.Type == JTokenType.Null ? null : RuleProgramJson.Text(value, "fault") };
            if (frame.Owners.Length > 65536 || frame.Owners.Any(n => n <= 0) || frame.Owners.Distinct().Count() != frame.Owners.Length || frame.OwnerIndex < 0 || frame.OwnerIndex > frame.Owners.Length ||
                frame.BodyIndex < 0 || frame.Targeted && frame.Owners.Length != 1 || frame.OwnerIndex == frame.Owners.Length && stage != DispatchStage.Owner ||
                (stage == DispatchStage.Body || stage == DispatchStage.Waiting || stage == DispatchStage.After) != (frame.Entry != null) ||
                frame.Entry != null && (!frame.Entry.Executing || frame.OwnerIndex >= frame.Owners.Length || frame.Entry.Owner != frame.Owners[frame.OwnerIndex]) ||
                (stage == DispatchStage.Waiting) != (frame.Pending != null) || frame.Fault != null && stage != DispatchStage.After)
                throw new InvalidDataException("Inconsistent event continuation.");
            kernel.dispatch.Add(frame);
        }
        var active = kernel.dispatch.Where(f => f.Entry != null).Select(f => f.Entry!.Identity).ToArray();
        if (kernel.dispatch.Count > kernel.maximumDepth || active.Distinct().Count() != active.Length ||
            entries.Values.Any(e => e.Executing != active.Contains(e.Identity) || !registered.Contains(e.Identity) && !active.Contains(e.Identity)) ||
            kernel.dispatch.Take(Math.Max(0, kernel.dispatch.Count - 1)).Any(f => f.Stage != DispatchStage.Waiting && f.Stage != DispatchStage.Next))
            throw new InvalidDataException("Event execution ownership differs from its continuation.");
        foreach (var token in RuleProgramJson.Array(root, "effects"))
        { var value = (JObject)token; RuleProgramJson.Keys(value, "owner", "event"); kernel.ConfigureOwner(RuleProgramJson.Integer(value, "owner"), RuleProgramJson.Text(value, "event")); }
        foreach (var owner in Numbers(root, "destroyed")) { if (owner <= 0 || !kernel.destroyed.Add(owner)) throw new InvalidDataException("Invalid destroyed owner."); }
        foreach (var name in Strings(root, "knownGroups")) if (!kernel.knownGroups.Add(Require.Text(name, "event"))) throw new InvalidDataException("Duplicate known event.");
        if (kernel.groups.Keys.Any(n => !kernel.knownGroups.Contains(n))) throw new InvalidDataException("Missing known event group.");
        kernel.faults.AddRange(Strings(root, "faults")); return kernel;
    }
}
