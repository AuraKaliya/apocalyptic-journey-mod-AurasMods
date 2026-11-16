using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Branch-owned command obligations. Every record retains its payload until its delivery phase is consumed.</summary>
public static class NativeCommandQueue
{
    public const string Pending = "rule/commands/pending";
    public const string Definition = "aura:command/v1";
    public static long Enqueue(SnapshotBuilder state, string command, long owner, IReadOnlyDictionary<string, StateValue> payload)
    {
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        var channel = command switch { "CurHp" or "MaxHp" or "Defend" => "status", "ActionChange"=>"authority-broadcast", "DamageText" or "DamagePopup" => "local-presentation", "State" or "DamageTextWire" or "DynamicVariableSync" or "DamageFilterSync" or "UpdateBuff" or "RemoveBuff" or "ClearBuffVar" or "Effect" => "origin-ignored-action", _ => throw new NotSupportedException("Unbound native command: " + command) };
        var fields = payload.ToDictionary(p => "payload/" + p.Key, p => p.Value, StringComparer.Ordinal);
        fields["command"] = StateValue.Symbol(command); fields["channel"] = StateValue.Symbol(channel); fields["owner"] = StateValue.Reference(owner);
        fields["instanceId"] = state.Entities[owner].Fields["unit/InstanceId"];
        fields["sender"] = battle.Fields["transport/sender"]; fields["reliable"] = StateValue.Boolean(command is "State" or "DynamicVariableSync" or "DamageFilterSync" or "ActionChange" or "UpdateBuff" or "RemoveBuff" or "ClearBuffVar");
        var id = CilHeap.Next(state); state.Entities[id] = new StateEntity(id, EntityKind.PendingEffect, Definition, battle.Id, StateLifetime.Continuation, fields);
        var existing = battle.Fields.TryGetValue(Pending, out var queue) ? queue.AsReferences() : Array.Empty<long>();
        state.Entities[battle.Id] = state.Entities[battle.Id].WithField(Pending, StateValue.References(existing.Concat(new[] { id }))); return id;
    }
    public static IReadOnlyList<long> Read(SnapshotBuilder state)
    { var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle); return battle.Fields.TryGetValue(Pending, out var value) ? value.AsReferences() : Array.Empty<long>(); }
    public static void Complete(SnapshotBuilder state, long id)
    {
        var queue = Read(state); if (queue.Count == 0 || queue[0] != id) throw new InvalidOperationException("Command completion must follow its owned queue.");
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (queue.Count == 1) state.Entities[battle.Id] = new StateEntity(battle.Id, battle.Kind, battle.Definition, battle.OwnerId, battle.Lifetime, battle.Fields.Where(p => p.Key != Pending));
        else state.Entities[battle.Id] = battle.WithField(Pending, StateValue.References(queue.Skip(1)));
        state.Entities[id] = state.Entities[id].WithField("completed", StateValue.Boolean(true));
    }
}
