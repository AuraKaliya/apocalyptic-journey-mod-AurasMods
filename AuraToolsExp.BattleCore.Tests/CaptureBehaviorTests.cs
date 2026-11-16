using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;

internal static class CaptureBehaviorTests
{
    internal static int Run()
    {
        var count = 0;
        void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); count++; }
        var identities = new CaptureIdentityTable();
        var delegates = VitalRuleTests.CreateSnapshot().Fork();
        var script = NativeScriptDelegate.GetOrCreate(delegates, "AllScripts.AllScripts+buff_keenedge_InitScript.Execute");
        Check(delegates.Entities[script].Fields["delegateType"].AsText() == NativeScriptDelegate.Signature && !delegates.Entities[script].Fields["noOp"].AsBoolean(), "Generated BUFF and card scripts retain the complete native delegate metadata.");
        Check(NativeScriptDelegate.GetOrCreate(delegates, "AllScripts.AllScripts+buff_keenedge_InitScript.Execute") == script, "Static script caches preserve shared delegate identity.");
        var cards = VitalRuleTests.CreateSnapshot().Fork();
        var config = new StateEntity(700, EntityKind.Card, "native:test-card", 5, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["vars/BaseScript"] = StateValue.Text("CommonCardItem"), ["hand/viewIdentity"] = StateValue.Int64(701) });
        cards.Entities[700] = config;
        cards.Entities[701] = new StateEntity(701, EntityKind.StateBlock, "native:CardView", 5, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["config"] = StateValue.Reference(700), ["controller"] = StateValue.Text("AttackCardItem"), ["destroyed"] = StateValue.Boolean(false) });
        Check(NativeCardControllers.Configured(config) == "CommonCardItem" && NativeCardControllers.Existing(cards, 700) == "AttackCardItem",
            "Changed configuration does not change an already instantiated native component.");
        var noType = new StateEntity(702, EntityKind.Card, "native:test-card", 5, StateLifetime.Instance, new Dictionary<string, StateValue>());
        Check(NativeCardControllers.Configured(noType, transform: true) == "CommonCardItem", "Transform has the native missing-variable default.");
        var missingCreation = false;
        try { NativeCardControllers.Configured(noType); } catch (NotSupportedException) { missingCreation = true; }
        Check(missingCreation, "New card creation must initialize its controller variable first.");
        cards.Entities[701] = cards.Entities[701].WithField("destroyed", StateValue.Boolean(true));
        var staleView = false;
        try { NativeCardControllers.Existing(cards, 700); } catch (NotSupportedException) { staleView = true; }
        Check(staleView, "Destroyed view identities cannot masquerade as a live card controller.");
        Check(NativeCaptureSchemas.IsBridgeRecord(new StateEntity(1,EntityKind.StateBlock,NativeCollections.List,0,StateLifetime.Instance,new Dictionary<string,StateValue>())),"Captured list state has a bridge schema, not a missing content hash.");
        Check(!NativeCaptureSchemas.IsBridgeRecord(new StateEntity(1,EntityKind.Card,NativeCollections.List,0,StateLifetime.Instance,new Dictionary<string,StateValue>()))&&!NativeCaptureSchemas.IsBridgeRecord(new StateEntity(1,EntityKind.StateBlock,"aura:unknown/v1",0,StateLifetime.Instance,new Dictionary<string,StateValue>())),"Bridge schemas cannot excuse a missing card definition or an unknown record type.");
        var first = new EqualObject(); var second = new EqualObject();
        Check(identities.Get(first) > 4 && identities.Get(first) == identities.Get(first), "Reference identity remains stable across zones.");
        Check(first.Equals(second) && identities.Get(first) != identities.Get(second), "Equal values do not merge native instances.");
        var source = new GetterTrap();
        Check(NativeFieldReader.IsFrameworkCollection(new List<object>()) && !NativeFieldReader.IsFrameworkCollection(new CustomCollection()), "Custom enumerators are not executed during capture.");
        Check(NativeFieldReader.TryRead(source, "Field", out var raw) && (int)raw! == 7, "Read a real native field.");
        Check(NativeFieldReader.TryRead(source, "Automatic", out raw) && (int)raw! == 9, "Read a known automatic backing field.");
        Check(!NativeFieldReader.TryRead(source, "Dangerous", out _) && source.Calls == 0, "Capture must not invoke getters, hooks or lazy initializers.");
        Check(NativeFieldReader.TryRead(source, "Nullable", out raw) && raw == null && !NativeFieldReader.TryRead(source, "Missing", out _), "Null and missing raw fields differ.");
        var empty = Array.Empty<long>();
        var original = new DeckRetrievalProjection(new long[] { 10, 11, 12 }, empty, new long[] { 20 }, empty, 5, 0);
        var start = original.BeginScript();
        Check(start.Prompt != null && start.State.Cooldown == 1 && original.Cooldown == 0, "Opening selection commits cooldown without mutating parent.");
        Check(start.Prompt!.Candidates.SequenceEqual(new long[] { 10, 11, 12 }), "Candidate ordering is the original deck view.");
        var cancel = start.State.Resume(start.Prompt, SelectionEndReason.UserCancelled, null);
        Check(cancel.Cooldown == 0 && cancel.Draw.SequenceEqual(original.Draw) && cancel.Hand.SequenceEqual(original.Hand), "Native cancellation resets cooldown and preserves zones.");
        var selected = start.State.Resume(start.Prompt, SelectionEndReason.Confirmed, 11);
        Check(selected.Draw.SequenceEqual(new long[] { 10, 12 }) && selected.Queued.SequenceEqual(new long[] { 11 }) && selected.Cooldown == 1, "Chosen physical card is removed from draw and enqueued.");
        Check(selected.ProjectCreationDrain().Hand.SequenceEqual(new long[] { 20, 11 }), "Creation projection preserves FIFO and selected identity.");
        Check(new DeckRetrievalProjection(empty, empty, empty, empty, 5, null).BeginScript().State.Cooldown == null, "Empty deck returns before initializing a cooldown key.");
        var full = new DeckRetrievalProjection(new long[] { 10 }, empty, new long[] { 20 }, empty, 1, null).BeginScript();
        Check(full.Prompt == null && full.State.Cooldown == 0, "Full hand blocks after missing cooldown is initialized.");
        var changed = new DeckRetrievalProjection(new long[] { 10, 11, 12 }, empty, new long[] { 20, 21, 22, 23, 24 }, empty, 5, 1);
        var overflow = changed.Resume(start.Prompt, SelectionEndReason.Confirmed, 11);
        Check(overflow.Draw.SequenceEqual(new long[] { 10, 12, 11 }) && overflow.Queued.Count == 0, "Capacity changed during choice returns selected card to the top, without loss.");
        var alreadyInHand = new DeckRetrievalProjection(new long[] { 10, 11, 12 }, new long[] { 11 }, new long[] { 11 }, empty, 5, 1).Resume(start.Prompt, SelectionEndReason.Confirmed, 11);
        Check(alreadyInHand.Discard.Count == 0 && alreadyInHand.Queued.Count == 0 && alreadyInHand.Hand.Single() == 11, "GetCardFromDeck removes both source views and avoids duplicate creation.");
        var rejected = false;
        try { start.State.Resume(start.Prompt, SelectionEndReason.OpenRejected, null); } catch (NotSupportedException) { rejected = true; }
        Check(rejected, "No callback is not the cancellation/refund branch.");
        Check(start.State.Resume(start.Prompt, SelectionEndReason.UserCancelled, null).Differences(original).Count == 0, "Projection comparison includes all owned fields.");
        return count;
    }

    private sealed class EqualObject
    {
        public override bool Equals(object? value) => value is EqualObject;
        public override int GetHashCode() => 1;
    }
    private sealed class CustomCollection : List<object> { }
    private sealed class GetterTrap
    {
        public int Field = 7;
        public int Calls;
        public int Automatic { get; } = 9;
        public object? Nullable = null;
        public int Dangerous { get { Calls++; throw new InvalidOperationException("Side effect"); } }
    }
}
