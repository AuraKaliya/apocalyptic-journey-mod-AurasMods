using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>The effective native asset must be bound by the caller; damage names do not imply flags.</summary>
public sealed class NativeDamageType
{
    public NativeDamageType(bool ignoreDefend, bool canUseTough, string popUpType)
    { IgnoreDefend = ignoreDefend; CanUseTough = canUseTough; PopUpType = popUpType ?? throw new ArgumentNullException(nameof(popUpType)); }
    public bool IgnoreDefend { get; }
    public bool CanUseTough { get; }
    public string PopUpType { get; }
}

/// <summary>Every dependency is mandatory. In particular a deferred buff check is not an immediate callback.</summary>
public interface INativeVitalEffects
{
    NativeDamageType DamageType(string name);
    void Emit(string name, string payloadType, IReadOnlyDictionary<string, StateValue> payload);
    void Enqueue(string command, long owner, IReadOnlyDictionary<string, StateValue> payload);
    void RolePropertyChanged(string property);
    void UpdateStatus(long owner);
    void Resurrect(long owner, int percent);
    void ScheduleAfterHit(long owner);
    void CheckAllBuff(long owner, string reduction);
}

public enum NativeHitDisposition { Ignored, Immune, Resisted, Applied }
public sealed class NativeHitResult
{
    internal NativeHitResult(NativeHitDisposition disposition, int original = 0, int amount = 0)
    { Disposition = disposition; Original = original; Amount = amount; }
    public NativeHitDisposition Disposition { get; }
    public int Original { get; }
    public int Amount { get; }
}

/// <summary>
/// Build-25641160 mechanical HP/shield/damage/healing transitions. This mutates an isolated branch;
/// callers must discard it on unsupported dependencies or budget exhaustion. It does not decide death
/// in a HP setter: the native authoritative status batch owns that subsequent transition.
/// </summary>
public sealed class NativeVitalRules
{
    private readonly SnapshotBuilder state;
    private readonly INativeVitalEffects effects;
    private readonly long battle, adventure;
    private readonly CultureInfo culture;
    private int remaining;
    private static readonly IReadOnlyDictionary<string, StateValue> Empty = new Dictionary<string, StateValue>();

    public NativeVitalRules(SnapshotBuilder branch, INativeVitalEffects effects, int budget = 8192)
    {
        state = branch ?? throw new ArgumentNullException(nameof(branch)); this.effects = effects ?? throw new ArgumentNullException(nameof(effects));
        if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget)); remaining = budget;
        battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle).Id;
        adventure = state.Entities.Values.Single(x => x.Kind == EntityKind.Adventure).Id;
        culture = CultureInfo.GetCultureInfo(Field(adventure, NativeDifficultyPrograms.CultureField).AsText());
    }
    private int depth;
    private Scope Enter()
    {
        if (--remaining < 0 || depth >= 128) throw new RuleBudgetExceededException();
        depth++; return new Scope(this);
    }
    private readonly struct Scope : IDisposable
    {
        private readonly NativeVitalRules owner;
        internal Scope(NativeVitalRules owner) { this.owner = owner; }
        public void Dispose() { owner.depth--; }
    }
    private StateValue Field(long id, string key) => state.Entities[id].Fields[key];
    private int Int(long id, string key) => Field(id, key).AsInt32();
    private bool Bool(long id, string key) => Field(id, key).AsBoolean();
    private void Write(long id, string key, StateValue value) => state.Entities[id] = state.Entities[id].WithField(key, value);
    private int Hp(long owner) => Int(owner, "status/curHp");
    private int Max(long owner) => Int(owner, "status/maxHp");
    private int Shield(long owner) => Int(owner, "status/defend");
    private bool Dead(long owner) => Field(owner, "status/_state").AsInt64() == 2;
    private bool Local(long owner) => Bool(owner, "unit/isFightPlayer");
    private long LocalPlayer => Field(battle, "localPlayer").AsReference();
    private string Id(long owner) => Field(owner, "unit/InstanceId").AsText();
    private string Text(int value) => value.ToString(culture);
    private float Dynamic(long owner, string name, float fallback = 0) => state.Entities[owner].Fields.TryGetValue("status/dynamic/" + name, out var value) ? value.AsFloat32() : fallback;
    private float RequiredDynamic(long owner, string name) => Field(owner, "status/dynamic/" + name).AsFloat32();
    private static Dictionary<string, StateValue> Payload(params (string Key, StateValue Value)[] items) => items.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
    private void Emit(long owner, string name) => effects.Emit(name + Id(owner), "", Empty);
    private void Command(long owner, string name, int value)
    { if (!Bool(owner, "status/destroyed") && !Bool(owner, "status/IsApplyingAuthoritativeStatus")) effects.Enqueue(name, owner, Payload(("value", StateValue.Int32(value)))); }
    private void RequireCombatRole()
    { if (Field(battle, "fight/fightType").AsInt64() == 0 || LocalPlayer == 0) throw new NotSupportedException("Role health outside an active combat needs the campaign binding."); }

    public void SetDefend(long owner, int value)
    {
        using var scope = Enter(); var old = Shield(owner); if (value == old) return;
        var delta = Math.Max(unchecked(value - old), unchecked(-old));
        Write(owner, "status/defend", StateValue.Int32(Math.Max(0, value)));
        Command(owner, "Defend", delta);
    }
    public void SetCurHp(long owner, int value)
    {
        using var scope = Enter(); if (value == Hp(owner)) return;
        if (value > Max(owner))
        {
            var rate = RequiredDynamic(owner, "ConversionRate");
            if (rate > 0)
            {
                var overflow = NativeCombatNumbers.UncheckedInt((double)(float)unchecked(value - Max(owner)) * rate);
                var shield = NativeCombatNumbers.Defence(overflow, Local(owner), Int(battle, "temporaryAttributes/Perceive"),
                    Dynamic(owner, "DefendPercent", 1), Field(battle, "debug/playerDefendGainMultiplier").AsFloat32(), culture);
                SetDefend(owner, unchecked(Shield(owner) + shield));
            }
            effects.Emit("HealOut" + Id(owner), "OutHealData", Payload(("val", StateValue.Text(Text(unchecked(value - Max(owner))))), ("Id", StateValue.Text(Id(owner)))));
            value = Max(owner); // A HealOut callback may change the maximum.
        }
        var delta = unchecked(value - Hp(owner)); Write(owner, "status/curHp", StateValue.Int32(value));
        if (Local(owner) && Max(owner) > 0) SetRoleSan(value);
        Emit(owner, "HpChange");
        Command(owner, "CurHp", Math.Max(delta, unchecked(-Max(owner))));
    }
    public void SetMaxHp(long owner, int value)
    {
        using var scope = Enter(); if (value == Max(owner)) return;
        if (value < Hp(owner)) SetCurHp(owner, value);
        var delta = unchecked(value - Max(owner)); Write(owner, "status/maxHp", StateValue.Int32(value));
        if (delta > 0) Emit(owner, "MaxHpAdd");
        Command(owner, "MaxHp", delta);
        if (delta > 0) SetCurHp(owner, unchecked(Hp(owner) + delta));
        if (Local(owner)) SetRoleMaxSan(value);
    }
    public void SetRoleSan(int value)
    {
        using var scope = Enter(); RequireCombatRole();
        if (Int(adventure, "role/san") == value || Bool(adventure, "role/isDead")) return;
        Write(adventure, "role/san", StateValue.Int32(value)); effects.RolePropertyChanged("San");
        if (Int(adventure, "role/san") > Int(adventure, "role/maxSan"))
        { Write(adventure, "role/san", Field(adventure, "role/maxSan")); effects.RolePropertyChanged("San"); }
        if (Hp(LocalPlayer) != Int(adventure, "role/san"))
        { SetCurHp(LocalPlayer, Int(adventure, "role/san")); effects.UpdateStatus(LocalPlayer); }
    }
    public void SetRoleMaxSan(int value)
    {
        using var scope = Enter(); RequireCombatRole(); var old = Int(adventure, "role/maxSan"); if (old == value) return;
        Write(adventure, "role/maxSan", StateValue.Int32(value)); effects.RolePropertyChanged("MaxSan");
        SetRoleSan(unchecked(Int(adventure, "role/san") + Math.Max(0, unchecked(value - old))));
        if (Int(adventure, "role/san") > Int(adventure, "role/maxSan")) SetRoleSan(Int(adventure, "role/maxSan"));
        if (Max(LocalPlayer) != Int(adventure, "role/maxSan"))
        { SetMaxHp(LocalPlayer, Int(adventure, "role/maxSan")); effects.UpdateStatus(LocalPlayer); }
    }
    public void AddDynamic(long owner, string key, float amount)
    {
        using var scope = Enter(); var next = (float)((double)Dynamic(owner, key) + amount);
        Write(owner, "status/dynamic/" + key, StateValue.Float32(next));
        effects.Enqueue("DynamicVariableSync", owner, Payload(("key", StateValue.Text(key)), ("value", StateValue.Float32(next))));
    }
    private bool TombUse => state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix + "TombUse", out var value) && bool.TryParse(value.AsText(), out var enabled) && enabled;
    private bool FirstDeadConversion(long target, long from)
    {
        if (!TombUse || from == 0 || Field(battle, "fight/fightType").AsInt64() != 3 || !Dead(target)) return false;
        if (!Bool(target, "status/firstDeadReviveMarked") || Bool(target, "status/firstDeadReviveConsumed")) return false;
        // Native membership compares InstanceId, not the physical object reference.
        var roster = Field(battle, "roster/players").AsReferences();
        return roster.Any(x => x != 0 && Id(x) == Id(target)) && roster.Any(x => x != 0 && Id(x) == Id(from));
    }
    private int CapDamage(long owner, int damage)
    {
        var cap = RequiredDynamic(owner, "MaxChangeHp");
        if (cap < 1f)
        {
            var already = RequiredDynamic(owner, "thisHP");
            var maximum = (double)(float)Max(owner) * cap;
            if ((double)already + (float)damage > maximum) damage = NativeCombatNumbers.UncheckedInt(maximum - already);
            AddDynamic(owner, "thisHP", damage);
        }
        return damage;
    }
    public int ApplyDamage(long owner, int damage, long from, NativeDamageType type, string damageType, string fromDataId)
    {
        using var scope = Enter(); if (FirstDeadConversion(owner, from))
        {
            var amount = Math.Max(0, damage); if (amount <= 0) return 0;
            SetCurHp(owner, unchecked(Hp(owner) + amount));
            if (Hp(owner) >= Max(owner) && TombUse)
            {
                if (Bool(owner, "status/firstDeadReviveMarked") && !Bool(owner, "status/firstDeadReviveConsumed"))
                { Write(owner, "status/firstDeadReviveMarked", StateValue.Boolean(false)); Write(owner, "status/firstDeadReviveConsumed", StateValue.Boolean(true)); }
                effects.Resurrect(owner, 100);
            }
            return amount;
        }
        var result = 0;
        if (!type.IgnoreDefend && Shield(owner) >= damage)
        { SetDefend(owner, unchecked(Shield(owner) - damage)); return damage; }
        if (!type.IgnoreDefend) damage = unchecked(damage - Shield(owner));
        damage = CapDamage(owner, damage);
        if (!type.IgnoreDefend) { result = Shield(owner); SetDefend(owner, 0); }
        SetCurHp(owner, unchecked(Hp(owner) - damage)); result = unchecked(result + damage);
        effects.Emit("Hurt" + Id(owner), "HurtData", Payload(("damageType", StateValue.Text(damageType)), ("val", StateValue.Text(Text(damage))),
            ("sourceId", StateValue.Text(Id(from))), ("fromDataId", StateValue.Text(fromDataId))));
        return result;
    }
    public NativeHitResult Hit(long owner, int value, string damageType, string fromDataId, string fromInstanceId)
    {
        using var scope = Enter(); var from = state.Entities[battle].Fields.TryGetValue("status/" + fromInstanceId, out var source) ? source.AsReference() : 0;
        if ((Dead(owner) && !FirstDeadConversion(owner, from)) || Bool(owner, "status/isNull") || !Bool(owner, "status/hasStatusBar") || from == 0 || Bool(from, "status/destroyed"))
            return new NativeHitResult(NativeHitDisposition.Ignored);
        var original = value;
        if (state.Entities[owner].Fields.TryGetValue("status/damageFilter/" + fromDataId, out var byId)) original = NativeCombatNumbers.Filter(original, byId.AsFloat32());
        if (state.Entities[owner].Fields.TryGetValue("status/damageFilter/" + damageType, out var byType)) original = NativeCombatNumbers.Filter(original, byType.AsFloat32());
        if (original <= 0 || Field(battle, "fight/fightType").AsInt64() == 0) return new NativeHitResult(NativeHitDisposition.Immune, original);
        var type = effects.DamageType(damageType);
        // Native deliberately feeds the original input, not the filtered display value, into damage calculation.
        var amount = type.IgnoreDefend ? value : NativeCombatNumbers.Received(value, Dynamic(owner, "AttackedDefaultDamage"), Dynamic(owner, "AttackedPercentDamage", 1));
        if (amount < 0) return new NativeHitResult(NativeHitDisposition.Resisted, original);
        var oldShield = Shield(owner); var oldHp = Hp(owner); var defended = !type.IgnoreDefend && amount > 0 && oldShield >= amount;
        var result = ApplyDamage(owner, amount, from, type, damageType, fromDataId);
        if (from != owner)
        {
            defended = defended && Hp(owner) == oldHp && Shield(owner) < oldShield;
            if (Bool(owner, "status/hasPendingHitReaction")) defended &= Bool(owner, "status/pendingHitReactionFullyDefended");
            Write(owner, "status/hasPendingHitReaction", StateValue.Boolean(true)); Write(owner, "status/pendingHitReactionFullyDefended", StateValue.Boolean(defended));
        }
        effects.Enqueue("DamageText", owner, Payload(("hit", StateValue.Int32(result)), ("originalVal", StateValue.Int32(original)),
            ("from", StateValue.Text(fromInstanceId)), ("to", StateValue.Text(Id(owner))), ("damageType", StateValue.Text(damageType))));
        effects.ScheduleAfterHit(owner);
        return new NativeHitResult(NativeHitDisposition.Applied, original, result);
    }
    public void FinishHitAtEndOfFrame(long owner)
    { using var scope = Enter(); if (!Dead(owner)) effects.CheckAllBuff(owner, "ReducePerAttacked"); }
    public void Heal(long owner, int value, string damageType)
    {
        using var scope = Enter(); if (Bool(owner, "status/isNull") || !Bool(owner, "status/hasStatusBar")) return;
        _ = effects.DamageType(damageType); // Native resolves the resource before emitting any event.
        var amount = NativeCombatNumbers.UncheckedInt((double)(float)value * Dynamic(owner, "HealMultiplier", 1));
        effects.Emit("Heal" + Id(owner), "HealData", Payload(("val", StateValue.Text(Text(amount))), ("Id", StateValue.Text(Id(owner)))));
        if (Local(owner)) amount = NativeCombatNumbers.UncheckedInt(Math.Round((float)((double)(float)amount * Field(battle, "debug/playerHealMultiplier").AsFloat32()), MidpointRounding.ToEven));
        effects.Enqueue("DamageText", owner, Payload(("hit", StateValue.Int32(amount)), ("originalVal", StateValue.Int32(amount)),
            ("from/isNull", StateValue.Boolean(true)), ("to", StateValue.Text(Id(owner))), ("damageType", StateValue.Text(damageType))));
        SetCurHp(owner, unchecked(Hp(owner) + amount));
        if (Bool(battle, "ui/present") && Field(battle, "fight/fightType").AsInt64() != 8 && !Bool(owner, "status/isNull") && Bool(owner, "status/hasStatusBar")) Emit(owner, "Heal");
    }
}
