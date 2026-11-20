using AuraToolsBattleProbe;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

internal sealed class OrdinaryReleaseComparison
{
    private readonly RuleArchiveCandidate rules;
    private readonly OrdinaryReleaseFixture fixture;
    private readonly Dictionary<string, bool> verifiedIdlePhases = new(StringComparer.Ordinal);
    private NativeBattleDriver driver;

    internal OrdinaryReleaseComparison(BattleSnapshot snapshot, RuleArchiveCandidate rules,
        IReadOnlyDictionary<string, NativeDamageType> damage, OrdinaryReleaseFixture fixture, bool resumed = false)
    {
        this.rules = rules;
        this.fixture = fixture;
        RequireAdmission(snapshot, snapshot.Execution, resumed);
        driver = new NativeBattleDriver(snapshot, rules, damage);
    }

    internal BattleSnapshot Snapshot => driver.Snapshot;
    internal int Restores { get; private set; }
    internal int IdlePhases { get; private set; }

    private void RequireAdmission(BattleSnapshot world, ExecutionStamp stamp, bool resumed = false)
    {
        var battle = world.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        var interaction = world.Entities.Single(entity => entity.Kind == EntityKind.Interaction);
        var role = world.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        if (!world.Execution.Matches(stamp) ||
            world.Rules.UniverseHash != rules.UniverseHash || world.Rules.ScenarioHash != rules.ScenarioHash ||
            battle.Fields["mode/type"].AsText() != "Witch.NormalMapManager" ||
            battle.Fields["fight/level"].AsText() != fixture.Level || battle.Fields["enemy/levelNote"].AsText() != "普通" ||
            !battle.Fields["network/serverActive"].AsBoolean() || !battle.Fields["network/playerIsServer"].AsBoolean() ||
            battle.Fields["network/connectionCount"].AsInt32() != 1 ||
            !ReviewedConfiguration() || interaction.Fields["deckUiOpen"].AsBoolean() || interaction.Fields["ui/InIEn"].AsBoolean() ||
            world.Boundary != DecisionBoundary.Action ||
            NativeBattleBoundary.Read(world.Fork()) != DecisionBoundary.Action)
            throw new InvalidOperationException("Return the ordinary-combat probe to native input.");
        bool ReviewedConfiguration()
        {
            var entities = world.Entities.ToDictionary(entity => entity.Id);
            var owner = battle.Fields["localPlayer"].AsReference();
            if (owner == 0 || entities[owner].Fields["player/id"].AsText() != "career_1" ||
                entities[role.Fields["career"].AsReference()].Fields["definitionId"].AsText() != "career_1" ||
                new[] { "relics", "blessings", "hardTags" }.Any(field => role.Fields[field].AsReferences().Count != 0))
                return false;
            var enemies = battle.Fields["roster/enemies"].AsReferences().Select(id =>
                entities[entities[id].Fields["config"].AsReference()].Fields["definitionId"].AsText()).ToArray();
            if (resumed ? enemies.Length == 0 || enemies.Length > fixture.Enemies.Count ||
                enemies.Where((enemy, index) => enemy != fixture.Enemies[index]).Any()
                : !enemies.SequenceEqual(fixture.Enemies))
                return false;
            var deck = world.Zones.Single(zone => zone.OwnerId == owner && zone.Kind == CardZoneKind.PermanentDeck).Cards;
            return deck.Select(id => entities[id].Fields["definitionId"].AsText()).SequenceEqual(fixture.PermanentDeck);
        }
    }

    internal JObject VerifyAdmissionRejections(ExecutionStamp oldBattle, ExecutionStamp current)
    {
        var source = Snapshot;
        var sourceFingerprint = SnapshotCodec.SemanticFingerprint(source);
        var battle = source.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        var interaction = source.Entities.Single(entity => entity.Kind == EntityKind.Interaction);
        BattleSnapshot Change(StateEntity entity, string field, StateValue value)
        {
            var branch = source.Fork();
            branch.Entities[entity.Id] = entity.WithField(field, value);
            return branch.Build();
        }
        bool Rejected(BattleSnapshot world, ExecutionStamp stamp)
        {
            try { RequireAdmission(world, stamp); }
            catch (InvalidOperationException) { return true; }
            return false;
        }
        RequireAdmission(source, current);
        var changedRules = source.Fork();
        changedRules.Rules = new RuleIdentity(new string('0', 64), source.Rules.EncodingHash, source.Rules.ScenarioHash);
        var player = source.Entities.Single(entity => entity.Id == battle.Fields["localPlayer"].AsReference());
        var firstDeckCard = source.Zones.Single(zone => zone.OwnerId == player.Id && zone.Kind == CardZoneKind.PermanentDeck).Cards[0];
        var card = source.Entities.Single(entity => entity.Id == firstDeckCard);
        var checks = new JObject
        {
            ["staleEpochRejected"] = Rejected(source, oldBattle),
            ["unverifiedEncounterRejected"] = Rejected(Change(battle, "fight/level", StateValue.Text("level_10001")), current),
            ["wrongAuthorityRejected"] = Rejected(Change(battle, "network/playerIsServer", StateValue.Boolean(false)), current),
            ["unverifiedCareerRejected"] = Rejected(Change(player, "player/id", StateValue.Text("career_2")), current),
            ["unverifiedDeckRejected"] = Rejected(Change(card, "definitionId", StateValue.Text("card_2")), current),
            ["unverifiedRosterRejected"] = Rejected(Change(battle, "roster/enemies", StateValue.References(Array.Empty<long>())), current),
            ["unownedWindowRejected"] = Rejected(Change(interaction, "deckUiOpen", StateValue.Boolean(true)), current),
            ["unverifiedRulesRejected"] = Rejected(changedRules.Build(), current),
            ["noRuleWriterCalled"] = !driver.HasActiveOperation && SnapshotCodec.SemanticFingerprint(Snapshot) == sourceFingerprint
        };
        if (fixture.HasDrawCard)
        {
            var deck = source.Zones.Single(zone => zone.OwnerId == player.Id && zone.Kind == CardZoneKind.PermanentDeck).Cards;
            var drawCard = source.Entities.Single(entity => entity.Id == deck[^1]);
            checks["unmodifiedDeckRejected"] = Rejected(Change(drawCard, "definitionId", StateValue.Text("card_2")), current);
        }
        return checks;
    }

    internal bool VerifyHandWindowRejection(BattleSnapshot window)
    {
        var initial = Snapshot;
        if (window.Execution.RunId != initial.Execution.RunId || window.Execution.BattleId != initial.Execution.BattleId ||
            window.Execution.ControlSessionId != initial.Execution.ControlSessionId ||
            window.Boundary != DecisionBoundary.Selection ||
            !window.Frames.Any(frame => frame.Program == NativeHandSelectionImport.CapturedProgram && frame.Prompt != null))
            throw new InvalidDataException("Missing live native hand-selection owner.");
        try { RequireAdmission(window, window.Execution); }
        catch (InvalidOperationException) { return !driver.HasActiveOperation && ReferenceEquals(initial, Snapshot); }
        return false;
    }

    internal IReadOnlyDictionary<string, BattleSnapshot> Run(JArray frames, JArray inputs, JArray observations, string output,
        int startPhase = 0, string caseName = "ordinary")
    {
        var inputAt = inputs.ToLookup(row => (int)row["phaseIndex"]!);
        var observedAt = observations.ToLookup(row => (int)row["phaseIndex"]!);
        if (inputAt.Any(rows => rows.Key < 0 || rows.Key >= frames.Count) ||
            observedAt.Any(rows => rows.Key < 0 || rows.Key > frames.Count))
            throw new InvalidDataException("Ordinary-combat input is outside the captured clock range.");
        var predictions = new Dictionary<string, BattleSnapshot>();
        var phase = startPhase;
        try
        {
            for (; phase <= frames.Count; phase++)
            {
                foreach (var checkpoint in observedAt[phase])
                {
                    var name = (string)checkpoint["name"]!;
                    if (Path.GetFileName(name) != name || name.Contains('/') || name.Contains('\\'))
                        throw new InvalidDataException("Invalid observation name.");
                    predictions.Add(name, Snapshot);
                    File.WriteAllBytes(Path.Combine(output, name + ".aubs"), SnapshotCodec.Encode(Snapshot));
                }
                foreach (var input in inputAt[phase]) Apply(input);
                if (phase == frames.Count) break;
                var frame = frames[phase]!;
                var phaseName = (string)frame["phase"]!;
                if (phaseName != "Update" && !driver.HasActiveOperation &&
                    (!verifiedIdlePhases.TryGetValue(phaseName, out var verified) || verified))
                {
                    var idle = Snapshot.Fork();
                    if (OrdinaryIdlePhases.TryAdvance(idle, frame))
                    {
                        if (!verified)
                        {
                            Phase(frame);
                            var direct = SnapshotCodec.Encode(OrdinaryIdlePhases.Finish(idle));
                            verifiedIdlePhases[phaseName] = direct.SequenceEqual(SnapshotCodec.Encode(Snapshot));
                            continue;
                        }
                        IdlePhases++;
                        while (phase + 1 < frames.Count && !inputAt.Contains(phase + 1) && !observedAt.Contains(phase + 1) &&
                            verifiedIdlePhases.TryGetValue((string)frames[phase + 1]!["phase"]!, out var next) && next &&
                            OrdinaryIdlePhases.TryAdvance(idle, frames[phase + 1]!))
                        {
                            phase++;
                            IdlePhases++;
                        }
                        driver = driver.ForkAtIdleCheckpoint(OrdinaryIdlePhases.Finish(idle));
                        continue;
                    }
                }
                Phase(frame);
            }
        }
        catch (Exception error)
        {
            File.WriteAllBytes(Path.Combine(output, caseName + "-blocked.aubs"), SnapshotCodec.Encode(Snapshot));
            throw new InvalidOperationException($"Independent battle stopped at phase {phase}.", error);
        }
        File.WriteAllBytes(Path.Combine(output, caseName + "-terminal.aubs"), SnapshotCodec.Encode(Snapshot));
        return predictions;
    }

    private void Phase(JToken frame)
    {
        float Float(string key) => StateValue.Float32Bits((int)frame[key]!).AsFloat32();
        driver.BeginFramePhase((string)frame["phase"]!, new NativeFrameClock((int)frame["frame"]!, Float("deltaBits"),
            Float("unscaledBits"), Float("scaledTimeBits"), Float("unscaledTimeBits")));
        Drain();
    }

    private void Apply(JToken input)
    {
        switch ((string)input["operation"]!)
        {
            case "play":
                var configuration = (long)input["card"]!;
                var target = (long)input["target"]!;
                var snapshot = Snapshot;
                if (NativeCardControllers.Existing(snapshot.Fork(), configuration) == "CommonCardItem")
                {
                    // UseCardDirectly chooses the first live enemy internally. The common-card script
                    // can then select Self. The native recording's self ID describes that script result.
                    var battle = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Battle);
                    target = battle.Fields["roster/enemies"].AsReferences().First();
                }
                driver.BeginPlay(configuration, target);
                break;
            case "end-turn": driver.BeginEndTurn(); break;
            case "skill": driver.BeginSkill((long)input["skill"]!); break;
            case "close-selection":
                driver = driver.Fork();
                Restores++;
                var closing = driver.Choices.Single();
                driver.BeginCloseChoice(closing.Task, closing.Prompt.Id);
                break;
            case "choose-card":
                driver = driver.Fork();
                Restores++;
                var choosing = driver.Choices.Single();
                var entities = Snapshot.Entities.ToDictionary(entity => entity.Id);
                var card = (long)input["card"]!;
                var view = choosing.Prompt.Candidates.Single(id => id == card ||
                    entities[id].Fields.TryGetValue("card", out var config) && config.AsReference() == card);
                driver.BeginChoiceView(choosing.Task, choosing.Prompt.Id, view);
                break;
            default: throw new InvalidDataException("Unknown ordinary combat input.");
        }
        Drain();
    }

    private void Drain()
    {
        var work = 0;
        while (driver.HasActiveOperation)
        {
            var step = driver.Advance(4096);
            work += step.Instructions;
            if (step.Kind == RuleAdvanceKind.Completed) return;
            if (step.Kind != RuleAdvanceKind.BudgetIncomplete || work > 200000)
                throw new InvalidOperationException(step.Kind + ": " + step.Detail);
        }
    }

    internal static JArray CompareBoundary(BattleSnapshot predicted, BattleSnapshot actual, string name)
    {
        var expected = Project(predicted);
        var native = Project(actual);
        return JArray.FromObject(expected.Keys.Union(native.Keys).Order(StringComparer.Ordinal)
            .Where(key => native.GetValueOrDefault(key) != expected.GetValueOrDefault(key))
            .Select(key => new { boundary = name, key, predicted = expected.GetValueOrDefault(key), native = native.GetValueOrDefault(key) }));
    }

    internal static bool EvergreenExpired(BattleSnapshot before, BattleSnapshot after)
    {
        var initial = EvergreenState(before);
        var final = EvergreenState(after);
        return before.Execution.RunId == after.Execution.RunId && before.Execution.BattleId == after.Execution.BattleId &&
            before.Execution.ControlSessionId == after.Execution.ControlSessionId && NativeBattleBoundary.Read(after.Fork()) == DecisionBoundary.Action &&
            initial.Owner == final.Owner && initial.Level == 1 && initial.Listeners == 1 && initial.Hp < initial.MaxHp &&
            final.Hp == initial.Hp + 1 && final.Level == 0 && final.Listeners == 0;
    }

    private static (string Owner, int Hp, int MaxHp, int Level, int Listeners) EvergreenState(BattleSnapshot snapshot)
    {
        var battle = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        var state = snapshot.Fork();
        var enemy = state.Entities[battle.Fields["roster/enemies"].AsReferences().Single()];
        var owner = enemy.Fields["unit/InstanceId"].AsText();
        var level = enemy.Fields["buffs"].AsReferences().Select(id => state.Entities[id])
            .SingleOrDefault(buff => buff.Fields["BuffId"].AsText() == OrdinaryReleaseFixture.Evergreen)?.Fields["level"].AsInt32() ?? 0;
        var listeners = CapturedEventRegistry.ReadGroup(state, "StartRound" + owner).Slots
            .Where(slot => slot != null && state.Entities.TryGetValue(slot.Owner, out var executor) &&
                executor.Definition == "native:ScriptExecutor" &&
                state.Entities[executor.Fields["config"].AsReference()].Fields["definitionId"].AsText() == OrdinaryReleaseFixture.Evergreen)
            .Sum(slot => slot!.Bodies.Count(body => !body.Disposed));
        return (owner, enemy.Fields["status/curHp"].AsInt32(), enemy.Fields["status/maxHp"].AsInt32(), level, listeners);
    }

    private static Dictionary<string, string> Project(BattleSnapshot snapshot)
    {
        var battle = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        var role = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        var entities = snapshot.Entities.ToDictionary(entity => entity.Id);
        var player = battle.Fields["localPlayer"].AsReference();
        string Card(long id) => entities[id].Fields["vars/InstanceID"].AsText();
        var result = new Dictionary<string, string> {
            ["enemy-order"] = string.Join("|", battle.Fields["roster/enemies"].AsReferences().Select(id => entities[id].Fields["unit/InstanceId"].AsText())),
            ["energy"] = entities[player].Fields["player/curPowerCount"].AsInt32().ToString(),
            ["retrieval-cooldown"] = role.Fields["skillTime/careercard_1"].AsInt32().ToString()
        };
        foreach (var zone in snapshot.Zones.Where(zone => zone.OwnerId == player))
            result["cards/" + zone.Kind] = string.Join("|", zone.Cards.Select(Card));
        foreach (var id in battle.Fields["roster/enemies"].AsReferences().Prepend(player))
        {
            var unit = entities[id];
            var prefix = "unit/" + unit.Fields["unit/InstanceId"].AsText();
            foreach (var field in new[] { "status/curHp", "status/defend", "status/maxHp" })
                result[prefix + "/" + field] = unit.Fields[field].AsInt32().ToString();
            result[prefix + "/buffs"] = string.Join("|", unit.Fields["buffs"].AsReferences().Select(buff =>
                entities[buff].Fields["BuffId"].AsText() + ":" + entities[buff].Fields["level"].AsInt32()));
            if (unit.Fields.TryGetValue("intentCards", out var intents))
                result[prefix + "/intents"] = string.Join("|", intents.AsReferences().Select(intent =>
                    entities[entities[intent].Fields["config"].AsReference()].Fields["definitionId"].AsText()));
        }
        var prompts = snapshot.Frames.Where(frame => frame.Prompt != null).Select(frame => frame.Prompt!)
            .Concat(NativeCoroutineState.Choices(snapshot.Fork()).Select(choice => choice.Prompt)).ToArray();
        result["selection"] = string.Join(";", prompts.Select(prompt => prompt.Minimum + "," + prompt.Maximum + ":" +
            string.Join("|", prompt.Candidates.Select(id => entities[id].Kind == EntityKind.Card ? Card(id) : Card(entities[id].Fields["card"].AsReference())))));
        foreach (var alias in snapshot.RandomAliases.Where(alias => alias.Key.StartsWith("fight/", StringComparison.Ordinal)))
            result["rng/" + alias.Key] = Convert.ToHexString(snapshot.RandomStreams.Single(stream => stream.Id == alias.Value).State.ToArray());
        return result;
    }

    internal static JArray CompareTerminal(BattleSnapshot predicted, BattleSnapshot actual)
    {
        var result = new JArray();
        if (predicted.Boundary != DecisionBoundary.BattleSettlement || actual.Boundary != DecisionBoundary.BattleSettlement)
            result.Add(new JObject { ["key"] = "battle-settlement-boundary", ["predicted"] = predicted.Boundary.ToString(), ["native"] = actual.Boundary.ToString() });
        var expected = predicted.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        var observed = actual.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        if (!expected.Fields.TryGetValue("flow/terminal", out var terminal) || terminal.AsText() != "BattleWon" ||
            !observed.Fields["ui/isWin"].AsBoolean())
            result.Add(new JObject { ["key"] = "native-victory" });
        var expectedRole = predicted.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        var actualRole = actual.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        foreach (var field in new[] { "role/money", "role/sumFeat", "role/san", "skillTime/careercard_1" })
            if (expectedRole.Fields[field].AsInt32() != actualRole.Fields[field].AsInt32())
                result.Add(new JObject { ["key"] = field, ["predicted"] = expectedRole.Fields[field].AsInt32(), ["native"] = actualRole.Fields[field].AsInt32() });
        return result;
    }

    internal static JArray CompareDefeat(BattleSnapshot predicted, BattleSnapshot actual)
    {
        var result = new JArray();
        var battle = predicted.Entities.Single(entity => entity.Kind == EntityKind.Battle);
        var expectedRole = predicted.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        var actualRole = actual.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
        var player = predicted.Entities.Single(entity => entity.Id == battle.Fields["localPlayer"].AsReference());
        var terminal = actual.Entities.Single(entity => entity.Id == actualRole.Fields["adventure/terminal"].AsReference());
        battle.Fields.TryGetValue("flow/terminal", out var outcome);
        if (predicted.Boundary != DecisionBoundary.BattleSettlement || outcome?.AsText() != "BattleLost" ||
            terminal.Fields["outcome"].AsText() != OutcomeKind.AdventureDefeated.ToString())
            result.Add(new JObject { ["key"] = "defeat-boundary", ["boundary"] = predicted.Boundary.ToString(), ["predicted"] = outcome?.AsText() });
        if (player.Fields["status/curHp"].AsInt32() > 0 || predicted.Execution.RunId != actual.Execution.RunId)
            result.Add(new JObject { ["key"] = "defeat-owner-or-health" });
        if (expectedRole.Fields["role/isDead"].AsBoolean() != actualRole.Fields["role/isDead"].AsBoolean())
            result.Add(new JObject { ["key"] = "role/isDead", ["predicted"] = expectedRole.Fields["role/isDead"].AsBoolean(),
                ["native"] = actualRole.Fields["role/isDead"].AsBoolean() });
        foreach (var field in new[] { "role/san", "role/sumFeat", "account/gain/achievement_witch_skill" })
        {
            var expected = expectedRole.Fields[field].AsInt32();
            var observed = actualRole.Fields[field].AsInt32();
            if (expected != observed)
                result.Add(new JObject { ["key"] = field, ["predicted"] = expected, ["native"] = observed });
        }
        return result;
    }
}
