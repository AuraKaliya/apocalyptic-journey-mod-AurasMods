using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

internal sealed class AdventureTransitionComparison
{
    private readonly RuleArchiveCandidate rules;
    private readonly IReadOnlyDictionary<string, NativeDamageType> damage;
    private NativeAdventureDriver driver;

    internal AdventureTransitionComparison(BattleSnapshot start, RuleArchiveCandidate rules, IReadOnlyDictionary<string, NativeDamageType> damage)
    {
        this.rules = rules;
        this.damage = damage;
        driver = new NativeAdventureDriver(start, rules, damage);
    }

    internal int Instructions { get; private set; }

    internal BattleSnapshot Settle(JArray frames, JToken inputs)
    {
        var hits = ((JArray)inputs["hits"]!).ToLookup(hit => (int)hit["phaseIndex"]!);
        if (hits.Count == 0 || hits.Any(group => group.Key < 0 || group.Key >= frames.Count))
            throw new InvalidDataException("The native hit inputs are missing or outside the observed clock trace.");
        var settled = false;
        for (var i = 0; i < frames.Count; i++)
        {
            foreach (var hit in hits[i])
            {
                var snapshot = driver.Snapshot;
                var environment = new NativeBattleEnvironment(snapshot, rules, damage);
                var session = environment.StartHit(snapshot, (long)hit["unit"]!, (int)inputs["damage"]!, "Normal", "aura-fixture", (string)inputs["source"]!);
                var budget = Drain(session.Advance);
                if (session.Faults.Count != 0 || budget == 0) throw new InvalidOperationException(string.Join("\n", session.Faults));
                driver = new NativeAdventureDriver(session.Snapshot(), rules, damage);
            }
            Phase(frames[i]!);
            if (!settled && driver.Snapshot.Boundary == DecisionBoundary.BattleSettlement)
            {
                driver.BeginBattleSettlement();
                Drain(driver.Advance);
                settled = true;
            }
        }
        if (!settled || driver.Choices.Count(option => option.Operation == "reward-money") != 1)
            throw new InvalidOperationException("The continuous world did not reach victory rewards.");
        return driver.Snapshot;
    }

    internal BattleSnapshot InitializeNext(JArray frames, JToken inputs)
    {
        var close = driver.Choices.Single(option => option.Operation == "reward-close");
        driver.BeginChoice(close, ExternalChoiceAuthority.ObservedPlayer);
        Drain(driver.Advance);
        driver.BeginProgress();
        Drain(driver.Advance);
        var encounter = (int)inputs["encounterAt"]!;
        if (encounter < 0 || encounter >= frames.Count) throw new InvalidDataException("The next encounter has no observed clock interval.");
        for (var i = 0; i < frames.Count; i++)
        {
            if (i == encounter)
            {
                driver.BeginObservedEncounter((string)inputs["level"]!);
                Drain(driver.Advance);
                driver.BeginProgress();
                Drain(driver.Advance);
                var snapshot = driver.Snapshot;
                var role = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
                var request = role.Fields["adventure/entropyRequest"].AsReference();
                if (inputs["uiRandomState"] is JArray initialRandom)
                    driver.ProvideInitialSystemRandom(request, snapshot.Execution, initialRandom.Values<int>().ToArray());
                else
                    driver.ProvideRandomSeed(request, snapshot.Execution, (int)inputs["uiRandomSeed"]!, "observed-native-random-seed");
                driver.BeginProgress();
                Drain(driver.Advance);
            }
            Phase(frames[i]!);
        }
        return driver.Snapshot;
    }

    private void Phase(JToken sample)
    {
        float Float(string key) => StateValue.Float32Bits((int)sample[key]!).AsFloat32();
        driver.BeginFramePhase((string)sample["phase"]!, new NativeFrameClock((int)sample["frame"]!, Float("deltaBits"),
            Float("unscaledBits"), Float("scaledTimeBits"), Float("unscaledTimeBits")));
        Drain(driver.Advance);
    }

    private int Drain(Func<int, Func<bool>?, RuleAdvanceResult> advance)
    {
        var count = 0;
        while (true)
        {
            var step = advance(4096, null);
            count += step.Instructions;
            if (step.Kind == RuleAdvanceKind.Completed) break;
            if (step.Kind != RuleAdvanceKind.BudgetIncomplete || count > 200000)
            {
                var stack = string.Join(" -> ", driver.Snapshot.Frames.Select(frame => frame.Program.Split('#')[0] + "@" + frame.Instruction));
                throw new InvalidOperationException(step.Kind + ": " + step.Detail + (stack.Length == 0 ? "" : " [" + stack + "]"));
            }
        }
        Instructions += count;
        return count;
    }

    internal static JArray NextBattleDifferences(BattleSnapshot predicted, BattleSnapshot observed, ExecutionStamp prior)
    {
        Dictionary<string, string> Project(BattleSnapshot snapshot)
        {
            var role = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
            var battle = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Battle);
            var entities = snapshot.Entities.ToDictionary(entity => entity.Id);
            var player = entities[battle.Fields["localPlayer"].AsReference()];
            string Number(StateEntity entity, string field) => entity.Fields[field].AsInt32().ToString();
            string Config(long id) => entities[id].Fields["definitionId"].AsText();
            string Buffs(StateEntity unit) => string.Join("|", unit.Fields["buffs"].AsReferences().Select(id =>
                entities[id].Fields["BuffId"].AsText() + ":" + Number(entities[id], "level")));
            var result = new Dictionary<string, string>
            {
                ["run"] = snapshot.Execution.RunId,
                ["encounter"] = battle.Fields["fight/level"].AsText(),
                ["fight-type"] = battle.Fields["fight/fightType"].AsInt64().ToString(),
                ["can-use-card"] = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Interaction).Fields["card/canUse"].AsBoolean().ToString(),
                ["stage"] = role.Fields[NativeAdventureContract.Stage].AsText(),
                ["money"] = Number(role, "role/money"),
                ["gold-achievement"] = Number(role, "account/gain/achievement_gold_1"),
                ["burn-achievement"] = Number(role, "account/gain/achievement_burn_20"),
                ["burn-count"] = Number(battle, "achievement/burnedCardsThisBattle"),
                ["hp"] = Number(player, "status/curHp"),
                ["max-hp"] = Number(player, "status/maxHp"),
                ["shield"] = Number(player, "status/defend"),
                ["energy"] = Number(player, "player/curPowerCount"),
                ["buffs"] = Buffs(player),
                ["skills"] = string.Join("|", battle.Fields["skills"].AsReferences().Select(id => Config(entities[id].Fields["config"].AsReference())))
            };
            foreach (var zone in snapshot.Zones.Where(zone => zone.OwnerId == player.Id))
                result[zone.Kind.ToString()] = string.Join("|", zone.Cards.Select(card => entities[card].Fields["vars/InstanceID"].AsText()));
            result.TryAdd(CardZoneKind.Exhausted.ToString(), "");
            result["enemies"] = string.Join("|", battle.Fields["roster/enemies"].AsReferences().Select(id =>
            {
                var enemy = entities[id];
                var intents = string.Join(",", enemy.Fields["intentCards"].AsReferences()
                    .Select(intent => Config(entities[intent].Fields["config"].AsReference())));
                return Config(enemy.Fields["config"].AsReference()) + ":" + Number(enemy, "status/curHp") + ":" +
                    Number(enemy, "status/defend") + ":" + Buffs(enemy) + ":" + intents;
            }));
            foreach (var alias in snapshot.RandomAliases.Where(alias => alias.Key == "fight/ui" || alias.Key.StartsWith("fight/", StringComparison.Ordinal)))
                result["rng/" + alias.Key] = Convert.ToHexString(snapshot.RandomStreams.Single(stream => stream.Id == alias.Value).State.ToArray());
            return result;
        }
        var expected = Project(predicted);
        var actual = Project(observed);
        var diff = JArray.FromObject(expected.Keys.Union(actual.Keys).OrderBy(key => key, StringComparer.Ordinal)
            .Where(key => expected.GetValueOrDefault(key) != actual.GetValueOrDefault(key))
            .Select(key => new { key, predicted = expected.GetValueOrDefault(key), native = actual.GetValueOrDefault(key) }));
        if (predicted.Execution.BattleId == prior.BattleId || observed.Execution.BattleId == prior.BattleId)
            diff.Add(new JObject { ["key"] = "battle epoch", ["reason"] = "The prior battle ID was reused." });
        if (predicted.Boundary != DecisionBoundary.Action)
            diff.Add(new JObject { ["key"] = "next decision", ["predicted"] = predicted.Boundary.ToString(), ["native"] = "Action" });
        var finalEntities = predicted.Entities.ToDictionary(entity => entity.Id);
        var finalBattle = predicted.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        var currentPlayer = finalBattle.Fields["localPlayer"].AsReference();
        var currentDestroyToken = finalBattle.Fields["flow/destroyToken"].AsReference();
        foreach (var coroutine in predicted.Entities.Where(entity => entity.Definition == NativeCoroutineState.Definition &&
                     entity.Fields.TryGetValue("task/core/unhandled", out var fault) && fault.AsBoolean()))
        {
            // The native card creator awaits the owning FightUI's destroy token.
            // A retired owner's cancelled wait is a completed teardown, distinct from a fault in the next battle.
            var fields = coroutine.Fields;
            var token = fields["task/core/cancellation"].AsReference();
            if (fields["program"].AsText().StartsWith(NativeTurnCardPrograms.Prefix + "creation-loop#", StringComparison.Ordinal) &&
                fields["task/core/status"].AsText() == nameof(NativeTaskStatus.Cancelled) &&
                fields["task/core/errorType"].AsText() == typeof(OperationCanceledException).FullName &&
                fields["frames"].AsReferences().Count == 0 && fields["awaiter"].AsReference() == 0 &&
                coroutine.OwnerId != currentPlayer && finalEntities.TryGetValue(coroutine.OwnerId, out var retired) &&
                retired.Fields.TryGetValue("unit/destroyed", out var destroyed) && destroyed.AsBoolean() &&
                token != currentDestroyToken && finalEntities.TryGetValue(token, out var cancellation) &&
                cancellation.Definition == NativeCancellationSource.Definition && cancellation.Fields["requested"].AsBoolean())
                continue;
            diff.Add(new JObject
            {
                ["key"] = "unhandled coroutine",
                ["program"] = fields["program"].AsText(),
                ["error"] = fields["task/core/errorMessage"].AsText()
            });
        }
        return diff;
    }
}
