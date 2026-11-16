// Test-only synchronous reference. Product execution uses NativeLifecyclePrograms.
using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public interface INativeDeathEffects : INativeVitalEffects
{
    void ScheduleResurrectionFinish(long owner, int milliseconds);
    void EnemyDead(long owner);
    void MarkRoleDead(string instanceId);
    void ResolveFakeDefeat(long owner);
    void TurnEnd();
    void SchedulePlayerDeathCheck(long owner, int milliseconds);
}

/// <summary>Native death entry, live-count/rebirth priority and resurrection. Terminal side effects require explicit bindings.</summary>
public sealed class LegacyDeathOracle : INativeStatusResolution
{
    private readonly SnapshotBuilder state;
    private readonly NativeVitalRules vital;
    private readonly INativeDeathEffects effects;
    private readonly long battle, adventure, interaction;
    private int remaining;
    private static readonly IReadOnlyDictionary<string, StateValue> Empty = new Dictionary<string, StateValue>();
    public LegacyDeathOracle(SnapshotBuilder state, NativeVitalRules vital, INativeDeathEffects effects, int budget = 8192)
    {
        this.state = state ?? throw new ArgumentNullException(nameof(state)); this.vital = vital ?? throw new ArgumentNullException(nameof(vital)); this.effects = effects ?? throw new ArgumentNullException(nameof(effects));
        if (budget <= 0) throw new ArgumentOutOfRangeException(nameof(budget)); remaining = budget;
        battle = state.Entities.Values.Single(x => x.Kind == EntityKind.Battle).Id; adventure = state.Entities.Values.Single(x => x.Kind == EntityKind.Adventure).Id;
        interaction = state.Entities.Values.Single(x => x.Kind == EntityKind.Interaction).Id;
    }
    private int depth;
    private Scope Enter()
    {
        if (--remaining < 0 || depth >= 128) throw new RuleBudgetExceededException();
        depth++; return new Scope(this);
    }
    private readonly struct Scope : IDisposable
    {
        private readonly LegacyDeathOracle owner;
        internal Scope(LegacyDeathOracle owner) { this.owner = owner; }
        public void Dispose() { owner.depth--; }
    }
    private StateValue Read(long id, string key) => state.Entities[id].Fields[key];
    private bool Bool(long id, string key) => Read(id, key).AsBoolean();
    private void Write(long id, string key, StateValue value) => state.Entities[id] = state.Entities[id].WithField(key, value);
    private bool Dead(long owner) => Read(owner, "status/_state").AsInt64() == 2;
    private bool Player(long owner) => Bool(owner, "unit/isFightPlayer");
    private string Id(long owner) => Read(owner, "unit/InstanceId").AsText();
    private bool Authority => Bool(battle, "network/serverActive") || !Bool(battle, "network/clientActive");
    private float Lives(long owner) => Read(owner, "status/dynamic/liveCount").AsFloat32();
    private int Rebirth(long owner)
    {
        foreach (var id in Read(owner, "buffs").AsReferences())
            if (Read(id, "BuffId").AsText() == "buff_rebirth") return Read(id, "level").AsInt32();
        return 0;
    }
    private void Emit(long owner, string name) => effects.Emit(name + Id(owner), "", Empty);
    public void SetState(long owner, long value)
    {
        using var scope = Enter(); if (value < 0 || value > 2) throw new NotSupportedException("Unknown native status enum.");
        if (value == 2 && Bool(owner, "status/_NetEnqueue") && Read(owner, "status/curHp").AsInt32() > 0 && Read(owner, "status/maxHp").AsInt32() > 0 || Read(owner, "status/_state").AsInt64() == value) return;
        Write(owner, "status/_state", StateValue.Int64(value));
        if (Dead(owner))
        {
            Emit(owner, "BeforeDead");
            // Native samples resurrection availability here for grave presentation,
            // then runs Dead callbacks before CheckDead selects the actual resource.
            _ = Rebirth(owner) >= 30 || Lives(owner) > 0;
            Emit(owner, "Dead"); CheckDead(owner, Authority);
        }
        if (!Dead(owner) && Player(owner)) Write(adventure, "role/isDead", StateValue.Boolean(false));
        if (!Bool(owner, "status/_NetEnqueue")) effects.Enqueue("State", owner, new Dictionary<string, StateValue> { ["value"] = Read(owner, "status/_state") });
    }
    public void CheckDead(long owner, bool allowAuthoritativeDeath)
    {
        using var scope = Enter(); if (Bool(owner, "unit/destroyed")) return;
        var local = Bool(owner, "status/localControlled"); var allowed = allowAuthoritativeDeath || local;
        if (!(Bool(owner, "unit/isEnemy") || Bool(owner, "unit/isPartner") || local) || Bool(owner, "status/isResurrecting")) return;
        if ((Read(owner, "status/curHp").AsInt32() <= 0 || Read(owner, "status/maxHp").AsInt32() <= 0) && !Dead(owner)) { SetState(owner, 2); return; }
        if (!Dead(owner)) return;
        if (allowed && !(Lives(owner) <= 0f)) // Preserve native NaN comparison semantics.
        {
            Write(owner, "status/dynamic/ResurrectionSource", StateValue.Float32(1)); vital.AddDynamic(owner, "liveCount", -1); Resurrect(owner, 100); return;
        }
        if (allowed && !(Lives(owner) > 0f) && Rebirth(owner) >= 30)
        { Write(owner, "status/dynamic/ResurrectionSource", StateValue.Float32(2)); Resurrect(owner, Rebirth(owner)); return; }
        if (!allowed) return;
        if (Bool(owner, "unit/isEnemy")) { Write(owner, "unit/enabled", StateValue.Boolean(false)); effects.EnemyDead(owner); return; }
        var tomb = state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix + "TombUse", out var flag) && bool.TryParse(flag.AsText(), out var enabled) && enabled;
        if (tomb && Read(battle, "fight/fightType").AsInt64() == 3 && Read(battle, "roster/players").AsReferences().Any(x => x != 0 && Id(x) == Id(owner)) &&
            !Bool(owner, "status/firstDeadReviveConsumed") && !Bool(owner, "status/firstDeadReviveMarked")) Write(owner, "status/firstDeadReviveMarked", StateValue.Boolean(true));
        effects.MarkRoleDead(Id(owner));
        if (Read(battle, "localPlayer").AsReference() != 0 && Id(Read(battle, "localPlayer").AsReference()) == Id(owner)) Write(adventure, "role/isDead", StateValue.Boolean(true));
        if (Bool(battle, "fight/IsFake")) { effects.ResolveFakeDefeat(owner); return; }
        if (Player(owner) && Read(battle, "fight/fightType").AsInt64() == 3) effects.TurnEnd();
        effects.SchedulePlayerDeathCheck(owner, 1000);
    }
    public void Resurrect(long owner, int percent)
    {
        using var scope = Enter(); if (!Dead(owner) || Bool(owner, "status/isResurrecting")) return;
        Write(owner, "status/isResurrecting", StateValue.Boolean(true));
        var hp = Math.Max(1, unchecked(Read(owner, "status/maxHp").AsInt32() * Math.Max(1, percent)) / 100);
        Write(owner, "status/isCommittingResurrection", StateValue.Boolean(true));
        try { SetState(owner, 0); } finally { Write(owner, "status/isCommittingResurrection", StateValue.Boolean(false)); }
        vital.SetCurHp(owner, hp); Write(owner, "status/curHp", StateValue.Int32(hp));
        if (Player(owner))
        {
            Write(adventure, "role/san", StateValue.Int32(hp)); Write(adventure, "role/isDead", StateValue.Boolean(false));
            if (Read(battle, "fight/fightType").AsInt64() == 3 && !Bool(interaction, "ui/InIEn")) Write(interaction, "card/canUse", StateValue.Boolean(true));
        }
        effects.UpdateStatus(owner); effects.ScheduleResurrectionFinish(owner, 200);
    }
    public void FinishResurrection(long owner)
    {
        using var scope = Enter(); Write(owner, "status/isResurrecting", StateValue.Boolean(false));
        Emit(owner, "Resurrection"); Emit(owner, "ResurrectionEnd");
        Write(owner, "status/dynamic/ResurrectionSource", StateValue.Float32(0));
    }
}
