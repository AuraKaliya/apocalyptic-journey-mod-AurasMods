using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public interface INativeLifecycleHost : INativeVitalEffects
{
    void PublishStatus(long owner, NativeStatusRecord record);
    void PresentLifecycle(string phase, long owner);
    string FinalDeathProgram(long owner);
    void RecordResurrection(long owner);
    RuleProgram ScheduledProgram(string id);
}

/// <summary>Callback-free lifecycle bodies; all gameplay notifications are in NativeLifecyclePrograms.</summary>
public static class NativeLifecycleRuntime
{
    public static IEnumerable<KeyValuePair<string, RulePrimitive>> Bind(Func<SnapshotBuilder, INativeLifecycleHost> host) => new[] {
        "record", "copy-record", "publish", "needs-transition", "event", "state-i8", "state-allowed", "dead", "exit-grave", "death-vocal", "revival-available", "enter-grave", "authority", "state-finish",
        "check-allowed", "needs-death", "can-resolve", "consume-life", "rebirth", "rebirth-available", "mark-rebirth", "final-program", "resurrect-allowed", "resurrect-hp", "commit-player", "update-status", "revive-grave", "resurrect-achievement"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.lifecycle." + key, (s, a) => Apply(s, key, a, host)));
    private static StateValue? Apply(SnapshotBuilder s, string op, IReadOnlyList<StateValue> a, Func<SnapshotBuilder, INativeLifecycleHost> host)
    {
        var battle = s.Entities.Values.Single(e => e.Kind == EntityKind.Battle); var role = s.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        var owner = a.Count != 0 && a[0].Kind == StateValueKind.EntityReference ? a[0].AsReference() : 0;
        StateValue F(string key) => s.Entities[owner].Fields["status/" + key];
        bool B(string key) => s.Entities[owner].Fields[key].AsBoolean();
        void W(string key, StateValue value) => s.Entities[owner] = s.Entities[owner].WithField("status/" + key, value);
        string Id() => s.Entities[owner].Fields["unit/InstanceId"].AsText();
        bool Dead() => F("_state").AsInt64() == 2;
        int Rebirth() => s.Entities[owner].Fields["buffs"].AsReferences().Where(id => s.Entities[id].Fields["BuffId"].AsText() == "buff_rebirth").Select(id => s.Entities[id].Fields["level"].AsInt32()).FirstOrDefault();
        switch (op)
        {
            case "record": return battle.Fields["authoritativeStatus/" + Id()];
            case "copy-record":
                var record = NativeStatusRecord.Read(s.Entities[a[1].AsReference()]); if (record.InstanceId != Id()) throw new InvalidOperationException("Authoritative identity changed.");
                W("maxHp", StateValue.Int32(record.Maximum)); W("curHp", StateValue.Int32(record.Current)); W("defend", StateValue.Int32(record.Defend));
                W("LastStatusDataVersion", StateValue.Int32(Math.Max(F("LastStatusDataVersion").AsInt32(), record.Version)));
                return StateValue.Int64(record.Current > 0 && record.Maximum > 0 && Dead() ? 0 : (record.Current <= 0 || record.Maximum <= 0) && !Dead() && !F("isResurrecting").AsBoolean() ? 2 : -1);
            case "needs-transition": return StateValue.Boolean(a[0].AsInt64() != -1);
            case "publish":
                var original = NativeStatusRecord.Read(s.Entities[a[1].AsReference()]); var version = unchecked(original.Version + 1);
                W("LastStatusDataVersion", StateValue.Int32(version)); host(s).PublishStatus(owner, new NativeStatusRecord(Id(), F("maxHp").AsInt32(), F("curHp").AsInt32(), F("defend").AsInt32(), F("_state").AsInt64(), version)); return null;
            case "event": return StateValue.Text(a[1].AsText() + Id());
            case "state-i8": return StateValue.Int64(a[0].AsInt32());
            case "state-allowed":
                var value = a[1].AsInt64(); if (value < 0 || value > 2) throw new NotSupportedException("Unknown status enum.");
                return StateValue.Boolean(F("_state").AsInt64() != value && !(value == 2 && F("_NetEnqueue").AsBoolean() && F("curHp").AsInt32() > 0 && F("maxHp").AsInt32() > 0));
            case "dead": return StateValue.Boolean(Dead());
            case "exit-grave": if (!F("isCommittingResurrection").AsBoolean()) host(s).PresentLifecycle("exit-grave", owner); return null;
            case "death-vocal": case "enter-grave": case "revive-grave": host(s).PresentLifecycle(op, owner); return null;
            case "revival-available": return StateValue.Boolean(Rebirth() >= 30 || F("dynamic/liveCount").AsFloat32() > 0);
            case "authority": return StateValue.Boolean(battle.Fields["network/serverActive"].AsBoolean() || !battle.Fields["network/clientActive"].AsBoolean());
            case "state-finish":
                if (!Dead() && B("unit/isFightPlayer")) s.Entities[role.Id] = s.Entities[role.Id].WithField("role/isDead", StateValue.Boolean(false));
                if (!F("_NetEnqueue").AsBoolean()) host(s).Enqueue("State", owner, new Dictionary<string, StateValue> { ["value"] = F("_state") }); return null;
            case "check-allowed": return StateValue.Boolean(!B("unit/destroyed") && battle.Fields["fight/present"].AsBoolean() && (B("unit/isEnemy") || B("unit/isPartner") || F("localControlled").AsBoolean()) && !F("isResurrecting").AsBoolean());
            case "needs-death": return StateValue.Boolean((F("curHp").AsInt32() <= 0 || F("maxHp").AsInt32() <= 0) && !Dead());
            case "can-resolve": return StateValue.Boolean(a[1].AsBoolean() || F("localControlled").AsBoolean());
            case "consume-life":
                var lives = F("dynamic/liveCount").AsFloat32(); if (lives <= 0) return StateValue.Boolean(false); // Native NaN semantics are intentional.
                W("dynamic/ResurrectionSource", StateValue.Float32(1)); new NativeVitalRules(s, host(s)).AddDynamic(owner, "liveCount", -1); return StateValue.Boolean(true);
            case "rebirth": return StateValue.Int32(Rebirth());
            case "rebirth-available": return StateValue.Boolean(!(F("dynamic/liveCount").AsFloat32() > 0) && a[1].AsInt32() >= 30);
            case "mark-rebirth": W("dynamic/ResurrectionSource", StateValue.Float32(2)); return null;
            case "final-program": return StateValue.Symbol(host(s).FinalDeathProgram(owner));
            case "resurrect-allowed": return StateValue.Boolean(Dead() && !F("isResurrecting").AsBoolean());
            case "resurrect-hp": return StateValue.Int32(Math.Max(1, unchecked(F("maxHp").AsInt32() * Math.Max(1, a[1].AsInt32())) / 100));
            case "commit-player":
                if (!B("unit/isFightPlayer")) return null;
                s.Entities[role.Id] = s.Entities[role.Id].WithField("role/san", a[1]).WithField("role/isDead", StateValue.Boolean(false));
                var interaction = s.Entities.Values.Single(e => e.Kind == EntityKind.Interaction);
                if (battle.Fields["fight/fightType"].AsInt64() == 3 && !interaction.Fields["ui/InIEn"].AsBoolean()) s.Entities[interaction.Id] = interaction.WithField("card/canUse", StateValue.Boolean(true));
                host(s).PresentLifecycle("player-health", owner); return null;
            case "update-status": host(s).UpdateStatus(owner); return null;
            case "resurrect-achievement": if (B("unit/isFightPlayer")) host(s).RecordResurrection(owner); return null;
            default: throw new NotSupportedException(op);
        }
    }
}
