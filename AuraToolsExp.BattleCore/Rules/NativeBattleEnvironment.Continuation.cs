using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class NativeActionSession
{
    private readonly NativeBattleEnvironment environment;
    private EventRuleMachine machine;
    private bool complete;
    private readonly DecisionBoundary finalBoundary;
    private readonly bool allowsPendingCommands;
    internal NativeActionSession(NativeBattleEnvironment environment, EventRuleMachine machine, DecisionBoundary finalBoundary = DecisionBoundary.Action, bool allowsPendingCommands = false)
    { this.environment = environment; this.machine = machine; this.finalBoundary = finalBoundary; this.allowsPendingCommands = allowsPendingCommands; }
    public SelectionPrompt? PendingChoice => machine.PendingChoice;
    public IReadOnlyList<NativeCoroutineChoice> PendingCoroutineChoices => machine.CoroutineChoices;
    public long RootCoroutine => machine.RootTask;
    public NativeTaskStatus? RootCoroutineStatus
    {
        get
        {
            if (machine.RootTask == 0) return null;
            var state = machine.Snapshot().Fork();
            return NativeTaskCompletion.Status(state, machine.RootTask, NativeTaskCompletion.Version(state, machine.RootTask));
        }
    }
    public StateValue? ReturnValue => machine.ReturnValue;
    public bool HasPendingCommands => NativeCommandQueue.Read(machine.Snapshot().Fork()).Count != 0;
    public IReadOnlyList<string> Faults => machine.Faults;
    [Obsolete("Use StartFramePhase with a sampled NativeFrameClock; a whole world has no single millisecond wake-up.")]
    public int? NextDelayMilliseconds
    {
        get { var snapshot = machine.Snapshot().Fork(); var pending = NativeTimedWork.Read(snapshot); return pending.Count == 0 ? null : pending.Min(id => snapshot.Entities[id].Fields["remainingMilliseconds"].AsInt32()); }
    }
    public IReadOnlyList<string> Trace
    {
        get
        {
            if (!complete || machine.ReturnValue == null) return Array.Empty<string>();
            if (machine.ReturnValue.Kind != StateValueKind.ReferenceList && machine.ReturnValue.Kind != StateValueKind.Text) return Array.Empty<string>();
            var state = machine.Snapshot(); var text = machine.ReturnValue.Kind == StateValueKind.ReferenceList
                ? string.Concat(machine.ReturnValue.AsReferences().Select(id => state.Entities.Single(e => e.Id == id).Fields["text"].AsText())) : machine.ReturnValue.AsText();
            return text.Split(new[] { '\n' }, StringSplitOptions.RemoveEmptyEntries);
        }
    }
    public RuleAdvanceResult Advance(int budget, Func<bool>? deadline = null)
    { var result = machine.Advance(budget, deadline); complete = result.Kind == RuleAdvanceKind.Completed; return result; }
    public void Resume(long prompt, SelectionEndReason reason, IEnumerable<long> selected) => machine.Resume(prompt, reason, selected);
    public NativeActionSession Fork() => complete ? throw new InvalidOperationException("Start a new action from the completed state.") : environment.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(Snapshot())), finalBoundary);
    public BattleSnapshot Snapshot()
    {
        var snapshot = machine.Snapshot(); if (!complete) return snapshot;
        var state = snapshot.Fork(); state.Boundary = NativeTimedWork.Read(state).Count == 0 && !NativeCoroutineState.HasBlockingWork(state) ? finalBoundary : DecisionBoundary.PostAction;
        var battle = state.Entities.Values.Single(e => e.Kind == EntityKind.Battle);
        if (battle.Fields.TryGetValue("flow/terminalRequests", out var requests) && requests.AsReferences().Count > 0) state.Boundary = DecisionBoundary.PostAction;
        if (battle.Fields.ContainsKey("flow/terminal") && !NativeCoroutineState.HasBlockingWork(state) && NativeCommandQueue.Read(state).Count == 0) state.Boundary = DecisionBoundary.BattleSettlement;
        var adventure=state.Entities.Values.Single(e=>e.Kind==EntityKind.Adventure);
        if(adventure.Fields.TryGetValue(NativeAdventureContract.Admitted,out var adventureAdmitted)&&adventureAdmitted.AsBoolean())state.Boundary=NativeAdventureContract.Boundary(state);
        else if (battle.Fields.TryGetValue("flow/admitted", out var admitted) && admitted.AsBoolean()) state.Boundary = NativeBattleBoundary.Read(state);
        if ((!allowsPendingCommands || state.Boundary == DecisionBoundary.Action) && NativeCommandQueue.Read(state).Count != 0) throw new InvalidOperationException("A completed action still owns command obligations.");
        NativeSnapshotReachability.Collect(state);
        return state.Build();
    }
}

public sealed partial class NativeBattleEnvironment
{
    private IEnumerable<KeyValuePair<string, RulePrimitive>> ActionBindings => new[] { "prepare", "commit", "pay", "no-power", "player", "late", "repeats", "repeat-more", "presentation", "commit-finish", "view-owner", "finish", "throw-begin", "throw-zone", "throw-finish", "executor", "script", "event-name", "event-payload",
        "command-next", "command-apply", "resolve-next", "afterhit-next", "alive", "destroy-next", "refresh-needed", "refresh-start", "refresh-at", "pending-work", "frame-finish", "frame-begin", "frame-trace-finish", "pre-use", "callback-plan", "callback-burn", "callback-remove", "callback-remove-card", "normal-use", "blocked-use", "post-use" }
        .Select(key => new KeyValuePair<string, RulePrimitive>("native.action." + key, (s, a) => new NativeBattleEnvironment(s, this).ActionStep(key, a)));
    private KeyValuePair<string, RulePrimitive>[] AllBindings => NativeScalarPrimitives.All.Concat(NativeDifficultyPrograms.Primitives).Concat(NativeScriptCombatPrimitives.Bind(s => new NativeBattleEnvironment(s, this)))
        .Concat(new NativeBuffRuntime(buffCatalogue, this).Bindings).Concat(new NativeScriptBuffRuntime(buffCatalogue, buffTransport).Bindings).Concat(buffTransport.Bindings).Concat(NativeRoleWatchers.Bindings)
        .Concat(NativeVitalRuntime.Bind(s => new NativeBattleEnvironment(s, this))).Concat(NativeHitRuntime.Bind(s => new NativeBattleEnvironment(s, this)))
        .Concat(NativeScriptDamageRuntime.Bind(s => new NativeBattleEnvironment(s, this))).Concat(NativeScriptDefenceRuntime.Bind(s => new NativeBattleEnvironment(s, this)))
        .Concat(NativeLifecycleRuntime.Bind(s => new NativeBattleEnvironment(s, this))).Concat(NativeAsyncPrograms.Bind(id => programs[id])).Concat(EnemyDeathBindings).Concat(IntentBindings).Concat(ActionBindings)
        .Concat(FlowBindings).Concat(TurnBindings).Concat(TurnCardBindings).Concat(TerminalBindings).Concat(EnemySpawnBindings).Concat(PresentationFinishBindings).Concat(AmbientBindings).Concat(NativePresentationTimeline.Bindings).Concat(NativeUnityCoroutineQueue.Bindings).Concat(SkillBindings).Concat(SkillEffectBindings).Concat(CardScriptBindings).Concat(NativeDiceRuntime.Bindings).Concat(NativeCollections.Bindings).Concat(ExtensionBindings).Concat(ComplexCardBindings).Concat(TargetFlowBindings).Concat(CardObjectBindings).Concat(PayloadBindings).Concat(RoleApiBindings).Concat(P3OperationBindings).Concat(HandSelectionBindings).Concat(RewardBindings).Concat(AdventureBindings).Concat(AdventureScriptBindings).Concat(AdventureUiBindings).Concat(BattleEntryBindings).Concat(AdventureStorageBindings).Concat(AdventureRecoveryBindings).ToArray();
    public NativeActionSession Start(long card, long target) => new(this, EventRuleMachine.StartProgram(state.Build(), CapturedEventRegistry.ReadAll(state), programSet,
        NativeActionPrograms.Prefix + "play", player, new[] { StateValue.Reference(card), StateValue.Reference(target) }, AllBindings));
    public NativeActionSession Restore(BattleSnapshot snapshot) => Restore(snapshot, RestoredBoundary(snapshot));
    public NativeActionSession Restore(BattleSnapshot snapshot, DecisionBoundary finalBoundary)
    {
        if (finalBoundary != RestoredBoundary(snapshot)) throw new InvalidOperationException("A restored operation cannot change its decision-boundary contract.");
        var root = snapshot.Frames[1].Program.Split('#')[0];
        var coroutine = snapshot.Frames[0].Locals.TryGetValue("rootTask", out var task) && task.AsReference() != 0;
        return new(this, EventRuleMachine.Restore(snapshot, programSet, AllBindings), finalBoundary,
            coroutine || finalBoundary == DecisionBoundary.AdventureTransition || root == NativeFrameSchedule.Program.Id || root == NativeBattleFlowPrograms.Prefix + "phase" || root == NativeCoroutinePrograms.Select.Id || NativeSkillPrograms.Framework.Any(p => p.Id == root));
    }
    private static DecisionBoundary RestoredBoundary(BattleSnapshot snapshot)
    {
        if (snapshot.Frames.Count < 2) throw new InvalidOperationException("No saved battle operation root.");
        var root = snapshot.Frames[1].Program.Split('#')[0];
        if (snapshot.Frames[0].Locals.TryGetValue("rootTask", out var rootTask) && rootTask.AsReference() != 0) return DecisionBoundary.PostAction;
        if (root == NativeActionPrograms.Prefix + "play") return DecisionBoundary.Action;
        if (root == NativeAdventurePrograms.Prefix + "choose" || root == NativeAdventurePrograms.Prefix + "progress" ||
            root == NativeAdventurePrograms.Prefix + "battle-settlement" || root == NativeAdventurePrograms.Prefix + "request-fight")
            return DecisionBoundary.AdventureTransition;
        if (root == NativeCoroutinePrograms.Select.Id || root == NativeBattleFlowPrograms.Prefix + "phase") return DecisionBoundary.PostAction;
        if (NativeSkillPrograms.Framework.Any(p => p.Id == root)) return DecisionBoundary.PostAction;
        if (NativeAsyncPrograms.All.Any(p => p.Id == root) || NativeP2Programs.All.Any(p => p.Id == root)) return DecisionBoundary.PostAction;
        if (root == NativeActionPrograms.Prefix + "hit-and-drain" || root == NativeActionPrograms.Prefix + "advance-time-and-drain" || root == NativeActionPrograms.Prefix + "state-and-drain" || NativeIntentPrograms.All.Any(p => p.Id == root)) return DecisionBoundary.PostAction;
        throw new NotSupportedException("Unknown saved operation boundary: " + root);
    }
    public NativeActionSession StartHit(BattleSnapshot source, long owner, int amount, string damageType, string sourceDefinition, string sourceUnit) => new(this,
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeActionPrograms.Prefix + "hit-and-drain", owner,
            new[] { StateValue.Reference(owner), StateValue.Int32(amount), StateValue.Text(damageType), StateValue.Text(sourceDefinition), StateValue.Text(sourceUnit) }, AllBindings), DecisionBoundary.PostAction);
    [Obsolete("Reimport a world and use StartFramePhase. Legacy timer snapshots are diagnostic-only.")]
    public NativeActionSession AdvanceTime(BattleSnapshot source, int elapsedMilliseconds) => throw new NotSupportedException("The callback-fence clock is retired. Reimport a world and advance its sampled native frame phases.");
    /// <summary>Only admitted, fully bound runner/queue graphs may be advanced; a diagnostic inventory is not admission.</summary>
    public NativeActionSession StartAsyncTick(BattleSnapshot source, long queue, NativeFrameClock clock, bool continuationQueue) => new(this,
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet,
            NativeAsyncPrograms.Prefix + (continuationQueue ? "yield-tick" : "runner-tick"), queue,
            new[] { StateValue.Reference(queue), StateValue.Int32(clock.Frame), StateValue.Float32(clock.DeltaTime), StateValue.Float32(clock.UnscaledDeltaTime) }, AllBindings), DecisionBoundary.PostAction);
    public NativeActionSession StartStateChange(BattleSnapshot source, long owner, long value) => new(this,
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeActionPrograms.Prefix + "state-and-drain", owner,
            new[] { StateValue.Reference(owner), StateValue.Int64(value) }, AllBindings), DecisionBoundary.PostAction);
    public NativeActionSession StartCancellation(BattleSnapshot source, long cancellation, bool throwOnFirstException = false) => new(this,
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeCancellationPrograms.Prefix + "cancel", cancellation,
            new[] { StateValue.Reference(cancellation), StateValue.Boolean(throwOnFirstException) }, AllBindings), DecisionBoundary.PostAction);
    public NativeActionSession StartCoroutine(BattleSnapshot source, string program, long owner, IReadOnlyList<StateValue> arguments, StateValue? defaultResult = null, bool blocksDecision = true, NativeCoroutineDomain domain = NativeCoroutineDomain.Inline) => new(this,
        EventRuleMachine.StartTask(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, program, owner, arguments, defaultResult ?? StateValue.Reference(0), AllBindings, blocksDecision, domain), DecisionBoundary.PostAction, true);
    public NativeActionSession ResumeCoroutineChoice(BattleSnapshot source, long task, long prompt, SelectionEndReason reason, IEnumerable<long> selected) => new(this,
        EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(source.Fork()), programSet, NativeCoroutinePrograms.Select.Id, task,
            new[] { StateValue.Reference(task), StateValue.Int64(prompt), StateValue.Int32((int)reason), StateValue.References(selected) }, AllBindings), DecisionBoundary.PostAction, true);
    public NativeActionSession StartFramePhase(BattleSnapshot source, string phase, long tick, NativeFrameClock clock)
    {
        var branch = source.Fork(); var root = branch.Entities[battle];
        var elapsed = clock.Frame > root.Fields["clock/frame"].AsInt32();
        var scaled = clock.ScaledTime ?? root.Fields["clock/scaledTime"].AsFloat32() + (elapsed ? clock.DeltaTime : 0);
        var unscaled = clock.UnscaledTime ?? root.Fields["clock/unscaledTime"].AsFloat32() + (elapsed ? clock.UnscaledDeltaTime : 0);
        var schedule = NativeFrameSchedule.Find(branch);
        return new(this, EventRuleMachine.StartProgram(source, CapturedEventRegistry.ReadAll(branch), programSet, NativeBattleFlowPrograms.Prefix + "phase", schedule,
            new[] { StateValue.Reference(schedule), StateValue.Text(phase), StateValue.Int64(tick), StateValue.Int32(clock.Frame), StateValue.Float32(clock.DeltaTime), StateValue.Float32(clock.UnscaledDeltaTime), StateValue.Float32(scaled), StateValue.Float32(unscaled) }, AllBindings), DecisionBoundary.PostAction, true);
    }
    public NativeActionSession StartDeferredContinuation(BattleSnapshot source, long owner, string callback, long runner, long pool, NativeDelayKind kind, float seconds = 0, int frames = 0, long cancellation = 0, long cancelledPool = 0)
    {
        if (!programs.TryGetValue(callback, out var target) || target.Parameters.Count != 1) throw new NotSupportedException("Deferred continuation must be a frozen one-owner program.");
        return StartCoroutine(source, NativeCoroutinePrograms.Deferred.Id, owner,
            new[] { StateValue.Reference(owner), StateValue.Symbol(callback), StateValue.Reference(runner), StateValue.Reference(pool), StateValue.Int32((int)kind), StateValue.Float32(seconds), StateValue.Int32(frames), StateValue.Reference(cancellation), StateValue.Reference(cancelledPool) });
    }
    public NativeActionResult Play(long card, long target)
    {
        var session = Start(card, target); var progress = session.Advance(16384);
        if (progress.Kind == RuleAdvanceKind.BudgetIncomplete) throw new RuleBudgetExceededException();
        if (progress.Kind != RuleAdvanceKind.Completed) throw new NotSupportedException("Action did not complete: " + progress.Kind + ":" + progress.Detail);
        return new NativeActionResult(session.Snapshot(), session.Trace.ToArray());
    }
    private bool PrepareAction(long card, long target)
    {
        if (state.Entities[battle].Fields.TryGetValue("flow/admitted", out var admitted) && admitted.AsBoolean() && NativeBattleBoundary.Read(state) != DecisionBoundary.Action)
            throw new NotSupportedException("The admitted world has not reached its next player decision.");
        if (NativeCoroutineState.HasBlockingWork(state)) throw new NotSupportedException("A mechanical coroutine or pending choice still owns this decision boundary.");
        if (state.Entities[battle].Fields.TryGetValue("flow/terminalRequests", out var terminal) && terminal.AsReferences().Count > 0) throw new NotSupportedException("An authoritative terminal command is pending delivery.");
        if (state.Frames.Count != 0 || Field(battle, "fight/fightType").AsInt64() != 3 || !Bool(interaction, "card/canUse") || Bool(interaction, "ui/InIEn")) throw new NotSupportedException("Action requires a ready player decision boundary.");
        foreach (var queue in new[] { "eventList", "targetList", "processingEventList", "processingTargetList" })
            if (Int(battle, "pending/" + queue + "/count") != 0) throw new NotSupportedException("Pending native commands need a continuation adapter.");
        if (Int(battle, "pending/dirtyStatusSync/count") != 0 || Int(battle, "achievement/inFlightUses") != 0 ||
            !Bool(battle, "action/nativeUseHooksExact") || Int(battle, "action/useCheckerCount") != 2 || Int(battle, "action/useCallbackCount") != 5 || Int(battle, "action/routerGameplaySubscribers") != 0)
            throw new NotSupportedException("Active callbacks or in-flight work exceed the basic action profile.");
        if (!Bool(battle, "network/serverActive") || !Bool(battle, "network/playerIsServer")) throw new NotSupportedException("Basic actions require local server authority.");
        if (Field(player, "status/_state").AsInt64() != 0) throw new NotSupportedException("Player lifecycle requires an active actor.");
        if (NativeCommandQueue.Read(state).Count != 0) throw new NotSupportedException("An earlier command continuation must drain before starting a new action.");
        var hand = Cards(CardZoneKind.Hand);
        if (hand.Count(c => c == card) != 1 || !Bool(card, "hand/enabled") || Bool(card, "hand/hasUse")) throw new NotSupportedException("Card is not an unambiguous ready native hand item.");
        RequireCardCallbackTags(card);
        var definition = Definition(card); var basis = (string?)definition["Expend"] ?? throw new NotSupportedException("Missing native cost.");
        if (NativeCilPrimitives.TryRead(state.Entities[card], "Usable", out var usable) && NativeCilPrimitives.Text(usable) == "0") throw new NotSupportedException("Native usable checker rejects the card.");
        var checkedCost = Math.Max(0, unchecked(NativeCombatNumbers.UncheckedInt((double)(float)int.Parse(basis, culture) * Dynamic(player, "CardCost", 1))
            + Variable(card, "TotalExCost") + Variable(card, "ExCost") + Variable(card, "OnceExCost")));
        var cost = Math.Max(0, unchecked(Math.Min(NativeCombatNumbers.UncheckedInt((double)(float)int.Parse(basis, culture) * Dynamic(player, "CardCost", 1)), 4)
            + Variable(card, "TotalExCost") + Variable(card, "ExCost") + Variable(card, "OnceExCost")));
        if (checkedCost > Int(player, "player/curPowerCount")) throw new NotSupportedException("Native affordability checker rejects the card.");
        var executor = Ref(card, "executor");
        if (state.Entities[adventure].Fields.ContainsKey("role/enchantment/" + Field(card, "vars/InstanceID").AsText()) && !state.Entities[card].Fields.ContainsKey("hand/enchantmentExecutor")) throw new NotSupportedException("Recapture the card view's enchantment executor identity.");
        if (Ref(executor, "Self") != player) throw new NotSupportedException("The hand executor has a different owner.");
        var attack = NativeCardControllers.Existing(state, card) == "AttackCardItem";
        if (target == 0 || !state.Entities.ContainsKey(target) || Bool(target, "status/destroyed") || !Bool(target, "status/componentEnabled") ||
            !(Bool(target, "unit/isFightPlayer") || Bool(target, "unit/isOtherPlayer") || Bool(target, "unit/isOtherObj") && Int(target, "status/curHp") > 0)) throw new NotSupportedException("The native card target is unavailable.");
        if (attack && target == player && (!NativeCilPrimitives.TryRead(state.Entities[card], "CanSelf", out var canSelf) || canSelf.AsText() == "False")) throw new InvalidOperationException("This native attack card cannot target its owner.");
        if (!attack && target != Field(battle, "roster/enemies").AsReferences().FirstOrDefault()) throw new NotSupportedException("A common card uses its native default target.");
        RemoveFields(battle, k => k.StartsWith(Prefix, StringComparison.Ordinal));
        Write(battle, Prefix + "afterHit", StateValue.References(Array.Empty<long>())); Write(battle, Prefix + "dirty", StateValue.References(Array.Empty<long>()));
        var previousLast = Ref(battle, "action/lastCard");
        Write(executor, "Target", StateValue.Reference(target));
        Write(battle, Prefix + "cost", StateValue.Int32(cost)); Write(battle, Prefix + "attack", StateValue.Boolean(attack)); Write(battle, Prefix + "previousLast", StateValue.Reference(previousLast));
        return ((string?)definition["InitScript"] ?? "").Contains("Damage");
    }
    private StateValue? ActionStep(string step, IReadOnlyList<StateValue> args)
    {
        long Card() => args[0].AsReference();
        switch (step)
        {
            case "prepare": return StateValue.Boolean(PrepareAction(Card(), args[1].AsReference()));
            case "commit":
                var recycle=CardTag(Card(),"Recycle");if(!Bool(battle,Prefix+"attack"))Write(Card(),"hand/hasUse",StateValue.Boolean(!recycle));
                if(!recycle){var hand = Cards(CardZoneKind.Hand); hand.Remove(Card()); Zone(CardZoneKind.Hand, hand); var wait = Cards(CardZoneKind.InPlay); wait.Add(Card()); Zone(CardZoneKind.InPlay, wait);}return null;
            case "pay":
                var cost = Int(battle, Prefix + "cost"); Write(player, "player/curPowerCount", StateValue.Int32(Math.Max(0, Int(player, "player/curPowerCount") - cost)));
                Write(battle, "player/TotalCost", StateValue.Int32(unchecked(Int(battle, "player/TotalCost") + cost))); return StateValue.Boolean(cost > 0);
            case "no-power": return StateValue.Boolean(Int(player, "player/curPowerCount") <= 0);
            case "pre-use": Write(Card(),"hand/hasUse",StateValue.Boolean(!CardTag(Card(),"Recycle")));if (!Bool(battle, Prefix + "attack")) NativeCilPrimitives.Write(state, Card(), "OnceExCost", StateValue.Text("0")); return null;
            case "callback-plan":
                RequireCardCallbackTags(Card());
                Write(battle, Prefix + "callbackBurn", StateValue.Boolean(CardTag(Card(), "Burnout")));
                Write(battle, Prefix + "callbackRemove", StateValue.Boolean(CardTag(Card(), "Fragmented") || NativeCilPrimitives.TryRead(state.Entities[Card()], "NeedRemove", out var needRemove) && needRemove.AsText() == "True"));
                var burn=Bool(battle,Prefix+"callbackBurn");var remove=Bool(battle,Prefix+"callbackRemove");var instant=CardTag(Card(),"Instant");var returning=CardTag(Card(),"Ouroboros")&&!burn&&!remove;
                Write(battle,Prefix+"callback/burn",StateValue.Boolean(burn));Write(battle,Prefix+"callback/remove",StateValue.Boolean(remove));Write(battle,Prefix+"callback/instant",StateValue.Boolean(instant));Write(battle,Prefix+"callback/combo",StateValue.Boolean(!instant&&CardTag(Card(),"Combo")));Write(battle,Prefix+"callback/return",StateValue.Boolean(returning));Write(battle,Prefix+"callback/throw",StateValue.Boolean(!burn&&!remove&&!returning&&!CardTag(Card(),"Recycle")));return null;
            case "normal-use":return StateValue.Boolean(!Bool(battle,Prefix+"callback/instant"));
            case "blocked-use":Write(Card(),"hand/hasUse",StateValue.Boolean(false));return null;
            case "post-use":Write(interaction,"card/ExUseCount",StateValue.Int32(0));Write(Card(),"hand/draging",StateValue.Boolean(false));if(Bool(battle,Prefix+"attack")&&!Bool(battle,Prefix+"callback/instant"))Write(battle,"action/lastCard",args[0]);return null;
            case "callback-burn": return Field(battle, Prefix + "callbackBurn");
            case "callback-remove": return Field(battle, Prefix + "callbackRemove");
            case "callback-remove-card": foreach (var zone in new[] { CardZoneKind.PermanentDeck, CardZoneKind.Reserve }) { var cards = Cards(zone); cards.Remove(Card()); Zone(zone, cards); } return null;
            case "player": return StateValue.Reference(player);
            case "late": return StateValue.Boolean(state.Entities[adventure].Fields.TryGetValue(NativeDifficultyPrograms.GameVarPrefix + "LateThrow", out var value) && bool.TryParse(value.AsText(), out var enabled) && enabled);
            case "repeats":
                var card = Card(); var attack = Bool(battle, Prefix + "attack");
                var repeats = unchecked(NativeCombatNumbers.UncheckedInt(Dynamic(player, "UseCount", 1)) + Int(interaction, "card/ExUseCount") + Variable(card, "ExUseCount"));
                Write(interaction, "card/UseCount", StateValue.Int32(repeats));
                if (attack) { Write(interaction, "card/ExUseCount", StateValue.Int32(0)); NativeCilPrimitives.Write(state, card, "OnceExCost", StateValue.Text("0")); }
                Write(player, "status/dynamic/UseCount", StateValue.Float32(1)); Enqueue("DynamicVariableSync", player, new Dictionary<string, StateValue> { ["key"] = StateValue.Text("UseCount"), ["value"] = StateValue.Float32(1) });
                return StateValue.Int32(repeats);
            case "repeat-more": return StateValue.Boolean(args[0].AsInt32() < args[1].AsInt32());
            case "presentation":
                PresentAction(Card()); Write(interaction, "card/ExUseCount", StateValue.Int32(0)); return null;
            case "commit-finish":
                if(!Bool(battle,Prefix+"attack")||!Bool(battle,Prefix+"callback/instant"))Write(battle, "action/lastCard", args[0]);
                if (Ref(battle, Prefix + "previousLast") != Card())
                {
                    Write(battle, "achievement/noCardUsedThisFight", StateValue.Boolean(false)); var count = unchecked(Int(battle, "achievement/currentTurnPlayedCards") + 1);
                    Write(battle, "achievement/currentTurnPlayedCards", StateValue.Int32(count)); var key = "account/gain/achievement_play_30";
                    var old = state.Entities[adventure].Fields.TryGetValue(key, out var gain) ? gain.AsInt32() : 0;
                    if (old != -999) Write(adventure, key, StateValue.Int32(Math.Max(old, Math.Min(30, Math.Max(0, count)))));
                }
                Write(Ref(Card(), "executor"), "Target", StateValue.Reference(0)); return null;
            case "command-next": return StateValue.Reference(NativeCommandQueue.Read(state).FirstOrDefault());
            case "command-apply": ApplyCommand(Card()); return null;
            case "resolve-next":
                long dirtyOwner;
                while ((dirtyOwner = Take(Prefix + "dirty")) != 0)
                { var currentOwner = FindStatus(Id(dirtyOwner)); if (currentOwner != 0 && !Bool(currentOwner, "status/destroyed")) return StateValue.Reference(currentOwner); }
                return StateValue.Reference(0);
            case "frame-begin":
                if (state.Frames.Count != 0) throw new InvalidOperationException("Resume the active program before starting another native operation.");
                foreach (var queue in new[] { "eventList", "targetList", "processingEventList", "processingTargetList" })
                    if (Int(battle, "pending/" + queue + "/count") != 0) throw new NotSupportedException("Incoming native command queues require their captured continuation before a new operation.");
                if (Int(battle, "pending/dirtyStatusSync/count") != 0) throw new NotSupportedException("Pending native status synchronization has not reached its boundary.");
                Write(battle, Prefix + "afterHit", StateValue.References(System.Array.Empty<long>())); Write(battle, Prefix + "dirty", StateValue.References(System.Array.Empty<long>())); return null;
            case "frame-trace-finish":
                var pages = Field(battle, Prefix + "tracePages"); RemoveFields(battle, k => k.StartsWith(Prefix, System.StringComparison.Ordinal)); return pages;
            case "afterhit-next": return StateValue.Reference(Take(Prefix + "afterHit"));
            case "alive": return StateValue.Boolean(Field(Card(), "status/_state").AsInt64() != 2);
            case "destroy-next": return StateValue.Reference(state.Entities[battle].Fields.TryGetValue("rule/buff/destroy", out var destroy) ? destroy.AsReferences().FirstOrDefault() : 0);
            case "refresh-needed": return Field(battle, "ui/NeedUpdateCardMsg");
            case "refresh-start":
                Write(battle, "ui/NeedUpdateCardMsg", StateValue.Boolean(false));
                return StateValue.References(Cards(CardZoneKind.Hand).Concat(Field(battle, "skills").AsReferences().Select(id => Ref(id, "config")))
                    .Concat(Field(battle, "roster/enemies").AsReferences().SelectMany(id => Field(id, "intentCards").AsReferences().Select(intent => Ref(intent, "config")))));
            case "refresh-at": return StateValue.Reference(args[0].AsReferences()[args[1].AsInt32()]);
            case "pending-work": return StateValue.Boolean(NativeCommandQueue.Read(state).Count != 0 || Int(battle, "pending/targetList/count") != 0 || Field(battle, Prefix + "afterHit").AsReferences().Count != 0);
            case "frame-finish":
                NativeBuffPresentation.FinishAttachedEffects(state);
                foreach (var unit in Field(battle, "statusOrder").AsReferences()) if (state.Entities[unit].Fields.TryGetValue("buffBar/isDirty", out var dirty) && dirty.AsBoolean() ||
                    state.Entities[unit].Fields.TryGetValue("buffBar/statusDisplayDirty", out var displayDirty) && displayDirty.AsBoolean()) NativeBuffPresentation.Sort(state, unit, buffCatalogue);
                var draws = state.Entities[battle].Fields.TryGetValue(Prefix + "presentationUnityDraws", out var pendingDraws) ? pendingDraws.AsInt32() : 0;
                Write(battle, Prefix + "presentationUnityDraws", StateValue.Int32(0));
                for (var i = 0; i < draws; i++) _ = NativeCapturedRandom.UnityWord(state);
                Trace("boundary:frame-drained"); return null;
            case "view-owner": return StateValue.Int64(Bool(battle, Prefix + "callbackBurn") || Bool(battle, Prefix + "callbackRemove") || Bool(battle,Prefix+"callback/return") || CardTag(Card(),"Recycle") ? 0 : Field(Card(), "hand/viewIdentity").AsInt64());
            case "finish":
                if (!Bool(battle, Prefix + "callbackBurn") && !Bool(battle, Prefix + "callbackRemove") && !Bool(battle,Prefix+"callback/return") && !CardTag(Card(),"Recycle")) RemoveFields(Card(), k => k.StartsWith("hand/", StringComparison.Ordinal) || k.StartsWith("inPlay/", StringComparison.Ordinal));
                if(CardTag(Card(),"Recycle")&&state.Entities[Card()].Fields.ContainsKey("hand/hasUse"))Write(Card(),"hand/hasUse",StateValue.Boolean(false));
                var current = Cards(CardZoneKind.Hand); for (var i = 0; i < current.Count; i++) Write(current[i], "hand/index", StateValue.Int32(i));
                var trace = Field(battle, Prefix + "tracePages"); RemoveFields(battle, k => k.StartsWith(Prefix, StringComparison.Ordinal)); return trace;
            case "throw-begin":
                var remaining = Cards(CardZoneKind.Hand); remaining.Remove(Card()); Zone(CardZoneKind.Hand, remaining); var inPlay = Cards(CardZoneKind.InPlay); inPlay.Remove(Card()); Zone(CardZoneKind.InPlay, inPlay); return StateValue.Boolean(remaining.Count == 0);
            case "throw-zone":
                if (NativeCilPrimitives.TryRead(state.Entities[Card()], "HasBurn", out var burned) && burned.AsText() == "True") throw new NotSupportedException("Burning card lifecycle requires its binding.");
                var discard = Cards(CardZoneKind.Discard); discard.Add(Card()); Zone(CardZoneKind.Discard, discard); return null;
            case "executor": return Field(Card(), "executor");
            case "throw-finish": Trace("presentation:discard-card"); return null;
            case "script":
                var phase = args[1].AsText(); var program = "native:" + Field(Card(), "definitionId").AsText() + "/" + phase;
                if (!programs.ContainsKey(program))
                {
                    if (Definition(Card())[phase] == null && !state.Entities[Ref(Card(), "executor")].Fields.ContainsKey("program/" + phase) && !compiled.Contains("compiled:" + Field(Card(), "definitionId").AsText() + "_" + phase)) return StateValue.Text(NativeActionPrograms.Prefix + "empty");
                    throw new NotSupportedException("Unbound action content: " + program);
                }
                EnsureCached(Card(), phase); return StateValue.Text(program);
            case "event-name": return StateValue.Text(args[0].AsText() + Id(player));
            case "event-payload":
                var name = args[0].AsText(); var type = name == "Action" || name == "ActionAfter" ? "ActionData" : name == "CostPower" ? "PowerData" : "";
                Trace("event:" + name + Id(player) + ":" + type); if (type.Length == 0) return StateValue.Reference(0);
                var fields = new Dictionary<string, StateValue> { ["Id"] = StateValue.Text(Id(player)) };
                if (type == "ActionData")
                { var data = args[1].AsReference(); fields["data"] = args[1]; fields["dataId"] = Field(data, "definitionId"); fields["dataType"] = Field(data, "dataType"); fields["rawData"] = NativeCilPrimitives.TryRead(state.Entities[data], "RawData", out var raw) ? raw : StateValue.Text(""); }
                return StateValue.Reference(EventPayloadState.Allocate(state, new RuleEventPayload(type, new[] { type, "ISourceData", "System.ValueType", "System.Object" }, fields)));
            default: throw new NotSupportedException("Unbound action step: " + step);
        }
    }
    private long Take(string key)
    {
        var values = Field(battle, key).AsReferences(); if (values.Count == 0) return 0;
        var first = values[0]; Write(battle, key, StateValue.References(values.Skip(1))); return first;
    }
    private void RequireCardCallbackTags(long card)
    {
        var supported = new[] { "", "Retain", "Inherent", "Burnout", "Fragmented", "Eternal", "Nihility", "Froze", "Instant", "Combo", "Recycle", "Ouroboros" };
        if (!Bool(card, "tagsCached") || state.Entities[card].Fields.Keys.Any(k => k.StartsWith("cachedTag/", StringComparison.Ordinal) && !supported.Contains(k.Substring(10)))) throw new NotSupportedException("A card tag requires its native use-callback continuation.");
    }
}
