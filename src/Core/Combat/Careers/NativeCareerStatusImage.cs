using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Companions;
using UnityEngine;
using Witch.Core;

namespace Aura.Core.Combat.Careers;

internal static class NativeCareerStatusImage
{
    internal static bool CanAct(IStatusManager? owner) => owner is StatusManager body && body.CurHp>0 && body.state!=IStatusManager.State.Dead
        && FightManager.Instance is FightManager fight && !fight.IsFake && fight.statuses!=null
        && fight.fightType!=FightType.Win && fight.fightType!=FightType.Escape && fight.fightType!=FightType.Loss
        && fight.statuses.TryGetValue(body.InstanceId,out var actual) && ReferenceEquals(actual,body)
        && ReferenceEquals(owner,FightPlayer.Instance?.Status) && body.InstanceId==RoleTable.Instance?.Id;
    private static void Report(string message)=>Diag.For(Aura.Core.Hosting.Modules.RuntimeDiagnostics.NativeSink,"combat.status-image-unavailable")?.Write(("reason",message));
    private static string Get(IDictionary<string,string>? data,string key)=>data!=null&&data.TryGetValue(key,out var value)?value:"";
    private static bool IsStateVariable(string key)=> key!="Id"&&key!="InstanceID"&&key!="stack"&&key!="BaseScript"
        &&key!="Usable"&&key!="CanSelf"&&key!="RawData"&&!key.StartsWith("DesVal",StringComparison.Ordinal)&&!key.StartsWith("__",StringComparison.Ordinal);
    public static CareerStatusImage Capture(IStatusManager owner, Func<string, string, bool> supported)
        =>CaptureImage(owner,supported,null);

    // A living seat can still own an empty counter. Ordinary status replacement continues to use
    // zero as removal. Only the battle snapshot restores the game's explicitly persistent counters.
    internal static bool MayKeepZero(string id)=>Get(Singleton<GameConfigManager>.Instance.GetOne(DataType.Buff,id),"CanZero")=="True";
    internal static CareerStatusImage CaptureSeat(IStatusManager owner,Func<string,bool> variable)
        =>CaptureImage(owner,(_,_)=>true,variable);
    private static CareerStatusImage CaptureImage(IStatusManager owner,Func<string,string,bool> supported,Func<string,bool>? seatVariable)
    {
        if (!CanAct(owner))
            throw new InvalidOperationException("The original local player is unavailable.");
        var buffs = new List<CareerBuffImage>();
        foreach (var item in LiveBuffs(owner))
        {
            var config = item?.buffConfig;
            var type = config == null ? "" : Get(config.dataConfig.data, "Type");
            if (config == null || !supported(config.BuffId, type) ||
                config.Level <= 0 && (seatVariable==null || config.Level!=0 || !MayKeepZero(config.BuffId))) continue;
            buffs.Add(new CareerBuffImage(config.BuffId, config.BuffName, type == "正面", config.Level, config.UpperBound,
                config.ReducePerTurn, config.ReducePerUse, config.ReducePerAttacked,
                config.dataConfig.Vars.Where(pair => IsStateVariable(pair.Key)&&(seatVariable==null||seatVariable(pair.Key))).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal)));
        }
        return new CareerStatusImage(owner.CurHp, Math.Max(0, FightPlayer.Instance.CurPowerCount),
            Math.Max(0, owner.Defend), buffs);
    }

    public static bool TryApply(IStatusManager owner, CareerStatusImage target, CareerStatusFields fields,
        Func<string, string, bool> supported, Func<bool>? complete = null)
    {
        if (!CanAct(owner) || !target.Has(fields) || owner is not StatusManager) return false;
        var unavailable = fields.HasFlag(CareerStatusFields.Buffs) ? target.Buffs.Keys.Where(id =>
            !supported(id, Get(Singleton<GameConfigManager>.Instance.GetOne(DataType.Buff, id), "Type"))).ToArray() : Array.Empty<string>();
        if (unavailable.Length > 0)
        {
            Report("record contains unavailable combat buffs: " + string.Join(",", unavailable));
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
            Report("Native status write rejected: "+ex.GetBaseException().Message);
        }
        try
        {
            if (CanAct(owner)) Apply(owner, before, CareerStatusFields.All, supported, beforeMaxHp);
            else Report("battle ended before native rollback could run.");
        }
        catch (Exception rollback) { Report("Native status rollback requires reconciliation: "+rollback.GetBaseException().Message); }
        return false;
    }

    private static void Apply(IStatusManager owner, CareerStatusImage target, CareerStatusFields fields,
        Func<string, string, bool> supported, int? restoreMaxHp = null)
    {
        // Buff callbacks can alter scalar stats. Apply the selected scalar values afterwards.
        if (fields.HasFlag(CareerStatusFields.Buffs))
            ApplyBuffs(owner, target, supported);
        if (fields.HasFlag(CareerStatusFields.Health))
            ApplyHealth(owner, target.Health!.Value, restoreMaxHp);
        if (fields.HasFlag(CareerStatusFields.Shield))
            ApplyShield(owner, target.Shield!.Value);
        if (fields.HasFlag(CareerStatusFields.Power))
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

    [ThreadStatic] private static IStatusManager? restoringOwner;
    [ThreadStatic] private static string? restoringBuff;
    internal static bool Restoring(IStatusManager owner, string buff) => ReferenceEquals(restoringOwner, owner) && restoringBuff == buff;

    internal static void RestoreSeat(IStatusManager owner,IEnumerable<CareerBuffImage> buffs)
    {
        if(owner.fatherObject is not OtherPlayer)throw new InvalidOperationException("Expected a combat teammate.");
        ApplyBuffs(owner,new CareerStatusImage(owner.CurHp,0,owner.Defend,buffs.ToList()),(_,_)=>true,seat:true);
    }

    // GetBuffs walks transforms. Destroyed/replaced icons survive until end of
    // frame, while the by-id dictionary already names the actual live item.
    internal static IEnumerable<IBuffItem> LiveBuffs(IStatusManager owner)=>
        (owner.GetBuffs()??Array.Empty<IBuffItem>()).Where(b=>b?.buffConfig!=null&&ReferenceEquals(owner.GetBuff(b.buffConfig.BuffId),b));

    internal static SortedDictionary<string,int> SeatDisplay(IStatusManager owner)
    {
        var result=new SortedDictionary<string,int>(StringComparer.Ordinal);
        foreach(var item in LiveBuffs(owner))
            if(item.buffConfig is BuffItemConfig b&&(b.Level>0||b.CanZero&&b.Level==0))result[b.BuffId]=b.Level;
        return result;
    }

    internal static void RestoreSeatDisplay(StatusManager owner,IReadOnlyDictionary<string,int> levels)
    {
        if(NativeCompanions.SeatBarOf(owner)?.isDisplay!=true)return;
        // Native UpdateBuff silently drops messages for bodies not yet present.
        // Repair missing icons only. Never add a level to a newer native value.
        foreach(var pair in levels)
            if(owner.GetBuff(pair.Key)==null&&GameConfigManager.Instance.GetOne(DataType.Buff,pair.Key)!=null&&
                (pair.Value>0||pair.Value==0&&MayKeepZero(pair.Key)))
                CreateSeatItem(owner,pair.Key,pair.Value,null);
    }

    // CreateNewBuff rejects level zero even for CanZero. An initial +1 followed
    // by a decrement would execute the buff and notify observers at a false level.
    private static void CreateSeatItem(StatusManager owner,string id,int level,CareerBuffImage? saved)
    {
        var bar=NativeCompanions.SeatBarOf(owner)??throw new InvalidOperationException("Missing seat buff bar.");
        var config=new BuffItemConfig(new DataConfig(id,DataType.Buff),owner,bar){level=level};
        if(level==0&&!config.CanZero||bar.isDisplay!=(saved==null))throw new InvalidOperationException("Invalid seat counter: "+id);
        if(saved!=null)CopyBuffState(config,saved);
        var node=UnityEngine.Object.Instantiate(ResourceLoader.Load("UI/BuffItem"),bar.content) as GameObject;
        if(node==null)throw new InvalidOperationException("Missing native buff item.");
        node.AddComponent<BuffItem>().Init(config,owner,bar);
        bar.MarkStatusDisplayDirty();
        if(!bar.isDisplay)FightManager.Instance.EnqueueEvent(new Fight.ActionCommand.UpdateBuff().Create(config));
    }

    private static void ApplyBuffs(IStatusManager owner, CareerStatusImage target, Func<string, string, bool> supported,bool seat=false)
    {
        // Apply also restores a host-owned OtherPlayer. Reading its current IDs
        // must not require the local player's hand, power, or career.
        var current = LiveBuffs(owner)
            .Select(x => x.buffConfig).Where(b => (b.Level > 0||seat&&MayKeepZero(b.BuffId)) && supported(b.BuffId, Get(b.dataConfig.data, "Type")));
        var ids = current.Select(b => b.BuffId).Union(target.Buffs.Keys).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        foreach (var id in ids)
        {
            target.Buffs.TryGetValue(id, out var saved);
            var previousOwner = restoringOwner;
            var previousBuff = restoringBuff;
            restoringOwner = owner;
            restoringBuff = id;
            try { SetBuff(owner, id, saved,seat); }
            finally { restoringOwner = previousOwner; restoringBuff = previousBuff; }
        }
    }

    private static void SetBuff(IStatusManager owner, string id, CareerBuffImage? saved,bool seat)
    {
        var live = owner.GetBuff(id)?.buffConfig;
        var created = live == null;
        if (saved == null || saved.Level <= 0 && !(seat&&MayKeepZero(id)))
        {
            if (live != null) owner.RemoveBuff(id);
            if (owner.GetBuff(id) != null) throw new InvalidOperationException("Buff removal failed: " + id);
            return;
        }
        if (live == null && seat && saved.Level == 0)
        {
            CreateSeatItem((StatusManager)owner,id,0,saved);
            live=owner.GetBuff(id)?.buffConfig??throw new InvalidOperationException("Counter creation failed: "+id);
        }
        else if (live == null)
        {
            // The native config overload skips the generic GetBuff acquisition event.
            // Native Apply/Clear maintain the buff's actual ongoing behavior.
            var config = new BuffItemConfig(new DataConfig(id, DataType.Buff), (StatusManager)owner, null!);
            config.Level = Math.Min(saved.Level, config.UpperBound);
            owner.AddBuff(config);
            live = owner.GetBuff(id)?.buffConfig;
            if (live == null) throw new InvalidOperationException("Buff creation failed: " + id);
        }
        var changedVariables=CopyBuffState(live,saved);
        var beforeLevel = live.Level;
        live.Level = saved.Level;
        if (beforeLevel == saved.Level && (created || changedVariables))
            Singleton<EventCenter>.Instance.EventTrigger(id + "OnLevelChange" + owner.InstanceId);
        if (owner.GetBuff(id)?.buffConfig?.Level != saved.Level)
            throw new InvalidOperationException("Buff replacement failed: " + id);
    }

    private static bool CopyBuffState(IBuffItemConfig live,CareerBuffImage saved)
    {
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
        return changedVariables;
    }

}
