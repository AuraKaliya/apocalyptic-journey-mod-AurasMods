using System.Security.Cryptography;
using AuraToolsBattleProbe;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

internal static class OrdinaryFixtureReview
{
    internal static int Run(string nativeDirectory, string independentDirectory, string outputPath)
    {
        if (File.Exists(outputPath)) throw new IOException("Use a new ordinary fixture review path.");
        var manifestBytes = File.ReadAllBytes(Path.Combine(nativeDirectory, "world-transitions.json"));
        var manifest = JObject.Parse(System.Text.Encoding.UTF8.GetString(manifestBytes));
        var reportBytes = File.ReadAllBytes(Path.Combine(independentDirectory, "report.json"));
        var report = JObject.Parse(System.Text.Encoding.UTF8.GetString(reportBytes));
        var fixture = OrdinaryReleaseFixture.Resolve((string?)manifest["ordinaryFixtureLevel"] ?? OrdinaryReleaseFixture.BaselineLevel,
            (string?)manifest["ordinaryFixtureVariant"]);
        var reportedLevel = (string?)report["ordinaryFixtureLevel"] ?? OrdinaryReleaseFixture.BaselineLevel;
        var previous = report["cases"]!.Single(row => (string?)row["id"] == "ordinary-complete");
        if ((string?)manifest["kind"] != "native-world-transitions" ||
            (string?)report["kind"] != "independent-ordinary-combat-comparison" ||
            (string?)report["inputManifestSha256"] != Hash(manifestBytes) ||
            (bool?)report["nativeOutcomeInjected"] != false ||
            (bool?)previous["success"] != true || previous["resumedFrom"] != null || reportedLevel != fixture.Level ||
            (string?)report["ordinaryFixtureVariant"] != fixture.Variant)
            throw new InvalidDataException("Review requires the independent full battle from the same native trace.");
        var trace = manifest["cases"]!.Single(row => (string?)row["id"] == "ordinary-complete");
        var inputs = (JArray)trace["arguments"]!["inputs"]!;
        var observations = ((JArray)trace["arguments"]!["observations"]!).ToDictionary(row => (string)row["name"]!);
        var evidence = new JArray();
        byte[] Read(string directory, string file, string? expected)
        {
            if (Path.GetFileName(file) != file || file.Contains('/') || file.Contains('\\'))
                throw new InvalidDataException("Invalid ordinary evidence filename.");
            var bytes = File.ReadAllBytes(Path.Combine(directory, file));
            var sha = Hash(bytes);
            if (expected != null && sha != expected) throw new InvalidDataException("Ordinary evidence changed: " + file);
            evidence.Add(new JObject { ["path"] = Path.GetRelativePath(Directory.GetCurrentDirectory(), Path.Combine(directory, file)).Replace('\\', '/'), ["sha256"] = sha });
            return bytes;
        }
        BattleSnapshot ReadNative(string file, string expected)
        {
            var document = JObject.Parse(System.Text.Encoding.UTF8.GetString(Read(nativeDirectory, file, expected)));
            var bytes = Convert.FromBase64String((string)document["SnapshotBase64"]!);
            var snapshot = SnapshotCodec.Decode(bytes, out var version);
            if ((bool?)document["TrainingEligible"] != false || (string?)document["SnapshotSha256"] != Hash(bytes) ||
                (string?)document["SemanticFingerprint"] != SnapshotCodec.SemanticFingerprint(snapshot, version))
                throw new InvalidDataException("Invalid ordinary snapshot: " + file);
            return snapshot;
        }
        var first = trace["before"]!;
        var nativeStart = ReadNative((string)first["path"]!, (string)first["sha256"]!);
        var archive = manifest["catalogue"]!;
        var rules = RuleArchive.ReadCandidate(Read(nativeDirectory, (string)archive["path"]!, (string)archive["sha256"]!));
        var damage = ((JObject)manifest["damageAssets"]!).Properties().ToDictionary(pair => pair.Name,
            pair => new NativeDamageType((bool)pair.Value["IgnoreDefend"]!, (bool)pair.Value["CanUseTough"]!, (string)pair.Value["PopUpType"]!));
        var start = new View(nativeStart);
        var comparisons = new JObject();
        var native = new Dictionary<string, View>();
        var predictedSnapshots = new Dictionary<string, BattleSnapshot>();
        foreach (var (name, record) in observations)
        {
            var capture = ReadNative(name + ".aurabattle.json", (string)record["sha256"]!);
            var checkpoint = SnapshotCodec.Decode(Read(independentDirectory, name + ".aubs", (string?)previous["checkpointSha256"]?[name]));
            if (capture.Execution.RunId != nativeStart.Execution.RunId || capture.Execution.BattleId != nativeStart.Execution.BattleId ||
                capture.Execution.ControlSessionId != nativeStart.Execution.ControlSessionId || !checkpoint.Execution.Matches(nativeStart.Execution) ||
                checkpoint.Rules.UniverseHash != rules.UniverseHash || checkpoint.Rules.ScenarioHash != rules.ScenarioHash)
                throw new InvalidDataException("Foreign checkpoint: " + name);
            var observed = new View(capture);
            var predicted = new View(checkpoint);
            native.Add(name, observed);
            predictedSnapshots.Add(name, checkpoint);
            var comparison = new JObject();
            var surfaces = observed.Surfaces();
            var prediction = predicted.Surfaces();
            foreach (var (surface, value) in surfaces)
            {
                var fields = (JObject)value!;
                var expected = (JObject)prediction[surface]!;
                var differences = new JObject();
                foreach (var field in fields.Properties().Select(p => p.Name).Union(expected.Properties().Select(p => p.Name)))
                    if (!JToken.DeepEquals(fields[field], expected[field]))
                        differences[field] = new JObject { ["native"] = fields[field]?.DeepClone(), ["predicted"] = expected[field]?.DeepClone() };
                comparison[surface] = differences;
            }
            comparisons[name] = comparison;
        }
        bool Matches(string surface, params string[] names) => names.All(name => !comparisons[name]![surface]!.HasValues);
        View At(string name) => native["ordinary-" + name];
        var opened = At("retrieval-open");
        var cancelled = At("retrieval-cancelled");
        var retrieved = At("retrieval-confirmed");
        var beforeDefence = At("before-defence");
        var defended = At("defence");
        var beforeAttack = At("before-targeted-attack");
        var attacked = At("targeted-attack");
        var beforeEndTurn = At("before-first-turn-end");
        var nextRound = At("next-player-turn");
        native.TryGetValue("ordinary-first-death", out var death);
        JToken[] Between(string from, string to)
        {
            var startPhase = from.Length == 0 ? 0 : (int)observations["ordinary-" + from]["phaseIndex"]!;
            var endPhase = (int)observations["ordinary-" + to]["phaseIndex"]!;
            return inputs.Where(row => (int)row["phaseIndex"]! >= startPhase && (int)row["phaseIndex"]! < endPhase).ToArray();
        }
        JToken One(string from, string to, string operation)
        {
            var entry = Between(from, to).Single();
            if ((string?)entry["operation"] != operation) throw new InvalidDataException("Unexpected recorded input before " + to);
            return entry;
        }
        var defenceInput = One("before-defence", "defence", "play");
        var attackInput = One("before-targeted-attack", "targeted-attack", "play");
        var defenceCard = start.Card((long)defenceInput["card"]!);
        var attackCard = start.Card((long)attackInput["card"]!);
        var target = start.ById[(long)attackInput["target"]!].Fields["unit/InstanceId"].AsText();
        var selectionInputs = Between("retrieval-cancelled", "retrieval-confirmed");
        var cancelInput = One("retrieval-open", "retrieval-cancelled", "close-selection");
        var selected = start.Card((long)selectionInputs.Single(row => (string?)row["operation"] == "choose-card")["card"]!);
        bool Spent(View before, View after, string card) => before.Energy - after.Energy == 1 &&
            before.Zone(CardZoneKind.Hand).Contains(card) && !after.Zone(CardZoneKind.Hand).Contains(card) &&
            after.Zone(CardZoneKind.Discard).Count(id => id == card) == 1;
        var consumed = fixture.HasDrawCard ? start.Card((long)One("before-draw-card", "after-draw-card", "play")["card"]!) : null;
        var afterConsume = fixture.HasDrawCard ? (int)observations["ordinary-after-draw-card"]["phaseIndex"]! : int.MaxValue;
        bool Conserved(KeyValuePair<string, View> checkpoint)
        {
            var active = (int)observations[checkpoint.Key]["phaseIndex"]! >= afterConsume
                ? start.ActiveCards.Where(card => card != consumed) : start.ActiveCards;
            return checkpoint.Value.ActiveCards.Order(StringComparer.Ordinal).SequenceEqual(active.Order(StringComparer.Ordinal)) &&
                checkpoint.Value.Zone(CardZoneKind.PermanentDeck).SequenceEqual(start.Zone(CardZoneKind.PermanentDeck));
        }
        One("before-first-turn-end", "next-player-turn", "end-turn");
        bool RejectsWithoutWrite(BattleSnapshot checkpoint, Action<NativeBattleDriver> request, string reason)
        {
            var fingerprint = SnapshotCodec.SemanticFingerprint(checkpoint);
            var driver = new NativeBattleDriver(checkpoint, rules, damage);
            bool Unchanged() => SnapshotCodec.SemanticFingerprint(checkpoint) == fingerprint &&
                JToken.DeepEquals(new View(checkpoint).Surfaces(), new View(driver.Snapshot).Surfaces());
            try
            {
                request(driver);
                var progress = driver.Advance(4096);
                return progress.Kind is RuleAdvanceKind.Faulted or RuleAdvanceKind.Unsupported &&
                    progress.Detail.Contains(reason, StringComparison.Ordinal) && Unchanged();
            }
            catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException)
            {
                return ex.Message.Contains(reason, StringComparison.Ordinal) && Unchanged();
            }
        }
        BattleSnapshot Predicted(string name) => predictedSnapshots["ordinary-" + name];
        var unverifiedSkillHooks = Predicted("retrieval-cancelled").Fork();
        var battle = unverifiedSkillHooks.Entities.Values.Single(entity => entity.Kind == EntityKind.Battle);
        unverifiedSkillHooks.Entities[battle.Id] = battle.WithField("achievement/retrievalSkillHooksExact", StateValue.Boolean(false));
        var checks = new JObject
        {
            ["defenceOneCostAndOneDiscard"] = Spent(beforeDefence, defended, defenceCard) && defended.Shield - beforeDefence.Shield == 5 &&
                Matches("cards", "ordinary-before-defence", "ordinary-defence") && Matches("units", "ordinary-defence"),
            ["attackOneCostAndOneDiscard"] = Spent(beforeAttack, attacked, attackCard) && Matches("cards", "ordinary-before-targeted-attack", "ordinary-targeted-attack"),
            [fixture.HasEvergreen ? "ordinaryAttackTargetIsolated" : "sameDefinitionEnemyTargetIsolated"] =
                beforeAttack.Enemies.Select(beforeAttack.EnemyDefinition).SequenceEqual(fixture.Enemies) &&
                beforeAttack.Enemies[^1] == target &&
                (beforeAttack.Hp(target) > attacked.Hp(target) || fixture.HasEvergreen && beforeAttack.EnemyShield(target) > attacked.EnemyShield(target)) &&
                beforeAttack.Enemies.Where(id => id != target).All(id => beforeAttack.Hp(id) == attacked.Hp(id)) &&
                Matches("units", "ordinary-targeted-attack"),
            ["duplicateCardRejectedWithoutPayment"] = RejectsWithoutWrite(Predicted("targeted-attack"),
                driver => driver.BeginPlay((long)attackInput["card"]!, (long)attackInput["target"]!), "ambiguous ready native hand item"),
            ["selfTargetRejectedWithoutPayment"] = RejectsWithoutWrite(Predicted("before-targeted-attack"),
                driver => driver.BeginPlay((long)attackInput["card"]!, beforeAttack.PlayerId), "cannot target its owner"),
            ["retainedAndRetrievedCardsPreservePhysicalIdentity"] = start.ActiveCards.Length == 12 && start.ActiveCards.Distinct().Count() == 12 &&
                native.All(Conserved) && cancelled.Zone(CardZoneKind.Draw).Contains(selected) && !retrieved.Zone(CardZoneKind.Draw).Contains(selected) &&
                retrieved.Zone(CardZoneKind.Hand).Count(card => card == selected) == 1 &&
                beforeEndTurn.Zone(CardZoneKind.Hand).Intersect(nextRound.Zone(CardZoneKind.Hand)).Any(card => start.CardDefinition(card) == "card_2") &&
                Matches("cards", observations.Keys.ToArray()),
            ["retrievalCostAndCooldown"] = One("", "retrieval-open", "skill")["skill"]!.Value<long>() == start.RetrievalSkillId &&
                cancelInput["card"] == null && selectionInputs.Length == 2 && (string?)selectionInputs[0]["operation"] == "skill" &&
                (long?)selectionInputs[0]["skill"] == start.RetrievalSkillId && start.Cooldown == 0 && opened.Cooldown == 1 &&
                cancelled.Cooldown == 0 && retrieved.Cooldown == 1 && nextRound.Cooldown == 0 &&
                new[] { opened, cancelled, retrieved }.All(view => view.Energy == start.Energy) &&
                Matches("skill", "ordinary-retrieval-open", "ordinary-retrieval-cancelled", "ordinary-retrieval-confirmed", "ordinary-next-player-turn"),
            ["coolingDownSkillRejectedWithoutPayment"] = RejectsWithoutWrite(Predicted("retrieval-confirmed"),
                driver => driver.BeginSkill(start.RetrievalSkillId), "cooling down"),
            ["unverifiedSkillHooksRejectedWithoutPayment"] = RejectsWithoutWrite(unverifiedSkillHooks.Build(),
                driver => driver.BeginSkill(start.RetrievalSkillId), "achievement hooks were not captured with reviewed identities"),
            ["skillProgressPersistsThroughCancel"] = start.SkillProgress == 0 &&
                new[] { opened, cancelled, retrieved, nextRound }.All(view => view.SkillProgress == 1) &&
                observations.Keys.All(name => comparisons[name]!["account"]!["achievement_witch_skill"] == null),
            ["accountProgressMatches"] = Matches("account", observations.Keys.ToArray()),
            ["perTurnCardCountResets"] = beforeEndTurn.PerTurnCardCount > 0 && nextRound.PerTurnCardCount == 0 &&
                Matches("perTurnCardCount", "ordinary-before-first-turn-end", "ordinary-next-player-turn") &&
                (fixture.HasEvergreen || Matches("perTurnCardCount", "ordinary-first-death")),
            ["roundAdvancesIntentAndRestoresPlayer"] = nextRound.IntentRevision > beforeEndTurn.IntentRevision &&
                nextRound.Phase == 3 && nextRound.Energy == start.Energy &&
                nextRound.Zone(CardZoneKind.Draw).Count < beforeEndTurn.Zone(CardZoneKind.Draw).Count &&
                Matches("units", "ordinary-next-player-turn") && Matches("cards", "ordinary-next-player-turn") && Matches("round", "ordinary-next-player-turn"),
            ["activeBuffsMatch"] = attacked.BuffLevel("buff_extraordinary") > beforeAttack.BuffLevel("buff_extraordinary") &&
                Matches("buffs", observations.Keys.ToArray()) && Matches("dynamic", "ordinary-defence", "ordinary-targeted-attack", "ordinary-next-player-turn")
        };
        if (fixture.HasEvergreen)
        {
            var applied = At("evergreen-applied");
            var beforeTick = At("evergreen-before-tick");
            var afterTick = At("evergreen-after-tick");
            var stacks = beforeTick.BuffLevel(OrdinaryReleaseFixture.Evergreen, target);
            One("evergreen-before-tick", "evergreen-after-tick", "end-turn");
            checks["evergreenAppliedAndTicked"] = start.BuffLevel(OrdinaryReleaseFixture.Evergreen, target) == 0 &&
                applied.BuffLevel(OrdinaryReleaseFixture.Evergreen, target) > 0 && stacks > 1 &&
                beforeTick.Hp(target) < beforeTick.MaxHp(target) &&
                afterTick.Hp(target) == Math.Min(beforeTick.MaxHp(target), beforeTick.Hp(target) + stacks) &&
                afterTick.BuffLevel(OrdinaryReleaseFixture.Evergreen, target) == stacks - 1 &&
                Matches("units", "ordinary-evergreen-applied", "ordinary-evergreen-before-tick", "ordinary-evergreen-after-tick") &&
                Matches("buffs", "ordinary-evergreen-applied", "ordinary-evergreen-before-tick", "ordinary-evergreen-after-tick");
        }
        else
        {
            checks["firstEnemyDeathRemovesOnlyItsInstance"] = death != null && death.Enemies.SequenceEqual(new[] { beforeAttack.Enemies[0] }) &&
                !death.Enemies.Contains(target) && Matches("units", "ordinary-first-death") && Matches("death", "ordinary-first-death");
        }
        if (consumed != null)
        {
            var before = At("before-draw-card");
            var after = At("after-draw-card");
            var predictedBefore = new View(Predicted("before-draw-card"));
            var predictedAfter = new View(Predicted("after-draw-card"));
            bool DrawsTwo(View first, View second)
            {
                var draw = first.Zone(CardZoneKind.Draw);
                return draw.Count >= 2 && first.Energy == second.Energy &&
                    second.Zone(CardZoneKind.Draw).SequenceEqual(draw.Take(draw.Count - 2)) &&
                    second.Zone(CardZoneKind.Hand).SequenceEqual(first.Zone(CardZoneKind.Hand).Where(card => card != consumed)
                        .Concat(draw.Reverse().Take(2))) && second.Zone(CardZoneKind.Discard).SequenceEqual(first.Zone(CardZoneKind.Discard));
            }
            bool Consumes(View first, View second) => first.FightCards.Count(card => card == consumed) == 1 &&
                second.FightCards.SequenceEqual(first.FightCards.Where(card => card != consumed)) &&
                first.ActiveCards.Count(card => card == consumed) == 1 && !second.ActiveCards.Contains(consumed) &&
                second.Zone(CardZoneKind.PermanentDeck).SequenceEqual(first.Zone(CardZoneKind.PermanentDeck));
            bool RecordsBurn(View first, View second) => first.BurnProgress == 0 && second.BurnProgress == 1 &&
                second.BurnedThisBattle == first.BurnedThisBattle + 1;
            checks["drawCardAddsTwoPhysicalCardsAtZeroCost"] = start.CardDefinition(consumed) == OrdinaryReleaseFixture.DrawCard &&
                DrawsTwo(before, after) && DrawsTwo(predictedBefore, predictedAfter) &&
                Matches("cards", "ordinary-before-draw-card", "ordinary-after-draw-card");
            checks["drawCardConsumedFromCombat"] = Consumes(before, after) && Consumes(predictedBefore, predictedAfter);
            checks["drawCardNativeBurnProgressMatches"] = RecordsBurn(before, after) && RecordsBurn(predictedBefore, predictedAfter);
        }
        var result = new JObject
        {
            ["schemaVersion"] = 1,
            ["kind"] = "ordinary-combat-fixture-review",
            ["ordinaryFixtureLevel"] = fixture.Level,
            ["sourceManifestSha256"] = Hash(manifestBytes),
            ["independentReportSha256"] = Hash(reportBytes),
            ["checkpointHashesVerified"] = observations.Keys.All(name => previous["checkpointSha256"]?[name] != null),
            ["inputs"] = evidence,
            ["checks"] = checks,
            ["differences"] = comparisons,
            ["summary"] = JObject.FromObject(native.ToDictionary(pair => pair.Key, pair => pair.Value.Summary()))
        };
        if (fixture.Variant != null) result["ordinaryFixtureVariant"] = fixture.Variant;
        File.WriteAllText(outputPath, result.ToString());
        Console.WriteLine(checks.ToString());
        return checks.Properties().All(check => (bool)check.Value) ? 0 : 1;
    }

    private static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    private sealed class View
    {
        private readonly BattleSnapshot snapshot;
        private readonly StateEntity battle;
        private readonly StateEntity player;
        private readonly StateEntity role;
        internal IReadOnlyDictionary<long, StateEntity> ById { get; }
        private readonly Dictionary<string, StateEntity> enemies;
        internal View(BattleSnapshot snapshot)
        {
            this.snapshot = snapshot;
            ById = snapshot.Entities.ToDictionary(entity => entity.Id);
            battle = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Battle);
            role = snapshot.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
            player = ById[battle.Fields["localPlayer"].AsReference()];
            enemies = battle.Fields["roster/enemies"].AsReferences().Select(id => ById[id])
                .ToDictionary(unit => unit.Fields["unit/InstanceId"].AsText());
        }
        internal IReadOnlyList<string> Enemies => enemies.Keys.ToArray();
        internal string EnemyDefinition(string enemy) => ById[enemies[enemy].Fields["config"].AsReference()].Fields["definitionId"].AsText();
        internal int Hp(string enemy) => enemies[enemy].Fields["status/curHp"].AsInt32();
        internal int MaxHp(string enemy) => enemies[enemy].Fields["status/maxHp"].AsInt32();
        internal int EnemyShield(string enemy) => enemies[enemy].Fields["status/defend"].AsInt32();
        internal int Energy => player.Fields["player/curPowerCount"].AsInt32();
        internal int Shield => player.Fields["status/defend"].AsInt32();
        internal int Cooldown => role.Fields["skillTime/careercard_1"].AsInt32();
        internal int SkillProgress => role.Fields["account/gain/achievement_witch_skill"].AsInt32();
        internal int PerTurnCardCount => battle.Fields["achievement/currentTurnPlayedCards"].AsInt32();
        internal int BurnedThisBattle => battle.Fields["achievement/burnedCardsThisBattle"].AsInt32();
        internal int BurnProgress => role.Fields["account/gain/achievement_burn_20"].AsInt32();
        internal IEnumerable<string> FightCards => battle.Fields["rawCardView/FightcardList"].AsReferences().Select(Card);
        internal long PlayerId => player.Id;
        internal long RetrievalSkillId => battle.Fields["skills"].AsReferences().Single();
        internal long Phase => battle.Fields["fight/fightType"].AsInt64();
        internal int IntentRevision => battle.Fields["turn/appliedIntentRevision"].AsInt32();
        internal string Card(long id) => ById[id].Fields["vars/InstanceID"].AsText();
        internal string CardDefinition(string instance) => ById.Values.First(entity => entity.Kind == EntityKind.Card &&
            entity.Fields["vars/InstanceID"].AsText() == instance).Fields["definitionId"].AsText();
        internal IReadOnlyList<string> Zone(CardZoneKind kind) => snapshot.Zones.SingleOrDefault(zone => zone.OwnerId == player.Id && zone.Kind == kind)
            ?.Cards.Select(Card).ToArray() ?? Array.Empty<string>();
        private IEnumerable<StateEntity> Buffs(StateEntity unit) => unit.Fields["buffs"].AsReferences().Select(id => ById[id]);
        internal int BuffLevel(string id, string? enemy = null) => Buffs(enemy == null ? player : enemies[enemy])
            .SingleOrDefault(buff => buff.Fields["BuffId"].AsText() == id)?.Fields["level"].AsInt32() ?? 0;
        internal string[] ActiveCards => new[] { CardZoneKind.Draw, CardZoneKind.Discard, CardZoneKind.Hand, CardZoneKind.PendingCreation,
            CardZoneKind.InPlay, CardZoneKind.Exhausted }.SelectMany(Zone).ToArray();
        internal object Summary() => new { Energy, Shield, Cooldown, IntentRevision, draw = Zone(CardZoneKind.Draw).Count,
            discard = Zone(CardZoneKind.Discard).Count, hand = Zone(CardZoneKind.Hand).Count, activeCards = ActiveCards.Length,
            extraordinary = BuffLevel("buff_extraordinary"), enemies = Enemies.ToDictionary(id => id, Hp) };
        internal JObject Surfaces()
        {
            var units = enemies.Values.Prepend(player).ToArray();
            string Unit(StateEntity value) => value == player ? "player" : value.Fields["unit/InstanceId"].AsText();
            var roster = new JObject { ["order"] = new JArray(Enemies) };
            var buffs = new JObject();
            foreach (var unit in units)
            {
                var owner = Unit(unit);
                roster[owner] = new JObject(new[] { "status/curHp", "status/maxHp", "status/defend", "status/_state" }
                    .Select(field => new JProperty(field, unit.Fields[field].Kind == StateValueKind.Int32 ?
                        unit.Fields[field].AsInt32() : unit.Fields[field].AsInt64())));
                if (unit.Fields.TryGetValue("intentCards", out var intents))
                    roster[owner]!["intents"] = new JArray(intents.AsReferences().Select(id => ById[ById[id].Fields["config"].AsReference()].Fields["definitionId"].AsText()));
                buffs[owner] = new JArray(Buffs(unit).Select(buff => new JObject
                {
                    ["id"] = buff.Fields["BuffId"].AsText(), ["level"] = buff.Fields["level"].AsInt32(),
                    ["perTurn"] = buff.Fields["ReducePerTurn"].AsInt32(), ["perUse"] = buff.Fields["ReducePerUse"].AsInt32(),
                    ["perAttacked"] = buff.Fields["ReducePerAttacked"].AsInt32()
                }));
            }
            var cards = new JObject(Enum.GetValues<CardZoneKind>().Select(zone => new JProperty(zone.ToString(), new JArray(Zone(zone)))));
            cards["energy"] = Energy;
            var account = new JObject(new[] { "achievement_extraordinary_9999", "achievement_play_30", "achievement_damage_2000",
                "achievement_defend_400", "achievement_witch_skill", "testTask_1" }
                .Select(key => new JProperty(key, role.Fields["account/gain/" + key].AsInt32())));
            return new JObject
            {
                ["units"] = roster, ["buffs"] = buffs, ["cards"] = cards, ["account"] = account,
                ["perTurnCardCount"] = new JObject { ["count"] = PerTurnCardCount },
                ["death"] = new JObject { ["enemies"] = new JArray(Enemies),
                    ["statusOrder"] = new JArray(battle.Fields["statusOrder"].AsReferences().Select(id => Unit(ById[id]))) },
                ["dynamic"] = new JObject(new[] { "PercentDamage", "AttackedPercentDamage" }.Select(field => new JProperty(field,
                    player.Fields["status/dynamic/" + field].AsFloat32()))),
                ["round"] = new JObject { ["phase"] = Phase, ["intentRevision"] = IntentRevision },
                ["skill"] = new JObject { ["cooldown"] = Cooldown, ["energy"] = Energy }
            };
        }
    }
}
