using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> EnemyDeathBindings => new[] {
        "begin", "player-present", "player-event", "status-owner", "kill-vocal", "executor", "watchers", "visual", "destroy-begin", "buffs", "more", "at", "contribution", "buff-destroyed", "destroy-finish", "restore-time"
    }.Select(key => new KeyValuePair<string, RulePrimitive>("native.enemy-death." + key, (s, a) => new NativeBattleEnvironment(s, this).EnemyDeathStep(key, a)));
    private StateValue? EnemyDeathStep(string key, IReadOnlyList<StateValue> args)
    {
        var owner = args.Count != 0 && args[0].Kind == StateValueKind.EntityReference ? args[0].AsReference() : 0;
        switch (key)
        {
            case "begin":
                Write(owner, "unit/enabled", StateValue.Boolean(false)); if (Bool(owner, "status/hasDead")) return StateValue.Boolean(false);
                if (!Bool(battle, "network/serverActive")) throw new NotSupportedException("Final enemy death requires server authority.");
                if (!Bool(owner, "status/colliderPresent")) throw new NullReferenceException("Missing native status collider.");
                Write(owner, "status/colliderEnabled", StateValue.Boolean(false)); Write(owner, "status/hasDead", StateValue.Boolean(true));
                Write(battle, "enemy/count", StateValue.Int32(unchecked(Int(battle, "enemy/count") - 1)));
                var enemies = Field(battle, "roster/enemies").AsReferences().ToList(); enemies.Remove(owner); Write(battle, "roster/enemies", StateValue.References(enemies)); return StateValue.Boolean(true);
            case "player-present": return StateValue.Boolean(player != 0 && !Bool(player, "unit/destroyed") && !Bool(player, "status/destroyed"));
            case "player-event": return StateValue.Text("OnEnemyDead" + Id(player));
            case "status-owner": return Field(owner, "status/nativeIdentity");
            case "kill-vocal": if (player != 0) PresentLifecycle("death-vocal", player); return null;
            case "executor": return Field(Ref(owner, "config"), "executor");
            case "watchers": NativeRoleWatchers.Clear(state, owner); return null;
            case "visual":
                if (Field(battle, "presentation/dotweenHash").AsText() != "8e90fc43ab564a5a51424af56531ab074a5a2e9cab271b2d653d287954237b83") throw new NotSupportedException("Enemy destruction requires the reviewed tween runtime.");
                if (Bool(owner, "status/hasStatusBar")) Write(owner, "presentation/statusBar/active", StateValue.Boolean(false));
                if (Bool(owner, "presentation/actionContent/present")) Write(owner, "presentation/actionContent/active", StateValue.Boolean(false));
                var fade = NativePresentationTimeline.Request(state, owner, "enemy-death", 3.8f, NativeEnemyDeathPrograms.Prefix + "destroy"); Write(fade, "killProgram", StateValue.Text(NativeEnemyDeathPrograms.Prefix + "destroy"));
                if (!Bool(battle, "presentation/curtainPresent"))
                {
                    Write(battle, "presentation/timeScale", StateValue.Float32(.1f)); NativePresentationTimeline.Request(state, owner, "time-stop", .06f, NativeEnemyDeathPrograms.Prefix + "restore-time", true);
                }
                return null;
            case "restore-time": Write(battle, "presentation/timeScale", StateValue.Float32(1)); return null;
            case "destroy-begin": if (Bool(owner, "status/hasDestroyed")) return StateValue.Boolean(false); Write(owner, "status/hasDestroyed", StateValue.Boolean(true)); return StateValue.Boolean(true);
            case "buffs": return Field(owner, "buffs");
            case "more": return StateValue.Boolean(args[1].AsInt32() < args[0].AsReferences().Count);
            case "at": return StateValue.Reference(args[0].AsReferences()[args[1].AsInt32()]);
            case "contribution":
                if (!Bool(owner, "isDisplay"))
                {
                    var source = Id(state.Entities[owner].OwnerId) + Field(owner, "BuffId").AsText();
                    Enqueue("ClearBuffVar", state.Entities[owner].OwnerId, new Dictionary<string, StateValue> { ["source"] = StateValue.Text(source) });
                    new NativeBuffRuntime(buffCatalogue, this).ClearContributions(state, source);
                }
                return null;
            case "buff-destroyed": RemoveFields(owner, name => name.StartsWith("ui/", StringComparison.Ordinal) && name != "ui/isDirty"); return null;
            case "destroy-finish":
                Write(owner, "unit/destroyed", StateValue.Boolean(true)); RemoveFields(owner, name => name == "unit/enabled" || name == "status/colliderEnabled" || name.StartsWith("presentation/statusBar/", StringComparison.Ordinal) || name == "presentation/actionContent/active" || name.StartsWith("ui/effects/", StringComparison.Ordinal));
                Write(owner, "unit/enabled/unavailable", StateValue.Symbol("destroyed-native-object"));
                foreach (var field in new[] { "status/destroyed", "status/isNull" }) Write(owner, field, StateValue.Boolean(true));
                Write(owner, "status/componentEnabled", StateValue.Boolean(false));
                foreach (var field in new[] { "status/hasStatusBar", "status/colliderPresent", "buffBar/available", "buffBar/updatesEnabled", "buffBar/contentPresent", "ui/effects/present", "presentation/actionContent/present" }) Write(owner, field, StateValue.Boolean(false));
                Write(owner, "buffBar/children", StateValue.References(Array.Empty<long>())); return null;
            default: throw new NotSupportedException(key);
        }
    }
}
