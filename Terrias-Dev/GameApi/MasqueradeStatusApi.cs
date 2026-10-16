using System;
using System.Collections.Generic;
using System.Linq;
using Terrias.Dll.Contracts;
using Terrias.Dll.Infrastructure;
using Witch.UI;
using Witch.UI.Window;

namespace Terrias.Dll.GameApi;

public static class MasqueradeStatusApi
{
    public static bool CanAct(IStatusManager? owner) => owner != null
        && ReferenceEquals(owner, FightPlayer.Instance?.Status)
        && StatusApi.IsAlive(owner) && BattleLifecycleApi.AcceptsCompanionContinuation;

    public static MasqueradeSnapshot Capture(IStatusManager owner, Func<string, string, bool> supported)
    {
        if (!ReferenceEquals(owner, FightPlayer.Instance?.Status))
            throw new InvalidOperationException("Masquerade requires the local player's executor.");
        var buffs = new List<MasqueradeBuff>();
        foreach (var item in owner.GetBuffs() ?? Array.Empty<IBuffItem>())
        {
            var config = item?.buffConfig;
            var type = config == null ? "" : DictionaryUtil.Get(config.dataConfig.data, "Type");
            if (config == null || !supported(config.BuffId, type) || config.Level <= 0) continue;
            buffs.Add(new MasqueradeBuff(config.BuffId, config.BuffName, type == "正面", config.Level, config.UpperBound,
                config.ReducePerTurn, config.ReducePerUse, config.ReducePerAttacked,
                config.dataConfig.Vars.Where(pair => IsStateVariable(pair.Key)).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)));
        }
        return new MasqueradeSnapshot(owner.CurHp, Math.Max(0, FightPlayer.Instance.CurPowerCount),
            Math.Max(0, owner.Defend), buffs);
    }

    public static bool TryApply(IStatusManager owner, MasqueradeSnapshot target, MasqueradeFields fields,
        Func<string, string, bool> supported, Func<bool>? complete = null)
    {
        if (!CanAct(owner) || !target.Has(fields) || owner is not StatusManager) return false;
        var unavailable = fields.HasFlag(MasqueradeFields.Buffs) ? target.Buffs.Keys.Where(id =>
            !supported(id, DictionaryUtil.Get(Singleton<GameConfigManager>.Instance.GetOne(DataType.Buff, id), "Type"))).ToArray() : Array.Empty<string>();
        if (unavailable.Length > 0)
        {
            TerriasLog.Warn("[Masquerade] record contains unavailable combat buffs: " + string.Join(",", unavailable));
            return false;
        }
        var before = Capture(owner, supported);
        var beforeMaxHp = owner.MaxHp;
        try
        {
            Apply(owner, target, fields, supported);
            if (complete == null || complete()) return true;
        }
        catch (Exception ex)
        {
            TerriasLog.Error("[Masquerade] exchange failed; restoring the previous live values", ex);
        }
        try
        {
            if (CanAct(owner)) Apply(owner, before, MasqueradeFields.All, supported, beforeMaxHp);
            else TerriasLog.Warn("[Masquerade] battle ended before native rollback could run.");
        }
        catch (Exception rollback) { TerriasLog.Error("[Masquerade] native rollback failed", rollback); }
        return false;
    }

    private static void Apply(IStatusManager owner, MasqueradeSnapshot target, MasqueradeFields fields,
        Func<string, string, bool> supported, int? restoreMaxHp = null)
    {
        // Buff callbacks can alter scalar stats. Apply the selected scalar values afterwards.
        if (fields.HasFlag(MasqueradeFields.Buffs))
            ApplyBuffs(owner, target, supported);
        if (fields.HasFlag(MasqueradeFields.Health))
            ApplyHealth(owner, target.Health!.Value, restoreMaxHp);
        if (fields.HasFlag(MasqueradeFields.Shield))
            ApplyShield(owner, target.Shield!.Value);
        if (fields.HasFlag(MasqueradeFields.Power))
            ApplyPower(target.Power!.Value);
        owner.UpdateStatus(true);
    }

    private static void ApplyHealth(IStatusManager owner, int value, int? restoreMaxHp)
    {
        var maximum = restoreMaxHp ?? Math.Max(owner.MaxHp, value);
        if (owner.MaxHp != maximum) owner.MaxHp = maximum;
        // MaxHp also changes current HP and the native adventure role. Set the exact incoming HP last.
        owner.CurHp = value;
        if (owner.CurHp != value || owner.MaxHp < value || restoreMaxHp.HasValue && owner.MaxHp != restoreMaxHp)
            throw new InvalidOperationException("Health or maximum-health replacement was not applied.");
    }

    private static void ApplyPower(int value)
    {
        // CurPowerCount treats decreases as spending. A state exchange isn't another payment.
        var paid = FightPlayer.TotalCost;
        try { FightPlayer.Instance.CurPowerCount = value; }
        finally { FightPlayer.TotalCost = paid; }
        if (FightPlayer.Instance.CurPowerCount != value)
            throw new InvalidOperationException("Power replacement was not applied.");
    }

    private static void ApplyShield(IStatusManager owner, int value)
    {
        owner.Defend = value;
        if (owner.Defend != value) throw new InvalidOperationException("Shield replacement was not applied.");
    }

    private static void ApplyBuffs(IStatusManager owner, MasqueradeSnapshot target, Func<string, string, bool> supported)
    {
        var ids = Capture(owner, supported).Buffs.Keys.Union(target.Buffs.Keys).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        foreach (var id in ids)
        {
            target.Buffs.TryGetValue(id, out var saved);
            SetBuff(owner, id, saved);
        }
    }

    private static void SetBuff(IStatusManager owner, string id, MasqueradeBuff? saved)
    {
        var live = owner.GetBuff(id)?.buffConfig;
        var created = live == null;
        if (saved == null || saved.Level <= 0)
        {
            if (live != null) owner.RemoveBuff(id);
            if (owner.GetBuff(id) != null) throw new InvalidOperationException("Buff removal failed: " + id);
            return;
        }
        if (live == null)
        {
            // The native config overload skips the generic GetBuff acquisition event.
            // Native Apply/Clear maintain the buff's actual ongoing behavior.
            var config = new BuffItemConfig(new DataConfig(id, DataType.Buff), (StatusManager)owner, null!);
            config.Level = Math.Min(saved.Level, config.UpperBound);
            owner.AddBuff(config);
            live = owner.GetBuff(id)?.buffConfig;
            if (live == null) throw new InvalidOperationException("Buff creation failed: " + id);
        }
        live.UpperBound = saved.UpperBound;
        live.ReducePerTurn = saved.ReducePerTurn;
        live.ReducePerUse = saved.ReducePerUse;
        live.ReducePerAttacked = saved.ReducePerAttacked;
        var variables = live.dataConfig.Vars;
        var changedVariables = false;
        foreach (var key in variables.Keys.Where(IsStateVariable).Where(key => !saved.Variables.ContainsKey(key)).ToArray())
        { variables.Remove(key); changedVariables = true; }
        foreach (var pair in saved.Variables.Where(pair => IsStateVariable(pair.Key)))
        {
            if (!variables.TryGetValue(pair.Key, out var old) || old != pair.Value) changedVariables = true;
            variables[pair.Key] = pair.Value;
        }
        var beforeLevel = live.Level;
        live.Level = saved.Level;
        if (beforeLevel == saved.Level && (created || changedVariables))
            Singleton<EventCenter>.Instance.EventTrigger(id + "OnLevelChange" + owner.InstanceId);
        if (owner.GetBuff(id)?.buffConfig?.Level != saved.Level)
            throw new InvalidOperationException("Buff replacement failed: " + id);
    }

    public static void Refresh(IStatusManager owner)
    {
        owner.GetBuff(MasqueradeIds.RecordBuff)?.UpdateMsg();
        var ui = UIManager.Instance?.GetUI<FightUI>("FightUI");
        if (ui != null) ui.NeedUpdateCardMsg = true;
    }

    public static IDataConfig CreateChoice(ScriptExecutor executor, string key, string name, string description)
    {
        var data = new Dictionary<string, string>(executor.dataConfig.data, StringComparer.Ordinal)
        {
            ["Id"] = MasqueradeIds.Prefix + "choice",
            ["Expend"] = "0", ["Rarity"] = "1", ["Tag"] = "", ["Action"] = "", ["PackBelong"] = "",
            ["InitScript"] = "", ["UseScript"] = "", ["DrawScript"] = "", ["DropScript"] = "",
            ["Icon"] = MasqueradeIds.Icon
        };
        foreach (var suffix in new[] { "", "_en", "_zh-Hant", "_ja" })
        {
            data["Name" + suffix] = name;
            data["Description" + suffix] = description;
        }
        var vars = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["BaseScript"] = "CommonCardItem", ["Usable"] = "1", ["MasqueradeChoice"] = key
        };
        return new DataConfig(data, vars, false, DataType.Card);
    }

    public static void RestoreCarrier(IStatusManager owner, int level)
    {
        if (level <= 0 || owner is not StatusManager native) return;
        if (owner.GetBuff(MasqueradeIds.RecordBuff) == null)
        {
            var marker = new BuffItemConfig(new DataConfig(MasqueradeIds.RecordBuff, DataType.Buff), native, null!);
            marker.Level = Math.Min(99, level);
            owner.AddBuff(marker);
        }
        else owner.GetBuff(MasqueradeIds.RecordBuff).buffConfig.Level = Math.Min(99, level);
    }

    private static bool IsStateVariable(string key) => key != "Id" && key != "InstanceID" && key != "stack"
        && key != "BaseScript" && key != "Usable" && key != "CanSelf" && key != "RawData"
        && !key.StartsWith("DesVal", StringComparison.Ordinal) && !key.StartsWith("__", StringComparison.Ordinal)
        && key != MasqueradeIds.StateVar && key != MasqueradeIds.ClearedVar;
}
