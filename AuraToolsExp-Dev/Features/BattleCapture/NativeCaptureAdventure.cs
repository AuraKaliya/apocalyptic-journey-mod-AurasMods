using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AuraToolsExp.BattleCore;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private readonly List<(object Dice, string Alias)> adventureDice = new();

    private void CaptureAdventure(object role, object runtime, object? save, long playerId)
    {
        CapturePropertySubscriptions(role);
        PutScalar(adventure,"role/Id",ReadField(role,"Id"));
        var manager=ReadField(typeof(PlayerManager),"Instance");if(manager!=null){PutScalar(adventure,"rest/foodCreated",ReadField(manager,"shareFoodCreated"));DataList(manager,"ShareFood",EntityKind.StateBlock,adventure,"rest/foods",playerId);}
        var relics=ReadField(role,"relicList");var unarmed=ReadField(role,"WithoutArmedRelicList");bool Exact(object? collection){var callback=collection==null?null:ReadField(collection,"CollectionChanged")as Delegate;return callback!=null&&callback.GetInvocationList().Length==1&&callback.Method.Module.Assembly==typeof(RoleTable).Assembly;}battle["role/relicListenersExact"]=StateValue.Boolean(Exact(relics)&&Exact(unarmed));battle["role/blessingAddListenerExact"]=StateValue.Boolean(Exact(ReadField(role,"blessingConfigs")));
        adventure["relics/version"]=StateValue.Int32(CollectionVersion(ReadField(role,"relicList")!));adventure["unarmedRelics/version"]=StateValue.Int32(CollectionVersion(ReadField(role,"WithoutArmedRelicList")!));
        adventure["blessings/version"]=StateValue.Int32(CollectionVersion(ReadField(role,"blessingConfigs")!));
        var achievements = ReadField(runtime, "AchievementTable");
        var itemCatalogue = achievements == null ? null : ReadField(achievements, "ItemDic") as IDictionary;
        battle["role/blessingItemsCaptured"] = StateValue.Boolean(itemCatalogue != null && itemCatalogue.Contains("Bless"));
        if (itemCatalogue != null && itemCatalogue.Contains("Bless"))
            foreach (var item in Items(itemCatalogue["Bless"], "account/items/Bless"))
                if (item is string id) adventure["account/items/Bless/" + id] = StateValue.Boolean(true);
                else throw new NotSupportedException("Native blessing item catalogue contains a non-string identity.");
        PutScalar(adventure,"account/Truth",ReadField(runtime,"Truth"));PutScalar(adventure,"account/storageMoney",ReadField(runtime,"Money"));DataList(runtime,"CardData",EntityKind.Card,adventure,"account/storage/cards",playerId);DataList(runtime,"RelicData",EntityKind.Relic,adventure,"account/storage/relics",playerId);foreach(var kind in new[]{("Card",EntityKind.Card,"cards"),("Relic",EntityKind.Relic,"relics")}){DataList(typeof(Witch.UI.Window.SafeBoxUI),"In"+kind.Item1+"List",kind.Item2,adventure,"storage/in/"+kind.Item3,playerId);DataList(typeof(Witch.UI.Window.SafeBoxUI),"Out"+kind.Item1+"List",kind.Item2,adventure,"storage/out/"+kind.Item3,playerId);}
        PutScalar(adventure, "native/language", ReadField(typeof(Globals), "Language"));
        CopyScalars(role, adventure, "role/", "Reward", "sumFeat", "SafeBoxRelicCount", "SafeBoxCardCount", "SafeBoxGetMoneyCount", "SafeBoxSaveMoneyCount", "GetRelic", "GetCardInBack");
        foreach (var name in new[] { "GetCardReward", "GetCard", "relicGets", "relicOwnSc" }) CopyMap(ReadField(role, name), adventure, "role/" + name + "/");
        ScalarSequence(role, "ExtraordinaryBlessings", adventure, "role/extraordinaryBlessings", false);
        ScalarSequence(role, "ChooseVars", adventure, "role/chooseVars", false);
        ScalarSequence(runtime, "UseCardPack", adventure, "account/enabledPacks", true);
        ScalarSequence(runtime, "UnLockDataConfigs", adventure, "account/unlocks", true);
        var settings = ReadField(runtime, "settingTable");
        if (settings != null) CopyMap(ReadField(settings, "dic"), adventure, "account/settings/");
        var money = ReadField(role, "money");
        if (money != null && Document.NativeAssemblies.TryGetValue("Loxodon.Framework.Obfuscation", out var assembly) &&
            assembly == "4693a2273b8a54075e4126a9287b30ff989520150d5cb5c776c9611da68770b1" &&
            ReadField(money, "seed") is int seed && ReadField(money, "data") is int data && ReadField(money, "check") is int check)
        {
            var value = data ^ seed;
            if (((seed >> 8) ^ value) != check) throw new InvalidOperationException("Native money integrity check failed.");
            adventure["role/money"] = StateValue.Int32(value);
        }
        else Gap("unsupported-money-layout", "role/money", "The obfuscation type or fingerprint is not recognized.");
        if (ReadField(role, "enchasedDict") is IDictionary enchantments)
        {
            var orderedEnchantments = new List<long>();
            foreach (DictionaryEntry pair in enchantments)
            {
                orderedEnchantments.Add(pair.Value == null ? 0 : Data(pair.Value, EntityKind.StateBlock, playerId));
                if (pair.Key is string key && pair.Value != null)
                    adventure["role/enchantment/" + key] = StateValue.Reference(Data(pair.Value, EntityKind.StateBlock, playerId));
            }
            adventure["role/enchantmentOrder"] = StateValue.References(orderedEnchantments);
        }
        if (save != null)
        {
            ScalarSequence(save, "EventRecord", adventure, "save/eventRecord", false);
            DataList(save, "ShareCards", EntityKind.Card, adventure, "save/sharedCards", playerId);
            DataList(save, "ShareRelics", EntityKind.Relic, adventure, "save/sharedRelics", playerId);
            var tree = ReadField(save, "mapTree");
            if (tree != null)
            {
                adventure["map/root"] = StateValue.Reference(MapNode(ReadField(tree, "root")));
                adventure["map/current"] = StateValue.Reference(MapNode(ReadField(tree, "currentNode")));
                adventure["map/selected"] = StateValue.References(NullableItems(ReadField(tree, "SelectNode"), "map/SelectNode").Select(node => MapNode(node)));
                adventure["map/default"] = StateValue.References(NullableItems(ReadField(tree, "DefaultNode"), "map/DefaultNode").Select(node => MapNode(node)));
                ScalarSequence(tree, "hasUsed", adventure, "map/used", false);
                var dice = ReadField(tree, "treedice"); if (dice != null) adventureDice.Add((dice, "map/tree"));
            }
            else Gap("missing-map-tree", "save/mapTree", "No generated map tree exists at this capture boundary.");
            adventure["map/last"] = StateValue.Reference(MapNode(ReadField(save, "LastNode")));
        }
        var map = ReadField(typeof(MapManager), "Instance");
        if (map != null)
        {
            CopyScalars(map, adventure, "map/", "CurrentMode", "SumOfEnemyPositive", "ExHp", "eventWait", "eventDone");
            ScalarSequence(map, "mapList", adventure, "map/list", false);
            ScalarSequence(map, "mapData", adventure, "map/data", false);
            var mode = ReadField(map, "ModeMapManager");
            if (mode is Witch.NormalMapManager)
                CopyScalars(mode, adventure, "map/normal/", "_level", "hasBless", "lazyLoad");
            else Gap("unsupported-map-mode", "map/mode", mode?.GetType().FullName ?? "null");
        }
        Gap("acquisition-admission-required", "adventure/acquisition", "Enabled packs and unlocks are captured; visibility, rewards and script-generated acquisition still require their own rule closure.");
        Gap("campaign-admission-required", "adventure/map", "Existing native graph is captured without making future choices; node generation, difficulty effects and terminal transitions still require exact programs.");
    }

    private static int CollectionVersion(object collection)
    {
        if(NativeFieldReader.TryRead(collection,"_version",out var version)&&version is int direct)return direct;
        foreach(var name in new[]{"items","_items"})if(NativeFieldReader.TryRead(collection,name,out var items)&&items!=null&&NativeFieldReader.TryRead(items,"_version",out version)&&version is int nested)return nested;
        throw new NotSupportedException("Native collection version is not available.");
    }

    private long MapNode(object? node) => MapNode(node, 0);

    private long MapNode(object? node, int depth)
    {
        if (node == null) return 0;
        if (depth > 128) throw new InvalidOperationException("Native map graph exceeds the diagnostic depth limit.");
        var id = identities.Get(node);
        if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue>();
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:MapNode", 1, StateLifetime.Adventure, fields);
        CopyScalars(node, fields, "", "depth", "type");
        var data = ReadField(node, "data");
        if (data == null) fields["data/isNull"] = StateValue.Boolean(true); else CopyMap(data, fields, "data/");
        var children = ReadField(node, "childrens");
        fields["children/isNull"] = StateValue.Boolean(children == null);
        if (children != null) fields["children"] = StateValue.References(NullableItems(children, "map/children").Select(child => MapNode(child, depth + 1)));
        var dice = ReadField(node, "NodeDice");
        if (dice != null){adventureDice.Add((dice, "map/node/" + id.ToString(CultureInfo.InvariantCulture)));fields["diceAlias"]=StateValue.Text("map/node/"+id.ToString(CultureInfo.InvariantCulture));}
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:MapNode", 1, StateLifetime.Adventure, fields);
        return id;
    }

    private IEnumerable<object?> NullableItems(object? source, string path)
    {
        if (source is not IEnumerable sequence || !NativeFieldReader.IsFrameworkCollection(source))
        { Gap("unsupported-nullable-collection", path, "No safe native collection was available."); return Array.Empty<object?>(); }
        var items = new List<object?>();
        foreach (var item in sequence)
        {
            if (items.Count >= BattleSnapshot.MaximumEntities) throw new InvalidOperationException("Native collection limit exceeded: " + path);
            items.Add(item);
        }
        return items;
    }

    private void ScalarSequence(object owner, string field, Dictionary<string, StateValue> destination, string key, bool unordered)
    {
        var source = ReadField(owner, field);
        if (source == null) { destination[key + "/isNull"] = StateValue.Boolean(true); return; }
        var items = NullableItems(source, key).ToArray();
        if (unordered)
        {
            if (items.Any(x => x is not string)) throw new InvalidOperationException("Unordered scalar sequence must contain strings: " + key);
            items = items.Cast<string>().OrderBy(x => x, StringComparer.Ordinal).Cast<object?>().ToArray();
        }
        var chunks = new List<long>();
        for (var start = 0; start < items.Length; start += 256)
        {
            var id = identities.GetPart(owner, field + "/chunk/" + start.ToString(CultureInfo.InvariantCulture));
            var fields = new Dictionary<string, StateValue> { ["offset"] = StateValue.Int32(start) };
            for (var index = start; index < Math.Min(items.Length, start + 256); index++)
                PutScalar(fields, "item/" + (index - start).ToString(CultureInfo.InvariantCulture), items[index]);
            entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:ScalarSequence", 1, StateLifetime.Adventure, fields);
            chunks.Add(id);
        }
        destination[key + "/count"] = StateValue.Int32(items.Length);
        destination[key + "/chunks"] = StateValue.References(chunks);
    }
}
