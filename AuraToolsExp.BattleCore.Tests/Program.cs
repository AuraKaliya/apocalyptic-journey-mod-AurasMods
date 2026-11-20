using AuraToolsExp.BattleCore;

var assertions = 0;
void Check(bool value, string name)
{
    if (!value) throw new InvalidOperationException(name);
    assertions++;
}
void Reject<T>(Action action, string name) where T : Exception
{
    try { action(); } catch (T) { assertions++; return; }
    throw new InvalidOperationException("Expected rejection: " + name);
}
Dictionary<string, StateValue> Fields(params (string Key, StateValue Value)[] values) => values.ToDictionary(x => x.Key, x => x.Value);
var empty = Fields();
var rules = new RuleIdentity(new string('a', 64), new string('b', 64), new string('c', 64));
var stamp = new ExecutionStamp("run", "battle", "control", 12);
var originalFields = Fields(("hp", StateValue.Int32(100)), ("popularity", StateValue.Int64(long.MaxValue)),
    ("negative-zero", StateValue.Float32Bits(unchecked((int)0x80000000))),
    ("native-nan-bits", StateValue.Float32Bits(0x7fc00017)), ("name", StateValue.Text("测试角色·α")));
var entities = new List<StateEntity>
{
    new(1, EntityKind.Adventure, "global:adventure", 0, StateLifetime.Adventure, Fields(("boss", StateValue.Boolean(false)))),
    new(2, EntityKind.Battle, "global:battle", 0, StateLifetime.Battle, Fields(("round", StateValue.Int32(3)))),
    new(3, EntityKind.Interaction, "global:interaction", 0, StateLifetime.Continuation, empty),
    new(4, EntityKind.ControlBudget, "global:control", 0, StateLifetime.Battle, Fields(("used-actions", StateValue.Int32(27)))),
    new(5, EntityKind.Unit, "base:player", 0, StateLifetime.Battle, originalFields),
    new(6, EntityKind.Skill, "base:careercard_23", 5, StateLifetime.Instance, Fields(("uses", StateValue.Int32(2))))
};
const int cardCount = 1500;
var cardIds = Enumerable.Range(100, cardCount).Select(x => (long)x).ToArray();
foreach (var id in cardIds)
    entities.Add(new StateEntity(id, EntityKind.Card, "fixture:generated-card", 5, StateLifetime.Battle,
        Fields(("cost", StateValue.Int32((int)(id % 5))), ("source", StateValue.Reference(6)))));
for (var n = 0; n < 400; n++)
    entities.Add(new StateEntity(10000 + n, EntityKind.Buff, "fixture:buff", 5, StateLifetime.Instance,
        Fields(("stacks", StateValue.Int32(n)), ("captured-increment", StateValue.Float32(0.1f)))));
var drawOrder = cardIds.Reverse().ToArray();
var randomBytes = new byte[] { 1, 2, 3, 4 };
var aliases = new Dictionary<string, int> { ["draw"] = 1, ["skill"] = 1, ["enemy"] = 2 };
var frames = new[]
{
    new ContinuationFrame(100, "fixture:outer", 7, 5, "action-4", empty, empty),
    new ContinuationFrame(2, "fixture:paid-selection", 12, 6, "action-4",
        Fields(("source", StateValue.Reference(6)), ("captured", StateValue.References(new long[] { 5, 5, 100 }))),
        Fields(("popularity-paid", StateValue.Int32(6)), ("uses-increment", StateValue.Int32(1))),
        new SelectionPrompt(42, new long[] { 100, 101, 102 }, 1, 2, false, true, new long[] { 101 }))
};
var state = new BattleSnapshot(rules, stamp, DecisionBoundary.Selection, entities,
    new[] { new CardZone(5, CardZoneKind.Draw, drawOrder), new CardZone(5, CardZoneKind.PermanentDeck, cardIds.Take(10)) },
    new[] { new RandomStreamState(1, "fixture-only", randomBytes), new RandomStreamState(2, "fixture-only", new byte[] { 9 }) }, aliases, frames);
originalFields["hp"] = StateValue.Int32(0); drawOrder[0] = 100; randomBytes[0] = 255; aliases["skill"] = 2;
Check(state.Entities.Single(x => x.Id == 5).Fields["hp"].AsInt32() == 100, "Captured fields must be isolated from the native source dictionary.");
Check(state.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards[0] == cardIds.Last(), "Capture preserves independent card order.");
Check(state.RandomStreams[0].State[0] == 1 && state.RandomAliases["skill"] == 1, "Captured random streams and aliases are immutable.");

var bytes = SnapshotCodec.Encode(state);
var restored = SnapshotCodec.Decode(bytes);
Check(SnapshotCodec.Encode(restored).SequenceEqual(bytes), "Canonical snapshot must survive a full transport round trip.");
Check(restored.Entities.Count(x => x.Kind == EntityKind.Card) == cardCount, "Generated cards must not be merged or truncated.");
Check(restored.Entities.Count(x => x.Kind == EntityKind.Buff) == 400, "Independent status instances must survive.");
Check(restored.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.SequenceEqual(cardIds.Reverse()), "Draw order must survive transport.");
Check(restored.Zones.Single(x => x.Kind == CardZoneKind.PermanentDeck).Cards.Contains(100) && restored.Zones.Single(x => x.Kind == CardZoneKind.Draw).Cards.Contains(100), "Two native views may reference the same physical card.");
var player = restored.Entities.Single(x => x.Id == 5);
Check(player.Fields["popularity"].AsInt64() == long.MaxValue, "Resource values cannot pass through a lossy floating projection.");
Check(player.Fields["negative-zero"].AsFloat32Bits() == unchecked((int)0x80000000) && player.Fields["native-nan-bits"].AsFloat32Bits() == 0x7fc00017, "Capture preserves exact float bits for diagnostics and rules.");
Check(player.Fields["name"].AsText() == "测试角色·α" && !player.Fields.ContainsKey("unknown"), "Unicode and missing/zero distinction survive.");
Check(restored.RandomAliases["draw"] == restored.RandomAliases["skill"] && restored.RandomAliases["enemy"] != restored.RandomAliases["draw"], "Random stream sharing is an identity relation.");
Check(restored.Frames.Select(x => x.Id).SequenceEqual(new long[] { 100, 2 }) && restored.Frames[1].Instruction == 12, "Continuation stack order is not entity sort order.");
Check(restored.Frames[1].Locals["captured"].AsReferences().SequenceEqual(new long[] { 5, 5, 100 }), "Captured references retain identity and multiplicity.");
Check(restored.Frames[1].CommittedEffects["popularity-paid"].AsInt32() == 6, "A suspended choice retains already committed costs.");

var prompt = restored.Frames[1].Prompt!;
Check(prompt.Selected.SequenceEqual(new long[] { 101 }), "A mid-selection capture retains the player's existing partial selection.");
Check(prompt.Resolve(42, SelectionEndReason.Confirmed, new long[] { 102, 100 }).Selected.SequenceEqual(new long[] { 100, 102 }), "Unordered selections have one canonical representation.");
Check(prompt.Resolve(42, SelectionEndReason.UserCancelled, Array.Empty<long>()).Reason == SelectionEndReason.UserCancelled && restored.Frames[1].CommittedEffects["popularity-paid"].AsInt32() == 6, "Cancellation does not imply an automatic refund.");
Reject<InvalidOperationException>(() => prompt.Resolve(43, SelectionEndReason.Confirmed, new long[] { 100 }), "stale prompt");
Reject<ArgumentException>(() => prompt.Resolve(42, SelectionEndReason.Confirmed, new long[] { 100, 100 }), "duplicate choice");
Reject<ArgumentException>(() => prompt.Resolve(42, SelectionEndReason.Confirmed, new long[] { 999 }), "foreign choice");
Reject<ArgumentException>(() => prompt.Resolve(42, SelectionEndReason.Confirmed, Array.Empty<long>()), "too few choices");
var ordered = new SelectionPrompt(1, new long[] { 100, 101 }, 1, 2, true, false);
Check(ordered.Resolve(1, SelectionEndReason.Confirmed, new long[] { 101, 100 }).Selected[0] == 101, "Ordered selections retain temporal meaning.");
Reject<InvalidOperationException>(() => ordered.Resolve(1, SelectionEndReason.UserCancelled, Array.Empty<long>()), "forced choice cancellation");
Reject<ArgumentException>(() => new SelectionPrompt(1, new long[] { 100 }, 1, 1, false, true, new long[] { 101 }), "invalid captured prefix");
var noCandidates = new SelectionPrompt(9, Array.Empty<long>(), 1, 1, false, false);
Check(noCandidates.Resolve(9, SelectionEndReason.EmptyCandidates, Array.Empty<long>()).Reason != SelectionEndReason.UserCancelled, "Empty candidates and user cancellation are different branches.");
Check(noCandidates.Resolve(9, SelectionEndReason.OpenRejected, Array.Empty<long>()).Reason == SelectionEndReason.OpenRejected, "An unopened prompt has its own result.");

var fork = restored.Fork();
fork.Entities[5] = fork.Entities[5].WithField("hp", StateValue.Int32(1));
fork.RandomStreams[0] = new RandomStreamState(1, "fixture-only", new byte[] { 8, 8 });
var branch = fork.Build();
Check(restored.Entities.Single(x => x.Id == 5).Fields["hp"].AsInt32() == 100 && restored.RandomStreams[0].State[0] == 1, "Search branches cannot mutate captured state or sibling random streams.");
Check(SnapshotCodec.SemanticFingerprint(branch) != SnapshotCodec.SemanticFingerprint(restored), "Changed mechanics must change semantic identity.");
var reordered = new BattleSnapshot(rules, stamp, state.Boundary, state.Entities.Reverse(), state.Zones.Reverse(), state.RandomStreams.Reverse(), state.RandomAliases.Reverse(), state.Frames);
Check(SnapshotCodec.Encode(reordered).SequenceEqual(bytes), "Unordered container iteration must not alter identity.");
var bad = restored.Fork(); bad.Entities[5] = bad.Entities[5].WithField("dangling", StateValue.Reference(999999));
Reject<ArgumentException>(() => bad.Build(), "dangling entity reference");
bad = restored.Fork(); bad.RandomAliases["draw"] = 100;
Reject<ArgumentException>(() => bad.Build(), "dangling random stream");
bad = restored.Fork(); bad.Zones.Add(new CardZone(5, CardZoneKind.Hand, new long[] { 6 }));
Reject<ArgumentException>(() => bad.Build(), "non-card zone member");
var repeatedZone = restored.Fork(); repeatedZone.Zones.Add(new CardZone(5, CardZoneKind.Hand, new long[] { 100, 100 }));
var repeatedBytes = SnapshotCodec.Encode(repeatedZone.Build());
Check(SnapshotCodec.Decode(repeatedBytes).Zones.Single(x => x.Kind == CardZoneKind.Hand).Cards.SequenceEqual(new long[] { 100, 100 }), "Native zone occurrences retain repeated physical references.");
var legacyBytes = (byte[])bytes.Clone(); legacyBytes[4] = 1; legacyBytes[5] = 0;
var legacyState = SnapshotCodec.Decode(legacyBytes, out var legacyVersion);
Check(legacyVersion == 1 && SnapshotCodec.Encode(legacyState)[4] == SnapshotCodec.Version && SnapshotCodec.SemanticFingerprint(legacyState, 1) != SnapshotCodec.SemanticFingerprint(legacyState), "Legacy diagnostics remain readable and new writes use the current protocol identity.");
foreach(var historicalVersion in new byte[]{2,3})
{
    var historical=(byte[])bytes.Clone();historical[4]=historicalVersion;var read=SnapshotCodec.Decode(historical,out var actualVersion);
    Check(actualVersion==historicalVersion&&SnapshotDiff.Compare(read,state).Count==0,"Historical v"+historicalVersion+" state retains its values and references.");
}
var wideState=state.Fork();wideState.Entities[5]=wideState.Entities[5].WithField("f-stack",StateValue.Float64Bits(unchecked((long)0x8000000000000000UL)));
var wideBytes=SnapshotCodec.Encode(wideState.Build());
Check(SnapshotCodec.Decode(wideBytes).Entities.Single(e=>e.Id==5).Fields["f-stack"].AsFloat64Bits()==long.MinValue,"Floating evaluation-stack cells retain signed zero.");
wideBytes[4]=2;Reject<InvalidDataException>(()=>SnapshotCodec.Decode(wideBytes),"v2 cannot falsely advertise floating evaluation-stack support");
var adventureState=state.Fork();adventureState.Boundary=DecisionBoundary.ExternalRandom;var adventureBytes=SnapshotCodec.Encode(adventureState.Build());
Check(SnapshotCodec.Decode(adventureBytes).Boundary==DecisionBoundary.ExternalRandom,"External entropy waits retain their distinct adventure boundary.");
adventureBytes[4]=3;Reject<InvalidDataException>(()=>SnapshotCodec.Decode(adventureBytes),"older readers cannot interpret a new adventure input boundary");
repeatedBytes[4] = 1;
Reject<InvalidDataException>(() => SnapshotCodec.Decode(repeatedBytes), "repeated occurrences cannot be mislabeled as the legacy protocol");
bad = restored.Fork(); bad.Entities.Remove(1);
Reject<ArgumentException>(() => bad.Build(), "missing adventure context");
var corrupted = (byte[])bytes.Clone(); corrupted[corrupted.Length - 1] ^= 1;
Reject<InvalidDataException>(() => SnapshotCodec.Decode(corrupted), "corrupt payload");
Reject<InvalidDataException>(() => SnapshotCodec.Decode(bytes.Take(bytes.Length - 1).ToArray()), "truncated state");
corrupted = (byte[])bytes.Clone(); corrupted[4] = 99;
Reject<InvalidDataException>(() => SnapshotCodec.Decode(corrupted), "foreign protocol");
bad = restored.Fork(); bad.Entities[5] = player.WithField("oversize", StateValue.Text(new string('x', 65537)));
Reject<InvalidDataException>(() => SnapshotCodec.Encode(bad.Build()), "oversized field must fail rather than truncate");
bad = restored.Fork();
var manyReferences = StateValue.References(Enumerable.Repeat(100L, 60000));
for (var i = 0; i < 5; i++) bad.Entities[5] = bad.Entities[5].WithField("references-" + i, manyReferences);
Reject<InvalidDataException>(() => SnapshotCodec.Encode(bad.Build()), "encoder and decoder enforce the same total item budget");
Reject<InvalidOperationException>(() => StateValue.Int64(1).AsInt32(), "numeric kinds are explicit");

var deadline = new DecisionDeadline(1000, 1000);
var ticket = new DecisionTicket(restored, deadline);
Check(deadline.RemainingMilliseconds(1199) == 1 && deadline.Expired(1200) && deadline.Expired(999), "Deadline includes the full 200 ms and fails closed on a clock reversal.");
Check(ticket.Check(restored, () => 1100, () => true) == CommitRejection.None, "A fresh legal decision can be committed.");
Check(ticket.Check(restored, () => 1100, () => false) == CommitRejection.IllegalAction, "Native legality is rechecked.");
Check(ticket.Check(branch, () => 1100, () => true) == CommitRejection.StateChanged, "A missed revision increment does not permit stale mechanics.");
var next = restored.Fork(); next.Execution = new ExecutionStamp("run", "battle", "control", 13);
Check(SnapshotCodec.SemanticFingerprint(next.Build()) == SnapshotCodec.SemanticFingerprint(restored) && ticket.Check(next.Build(), () => 1100, () => true) == CommitRejection.ExecutionChanged, "Cache identity and execution freshness are separate.");
var invoked = false;
Check(ticket.Check(restored, () => 1200, () => { invoked = true; return true; }) == CommitRejection.Expired && !invoked, "Expired work cannot reach a native commit probe.");
long advancingClock = 1199;
Check(ticket.Check(restored, () => advancingClock, () => { advancingClock = 1200; return true; }) == CommitRejection.Expired, "Time spent revalidating is part of the same decision deadline.");
Check(!AdventureLabels.TryGetTerminalLabel(OutcomeKind.BattleWon, out _) && !AdventureLabels.TryGetTerminalLabel(OutcomeKind.Interrupted, out _) && !AdventureLabels.TryGetTerminalLabel(OutcomeKind.UnsupportedRules, out _), "Battle wins, truncations and unsupported rules are not false adventure labels.");
Check(AdventureLabels.TryGetTerminalLabel(OutcomeKind.AdventureCleared, out var win) && win == 1 && AdventureLabels.TryGetTerminalLabel(OutcomeKind.AdventureDefeated, out var loss) && loss == 0, "Only actual adventure terminals have value labels.");
Check(SnapshotDiff.Compare(restored, next.Build()).Count == 0, "Diff ignores execution metadata but retains mechanical state.");
Check(SnapshotDiff.Compare(restored, branch).Contains("entity/5/field/hp"), "Diff identifies the changed mechanical field.");
var absentVsZero = restored.Fork(); absentVsZero.Entities[5] = player.WithField("missing", StateValue.Int32(0));
Check(SnapshotDiff.Compare(restored, absentVsZero.Build()).Contains("entity/5/field/missing"), "Absent is not zero in state comparison.");
var suiteFailures=new List<string>();
var executedSuites = new List<string>();
void RunSuite(string name,Func<int> execute)
{
    if(args.Length>0&&!args.Contains(name))return;
    executedSuites.Add(name);
    try{var count=execute();assertions+=count;Console.WriteLine(name+": passed "+count);}
    catch(Exception error){suiteFailures.Add(name+": "+error);Console.Error.WriteLine(name+": FAILED "+error.Message);}
}
RunSuite("CaptureBehaviorTests", () => CaptureBehaviorTests.Run());
RunSuite("AtomicBranchTests", () => AtomicBranchTests.Run());
RunSuite("MechanicalSurfaceTests", () => MechanicalSurfaceTests.Run());
RunSuite("AsyncProjectionTests", () => AsyncProjectionTests.Run());
RunSuite("PresentationFenceTests", () => PresentationFenceTests.Run());
RunSuite("EventKernelTests", () => EventKernelTests.Run());
RunSuite("ComplexSkillTests", () => ComplexSkillTests.Run());
RunSuite("RulePrimitiveTests", () => RulePrimitiveTests.Run());
RunSuite("NativeNumberGoldenTests", () => NativeNumberGoldenTests.Run());
RunSuite("BuffLifecycleTests", () => BuffLifecycleTests.Run());
RunSuite("TargetRuleTests", () => TargetRuleTests.Run());
RunSuite("VitalRuleTests", () => VitalRuleTests.Run());
RunSuite("BattleEndTests", () => BattleEndTests.Run());
RunSuite("ActorValueTests", () => ActorValueTests.Run());
RunSuite("CilCompilerTests", () => CilCompilerTests.Run(restored));
RunSuite("NativeCilGoldenTests", () => NativeCilGoldenTests.Run(restored));
RunSuite("CilHeapTests", () => CilHeapTests.Run(restored));
RunSuite("CommonApiRepairTests", () => CommonApiRepairTests.Run(restored));
RunSuite("FourthRepairTests", () => FourthRepairTests.Run(restored));
RunSuite("FifthRepairTests", () => FifthRepairTests.Run(restored));
RunSuite("RuleArchiveCapacityTests", () => RuleArchiveCapacityTests.Run());
RunSuite("IdleCheckpointTests", () => IdleCheckpointTests.Run());
RunSuite("CilClosureCompilerTests", () => CilClosureCompilerTests.Run(restored));
RunSuite("CilEventBindingTests", () => CilEventBindingTests.Run(restored));
RunSuite("CilCapturedHeapTests", () => CilCapturedHeapTests.Run(restored));
RunSuite("EventContinuationTests", () => EventContinuationTests.Run(restored));
RunSuite("BuffProgramTests", () => BuffProgramTests.Run(restored));
RunSuite("DeferredScopeTests", () => DeferredScopeTests.Run(restored));
RunSuite("RoleWatcherTests", () => RoleWatcherTests.Run(restored));
RunSuite("ActionContinuationTests", () => ActionContinuationTests.Run(restored));
RunSuite("NativeCommandQueueTests", () => NativeCommandQueueTests.Run(restored));
RunSuite("NativeIntegerMapTests", () => NativeIntegerMapTests.Run(restored));
RunSuite("VitalContinuationTests", () => VitalContinuationTests.Run());
RunSuite("IntentHeapTests", () => IntentHeapTests.Run());
RunSuite("ScriptDefenceContinuationTests", () => ScriptDefenceContinuationTests.Run());
RunSuite("LifecycleContinuationTests", () => LifecycleContinuationTests.Run());
RunSuite("NativeDelayTests", () => NativeDelayTests.Run());
RunSuite("PlayerLoopScenario", () => AuraToolsBattleProbe.PlayerLoopScenario.Verify(VitalRuleTests.CreateSnapshot()));
RunSuite("ContinuationQueueScenario", () => AuraToolsBattleProbe.ContinuationQueueScenario.Verify(VitalRuleTests.CreateSnapshot()));
RunSuite("AsyncRuleScenario", () => AuraToolsBattleProbe.AsyncRuleScenario.Verify(VitalRuleTests.CreateSnapshot()));
RunSuite("TaskCompletionScenario", () => AuraToolsBattleProbe.TaskCompletionScenario.Verify(VitalRuleTests.CreateSnapshot()));
RunSuite("GuardedCallTests", () => GuardedCallTests.Run());
RunSuite("AsyncFailureTests", () => AsyncFailureTests.Run());
RunSuite("WaitUntilScenario", () => AuraToolsBattleProbe.WaitUntilScenario.Verify(VitalRuleTests.CreateSnapshot()));
RunSuite("WhenAnyScenario", () => AuraToolsBattleProbe.WhenAnyScenario.Verify(VitalRuleTests.CreateSnapshot()));
RunSuite("TaskPoolScenario", () => AuraToolsBattleProbe.TaskPoolScenario.Verify(VitalRuleTests.CreateSnapshot()));
RunSuite("RuleMachineScenario", () => AuraToolsBattleProbe.RuleMachineScenario.Verify(restored));
RunSuite("RuleArchiveScenario", () => AuraToolsBattleProbe.RuleArchiveScenario.Verify());
RunSuite("DifficultyScenario", () => AuraToolsBattleProbe.DifficultyScenario.Verify(restored));
RunSuite("RetrievalProgramScenario", () => AuraToolsBattleProbe.RetrievalProgramScenario.Verify(restored));
var reportPath = Environment.GetEnvironmentVariable("AURA_TEST_REPORT");
if (!string.IsNullOrWhiteSpace(reportPath))
{
    var report = new { kind = "battle-core-behavior-tests", success = suiteFailures.Count == 0, assertions, suites = executedSuites, failures = suiteFailures, qualified = false };
    File.WriteAllText(reportPath, System.Text.Json.JsonSerializer.Serialize(report, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
}
if(suiteFailures.Count!=0)throw new InvalidOperationException(string.Join("\n",suiteFailures));
Console.WriteLine($"AuraToolsExp.BattleCore passed: {assertions} assertions; synthetic snapshot {state.Entities.Count} entities / {bytes.Length} bytes. No native rule or inference performance qualification is implied.");
