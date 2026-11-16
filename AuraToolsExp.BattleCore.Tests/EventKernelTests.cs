using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsBattleProbe;

internal static class EventKernelTests
{
    private sealed class Harness : IOrderingEvents
    {
        private long next;
        private readonly Dictionary<string, Action> programs = new();
        public OrderedEventKernel Kernel { get; }
        public Harness() { Kernel = new OrderedEventKernel((_, invocation) => programs[invocation.Body.Program](), 1); }
        public void Add(string name, long owner, Action action, int disposal = 0)
        { var id = ++next; var program = "test:" + id; programs.Add(program, action); Kernel.Add(name, owner, new RuleEventBody(id, program, disposal)); }
        public void Remove(string name, long owner) => Kernel.Remove(name, owner);
        public void Clear(int disposal) => Kernel.ClearDisposal(disposal);
        public void Emit(string name) => Kernel.Dispatch(name);
    }
    internal static int Run()
    {
        var count = 0;
        void Check(bool value, string reason) { if (!value) throw new InvalidOperationException(reason); count++; }
        var harness = new Harness();
        var actual = EventOrderingScenario.Run(harness);
        var expected = new[] { "A", "replacement", "new-owner", "tail-once", "replacement", "boundary-1",
            "A", "replacement", "new-owner", "boundary-2", "reused-slot", "replacement", "new-owner", "boundary-3",
            "reused-slot", "replacement", "boundary-4", "remove-current-body", "boundary-5", "shifted-body" };
        Check(actual.SequenceEqual(expected), "Owner snapshots, live body mutation, nested guards and slot reuse must keep native order: " + string.Join(",", actual));
        var fork = harness.Kernel.Fork(); fork.Remove("nested", 4);
        Check(harness.Kernel.OwnerOrder("nested").SequenceEqual(new long[] { 4, 2 }) && fork.OwnerOrder("nested").SequenceEqual(new long[] { 2 }), "Event registry forks are isolated.");
        var log = new List<string>();
        var kernel = new OrderedEventKernel((_, call) => { log.Add(call.Body.Program); if (call.Body.Program == "fault") throw new NativeRuleFaultException("native error"); }, 1);
        kernel.Add("fault-event", 1, new RuleEventBody(1, "fault", 1));
        kernel.Add("fault-event", 1, new RuleEventBody(2, "skipped", 0));
        kernel.Add("fault-event", 2, new RuleEventBody(3, "later-owner", 0));
        kernel.Dispatch("fault-event");
        Check(log.SequenceEqual(new[] { "fault", "later-owner" }) && kernel.Faults.Count == 1, "Native callback fault aborts that owner's remaining bodies but permits later owners.");
        Check(kernel.BodyOrder("fault-event", 1).Contains(1), "A throwing OnTrigger body has not reached its disposal statement.");
        kernel = new OrderedEventKernel((_, call) => log.Add(call.Body.Program), 1);
        kernel.Add("typed", 1, new RuleEventBody(1, "wrong-type", 1, "damage"));
        kernel.Add("typed", 1, new RuleEventBody(2, "create", 0, "create"));
        kernel.Add("typed", 1, new RuleEventBody(3, "no-args", 0));
        log.Clear(); kernel.Dispatch("typed", new RuleEventPayload("create", Array.Empty<string>(), new Dictionary<string, StateValue>()));
        Check(log.SequenceEqual(new[] { "create", "no-args" }) && !kernel.BodyOrder("typed", 1).Contains(1), "Unmatched typed body is not called but OnTrigger still disposes it.");
        kernel.ConfigureOwner(1, "card_OnTriggerEffectunit");
        kernel.Add("card_OnTriggerEffectunit", 2, new RuleEventBody(4, "post", 0));
        log.Clear(); kernel.DispatchTo("typed", 1);
        Check(!log.Contains("post"), "Targeted dispatch does not emit the script effect event.");
        log.Clear(); kernel.Dispatch("typed");
        Check(log.SequenceEqual(new[] { "no-args", "post" }), "Broadcast emits the script effect after the owner.");
        kernel = new OrderedEventKernel((world, call) => { world.Remove("loop", 1); world.Add("loop", 1, call.Body); world.DispatchTo("loop", 1); }, 1, 8);
        kernel.Add("loop", 1, new RuleEventBody(1, "loop", 0));
        var rejected = false; try { kernel.Dispatch("loop", budget: 100); } catch (RuleBudgetExceededException) { rejected = true; }
        Check(rejected, "A replacement-entry recursion is bounded and cannot produce a completed leaf.");
        var table = new CaptureIdentityTable(); var source = new object();
        Check(table.GetPart(source, "a") == table.GetPart(source, "a") && table.GetPart(source, "a") != table.Get(source) && table.GetPart(source, "a") != table.GetPart(source, "b"), "Derived capture slots are stable and distinct from physical objects.");
        kernel = new OrderedEventKernel((_, call) => log.Add(call.Body.Program), 1);
        for (var i = 1; i <= 5; i++) kernel.Add("holes", i, new RuleEventBody(i, "owner" + i, 0));
        kernel.Remove("holes", 2); kernel.Remove("holes", 4);
        var saved = kernel.CaptureState();
        Check(saved.Groups.Single().FreeSlotsTopFirst.SequenceEqual(new[] { 3, 1 }), "Event snapshots retain free-slot reuse order, not only active owners.");
        var restored = OrderedEventKernel.Restore(saved, (_, call) => log.Add(call.Body.Program), 1);
        restored.Add("holes", 6, new RuleEventBody(6, "new6", 0)); restored.Add("holes", 7, new RuleEventBody(7, "new7", 0));
        Check(restored.OwnerOrder("holes").SequenceEqual(new long[] { 1, 7, 3, 6, 5 }) && kernel.OwnerOrder("holes").SequenceEqual(new long[] { 1, 3, 5 }), "Restored registry reuses native slots without mutating its source.");
        rejected = false;
        try { new EventGroupState("bad", new EventOwnerState?[] { null, null }, new[] { 0, 0 }); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "A forged event free-list cannot change future trigger order.");
        rejected = false;
        try { OrderedEventKernel.Restore(new EventRegistryState(new[] { new EventGroupState("busy", new[] { new EventOwnerState(1, true, Array.Empty<EventBodyState>()) }, Array.Empty<int>()) }, Array.Empty<KeyValuePair<long,string>>(), Array.Empty<long>()), (_, __) => { }, 1); }
        catch (InvalidOperationException) { rejected = true; }
        Check(rejected, "In-progress native dispatch cannot be restored without its continuation.");
        return count;
    }
}
