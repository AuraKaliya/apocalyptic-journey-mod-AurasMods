// Test-only synchronous reference; the product runs saved lifecycle programs.
using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Required server lifecycle callbacks, performed while authoritative flags are set.</summary>
public interface INativeStatusResolution
{
    void SetState(long owner, long status);
    void CheckDead(long owner, bool allowAuthoritativeDeath);
}

public static class LegacyStatusResolutionOracle
{
    /// <summary>The caller supplies the actual dirty-record order and owns publishing/replacing the returned record.</summary>
    public static NativeStatusRecord Resolve(SnapshotBuilder state, long owner, NativeStatusRecord server, INativeStatusResolution lifecycle)
    {
        if (state == null || server == null || lifecycle == null) throw new ArgumentNullException();
        var unit = state.Entities[owner];
        if (unit.Fields["unit/InstanceId"].AsText() != server.InstanceId) throw new ArgumentException("Server record identity differs from its status.");
        void Write(string key, StateValue value) => state.Entities[owner] = state.Entities[owner].WithField("status/" + key, value);
        StateValue Read(string key) => state.Entities[owner].Fields["status/" + key];
        var authoritative = Read("IsApplyingAuthoritativeStatus"); var network = Read("_NetEnqueue");
        Write("IsApplyingAuthoritativeStatus", StateValue.Boolean(true)); Write("_NetEnqueue", StateValue.Boolean(true));
        try
        {
            Write("maxHp", StateValue.Int32(server.Maximum)); Write("curHp", StateValue.Int32(server.Current)); Write("defend", StateValue.Int32(server.Defend));
            Write("LastStatusDataVersion", StateValue.Int32(Math.Max(Read("LastStatusDataVersion").AsInt32(), server.Version)));
            if (Read("curHp").AsInt32() > 0 && Read("maxHp").AsInt32() > 0 && Read("_state").AsInt64() == 2) lifecycle.SetState(owner, 0);
            else if ((Read("curHp").AsInt32() <= 0 || Read("maxHp").AsInt32() <= 0) && Read("_state").AsInt64() != 2 && !Read("isResurrecting").AsBoolean()) lifecycle.SetState(owner, 2);
            lifecycle.CheckDead(owner, true);
        }
        finally { Write("_NetEnqueue", network); Write("IsApplyingAuthoritativeStatus", authoritative); }
        // Native uses this input record's version + 1, even if LastStatusDataVersion was already greater.
        var next = new NativeStatusRecord(server.InstanceId, Read("maxHp").AsInt32(), Read("curHp").AsInt32(), Read("defend").AsInt32(), Read("_state").AsInt64(), unchecked(server.Version + 1));
        Write("LastStatusDataVersion", StateValue.Int32(next.Version)); return next;
    }
}
