using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Features.BattleCapture;

namespace AuraToolsBattleProbe;

internal static class NativeEventComparison
{
    private sealed class Native : IOrderingEvents
    {
        private readonly EventCenter center = new();
        private readonly Dictionary<long, object> owners = new();
        private object Owner(long id) { if (!owners.TryGetValue(id, out var owner)) owners.Add(id, owner = new object()); return owner; }
        public void Add(string name, long owner, Action action, int disposal = 0) => center.AddEventListener(name, action, Owner(owner), (EventDispose)disposal);
        public void Remove(string name, long owner) => center.RemoveEventListener(name, Owner(owner));
        public void Clear(int disposal) => center.Clear((EventDispose)disposal);
        public void Emit(string name) => center.EventTrigger(name, fromNetwork: true);
    }
    private sealed class Pure : IOrderingEvents
    {
        private long id;
        private readonly Dictionary<string, Action> programs = new();
        private OrderedEventKernel kernel;
        private readonly bool resumable;
        internal int Restores;
        public Pure(bool resumable = false) { this.resumable = resumable; kernel = new OrderedEventKernel((_, call) => programs[call.Body.Program](), (int)EventDispose.OnTrigger); }
        public void Add(string name, long owner, Action action, int disposal = 0)
        { var key = (++id).ToString(); programs.Add(key, action); kernel.Add(name, owner, new RuleEventBody(id, key, disposal)); }
        public void Remove(string name, long owner) => kernel.Remove(name, owner);
        public void Clear(int disposal) => kernel.ClearDisposal(disposal);
        public void Emit(string name)
        {
            if (!resumable) { kernel.Dispatch(name); return; }
            var depth = kernel.DispatchDepth; kernel.Begin(name);
            while (kernel.DispatchDepth > depth)
            {
                var progress = kernel.AdvanceDispatch(1);
                kernel = OrderedEventKernel.RestoreContinuation(kernel.CaptureContinuation(), (_, _) => throw new InvalidOperationException("Synchronous callback in resumed probe.")); Restores++;
                if (kernel.DispatchDepth == depth) break;
                if (progress != EventDispatchProgress.AwaitingCallback) continue;
                var call = kernel.PendingInvocation!; programs[call.Body.Program](); kernel.CompleteInvocation(call.Body.Id);
                kernel = OrderedEventKernel.RestoreContinuation(kernel.CaptureContinuation(), (_, _) => throw new InvalidOperationException()); Restores++;
            }
        }
    }
    private sealed class Payload : ISourceData { }
    private sealed class OtherPayload : ISourceData { }

    internal static object Verify()
    {
        var native = EventOrderingScenario.Run(new Native());
        var pure = EventOrderingScenario.Run(new Pure());
        if (!native.SequenceEqual(pure)) throw new InvalidOperationException("Native event ordering mismatch: " + string.Join(",", native) + " / " + string.Join(",", pure));
        var resumable = new Pure(true); var resumed = EventOrderingScenario.Run(resumable);
        if (!native.SequenceEqual(resumed) || resumable.Restores < 30) throw new InvalidOperationException("Native/resumed event ordering differs.");
        var center = new EventCenter(); var owner = new object(); var log = new List<string>();
        center.AddEventListener<OtherPayload>("typed", _ => log.Add("wrong"), owner, EventDispose.OnTrigger);
        center.AddEventListener<Payload>("typed", _ => log.Add("typed"), owner);
        center.AddEventListener("typed", () => log.Add("untyped"), owner);
        center.EventTrigger("typed", new Payload(), fromNetwork: true);
        center.EventTrigger("typed", new OtherPayload(), fromNetwork: true);
        if (!log.SequenceEqual(new[] { "typed", "untyped", "untyped" })) throw new InvalidOperationException("Native typed invocation/disposal contract differs.");
        var pureLog = new List<string>();
        var kernel = new OrderedEventKernel((_, call) => pureLog.Add(call.Body.Program), 1);
        kernel.Add("typed", 1, new RuleEventBody(1, "wrong", 1, "other"));
        kernel.Add("typed", 1, new RuleEventBody(2, "typed", 0, "payload"));
        kernel.Add("typed", 1, new RuleEventBody(3, "untyped", 0));
        kernel.Dispatch("typed", new RuleEventPayload("payload", Array.Empty<string>(), new Dictionary<string, StateValue>()));
        kernel.Dispatch("typed", new RuleEventPayload("other", Array.Empty<string>(), new Dictionary<string, StateValue>()));
        if (!pureLog.SequenceEqual(log)) throw new InvalidOperationException("Typed invocation projection differs.");
        // Use a real ScriptExecutor owner to verify the native post-effect rule after self-removal.
        log.Clear(); center = new EventCenter();
        var config = new DataConfig("card_1", DataType.Card);
        var executor = config.scriptExecutor; executor.Self = FightPlayer.Instance.Status;
        center.AddEventListener("post", () => { log.Add("body"); center.RemoveEventListener("post", executor); }, executor);
        center.AddEventListener("card_1_OnTriggerEffect" + executor.Self.InstanceId, () => log.Add("after"), owner);
        center.EventTrigger("post", fromNetwork: true);
        if (!log.SequenceEqual(new[] { "body", "after" })) throw new InvalidOperationException("Native post-effect-after-removal contract differs.");
        return new { ownerMutationAndNesting = native, resumedOwnerMutationAndNesting = resumed, resumable.Restores, typed = pureLog, postEffect = log, restoredSlots = VerifySlots() };
    }
    private static object VerifySlots()
    {
        var center = new EventCenter(); var owners = Enumerable.Range(0, 7).Select(_ => new object()).ToArray(); var nativeLog = new List<long>();
        void Add(int number) => center.AddEventListener("slots", () => nativeLog.Add(number), owners[number - 1]);
        for (var i = 1; i <= 5; i++) Add(i);
        center.RemoveEventListener("slots", owners[1]); center.RemoveEventListener("slots", owners[3]);
        var groups = (IDictionary)typeof(EventCenter).GetField("objEventDict", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)!.GetValue(center);
        var layout = NativeDictionarySlots.Read((IDictionary)groups["slots"]);
        var slots = layout.Keys.Select(key => key == null ? null : new EventOwnerState(Array.IndexOf(owners, key) + 1, false,
            new[] { new EventBodyState(new RuleEventBody(Array.IndexOf(owners, key) + 1, "body", 0), false) })).ToArray();
        var pureLog = new List<long>();
        var state = new EventRegistryState(new[] { new EventGroupState("slots", slots, layout.FreeSlotsTopFirst) }, Array.Empty<KeyValuePair<long,string>>(), Array.Empty<long>());
        var kernel = OrderedEventKernel.Restore(state, (_, call) => pureLog.Add(call.Owner), 1);
        Add(6); Add(7); kernel.Add("slots", 6, new RuleEventBody(6, "body", 0)); kernel.Add("slots", 7, new RuleEventBody(7, "body", 0));
        center.EventTrigger("slots", fromNetwork: true); kernel.Dispatch("slots");
        if (!nativeLog.SequenceEqual(pureLog) || !pureLog.SequenceEqual(new long[] { 1, 7, 3, 6, 5 })) throw new InvalidOperationException("Native restored dictionary slot order differs.");
        return new { free = layout.FreeSlotsTopFirst, order = pureLog };
    }
}
