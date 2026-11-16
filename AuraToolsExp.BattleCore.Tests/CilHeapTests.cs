using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class CilHeapTests
{
    internal static int Run(BattleSnapshot snapshot)
    {
        var count = 0;
        void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); count++; }
        void Reject<T>(Action action) where T : Exception { try { action(); } catch (T) { count++; return; } throw new InvalidOperationException("Expected heap rejection."); }
        var sourceHash = SnapshotCodec.SemanticFingerprint(snapshot);
        var state = snapshot.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        var layout = new CilHeapLayout("AllScripts.example.closure", new[] { new CilHeapField("counter", StateValueKind.Int32), new CilHeapField("owner", StateValueKind.EntityReference), new CilHeapField("name", StateValueKind.Text) });
        var reordered = new CilHeapLayout(layout.Type, layout.Fields.Reverse());
        Check(layout.Fingerprint == reordered.Fingerprint, "Layout identity is independent of reflection enumeration order");
        var closure = CilHeap.Allocate(state, layout);
        Check(CilHeap.Read(state, closure, layout, "counter").AsInt32() == 0 && CilHeap.Read(state, closure, layout, "name").AsReference() == 0, "CLR field defaults include null text");
        CilHeap.Write(state, closure, layout, "counter", StateValue.Int32(7)); CilHeap.Write(state, closure, layout, "owner", StateValue.Reference(5));
        var program = new RuleProgram("callback:read-capture", new[] { "self" }, new[] { new RuleInstruction(RuleCode.ReadField, "value", "self", key: "field/counter"), new RuleInstruction(RuleCode.Return, input: "value") });
        var first = CilHeap.CreateDelegate(state, program, closure, 0); var second = CilHeap.CreateDelegate(state, program, closure, 0);
        var programs = new Dictionary<string, RuleProgram> { [program.Id] = program };
        Check(first != second && CilHeap.Resolve(state, first, programs).Target == CilHeap.Resolve(state, second, programs).Target, "Two delegates share the same captured cell object");
        var encoded = SnapshotCodec.Encode(state.Build()); var restored = SnapshotCodec.Decode(encoded).Fork();
        CilHeap.Write(restored, closure, layout, "counter", StateValue.Int32(11));
        var callable = CilHeap.Resolve(restored, second, programs);
        var machine = RuleMachine.Start(restored.Build(), programs.Values, callable.Program.Id, second, callable.Arguments(Array.Empty<StateValue>()), "heap-callback");
        Check(machine.Advance(100).Kind == RuleAdvanceKind.Completed && machine.ReturnValue!.AsInt32() == 11, "Restored capture executes through the existing Rule IR interpreter");
        Check(CilHeap.Read(state, closure, layout, "counter").AsInt32() == 7, "A search branch cannot mutate its parent's captured cells");
        var before = SnapshotCodec.SemanticFingerprint(restored.Build());
        Reject<InvalidOperationException>(() => CilHeap.Write(restored, closure, layout, "counter", StateValue.Text("wrong")));
        Reject<InvalidOperationException>(() => CilHeap.Write(restored, closure, layout, "owner", StateValue.Reference(long.MaxValue)));
        Reject<InvalidOperationException>(() => CilHeap.Write(restored, closure, layout, "unknown", StateValue.Int32(1)));
        Check(SnapshotCodec.SemanticFingerprint(restored.Build()) == before, "Rejected assignments are atomic");
        var changed = new CilHeapLayout(layout.Type, new[] { new CilHeapField("counter", StateValueKind.Int64) });
        Reject<InvalidOperationException>(() => CilHeap.Read(restored, closure, changed, "counter"));
        Reject<ArgumentException>(() => new CilHeapLayout(layout.Type, new[] { layout.Fields[0], layout.Fields[0] }));
        Reject<ArgumentException>(() => CilHeap.CreateDelegate(restored, program, closure, 1));
        var replacement = new RuleProgram(program.Id, new[] { "self" }, new[] { new RuleInstruction(RuleCode.Return, input: "self") });
        Reject<NotSupportedException>(() => CilHeap.Resolve(restored, first, new Dictionary<string, RuleProgram> { [program.Id] = replacement }));
        var next = CilHeap.Allocate(restored, layout); restored.Entities.Remove(next); var afterRemoval = CilHeap.Allocate(restored, layout);
        Check(afterRemoval > next, "Saved allocator does not reuse a retired heap identity");
        Check(SnapshotCodec.SemanticFingerprint(snapshot) == sourceHash, "Heap operations leave the original input untouched");
        return count;
    }
}
