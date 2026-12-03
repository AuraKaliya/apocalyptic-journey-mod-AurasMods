using System;
using System.Runtime.CompilerServices;
using Terrias.Dll.GameApi;
using Terrias.Dll.Infrastructure;
using Terrias.Dll.Mechanics;

namespace Terrias.Dll.Application;

/// <summary>The live buff owns reads; the native role payload owns adventure persistence.</summary>
public static class MasqueradeCarrierService
{
    private static ConditionalWeakTable<IDataConfig, Binding> bindings = new();
    private static bool battleActive;
    private static int restoring;

    public static MasqueradeState? Find(IStatusManager? owner)
    {
        if (!MasqueradePersistenceApi.Owns(owner)) return null;
        var config = owner!.GetBuff(MasqueradeIds.RecordBuff)?.buffConfig;
        if (config == null || config.Level <= 0 || DictionaryUtil.Get(config.dataConfig.Vars, MasqueradeIds.ClearedVar) == "1") return null;
        var data = config.dataConfig;
        var json = DictionaryUtil.Get(data.Vars, MasqueradeIds.StateVar);
        var adventure = MasqueradePersistenceApi.AdventureId;
        if (bindings.TryGetValue(data, out var binding) && binding.Json == json && binding.Adventure == adventure && binding.Owner == owner.InstanceId)
            return binding.State;
        MasqueradeState state;
        if (json.Length == 0) state = new MasqueradeState();
        else if (!MasqueradeArchiveCodec.TryDecode(json, adventure, owner.InstanceId, out state, out _))
        {
            TerriasLog.WarnOnce("Masquerade.BadPayload." + owner.InstanceId, "[Masquerade] rejected an invalid or foreign buff record.");
            return null;
        }
        bindings.Remove(data);
        bindings.Add(data, new Binding(state, json, adventure, owner.InstanceId));
        return state;
    }

    public static void EnterBattle()
    {
        battleActive = false;
        bindings = new ConditionalWeakTable<IDataConfig, Binding>();
    }

    public static void RestoreBattle()
    {
        var owner = FightPlayer.Instance?.Status;
        if (!MasqueradePersistenceApi.Owns(owner) || !MasqueradePersistenceApi.Ready) return;
        var json = MasqueradePersistenceApi.Read();
        if (!MasqueradeArchiveCodec.TryDecode(json, MasqueradePersistenceApi.AdventureId, owner!.InstanceId, out var state, out var level)
            || level <= 0) return;
        restoring++;
        try
        {
            MasqueradeStatusApi.RestoreCarrier(owner, level);
            var data = owner.GetBuff(MasqueradeIds.RecordBuff)?.buffConfig?.dataConfig
                ?? throw new InvalidOperationException("The persistent aspects buff did not materialize.");
            data.Vars[MasqueradeIds.ClearedVar] = "0";
            data.Vars[MasqueradeIds.StateVar] = json;
            bindings.Remove(data);
            bindings.Add(data, new Binding(state, json, MasqueradePersistenceApi.AdventureId, owner.InstanceId));
            MasqueradeStatusApi.Refresh(owner);
        }
        finally { restoring--; }
        // Rewrite retained v2 records with the normalized extrema under the current rules.
        Save(owner, state);
    }

    public static void BattleReady() => battleActive = true;
    public static void LeaveBattle() => battleActive = false;

    public static void GainLayer(ScriptExecutor self)
    {
        var owner = self?.Self;
        if (!MasqueradeStatusApi.CanAct(owner) || !MasqueradePersistenceApi.Ready) return;
        owner!.AddBuff(MasqueradeIds.RecordBuff, 1);
        Changed(owner);
    }

    public static void Applied(ScriptExecutor self)
    {
        if (restoring > 0 || !MasqueradePersistenceApi.Owns(self?.Self)) return;
        self!.Vars[MasqueradeIds.ClearedVar] = "0";
    }

    public static void Cleared(ScriptExecutor self)
    {
        if (!MasqueradePersistenceApi.Owns(self?.Self)) return;
        self!.Vars[MasqueradeIds.ClearedVar] = "1";
        bindings.Remove(self.dataConfig);
        // Native teardown is not an in-battle dispel. The saved role payload remains.
        if (restoring == 0 && battleActive && MasqueradeStatusApi.CanAct(self.Self) && MasqueradePersistenceApi.Ready)
            MasqueradePersistenceApi.Write(self.Self, MasqueradeArchiveCodec.Encode(new MasqueradeState(),
                MasqueradePersistenceApi.AdventureId, self.Self.InstanceId, 0));
        MasqueradeStatusApi.Refresh(self.Self);
    }

    public static void Changed(IStatusManager? owner)
    {
        if (restoring > 0 || !MasqueradePersistenceApi.Owns(owner)) return;
        var state = Find(owner);
        if (state != null) Save(owner!, state);
    }

    public static void Save(IStatusManager owner, MasqueradeState state)
    {
        var config = owner.GetBuff(MasqueradeIds.RecordBuff)?.buffConfig;
        if (config == null || config.Level <= 0 || !ReferenceEquals(Find(owner), state)) return;
        var json = MasqueradeArchiveCodec.Encode(state, MasqueradePersistenceApi.AdventureId, owner.InstanceId, config.Level);
        MasqueradePersistenceApi.Write(owner, json);
        config.dataConfig.Vars[MasqueradeIds.StateVar] = json;
        bindings.Remove(config.dataConfig);
        bindings.Add(config.dataConfig, new Binding(state, json, MasqueradePersistenceApi.AdventureId, owner.InstanceId));
        MasqueradeStatusApi.Refresh(owner);
    }

    private sealed class Binding
    {
        public Binding(MasqueradeState state, string json, string adventure, string owner)
        { State = state; Json = json; Adventure = adventure; Owner = owner; }
        public MasqueradeState State { get; }
        public string Json { get; }
        public string Adventure { get; }
        public string Owner { get; }
    }
}
