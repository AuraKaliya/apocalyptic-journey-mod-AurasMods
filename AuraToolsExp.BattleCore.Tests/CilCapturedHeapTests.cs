using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class CilCapturedHeapTests
{
    internal static int Run(BattleSnapshot snapshot)
    {
        var checks = 0;
        void Check(bool valid, string reason) { if (!valid) throw new InvalidOperationException(reason); checks++; }
        var state = snapshot.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        const long target = 22000, first = 22001, second = 22002;
        const string method = "AllScripts.DisplayClass.Read", module = "00112233445566778899aabbccddeeff";
        var layout = new CilHeapLayout("AllScripts.DisplayClass, AllScripts", new[] { new CilHeapField("counter", StateValueKind.Int32), new CilHeapField("Self", StateValueKind.EntityReference) });
        var program = new RuleProgram("cil:callback/" + module + "/7/" + method, new[] { "receiver" }, new[] {
            new RuleInstruction(RuleCode.HeapRead, "value", key: "counter", arguments: new[] { "receiver" }, value: StateValue.Text(layout.Encode())),
            new RuleInstruction(RuleCode.Return, input: "value") });
        state.Entities[target] = new StateEntity(target, EntityKind.StateBlock, "native:Closure", 2, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["type"] = StateValue.Text("AllScripts.DisplayClass"), ["counter"] = StateValue.Int32(9), ["Self"] = StateValue.Reference(5) });
        foreach (var id in new[] { first, second })
            state.Entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Delegate", 2, StateLifetime.Instance, new Dictionary<string, StateValue> {
                ["method"] = StateValue.Text(method), ["assembly"] = StateValue.Text("AllScripts"), ["static"] = StateValue.Boolean(false), ["target"] = StateValue.Reference(target),
                ["moduleMvid"] = StateValue.Text(module), ["metadataToken"] = StateValue.Int32(7) });
        var invalid = state.Build().Fork(); invalid.Entities[second] = invalid.Entities[second].WithField("metadataToken", StateValue.Int32(8));
        var fingerprint = SnapshotCodec.SemanticFingerprint(invalid.Build());
        var rejected = false;
        try { CilCapturedHeap.ImportDelegate(invalid, second, new[] { program }); } catch (NotSupportedException) { rejected = true; }
        Check(rejected && SnapshotCodec.SemanticFingerprint(invalid.Build()) == fingerprint, "Method-token mismatch rejects without partial graph conversion");
        CilCapturedHeap.ImportDelegate(state, first, new[] { program }); CilCapturedHeap.ImportDelegate(state, second, new[] { program });
        state = SnapshotCodec.Decode(SnapshotCodec.Encode(state.Build())).Fork();
        var programs = new Dictionary<string, RuleProgram> { [program.Id] = program };
        Check(CilHeap.Resolve(state, first, programs).Target == CilHeap.Resolve(state, second, programs).Target && CilHeap.Read(state, target, layout, "Self").AsReference() == 5,
            "Imported delegates preserve a shared capture and existing native entity aliases");
        CilHeap.Write(state, target, layout, "counter", StateValue.Int32(17));
        var callable = CilHeap.Resolve(state, second, programs);
        var machine = RuleMachine.Start(state.Build(), programs.Values, callable.Program.Id, second, callable.Arguments(Array.Empty<StateValue>()), "imported-capture");
        Check(machine.Advance(100).Kind == RuleAdvanceKind.Completed && machine.ReturnValue!.AsInt32() == 17, "Imported callback observes later writes to the shared capture");
        return checks;
    }
}
