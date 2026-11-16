using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class IntentHeapTests
{
    internal static int Run()
    {
        var s = VitalRuleTests.CreateSnapshot().Fork(); var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        Check(NativeIntentPrograms.All.Count == 4, "All public intent roots satisfy VM structural validation before publication");
        s.Entities[6] = s.Entities[6].WithField("intent/heap", StateValue.References(Array.Empty<long>()));
        for (var i = 0; i < 4; i++)
        {
            var config = 100L + i; var card = 200L + i;
            s.Entities[config] = new StateEntity(config, EntityKind.StateBlock, "test:config", 6, StateLifetime.Battle, new Dictionary<string, StateValue> { ["vars/priority"] = StateValue.Text("5") });
            s.Entities[card] = new StateEntity(card, EntityKind.Intent, "native:ObjectCard", 6, StateLifetime.Battle, new Dictionary<string, StateValue> {
                ["config"] = StateValue.Reference(config), ["nowCD"] = StateValue.Int32(0), ["isIgnored"] = StateValue.Boolean(false) });
            NativeIntentHeap.Push(s, 6, card);
        }
        Check(NativeIntentHeap.Pop(s, 6) == 200, "First equal-priority item remains the root");
        s = SnapshotCodec.Decode(SnapshotCodec.Encode(s.Build())).Fork();
        Check(NativeIntentHeap.Pop(s, 6) == 203 && NativeIntentHeap.Pop(s, 6) == 202 && NativeIntentHeap.Pop(s, 6) == 201, "Native equal-priority heap is neither FIFO nor stable-sort order after restore");
        NativeIntentHeap.Push(s, 6, 200); NativeIntentHeap.Push(s, 6, 201); NativeIntentHeap.Push(s, 6, 200);
        Check(s.Entities[6].Fields["intent/heap"].AsReferences().Count(id => id == 200) == 2, "Repeated physical intent cards retain shared identity");
        s.Entities[200] = s.Entities[200].WithField("nowCD", StateValue.Int32(2));
        Check(NativeIntentHeap.Priority(s, 200) == -1 && s.Entities[6].Fields["intent/heap"].AsReferences()[0] == 200, "Changing cooldown does not silently rebuild the existing heap");
        Check(NativeIntentHeap.Pop(s, 6) == 200 && NativeIntentHeap.Pop(s, 6) == 201, "Pop returns the stored root before applying current priorities to children");
        s.Entities[201] = s.Entities[201].WithField("isIgnored", StateValue.Boolean(true));
        Check(NativeIntentHeap.Priority(s, 201) == -1, "Ignored cards have negative priority but are not removed from the heap");
        return checks;
    }
}
