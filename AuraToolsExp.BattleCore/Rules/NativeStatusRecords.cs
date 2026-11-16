using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Native server records are immutable copies, distinct from the predicted local status.</summary>
public sealed class NativeStatusRecord
{
    public NativeStatusRecord(string instanceId, int maximum, int current, int defend, long status, int version)
    { InstanceId = instanceId ?? throw new ArgumentNullException(nameof(instanceId)); Maximum = maximum; Current = current; Defend = defend; Status = status; Version = version; }
    public string InstanceId { get; }
    public int Maximum { get; }
    public int Current { get; }
    public int Defend { get; }
    public long Status { get; }
    public int Version { get; }
    public static NativeStatusRecord Read(StateEntity record)
    {
        if (record.Definition != "native:CommandRecord" || record.Fields["type"].AsText() != "StatusDataTransfer") throw new ArgumentException("Expected captured native status record.");
        var f = record.Fields;
        return new NativeStatusRecord(f["StatusDataTransfer/InstanceId"].AsText(), f["StatusDataTransfer/maxHp"].AsInt32(), f["StatusDataTransfer/curHp"].AsInt32(),
            f["StatusDataTransfer/defend"].AsInt32(), f["StatusDataTransfer/state"].AsInt64(), f["StatusDataTransfer/Version"].AsInt32());
    }
}

public static class NativeStatusRecords
{
    /// <summary>Each returned record is a native Replace call, in order. MaxHp intentionally rereads its old local copy.</summary>
    public static IReadOnlyList<NativeStatusRecord> Apply(NativeStatusRecord before, string command, int value)
    {
        if (before == null) throw new ArgumentNullException(nameof(before));
        var version = unchecked(before.Version + 1);
        NativeStatusRecord Record(int max, int hp, int shield) => new(before.InstanceId, max, hp, shield, before.Status, version);
        switch (command)
        {
            case "CurHp": return new[] { Record(before.Maximum, Math.Min(before.Maximum, unchecked(before.Current + value)), before.Defend) };
            case "Defend": return new[] { Record(before.Maximum, before.Current, unchecked(before.Defend + value)) };
            case "MaxHp":
                var first = Record(unchecked(before.Maximum + value), before.Current, before.Defend);
                // The second native Replace uses the ORIGINAL StatusDataTransfer, not the first replacement.
                // It consequently restores the old maximum and repeats the old version + 1.
                return before.Current > before.Maximum
                    ? new[] { first, Record(before.Maximum, before.Maximum, before.Defend) } : new[] { first };
            default: throw new NotSupportedException("Unbound native status command: " + command);
        }
    }

}
