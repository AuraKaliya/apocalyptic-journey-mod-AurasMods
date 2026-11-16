using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using AuraToolsExp.BattleCore;
using Newtonsoft.Json;
using UnityEngine;
using Witch.UI.Window;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    internal Dictionary<string, object> SelectionGraphRoots { get; } = new(StringComparer.Ordinal);
    private void CaptureRandom(object fight, FightUI ui)
    {
        string? poolHash = null;
        if (ReadField(typeof(TempDataManager), "seeds") is float[] pool)
        {
            if (pool.Length > 4_000_000) throw new InvalidOperationException("Native random pool exceeds diagnostic safety limit.");
            var bytes = new byte[checked(pool.Length * sizeof(float))];
            Buffer.BlockCopy(pool, 0, bytes, 0, bytes.Length);
            if (!BitConverter.IsLittleEndian) for (var i = 0; i < bytes.Length; i += 4) Array.Reverse(bytes, i, 4);
            poolHash = BattleCaptureRuntime.Hash(bytes);
            Document.Blobs[poolHash] = Convert.ToBase64String(bytes);
            battle["randomPoolFormat"] = StateValue.Symbol("float32-le");
            battle["randomPoolLength"] = StateValue.Int32(pool.Length);
        }
        else Gap("random-pool-unavailable", "TempDataManager.seeds", "Exact pooled random outcomes cannot be recovered.");
        CaptureDice(ReadField(fight, "CheckDice"), "fight/check", poolHash);
        CaptureDice(ReadField(fight, "DefaultDice"), "fight/default", poolHash);
        battle["dice/check"] = StateValue.Reference(CaptureDiceObject(ReadField(fight, "CheckDice")!)); battle["dice/default"] = StateValue.Reference(CaptureDiceObject(ReadField(fight, "DefaultDice")!));
        foreach (var item in adventureDice) CaptureDice(item.Dice, item.Alias, poolHash);
        var map = ReadField(typeof(MapManager), "Instance");
        if (map != null)
        {
            var mode = ReadField(map, "ModeMapManager");
            if (mode != null) CaptureDice(ReadField(mode, "NowDice"), "map", poolHash);
        }
        // Unity exposes state by value. Reading it does not advance the generator.
        CaptureIntegerRandom(UnityEngine.Random.state, "unity", "unity-state-raw");
        var random = ReadField(ui, "random");
        if (random != null) CaptureIntegerRandom(random, "fight/ui", "system-random-raw");
        Gap("random-call-graph-unmapped", "random", "Raw states and physical cursor aliases are retained; all script RNG consumers and presentation/gameplay ownership are not yet certified.");
    }

    private void CaptureDice(object? wrapper, string alias, string? poolHash)
    {
        if (wrapper == null || poolHash == null) { Gap("dice-unavailable", alias, "Stream or pool is absent."); return; }
        var dice = wrapper is Dice ? wrapper : ReadField(wrapper, "dice");
        var cursor = dice == null ? null : ReadField(dice, "_cursor");
        if (cursor == null || ReadField(cursor, "val") is not int value) { Gap("dice-cursor-unavailable", alias, "No native cursor value."); return; }
        var id = checked((int)identities.Get(cursor));
        if (streams.All(x => x.Id != id))
            streams.Add(new RandomStreamState(id, "native:pooled-f32-v25641160",
                Encoding.UTF8.GetBytes(JsonConvert.SerializeObject(new { cursor = value, pool = poolHash }))));
        aliases.Add(alias, id);
        PutScalar(battle, "randomAlias/" + alias + "/type", ReadField(dice!, "Type"));
        var range = ReadField(dice!, "Range");
        if (range != null)
        {
            PutScalar(battle, "randomAlias/" + alias + "/min", ReadField(range, "Item1"));
            PutScalar(battle, "randomAlias/" + alias + "/max", ReadField(range, "Item2"));
        }
    }

    private void CaptureIntegerRandom(object random, string alias, string algorithm)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        var fields = random.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public).OrderBy(x => x.Name, StringComparer.Ordinal).ToArray();
        var complete = fields.Length > 0;
        foreach (var field in fields)
        {
            writer.Write(field.Name);
            switch (field.GetValue(random))
            {
                case int value: writer.Write((byte)1); writer.Write(value); break;
                case uint value: writer.Write((byte)2); writer.Write(value); break;
                case int[] values:
                    if (values.Length > 4096) throw new InvalidOperationException("Random state array exceeds limit.");
                    writer.Write((byte)3); writer.Write(values.Length); foreach (var item in values) writer.Write(item); break;
                default: complete = false; break;
            }
        }
        if (!complete) { Gap("unsupported-random-layout", alias, random.GetType().FullName ?? "unknown"); return; }
        // Unity.state is a value, so its stream has a fixed identity within each capture.
        var id = alias == "unity" ? 1 : checked((int)identities.Get(random));
        streams.Add(new RandomStreamState(id, algorithm, stream.ToArray())); aliases.Add(alias, id);
    }

    private void CaptureListeners(FightUI? ui, long playerId)
    {
        var center = ReadField(typeof(Singleton<EventCenter>), "Instance");
        var events = center == null ? null : ReadField(center, "objEventDict") as IDictionary;
        if (events == null) { Gap("listener-inventory-unavailable", "events", "No raw event registry was available."); return; }
        var deck = UnityEngine.Object.FindObjectsByType<DeckUI>(FindObjectsSortMode.None).SingleOrDefault(x => x.gameObject.activeInHierarchy);
        var knownChoice = false;
        foreach (DictionaryEntry group in events)
        {
            if (group.Key is not string eventName || group.Value is not IDictionary owners) continue;
            var groupId = identities.Get(owners);
            var groupFields = new Dictionary<string, StateValue> { ["event"] = StateValue.Text(eventName) };
            try
            {
                var layout = NativeDictionarySlots.Read(owners);
                groupFields["slotCount"] = StateValue.Int32(layout.Keys.Count);
                groupFields["freeCount"] = StateValue.Int32(layout.FreeSlotsTopFirst.Count);
                var pages = new List<long>();
                for (var start = 0; start < layout.Keys.Count; start += 128)
                {
                    var fields = new Dictionary<string, StateValue> { ["start"] = StateValue.Int32(start), ["count"] = StateValue.Int32(Math.Min(128, layout.Keys.Count - start)) };
                    for (var i = start; i < Math.Min(start + 128, layout.Keys.Count); i++)
                    {
                        var key = layout.Keys[i];
                        fields["slot/" + i + "/owner"] = StateValue.Int64(key == null ? 0 : identities.Get(key));
                        if (key == null) continue;
                        CopyScalars(owners[key], fields, "slot/" + i + "/", "IsExecuting");
                        if (key is ScriptExecutor executor) fields["slot/" + i + "/executor"] = StateValue.Reference(CaptureExecutor(executor, 2));
                    }
                    var page = identities.GetPart(owners, "slots/" + start); pages.Add(page);
                    entities[page] = new StateEntity(page, EntityKind.StateBlock, "native:EventRegistrySlots", groupId, StateLifetime.Battle, fields);
                }
                groupFields["slotPages"] = StateValue.References(pages); pages.Clear();
                for (var start = 0; start < layout.FreeSlotsTopFirst.Count; start += 512)
                {
                    var fields = new Dictionary<string, StateValue> { ["start"] = StateValue.Int32(start), ["count"] = StateValue.Int32(Math.Min(512, layout.FreeSlotsTopFirst.Count - start)) };
                    for (var i = start; i < Math.Min(start + 512, layout.FreeSlotsTopFirst.Count); i++) fields["free/" + i] = StateValue.Int32(layout.FreeSlotsTopFirst[i]);
                    var page = identities.GetPart(owners, "free/" + start); pages.Add(page);
                    entities[page] = new StateEntity(page, EntityKind.StateBlock, "native:EventRegistryFreeSlots", groupId, StateLifetime.Battle, fields);
                }
                groupFields["freePages"] = StateValue.References(pages);
            }
            catch (NotSupportedException error) { Gap("event-dictionary-layout-unmapped", eventName, error.Message); }
            entities[groupId] = new StateEntity(groupId, EntityKind.StateBlock, "native:EventRegistryGroup", 2, StateLifetime.Battle, groupFields);
            battle["eventRegistry/" + eventName] = StateValue.Reference(groupId);
            var order = new List<long>();
            foreach (DictionaryEntry ownerEntry in owners)
            {
                if (ownerEntry.Value == null) continue;
                var info = ownerEntry.Value;
                var list = ReadField(info, "actions");
                if (list == null) continue;
                foreach (var body in Items(ReadField(list, "actions"), "listener/bodies"))
                {
                    var id = identities.Get(body);
                    var fields = new Dictionary<string, StateValue> { ["event"] = StateValue.Text(eventName),
                        ["ownerIdentity"] = StateValue.Int64(identities.Get(ownerEntry.Key)),
                        ["ownerType"] = StateValue.Text(ownerEntry.Key.GetType().FullName ?? "unknown") };
                    CopyScalars(info, fields, "", "IsExecuting");
                    if (ownerEntry.Key is ScriptExecutor executor) fields["ownerState"] = StateValue.Reference(CaptureExecutor(executor, 2));
                    CopyScalars(body, fields, "", "Dispose", "isDisposed");
                    var callback = ReadField(body, "Action") as Delegate;
                    if (callback != null) fields["callback"] = StateValue.Reference(CaptureDelegate(callback, 2, 0));
                    var method = callback?.Method;
                    fields["method"] = StateValue.Text(method == null ? "" : method.DeclaringType?.FullName + "." + method.Name);
                    fields["assembly"] = StateValue.Text(method?.DeclaringType?.Assembly.GetName().Name ?? "");
                    entities[id] = new StateEntity(id, EntityKind.Listener, "native:event-listener", 2, StateLifetime.Instance, fields);
                    order.Add(id);
                    if (eventName == "SelectCardEnd" && deck != null && callback != null && !knownChoice)
                        knownChoice = TryCaptureSelection(callback, deck, playerId, id);
                    // Delegate metadata does not capture behavior or closure locals.
                    Gap("listener-program-unmapped", fields["method"].AsText(), "Listener identity/order/disposal flags only; not an executable rule.");
                }
            }
            battle["listeners/" + eventName] = StateValue.References(order);
        }
        interaction["deckUiOpen"] = StateValue.Boolean(deck != null);
        if (deck != null && !knownChoice) Gap("unknown-selection", "DeckUI", "Candidates may be visible, but the selection continuation is not mapped. Do not train or choose automatically.");
    }

    private bool TryCaptureSelection(Delegate selectEnd, DeckUI deck, long playerId, long listener)
    {
        if (!Document.NativeAssemblies.TryGetValue("AllScripts", out var hash) || hash != "8887d333db482ad066f1e6dfab77ff89a7412c4800a50c1131d9def71c94e90d") return false;
        if (!Document.NativeAssemblies.TryGetValue("Witch", out var witch) || witch != "17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b" ||
            !Document.NativeAssemblies.TryGetValue("Witch.Core", out var core) || core != "435399e8c25dbb401bcf3ce64414a986eb8ba10d3521554f6d6e1c72bd986577") return false;
        var callback = ClosureField(selectEnd.Target, "onSelected", 0) as Delegate;
        if (callback == null || callback.GetInvocationList().Length != 1 || selectEnd.GetInvocationList().Length != 1 || !selectEnd.Method.Name.Contains("SelectDeckCards")) return false;
        var assembly = callback.Method.DeclaringType?.Assembly.GetName().Name;
        var type = callback.Method.DeclaringType?.FullName ?? "";
        var retrieval = assembly == "AllScripts" && type.Contains("careercard_1_UseScript");
        var conversion = assembly == "AllScripts" && type.Contains("careercard_9_UseScript");
        var genericAdd = assembly == "Witch" && callback.Method.Name.Contains("AddCardByDeck");
        var external=assembly=="AllScripts"&&!retrieval&&!conversion;
        if (!retrieval && !conversion && !genericAdd&&!external) return false;
        var views = deck.GetComponentsInChildren<DisplayCard>(false).Where(view => BattleCaptureRuntime.Raw(view, "dataConfig") != null).ToArray();
        if (views.Length == 0) return false;
        var chosen = ClosureField(selectEnd.Target, "cardList", 0);
        var completion = ClosureField(selectEnd.Target, "selectCompletion", 0);
        if (chosen == null || completion == null) return false;
        var count = SelectionCount(deck, chosen);
        if (count < 1 || count > views.Length || !genericAdd && !external && count != 1) return false;
        var selected = Items(chosen, "retrieval/selected").Select(x => Data(x, EntityKind.Card, playerId)).ToArray();
        var frameId = identities.Get(selectEnd.Target!);
        var slots = new List<long>(); var selectedSlots = new List<long>();
        foreach (var view in views)
        {
            var card = Data(BattleCaptureRuntime.Raw(view, "dataConfig")!, EntityKind.Card, playerId); var slot = identities.GetPart(view, "ai/selection-slot");
            var isSelected = BattleCaptureRuntime.Raw(view, "isSelect") is true;
            entities[slot] = new StateEntity(slot, EntityKind.StateBlock, AuraToolsExp.BattleCore.Rules.NativeSkillSelection.SlotDefinition, playerId, StateLifetime.Continuation,
                new Dictionary<string, StateValue> { ["card"] = StateValue.Reference(card), ["ordinal"] = StateValue.Int32(slots.Count), ["selected"] = StateValue.Boolean(isSelected) });
            slots.Add(slot); if (isSelected) selectedSlots.Add(slot);
        }
        if (selected.Length >= count || !selected.OrderBy(id => id).SequenceEqual(selectedSlots.Select(slot => entities[slot].Fields["card"].AsReference()).OrderBy(id => id))) return false;
        var prompt = new SelectionPrompt(frameId, slots, count, count, true, true, selectedSlots);
        var effects = new Dictionary<string, StateValue>();
        var executor = genericAdd ? null : ClosureField(callback.Target, "sc", 0) as ScriptExecutor;
        if (!genericAdd && !external && executor == null) return false;
        var capturedSelf = conversion ? ClosureField(callback.Target, "Self", 0) : executor == null ? null : ReadField(executor, "Self");
        var config = executor == null ? 0 : Data(ReadField(executor, "dataConfig")!, EntityKind.Card, playerId);
        var locals = new Dictionary<string, StateValue> { ["mode"] = StateValue.Text(retrieval ? "retrieve" : conversion ? "convert" : external?"external":"generate"),
            ["config"] = StateValue.Reference(config), ["self"] = StateValue.Reference(capturedSelf == null ? 0 : StatusReference(capturedSelf)),
            ["listener"] = StateValue.Reference(listener), ["callback"] = entities[listener].Fields["callback"], ["selectedCards"] = StateValue.References(selected),
            ["originKnown"] = StateValue.Boolean(!genericAdd), ["partialCloseCommits"] = StateValue.Boolean(true) };
        if(external)locals["externalCallback"]=StateValue.Reference(CaptureDelegate(callback,playerId,0));
        SelectionGraphRoots["completion"] = completion;
        frames.Add(new ContinuationFrame(frameId, AuraToolsExp.BattleCore.Rules.NativeSkillSelectionImport.CapturedProgram, 1, playerId, "native-frame:" + frameId, locals, effects, prompt));
        Gap("selection-admission-required", "DeckUI", "The open callback, ordered results and view slots are captured; task/cancellation ownership must be admitted before execution.");
        return true;
    }

    private static int SelectionCount(DeckUI deck, object chosen)
    {
        var counts = new HashSet<int>();
        foreach (var card in deck.GetComponentsInChildren<DisplayCard>(false))
        {
            var button = card.GetComponentInParent<Michsky.MUIP.ButtonManager>();
            if (button == null) continue;
            var click = BattleCaptureRuntime.Raw(button, "onClick");
            var calls = click == null ? null : BattleCaptureRuntime.Raw(click, "m_Calls");
            var list = calls == null ? null : BattleCaptureRuntime.Raw(calls, "m_RuntimeCalls");
            if (list is not IEnumerable entries || !NativeFieldReader.IsFrameworkCollection(list)) continue;
            foreach (var entry in entries)
            {
                if (entry == null || BattleCaptureRuntime.Raw(entry, "Delegate") is not Delegate action) continue;
                foreach (var handler in action.GetInvocationList())
                    if (ReferenceEquals(ClosureField(handler.Target, "DataConfigList", 0), chosen) && ClosureField(handler.Target, "count", 0) is int count)
                        counts.Add(count);
            }
        }
        return counts.Count == 1 ? counts.Single() : -1;
    }

    private static object? ClosureField(object? closure, string name, int depth)
    {
        if (closure == null || depth > 3) return null;
        var type = closure.GetType();
        if (!type.IsDefined(typeof(CompilerGeneratedAttribute), false)) return null;
        if (NativeFieldReader.TryRead(closure, name, out var value)) return value;
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            if (!field.FieldType.IsDefined(typeof(CompilerGeneratedAttribute), false)) continue;
            var found = ClosureField(field.GetValue(closure), name, depth + 1);
            if (found != null) return found;
        }
        return null;
    }
}
