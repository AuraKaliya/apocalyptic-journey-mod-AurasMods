using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Atomic pieces of ScriptExecutor.AddBuff. Dispatch and lifecycle stay on the saved VM stack.</summary>
public sealed class NativeScriptBuffRuntime
{
    private readonly NativeBuffCatalogue catalogue;
    private readonly NativeBuffTransport? transport;
    public NativeScriptBuffRuntime(NativeBuffCatalogue catalogue, NativeBuffTransport? transport = null) { this.catalogue = catalogue; this.transport = transport; }
    public IEnumerable<KeyValuePair<string, RulePrimitive>> Bindings => new[] {
        "script-valid-target", "script-has-id", "script-targets", "script-has-target", "script-target-at", "script-arguments", "script-payload", "dynamic-payload", "dynamic-flat-payload", "dynamic-send", "script-event", "script-send", "source-payload", "source-event"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.buff." + key, (s, a) => Invoke(s, key, a)));
    private StateValue Invoke(SnapshotBuilder s, string op, IReadOnlyList<StateValue> a)
    {
        long Ref(long id, string field) => s.Entities[id].Fields[field].AsReference();
        string Unit(long id) => id == 0 ? throw new NullReferenceException() : s.Entities[id].Fields["unit/InstanceId"].AsText();
        bool Valid(long id) => id != 0 && !s.Entities[id].Fields["status/isNull"].AsBoolean();
        switch (op)
        {
            case "script-valid-target": return StateValue.Boolean(Valid(a[0].AsReference()));
            case "script-has-id":
                var target = a[0].AsReference(); return StateValue.Boolean(target != 0 && s.Entities[target].Fields["unit/InstanceId"].Kind == StateValueKind.Text);
            case "script-targets": return StateValue.References(s.Entities[NativeStatusLists.ObjectList(s, a[0].AsReference())].Fields["items"].AsReferences().Where(Valid));
            case "script-has-target": return StateValue.Boolean(a[1].AsInt32() < a[0].AsReferences().Count);
            case "script-target-at": return StateValue.Reference(a[0].AsReferences()[a[1].AsInt32()]);
            case "script-arguments":
                var arguments = CilHeap.Next(s); s.Entities[arguments] = new StateEntity(arguments, EntityKind.StateBlock, "native:ScriptArguments", 0, StateLifetime.Continuation,
                    new Dictionary<string, StateValue> { ["0"] = a[0], ["1"] = a[1], ["length"] = StateValue.Int32(2) }); return StateValue.Reference(arguments);
            case "script-payload": case "dynamic-payload": case "dynamic-flat-payload": return StateValue.Reference(EventPayloadState.Allocate(s, new RuleEventPayload("ScriptExecuteData", new[] { "ScriptExecuteData", "ISourceData", "System.ValueType", "System.Object" },
                new Dictionary<string, StateValue> { ["MethodName"] = StateValue.Text(op == "script-payload" ? "AddBuff" : op == "dynamic-payload" ? "ChangeDynamicVarPercent" : "ChangeDynamicVar"), ["Executor"] = a[0], ["Arguments"] = a[1] })));
            case "script-event": return StateValue.Text("ScriptExecute" + Unit(a[0].AsReference()));
            case "source-event": return StateValue.Text("AddBuff" + Unit(a[0].AsReference()));
            case "script-send": case "dynamic-send":
                // ForEachObject materializes object[].Select(x => x.ToString()) even
                // when TrySendOnlineEvent later decides the receiver is local.
                if (NativeCilPrimitives.Text(a[1]) == null || NativeCilPrimitives.Text(a[2]) == null) throw new NullReferenceException();
                var executor = a[0].AsReference(); var status = Ref(executor, "status");
                if (status == 0 || NativeCilPrimitives.TryRead(s.Entities[Ref(executor, "config")], "Online", out _)) return StateValue.Boolean(false);
                var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
                if (!battle.Fields.TryGetValue("transport/playerManagerPresent", out var present)) throw new NotSupportedException("Transport ownership capture is missing.");
                if (!present.AsBoolean() || s.Entities[status].Fields["status/roleControlled"].AsBoolean()) return StateValue.Boolean(false);
                if (op == "dynamic-send") throw new NotSupportedException("Remote dynamic-variable receiver is not bound.");
                if (transport == null) throw new NotSupportedException("AddBuff requires the captured receiver and durable command queue for this target.");
                transport.Send(s, executor, a[1].AsText(), a[2].AsText()); return StateValue.Boolean(true);
            case "source-payload":
                var sourceExecutor = a[0].AsReference(); var name = a[1].AsText().Replace("*", "");
                if (!catalogue.Definitions.TryGetValue(name, out var definition)) throw new NotSupportedException("Unknown native BUFF configuration: " + name);
                var config = catalogue.CreateConfig(s, definition, 0);
                return StateValue.Reference(EventPayloadState.Allocate(s, new RuleEventPayload("AddBuffData", new[] { "AddBuffData", "IRebuildableEventData", "ISourceData", "System.ValueType", "System.Object" }, new Dictionary<string, StateValue> {
                    ["data"] = StateValue.Reference(config), ["dataId"] = StateValue.Text(name), ["dataType"] = StateValue.Text("Buff"), ["rawData"] = StateValue.Text(""),
                    ["fromId"] = StateValue.Text(Unit(Ref(sourceExecutor, "Self"))), ["dataFromid"] = s.Entities[Ref(sourceExecutor, "config")].Fields["definitionId"],
                    ["toId"] = StateValue.Text(Unit(Ref(sourceExecutor, "status"))) })));
            default: throw new NotSupportedException(op);
        }
    }
}
