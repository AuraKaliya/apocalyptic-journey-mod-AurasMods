using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using Newtonsoft.Json;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private void CaptureCardTagCache(object manager, long owner)
    {
        foreach (var entity in entities.Values.Where(x => x.Kind == EntityKind.Card).ToArray())
            entities[entity.Id] = entity.WithField("tagsCached", StateValue.Boolean(false));
        if (ReadField(manager, "CardTags") is not IDictionary cache) { Gap("missing-card-tag-cache", "cards/tags", "Native tag cache is unavailable."); return; }
        foreach (DictionaryEntry entry in cache)
        {
            if (entry.Key is not DataConfig card) continue;
            var id = Data(card, EntityKind.Card, owner);
            var fields = entities[id].Fields.ToDictionary(x => x.Key, x => x.Value);
            fields["tagsCached"] = StateValue.Boolean(true);
            foreach (var tag in Items(entry.Value, "card/cachedTags"))
                if (tag is string text) fields["cachedTag/" + text] = StateValue.Boolean(true);
            entities[id] = new StateEntity(id, EntityKind.Card, entities[id].Definition, entities[id].OwnerId, StateLifetime.Instance, fields);
        }
    }

    private long Data(object config, EntityKind requestedKind, long owner, bool stateOnly = false)
    {
        var id = identities.Get(config);
        if (ReadField(config, "_Vars") is IDictionary<string, string> variableMap)
        {
            configVariableOwners[variableMap] = id;
            var mapId = identities.Get(variableMap);
            if (entities.TryGetValue(mapId, out var capturedMap) && capturedMap.Definition == AuraToolsExp.BattleCore.Rules.NativeStringMaps.Definition)
                entities[mapId] = new StateEntity(mapId, EntityKind.StateBlock, capturedMap.Definition, id, StateLifetime.Instance,
                    capturedMap.Fields.Where(p => !p.Key.StartsWith("value/", StringComparison.Ordinal)).ToDictionary(p => p.Key, p => p.Key == "valueOwner" ? StateValue.Reference(id) : p.Key == "prefix" ? StateValue.Text("vars/") : p.Value));
        }
        if (entities.ContainsKey(id)) return id;
        if (config is not DataConfig)
            Gap("foreign-data-config", "entity/" + id, "Custom IDataConfig requires its own raw state adapter.");
        var fields = new Dictionary<string, StateValue>(StringComparer.Ordinal);
        var rawData = ReadField(config, "_data");
        var data = rawData != null && NativeFieldReader.IsFrameworkCollection(rawData) ? rawData as IEnumerable<KeyValuePair<string, string>> : null;
        var type = ReadField(config, "Type");
        var definition = new CapturedDefinition
        {
            DataType = type is Enum ? type.ToString()! : "unknown",
            Data = data == null ? new SortedDictionary<string, string>(StringComparer.Ordinal) :
                new SortedDictionary<string, string>(data.ToDictionary(x => x.Key, x => x.Value), StringComparer.Ordinal)
        };
        if (data == null) Gap("missing-definition", "entity/" + id, "Effective native definition was not available through its raw field.");
        definition.Id = definition.Data.TryGetValue("Id", out var name) ? name : "";
        definition.Hash = BattleCaptureRuntime.HashText(definition.DataType + "\n" + JsonConvert.SerializeObject(definition.Data));
        Document.Definitions[definition.Hash] = definition;
        CopyMap(ReadField(config, "_Vars"), fields, "vars/");
        PutScalar(fields, "isCompiling", ReadField(config, "isCompiling"));
        var kind = requestedKind;
        if (!stateOnly && type is DataType native)
            kind = native switch { DataType.Card => EntityKind.Card, DataType.Relic => EntityKind.Relic,
                DataType.Bless => EntityKind.Blessing, DataType.Hard => EntityKind.Difficulty, _ => requestedKind };
        fields["dataType"] = StateValue.Text(definition.DataType);
        fields["definitionId"] = StateValue.Text(definition.Id);
        entities[id] = new StateEntity(id, kind, definition.Hash, owner, StateLifetime.Instance, fields);
        var executor = ReadField(config, "scriptExecutor");
        fields["executor"] = StateValue.Reference(executor == null ? 0 : CaptureExecutor(executor, id));
        entities[id] = new StateEntity(id, kind, definition.Hash, owner, StateLifetime.Instance, fields);
        return id;
    }

    private long CardItemState(object item, long owner, string prefix = "hand/")
    {
        var config = ReadField(item, "dataConfig") ?? throw new InvalidOperationException("Hand item lacks a native DataConfig.");
        var id = Data(config, EntityKind.Card, owner);
        var fields = entities[id].Fields.ToDictionary(x => x.Key, x => x.Value);
        CopyScalars(item, fields, prefix, "hasUse", "hasDone", "draging", "ignore", "index");
        fields[prefix + "viewIdentity"] = StateValue.Int64(identities.Get(item));
        var enchantment = ReadField(item, "enchScriptExecutor"); fields[prefix + "enchantmentExecutor"] = StateValue.Reference(enchantment == null ? 0 : CaptureExecutor(enchantment, id));
        if (item is UnityEngine.Behaviour view && view != null) fields[prefix + "enabled"] = StateValue.Boolean(view.enabled);
        fields[prefix+"view"]=StateValue.Reference(CaptureCardView(item,owner));
        entities[id] = new StateEntity(id, EntityKind.Card, entities[id].Definition, owner, StateLifetime.Instance, fields);
        return id;
    }
    private long CaptureCardView(object item,long owner)
    {
        var id=identities.Get(item);if(entities.ContainsKey(id))return id;var config=ReadField(item,"dataConfig")!;
        entities[id]=new StateEntity(id,EntityKind.StateBlock,"native:CardView",owner,StateLifetime.Instance,new Dictionary<string,StateValue>());
        var enchantment=ReadField(item,"enchScriptExecutor");var fields=new Dictionary<string,StateValue>{["config"]=StateValue.Reference(Data(config,EntityKind.Card,owner)),["destroyed"]=StateValue.Boolean(item is UnityEngine.Object dead&&dead==null),["controller"]=StateValue.Text(item.GetType().Name),["enchantment"]=StateValue.Reference(enchantment==null?0:CaptureExecutor(enchantment,owner))};
        PutScalar(fields,"isReverse",ReadField(item,"isReverse"));fields["enabled"]=StateValue.Boolean(item is UnityEngine.Behaviour behaviour&&behaviour!=null&&behaviour.enabled);entities[id]=new StateEntity(id,EntityKind.StateBlock,"native:CardView",owner,StateLifetime.Instance,fields);return id;
    }

    private long Unit(object unit, object? suppliedStatus = null)
    {
        var id = identities.Get(unit);
        if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue>(StringComparer.Ordinal);
        entities[id] = new StateEntity(id, EntityKind.Unit, "native:" + unit.GetType().FullName, 0, StateLifetime.Battle, fields);
        CopyScalars(unit, fields, "unit/", "InstanceId");
        fields["unit/isEnemy"] = StateValue.Boolean(unit is Enemy);
        fields["unit/isFightPlayer"] = StateValue.Boolean(unit is FightPlayer);
        fields["unit/isPartner"] = StateValue.Boolean(unit is Partner);
        fields["unit/isOtherPlayer"] = StateValue.Boolean(unit is OtherPlayer);
        fields["unit/isOtherObj"] = StateValue.Boolean(unit is OtherObj);
        if (unit is FightObject nativeUnit && nativeUnit.GetType().Assembly == typeof(FightPlayer).Assembly)
        { fields["unit/vocalLocation"] = StateValue.Text(nativeUnit.VocalLocation ?? ""); fields["unit/localizedName"] = StateValue.Text(nativeUnit.Name ?? ""); }
        var destroyed = unit is UnityEngine.Object nativeObject && nativeObject == null;
        fields["unit/destroyed"] = StateValue.Boolean(destroyed);
        if (!destroyed && unit is UnityEngine.Behaviour behaviour) fields["unit/enabled"] = StateValue.Boolean(behaviour.enabled);
        else if (destroyed)
        {
            fields["unit/enabled/unavailable"] = StateValue.Symbol("destroyed-native-object");
            Gap("destroyed-unit-reference", "entity/" + id, "A retained callback references an old destroyed native unit; managed identity/fields are retained without invoking Unity properties.");
        }
        if (unit is FightPlayer)
            CopyScalars(unit, fields, "player/", "id", "maxPowerCount", "curPowerCount", "isEnd");
        if (unit is OtherObj)
        {
            CopyScalars(unit, fields, "intent/", "Attack", "Defend", "ActionCount", "MaxActionCount", "ActionIntentRevision");
            var config = ReadField(unit, "dataConfig");
            if (config != null) fields["config"] = StateValue.Reference(Data(config, EntityKind.StateBlock, id));
            fields["intentCards"] = StateValue.References(Items(ReadField(unit, "ActionCards"), "unit/intents").Select(card => CaptureObjectCard(card, id)));
            var action = ReadField(unit, "FightAction");
            fields["intent/actionPresent"] = StateValue.Boolean(action != null);
            if (action != null)
            {
                // The display list is a copy, whereas CardList is consumed in place.
                // Preserve repeated physical cards and the actual binary-heap order:
                // sorting by priority loses native equal-priority tie behaviour.
                foreach (var list in new[] { "CardList", "allCards" })
                    fields["intent/" + list] = StateValue.References(Items(ReadField(action, list), "unit/action/" + list).Select(card => CaptureObjectCard(card, id)));
                var heap = ReadField(action, "ObjectCards");
                fields["intent/heap"] = StateValue.References(Items(heap == null ? null : ReadField(heap, "data"), "unit/action/heap").Select(card => CaptureObjectCard(card, id)));
            }
            Gap("intent-program-unmapped", "entity/" + id, "Physical intent cards, consumed queue and binary heap are retained; complete turn execution remains uncertified.");
        }
        // FightPlayer overrides Status with a lookup in FightManager.statuses; its base backing field is not authoritative.
        var nativeId = ReadField(unit, "InstanceId") as string;
        var currentStatus = nativeId != null && nativeStatuses?.Contains(nativeId) == true ? nativeStatuses[nativeId] : null;
        var status = suppliedStatus ?? (currentStatus != null && ReferenceEquals(ReadField(currentStatus, "fatherObject"), unit) ? currentStatus : ReadField(unit, "Status"));
        fields["status/componentEnabled"] = StateValue.Boolean(status is UnityEngine.Behaviour enabledStatus && enabledStatus != null && enabledStatus.enabled);
        if (status != null)
        {
            fields["status/nativeIdentity"] = StateValue.Int64(identities.Get(status));
            CopyScalars(status, fields, "status/", "maxHp", "curHp", "defend", "_state", "_animatedState", "firstDeadReviveMarked",
                "firstDeadReviveConsumed", "hasDead", "isResurrecting", "_NetEnqueue", "IsApplyingAuthoritativeStatus", "LastStatusDataVersion", "isCommittingResurrection",
                "hasPendingHitReaction", "pendingHitReactionFullyDefended", "hasDestroyed");
            fields["grave/active"] = StateValue.Boolean(ReadField(status, "isGraveVisualActive") is true); fields["grave/entering"] = StateValue.Boolean(ReadField(status, "isPlayingGraveEnter") is true); fields["grave/reviving"] = StateValue.Boolean(ReadField(status, "isPlayingGraveRevive") is true);
            var bodyRenderer = ReadField(status, "bodyRenderer") as UnityEngine.Renderer; fields["grave/bodyAvailable"] = StateValue.Boolean(bodyRenderer != null);
            fields["grave/bodyEnabled"] = StateValue.Boolean(bodyRenderer != null && bodyRenderer.enabled);
            var graveAnimator = ReadField(status, "graveAnimator") as UnityEngine.Animator;
            if (graveAnimator != null)
            {
                var animation = graveAnimator.GetCurrentAnimatorStateInfo(0); fields["grave/normalizedTime"] = StateValue.Float32(animation.normalizedTime); fields["grave/length"] = StateValue.Float32(animation.length);
                fields["grave/speed"] = StateValue.Float32(graveAnimator.speed); fields["grave/transition"] = StateValue.Boolean(graveAnimator.IsInTransition(0));
                fields["grave/stateHash"] = StateValue.Int32(animation.shortNameHash); fields["grave/updateMode"] = StateValue.Int32((int)graveAnimator.updateMode);
            }
            if (unit is FightPlayer) PutScalar(fields, "narration/boredLastAction", ReadField(unit, "_boredLastActionTime"));
            var statusBar = ReadField(status, "statusBarObj");
            if (statusBar is UnityEngine.GameObject statusView && statusView != null)
            {
                var position = statusView.transform.localPosition;
                fields["presentation/statusBar/x"] = StateValue.Float32(position.x); fields["presentation/statusBar/y"] = StateValue.Float32(position.y);
                fields["presentation/statusBar/active"] = StateValue.Boolean(statusView.activeSelf);
            }
            var actionContent = ReadField(status, "actionContent") as UnityEngine.GameObject;
            fields["presentation/actionContent/present"] = StateValue.Boolean(actionContent != null);
            if (actionContent != null) fields["presentation/actionContent/active"] = StateValue.Boolean(actionContent.activeSelf);
            fields["status/hasStatusBar"] = StateValue.Boolean(statusBar != null && !(statusBar is UnityEngine.Object nativeBar && nativeBar == null));
            fields["status/destroyed"] = StateValue.Boolean(status is UnityEngine.Object nativeStatus && nativeStatus == null);
            fields["status/isNull"] = StateValue.Boolean(status is not UnityEngine.MonoBehaviour statusComponent || statusComponent == null || statusComponent.gameObject == null);
            CaptureAttachedEffectPresentation(status, fields);
            if (status is UnityEngine.Component colliderOwner && colliderOwner != null)
            {
                var collider = colliderOwner.GetComponent<UnityEngine.BoxCollider>();
                fields["status/colliderPresent"] = StateValue.Boolean(collider != null);
                if (collider != null) fields["status/colliderEnabled"] = StateValue.Boolean(collider.enabled);
            }
            else fields["status/colliderPresent"] = StateValue.Boolean(false);
            var localManager = ReadField(typeof(PlayerManager), "Instance");
            var mirror = ReadField(status, "MiDataConfig");
            // A mirror's default DataType.Card does not make it a playable card instance.
            fields["status/mirrorConfig"] = StateValue.Reference(mirror == null ? 0 : Data(mirror, EntityKind.StateBlock, id, stateOnly: true));
            var localInfo = localManager == null ? null : ReadField(localManager, "playerInfo");
            var localId = localInfo == null ? null : ReadField(localInfo, "Id") as string;
            var temporary = ReadField(typeof(Singleton<TempDataManager>), "Instance");
            var ownerMap = temporary == null ? null : ReadField(temporary, "RoleStatusMap") as IDictionary;
            battle["transport/playerManagerPresent"] = StateValue.Boolean(localManager != null);
            var roleId = ReadField(RoleTable.Instance, "Id") as string;
            fields["status/roleControlled"] = StateValue.Boolean(roleId != null && ownerMap != null && ownerMap.Contains(roleId) &&
                NullableItems(ownerMap[roleId], "status/role-control").Any(value => value is string controlledId && controlledId == nativeId));
            var server = ReadField(typeof(GameServer), "Instance"); var lobby = server == null ? null : ReadField(server, "LobbyInfo");
            if (lobby != null && ownerMap != null)
            {
                var players = NullableItems(ReadField(lobby, "AddedPlayers"), "transport/lobby").ToArray();
                var routingComplete = players.All(info => ReadField(info!, "Id") is string recipientId && (recipientId == nativeId || ownerMap.Contains(recipientId)));
                var recipients = players.Where(info => {
                    var recipientId = info == null ? null : ReadField(info, "Id") as string;
                    return recipientId == nativeId || recipientId != null && ownerMap.Contains(recipientId) && NullableItems(ownerMap[recipientId], "transport/owners").Any(v => v is string value && value == nativeId);
                }).ToArray();
                if (routingComplete) fields["transport/receiverCount"] = StateValue.Int32(recipients.Length);
                else Gap("incomplete-transport-owner-map", "entity/" + id, "Native routing may fault after earlier recipients; a partial delivery program is required.");
                for (var receiver = 0; receiver < recipients.Length; receiver++)
                    fields["transport/receiver/" + receiver + "/local"] = StateValue.Boolean(ReadField(recipients[receiver]!, "Id") as string == localId);
            }
            PutScalar(battle, "transport/sender", localId);
            fields["status/localControlled"] = StateValue.Boolean(!string.IsNullOrEmpty(localId) && ownerMap != null && ownerMap.Contains(localId) &&
                NullableItems(ownerMap[localId], "status/local-control").Any(value => value is string controlledId && controlledId == nativeId));
            CopyMap(ReadField(status, "dynamicVariables"), fields, "status/dynamic/");
            fields["status/dynamicMap"] = StateValue.Reference(ReadField(status, "dynamicVariables") is Dictionary<string, float> floats ? CaptureFloatMap(floats, id) : 0);
            CopyMap(ReadField(status, "DamageFilter"), fields, "status/damageFilter/");
            if (ReadField(status, "dynamicVariablesLog") is IDictionary log)
                foreach (DictionaryEntry entry in log)
                {
                    if (entry.Key is not string source || entry.Value is not IDictionary values) { Gap("unsupported-contribution-log", "entity/" + id, "Expected source-to-float-map log."); continue; }
                    var contributionId = identities.Get(values);
                    var contribution = new Dictionary<string, StateValue> { ["count"] = StateValue.Int32(values.Count) };
                    var position = 0;
                    foreach (DictionaryEntry item in values)
                    {
                        if (item.Key is not string key || item.Value is not float amount) throw new InvalidOperationException("Unexpected native contribution entry.");
                        contribution["key/" + position++] = StateValue.Text(key); contribution["value/" + key] = StateValue.Float32(amount);
                    }
                    entities[contributionId] = new StateEntity(contributionId, EntityKind.StateBlock, "native:DynamicContribution", id, StateLifetime.Battle, contribution);
                    fields["status/contributions/" + source] = StateValue.Reference(contributionId);
                }
            fields["effects"] = StateValue.References(Items(ReadField(status, "effectList"), "status/effects").Select(x => Data(x, EntityKind.StateBlock, id)));
            var buffBar = ReadField(status, "buffBarUI");
            var buffIds = new List<long>();
            if (buffBar != null && ReadField(buffBar, "BuffDic") is IDictionary buffs)
            {
                var layout = NativeDictionarySlots.Read(buffs); var dictionaryId = identities.GetPart(buffs, "buff-slot-state");
                entities[dictionaryId] = new StateEntity(dictionaryId, EntityKind.StateBlock, AuraToolsExp.BattleCore.Rules.NativeBuffDictionary.Definition, id, StateLifetime.Battle,
                    AuraToolsExp.BattleCore.Rules.NativeBuffDictionary.Fields(layout.Keys.Select(k => k as string), layout.FreeSlotsTopFirst));
                fields["buffBar/dictionary"] = StateValue.Reference(dictionaryId);
                fields["buffBar/available"] = StateValue.Boolean(buffBar is UnityEngine.Object bar && bar != null);
                fields["buffBar/updatesEnabled"] = StateValue.Boolean(buffBar is UnityEngine.Behaviour barBehaviour && barBehaviour != null && barBehaviour.isActiveAndEnabled);
                var barDisplay = BuffDisplayState(unit, nativeId);
                if (barDisplay.HasValue) fields["buffBar/isDisplay"] = StateValue.Boolean(barDisplay.Value);
                CopyScalars(buffBar, fields, "buffBar/", "isDirty", "statusDisplayDirty");
                foreach (DictionaryEntry entry in buffs)
                {
                    if (entry.Value == null) continue;
                    buffIds.Add(CaptureBuff(entry.Value, unit, nativeId, id));
                }
            }
            else Gap("buff-inventory-unavailable", "entity/" + id, "No raw BuffDic was available; this does not prove zero buffs.");
            fields["buffs"] = StateValue.References(buffIds);
            var content = buffBar == null ? null : ReadField(buffBar, "content") as UnityEngine.Transform;
            fields["buffBar/contentPresent"] = StateValue.Boolean(content != null);
            var children = new List<long>();
            if (content != null) foreach (UnityEngine.Transform child in content)
            {
                var item = child.GetComponent<BuffItem>();
                children.Add(item == null ? 0 : CaptureBuff(item, unit, nativeId, id));
            }
            fields["buffBar/children"] = StateValue.References(children);
        }
        else Gap("missing-status", "entity/" + id, "Unit status was unavailable.");
        entities[id] = new StateEntity(id, EntityKind.Unit, "native:" + unit.GetType().FullName, 0, StateLifetime.Battle, fields);
        return id;
    }

    private long CaptureObjectCard(object card, long owner)
    {
        var id = identities.Get(card); if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue>();
        entities[id] = new StateEntity(id, EntityKind.Intent, "native:ObjectCard", owner, StateLifetime.Battle, fields);
        CopyScalars(card, fields, "", "nowCD", "isIgnored");
        var config = ReadField(card, "dataConfig");
        if (config != null) fields["config"] = StateValue.Reference(Data(config, EntityKind.StateBlock, owner));
        entities[id] = new StateEntity(id, EntityKind.Intent, "native:ObjectCard", owner, StateLifetime.Battle, fields);
        return id;
    }

    private long CaptureBuff(object buff, object unit, string? nativeId, long id)
    {
        var known = identities.Get(buff); if (entities.ContainsKey(known)) return known;

        var config = ReadField(buff, "buffConfig");
        if (config == null) throw new InvalidOperationException("Missing live BUFF configuration.");
        var buffId = identities.Get(buff);
        var buffFields = new Dictionary<string, StateValue>();
        entities[buffId] = new StateEntity(buffId, EntityKind.Buff, "native:BuffItem", id, StateLifetime.Instance, buffFields);
        CopyScalars(config, buffFields, "", "level", "CanZero", "UpperBound", "ReducePerTurn", "ReducePerUse", "ReducePerAttacked", "BuffId", "Type");
        CopyScalars(buff, buffFields, "", "HasClear");
        buffFields["destroyed"] = StateValue.Boolean(buff is UnityEngine.Object nativeBuff && nativeBuff == null);
        CopyScalars(buff, buffFields, "ui/", "isDirty");
        var display = BuffDisplayState(unit, nativeId);
        if (display.HasValue) buffFields["isDisplay"] = StateValue.Boolean(display.Value);
        var buffData = ReadField(config, "dataConfig");
        if (buffData != null) buffFields["config"] = StateValue.Reference(Data(buffData, EntityKind.StateBlock, id));
        var effectIds = new List<long>();
        var effectIndex = 0;
        foreach (var effect in Items(ReadField(buff, "effectList"), "buff/effects"))
        {
            var effectId = identities.GetPart(buff, "effect/" + effectIndex++);
            var effectFields = new Dictionary<string, StateValue>();
            var effectData = ReadField(effect, "Item1");
            if (effectData != null) effectFields["config"] = StateValue.Reference(Data(effectData, EntityKind.StateBlock, id));
            if (ReadField(effect, "Item2") is Delegate effectCallback) effectFields["callback"] = StateValue.Reference(CaptureDelegate(effectCallback, id, 0));
            entities[effectId] = new StateEntity(effectId, EntityKind.PendingEffect, "native:BuffEffect", id, StateLifetime.Instance, effectFields);
            effectIds.Add(effectId);
        }
        buffFields["effects"] = StateValue.References(effectIds);
        buffFields["effects/version"]=StateValue.Int32(CollectionVersion(ReadField(buff,"effectList")!));
        entities[buffId] = new StateEntity(buffId, EntityKind.Buff, "native:BuffItem", id, StateLifetime.Instance, buffFields);

        CaptureBuffPresentation(buff, buffFields);
        entities[buffId] = new StateEntity(buffId, EntityKind.Buff, "native:BuffItem", id, StateLifetime.Instance, buffFields);
        Gap("buff-program-unmapped", "entity/" + buffId, "BUFF state is captured; complete family certification is still required.");
        return buffId;
    }

    // BuffBarUI.isDisplay is computed; invoking its Modifiable getter would not
    // be a read-only raw capture. Reproduce the reviewed getter from backing fields.
    private bool? BuffDisplayState(object unit, string? nativeId)
    {
        var manager = ReadField(typeof(PlayerManager), "Instance");
        if (manager == null || manager is UnityEngine.Object obj && obj == null) return true;
        var info = ReadField(manager, "playerInfo"); var playerId = info == null ? null : ReadField(info, "Id") as string;
        if (unit is OtherPlayer && playerId != nativeId) return true;
        var identity = ReadField(manager, "netIdentity");
        if (identity == null || ReadField(identity, "isServer") is not bool server)
        { Gap("buff-authority-unavailable", "buffs", "Network identity has no reviewed raw server flag."); return null; }
        if (unit is Enemy && !server) return true;
        if (unit is Partner)
        {
            var temp = ReadField(typeof(Singleton<TempDataManager>), "Instance");
            var owners = temp == null ? null : ReadField(temp, "RoleStatusMap") as IDictionary;
            if (owners == null || playerId == null) { Gap("buff-authority-unavailable", "partner-buffs", "Companion owner map is unavailable."); return null; }
            return !Items(owners.Contains(playerId) ? owners[playerId] : null, "buffs/roleStatusMap").OfType<string>().Contains(nativeId);
        }
        return false;
    }
}
