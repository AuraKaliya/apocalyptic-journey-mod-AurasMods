using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> EnemySpawnBindings => new[] { "allocate", "intent-configs", "heap-add", "append" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.enemy-spawn." + key, (s, a) => new NativeBattleEnvironment(s, this).EnemySpawnStep(key, a)));
    private long NewConfig(string id, string type, long owner, bool bindOwner = true)
    {
        id = id.Replace("*", "");
        var definition = definitions.Values.Single(d => (string?)d["id"] == id && (string?)d["type"] == type);
        if (definition["cachedDefinition"]?.Value<bool>() != true || definition["cacheScripts"] is not JObject cachedMethods) throw new NotSupportedException("Generated config requires its frozen native cache prototype.");
        var config = CilHeap.Next(state); var executor = CilHeap.Next(state); var list = CilHeap.Next(state);
        var fields = new Dictionary<string, StateValue> { ["isCompiling"] = StateValue.Boolean(false), ["dataType"] = StateValue.Text(type), ["definitionId"] = StateValue.Text(id), ["executor"] = StateValue.Reference(executor),
            ["vars/InstanceID"] = StateValue.Text("00000000-0000-4000-8000-" + config.ToString("x12")), ["vars/Id"] = StateValue.Text(id.Replace("*", "")),
            ["vars/ThisCount"] = StateValue.Text("0"), ["vars/layersExperienced"] = StateValue.Text("0"), ["tagsCached"] = StateValue.Boolean(false) };
        for (var i = 1; i <= 4; i++) fields["vars/DesVal" + i] = StateValue.Text("");
        if (definition["fields"]?["Tag"] is JValue tag) fields["vars/Tag"] = StateValue.Text((string?)tag ?? "");
        state.Entities[config] = new StateEntity(config, type == "Card" ? EntityKind.Card : type == "Bless" ? EntityKind.Blessing : type=="Relic"?EntityKind.Relic:EntityKind.StateBlock, (string)definition["hash"]!, owner, StateLifetime.Instance, fields);
        state.Entities[executor] = new StateEntity(executor, EntityKind.StateBlock, "native:ScriptExecutor", config, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(config), ["Self"] = StateValue.Reference(bindOwner ? owner : 0), ["Target"] = StateValue.Reference(0), ["status"] = StateValue.Reference(bindOwner ? owner : 0),
                ["ObjectList"] = StateValue.Reference(list), ["handlers/count"] = StateValue.Int32(0), ["handlers/items"] = StateValue.References(Array.Empty<long>()) });
        state.Entities[list] = new StateEntity(list, EntityKind.StateBlock, NativeStatusLists.Definition, config, StateLifetime.Instance, new Dictionary<string, StateValue> { ["items"] = StateValue.References(bindOwner ? new[] { owner } : Array.Empty<long>()), ["version"] = StateValue.Int32(bindOwner ? 1 : 0) });
        if (definition["cacheCompiling"]?.Value<bool>() == false) foreach (var property in cachedMethods.Properties())
        {
            var method = (JObject)property.Value;
            if ((string?)method["assembly"] != "AllScripts" || (string?)method["method"] != "Execute" || method["targetType"]?.Type != JTokenType.Null || (int?)method["invocationCount"] != 1) throw new NotSupportedException("Unbound generated-config cache delegate.");
            var name = (string)method["type"]! + ".Execute";
            var callback = NativeScriptDelegate.GetOrCreate(state, name);
            Write(executor, "program/" + property.Name, StateValue.Reference(callback));
        }
        return config;
    }
    private StateValue? EnemySpawnStep(string operation, IReadOnlyList<StateValue> args)
    {
        if (operation == "allocate")
        {
            InitializeFlowQueues(); var definition = definitions.Values.Single(d => (string?)d["id"] == args[0].AsText() && (string?)d["type"] == "Enemy"); var data = definition["fields"]!;
            int Number(string key) => NativeCombatNumbers.TextToInt((string)data[key]!, culture);
            int GameVar(string name) => state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix + name, out var value) ? NativeCombatNumbers.TextToInt(value.AsText(), culture) : 0;
            var level = Int(battle, "enemy/adventureLevel"); var enemyLevel = int.TryParse((string?)data["Level"], out var parsed) ? parsed : 0;
            var growth = (float)NativeEnemyGrowth.GrowthCount(level, enemyLevel); var growthMultiplier = Field(battle, "enemy/debugGrowthMultiplier").AsFloat32();
            if (growth > 1 && Math.Abs(growthMultiplier - 1) >= Math.Max(.000001f * Math.Max(Math.Abs(growthMultiplier), 1), float.Epsilon * 8)) growth = 1 + (growth - 1) * growthMultiplier;
            var stats = NativeEnemyGrowth.Compute(Number("Attack"), Number("Defend"), Number("Hp"), Number("ActionCount"), Field(battle, "fight/SumOfEnemyPositive").AsFloat32(), Field(battle, "fight/EnemyHp").AsFloat32(), level, Int(battle, "network/connectionCount"),
                GameVar("EXEnemyAtk"), GameVar("EXEnemyHp"), GameVar("HighExHp"), growth, Field(battle, "enemy/debugAttackMultiplier").AsFloat32(), Field(battle, "enemy/debugHpMultiplier").AsFloat32());
            var owner = CilHeap.Next(state); var identity = "e" + Int(battle, "enemy/indexCount");
            var fields = new Dictionary<string, StateValue> { ["unit/InstanceId"] = StateValue.Text(identity), ["unit/vocalLocation"] = StateValue.Text((string?)data["Vocal"]??""), ["unit/localizedName"] = StateValue.Text((string?)data["Name"] ?? ""),
                ["status/maxHp"] = StateValue.Int32(stats.MaxHp), ["status/curHp"] = StateValue.Int32(stats.MaxHp), ["status/defend"] = StateValue.Int32(0), ["status/_state"] = StateValue.Int64(0), ["status/_animatedState"] = StateValue.Int64(0), ["status/LastStatusDataVersion"] = StateValue.Int32(0),
                ["intent/Attack"] = StateValue.Int32(stats.Attack), ["intent/Defend"] = StateValue.Int32(stats.Defence), ["intent/ActionCount"] = StateValue.Int32(stats.Actions), ["intent/MaxActionCount"] = StateValue.Int32(stats.Actions), ["intent/ActionIntentRevision"] = StateValue.Int32(0) };
            foreach (var flag in new[] { "unit/isEnemy", "unit/isOtherObj", "unit/enabled", "status/roleControlled", "status/hasStatusBar", "status/colliderPresent", "status/colliderEnabled", "buffBar/available", "buffBar/updatesEnabled", "buffBar/contentPresent", "presentation/actionContent/present", "presentation/actionContent/active", "presentation/statusBar/active", "ui/effects/present", "intent/actionPresent" }) fields[flag] = StateValue.Boolean(true);
            foreach (var flag in new[] { "unit/isFightPlayer", "unit/isPartner", "unit/isOtherPlayer", "unit/destroyed", "status/destroyed", "status/isNull", "status/localControlled", "status/hasDead", "status/hasDestroyed", "status/isResurrecting", "status/isCommittingResurrection", "status/_NetEnqueue", "status/IsApplyingAuthoritativeStatus", "status/firstDeadReviveMarked", "status/firstDeadReviveConsumed", "status/hasPendingHitReaction", "status/pendingHitReactionFullyDefended", "buffBar/isDirty", "buffBar/statusDisplayDirty", "buffBar/isDisplay", "ui/effects/dirty", "grave/active", "grave/entering", "grave/reviving" }) fields[flag] = StateValue.Boolean(false);
            foreach (var list in new[] { "buffs", "effects", "buffBar/children", "intentCards", "intent/CardList", "intent/allCards", "intent/heap", "ui/effects/items" }) fields[list] = StateValue.References(Array.Empty<long>());
            foreach (var key in new[] { "DefaultDamage", "AttackedDefaultDamage", "RetainCard", "thisHP", "liveCount", "ConversionRate", "ResurrectionSource", "BurnCount" }) fields["status/dynamic/" + key] = StateValue.Float32(0);
            foreach (var key in new[] { "PercentDamage", "AttackedPercentDamage", "CardCost", "DefendPercent", "UseCount", "MaxChangeHp", "HealMultiplier", "ReturnAgainGainMultiplier", "TruePercentDamage" }) fields["status/dynamic/" + key] = StateValue.Float32(1);
            fields["status/dynamic/RoundCard"] = StateValue.Float32(4);
            fields["status/componentEnabled"] = StateValue.Boolean(true);
            fields["ui/effects/active"] = StateValue.Boolean(false); fields["ui/effects/contentPresent"] = StateValue.Boolean(true); fields["ui/effects/templatePresent"] = StateValue.Boolean(true); fields["ui/effects/rows"] = StateValue.Int32(0);
            fields["ui/effects/templateBehaviours"] = Field(player, "ui/effects/templateBehaviours"); fields["grave/bodyAvailable"] = StateValue.Boolean(true); fields["grave/bodyEnabled"] = StateValue.Boolean(true);
            fields["presentation/statusBar/x"] = Field(battle, "enemy/spawnStatusBarX"); fields["presentation/statusBar/y"] = Field(battle, "enemy/spawnStatusBarY");
            state.Entities[owner] = new StateEntity(owner, EntityKind.Unit, "native:Enemy", 0, StateLifetime.Battle, fields);
            NativeFloatMaps.BindNewStatus(state, owner);
            Write(owner, "config", StateValue.Reference(NewConfig(args[0].AsText(), "Enemy", owner)));
            var mirrorTemplate = state.Entities[Ref(player, "status/mirrorConfig")]; var mirror = CilHeap.Next(state); var mirrorExecutor = CilHeap.Next(state); var mirrorList = CilHeap.Next(state);
            var mirrorFields = mirrorTemplate.Fields.Where(p => !p.Key.StartsWith("vars/", StringComparison.Ordinal) && p.Key != "executor").ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
            mirrorFields["vars/InstanceID"] = StateValue.Text("00000000-0000-4000-8000-" + mirror.ToString("x12")); mirrorFields["vars/Online"] = StateValue.Text(identity); mirrorFields["executor"] = StateValue.Reference(mirrorExecutor);
            state.Entities[mirror] = new StateEntity(mirror, EntityKind.StateBlock, mirrorTemplate.Definition, owner, StateLifetime.Instance, mirrorFields);
            state.Entities[mirrorExecutor] = new StateEntity(mirrorExecutor, EntityKind.StateBlock, "native:ScriptExecutor", mirror, StateLifetime.Instance, new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(mirror), ["Self"] = StateValue.Reference(owner), ["Target"] = StateValue.Reference(owner), ["status"] = StateValue.Reference(owner), ["ObjectList"] = StateValue.Reference(mirrorList), ["handlers/count"] = StateValue.Int32(0), ["handlers/items"] = StateValue.References(Array.Empty<long>()) });
            state.Entities[mirrorList] = new StateEntity(mirrorList, EntityKind.StateBlock, NativeStatusLists.Definition, mirror, StateLifetime.Instance, new Dictionary<string, StateValue> { ["items"] = StateValue.References(new[] { owner }), ["version"] = StateValue.Int32(1) }); Write(owner, "status/mirrorConfig", StateValue.Reference(mirror));
            var status = CilHeap.Next(state); state.Entities[status] = new StateEntity(status, EntityKind.StateBlock, "native:StatusIdentity", owner, StateLifetime.Instance, Array.Empty<KeyValuePair<string, StateValue>>()); Write(owner, "status/nativeIdentity", StateValue.Int64(status));
            var dictionary = CilHeap.Next(state); state.Entities[dictionary] = new StateEntity(dictionary, EntityKind.StateBlock, NativeBuffDictionary.Definition, owner, StateLifetime.Instance, NativeBuffDictionary.Fields(Array.Empty<string>(), Array.Empty<int>())); Write(owner, "buffBar/dictionary", StateValue.Reference(dictionary));
            var statusRecord = CilHeap.Next(state); state.Entities[statusRecord] = new StateEntity(statusRecord, EntityKind.StateBlock, "native:CommandRecord", owner, StateLifetime.Battle,
                new Dictionary<string, StateValue> { ["type"] = StateValue.Text("StatusDataTransfer"), ["StatusDataTransfer/InstanceId"] = StateValue.Text(identity), ["StatusDataTransfer/maxHp"] = StateValue.Int32(stats.MaxHp), ["StatusDataTransfer/curHp"] = StateValue.Int32(stats.MaxHp), ["StatusDataTransfer/defend"] = StateValue.Int32(0), ["StatusDataTransfer/state"] = StateValue.Int64(0), ["StatusDataTransfer/Version"] = StateValue.Int32(0) });
            Write(battle, "authoritativeStatus/" + identity, StateValue.Reference(statusRecord)); Write(battle, "statusOrder", StateValue.References(Field(battle, "statusOrder").AsReferences().Concat(new[] { owner })));
            Write(battle, "status/" + identity, StateValue.Reference(owner));
            var intents = new List<long>();
            foreach (var id in ((string)data["CardList"]!).Split(',').Select(id => id.Replace(" ", "")).Where(id => id.Length > 0))
            {
                var card = NewConfig(id, "EnemyCard", owner); var intent = CilHeap.Next(state); intents.Add(intent);
                state.Entities[intent] = new StateEntity(intent, EntityKind.Intent, "native:ObjectCard", owner, StateLifetime.Battle, new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(card), ["nowCD"] = StateValue.Int32(0), ["isIgnored"] = StateValue.Boolean(false) });
            }
            Write(owner, "intent/allCards", StateValue.References(intents)); return StateValue.Reference(owner);
        }
        var actor = args[0].AsReference();
        switch (operation)
        {
            case "intent-configs": return StateValue.References(Field(actor, "intent/allCards").AsReferences().Select(id => Ref(id, "config")));
            case "heap-add": NativeIntentHeap.Push(state, actor, Field(actor, "intent/allCards").AsReferences().Single(id => Ref(id, "config") == args[1].AsReference())); return null;
            case "append":
                Write(battle, "roster/enemies", StateValue.References(Field(battle, "roster/enemies").AsReferences().Concat(new[] { actor }))); Write(battle, "enemy/indexCount", StateValue.Int32(Int(battle, "enemy/indexCount") + 1)); Write(battle, "enemy/count", StateValue.Int32(Int(battle, "enemy/count") + 1));
                if (Field(battle, "fight/fightType").AsInt64() != 0 && Field(battle, "fight/fightType").AsInt64() != 1) Write(battle, "actionOrder", StateValue.References(Field(battle, "actionOrder").AsReferences().Concat(new[] { actor })));
                return Field(actor, "config");
            default: throw new NotSupportedException(operation);
        }
    }
}
