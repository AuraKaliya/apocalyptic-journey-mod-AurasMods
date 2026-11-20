using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsBattleProbe;
using Newtonsoft.Json.Linq;

internal static class WorldBatch
{
    internal static int Run(string evidenceDirectory, string outputDirectory, string? singleCase = null, string? ordinaryResume = null)
    {
        var input = Path.GetFullPath(evidenceDirectory); var output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output)) throw new IOException("Use a new batch output directory."); Directory.CreateDirectory(output);
        var manifestBytes = File.ReadAllBytes(Path.Combine(input, "world-transitions.json"));
        var manifest = JObject.Parse(System.Text.Encoding.UTF8.GetString(manifestBytes));
        if ((int?)manifest["schemaVersion"] != 1 || (string?)manifest["kind"] != "native-world-transitions" || (bool?)manifest["trainingEligible"] != false) throw new InvalidDataException("Unknown native transition manifest.");
        string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        byte[] Read(JToken file)
        {
            var name = (string)file["path"]!;
            if (Path.GetFileName(name) != name || name.Contains('\\') || name.Contains('/')) throw new InvalidDataException("Evidence paths must name a local file.");
            var bytes = File.ReadAllBytes(Path.Combine(input, name));
            if (Hash(bytes) != (string?)file["sha256"]) throw new InvalidDataException("Native evidence changed: " + name); return bytes;
        }
        (BattleSnapshot Snapshot, JObject Document) Capture(JToken file)
        {
            var document = JObject.Parse(System.Text.Encoding.UTF8.GetString(Read(file)));
            var bytes = Convert.FromBase64String((string)document["SnapshotBase64"]!);
            if (Hash(bytes) != (string?)document["SnapshotSha256"] || (bool?)document["TrainingEligible"] != false) throw new InvalidDataException("Invalid native snapshot.");
            var snapshot = SnapshotCodec.Decode(bytes, out var version);
            if (SnapshotCodec.SemanticFingerprint(snapshot, version) != (string?)document["SemanticFingerprint"]) throw new InvalidDataException("Native semantic fingerprint changed.");
            return (snapshot, document);
        }
        var rules = RuleArchive.ReadCandidate(Read(manifest["catalogue"]!));
        var damage = ((JObject)manifest["damageAssets"]!).Properties().ToDictionary(p => p.Name,
            p => new NativeDamageType((bool)p.Value["IgnoreDefend"]!, (bool)p.Value["CanUseTough"]!, (string)p.Value["PopUpType"]!));
        BattleSnapshot Admit((BattleSnapshot Snapshot, JObject Document) capture, bool ordinary = false)
        {
            var blobs = ((JObject)capture.Document["Blobs"]!).Properties().ToDictionary(p => p.Name, p => (string)p.Value!);
            foreach (var blob in blobs) if (Hash(Convert.FromBase64String(blob.Value)) != blob.Key) throw new InvalidDataException("Native blob hash changed.");
            return ordinary
                ? NativeAdventureWorldImport.Import(capture.Snapshot, rules, (JObject)capture.Document["AsyncInventory"]!, blobs)
                : NativeBattleWorldImport.Import(capture.Snapshot, rules, (JObject)capture.Document["AsyncInventory"]!, blobs);
        }
        var rows = new JArray(); var ids = new HashSet<string>();
        var recorded = (JArray)manifest["cases"]!;
        var cases = singleCase != null ? new JArray(recorded.Single(row => (string?)row["id"] == singleCase)) : recorded;
        var adventure = cases.Any(c => ((string?)c["id"])?.StartsWith("adventure-", StringComparison.Ordinal) == true);
        var ordinaryRelease = cases.Any(c => (string?)c["operation"] == "ordinary-complete");
        var fixtureLevel = (string?)manifest["ordinaryFixtureLevel"] ?? OrdinaryReleaseFixture.BaselineLevel;
        var fixtureVariant = (string?)manifest["ordinaryFixtureVariant"];
        if (ordinaryResume != null && !ordinaryRelease) throw new InvalidDataException("Resume applies only to the ordinary combat batch.");
        ExecutionStamp? ordinaryStart = null;
        if (singleCase == "ordinary-handback")
            ordinaryStart = Capture(recorded.Single(row => (string?)row["id"] == "ordinary-complete")["before"]!).Snapshot.Execution;
        BattleSnapshot? chained = null;
        foreach (var item in cases)
        {
            var id = (string)item["id"]!; if (!Regex.IsMatch(id, "^[A-Za-z0-9_-]+$") || !ids.Add(id)) throw new InvalidDataException("Invalid case identity.");
            var row = new JObject { ["id"] = id, ["success"] = false }; var watch = Stopwatch.StartNew();
            using var profile = new RulePerformance();
            try
            {
                var before = Capture(item["before"]!); var original = SnapshotCodec.SemanticFingerprint(before.Snapshot);
                var frames = JArray.Parse(System.Text.Encoding.UTF8.GetString(Read(item["frames"]!)));
                var frameLimit = (string?)item["operation"] == "ordinary-complete" ? 32768 : 20000;
                if (frames.Count == 0 || frames.Count > frameLimit) throw new InvalidDataException("Invalid clock trace extent.");
                if ((string?)item["operation"] is "ordinary-complete" or "ordinary-handback" or "ordinary-defeat" or "ordinary-evergreen-expiry")
                {
                    var fixture = OrdinaryReleaseFixture.Resolve(fixtureLevel, fixtureVariant);
                    var releaseDriver = new OrdinaryReleaseComparison(Admit(before), rules, damage, fixture);
                    if ((string?)item["operation"] == "ordinary-complete")
                    {
                        ordinaryStart = before.Snapshot.Execution;
                        var arguments = item["arguments"]!;
                        var observations = (JArray)arguments["observations"]!;
                        var prefix = new Dictionary<string, BattleSnapshot>();
                        var startPhase = 0;
                        if (ordinaryResume != null)
                        {
                            var earlierReport = File.ReadAllBytes(Path.Combine(ordinaryResume, "report.json"));
                            var prefixReport = JObject.Parse(System.Text.Encoding.UTF8.GetString(earlierReport));
                            if ((string?)prefixReport["kind"] != "independent-ordinary-combat-comparison" ||
                                (bool?)prefixReport["nativeOutcomeInjected"] != false || (string?)prefixReport["inputManifestSha256"] != Hash(manifestBytes))
                                throw new InvalidDataException("The checkpoint belongs to a different native capture.");
                            var saved = new JArray();
                            foreach (var observation in observations.OrderBy(value => (int)value["phaseIndex"]!))
                            {
                                var name = (string)observation["name"]!;
                                if (Path.GetFileName(name) != name || name.Contains('/') || name.Contains('\\'))
                                    throw new InvalidDataException("Invalid ordinary checkpoint filename.");
                                var path = Path.Combine(ordinaryResume, name + ".aubs");
                                if (!File.Exists(path)) break;
                                var bytes = File.ReadAllBytes(path);
                                var checkpoint = SnapshotCodec.Decode(bytes);
                                if (!checkpoint.Execution.Matches(ordinaryStart) || checkpoint.Rules.UniverseHash != rules.UniverseHash ||
                                    checkpoint.Rules.ScenarioHash != rules.ScenarioHash)
                                    throw new InvalidDataException("The checkpoint belongs to another battle or rule universe.");
                                prefix.Add(name, checkpoint);
                                saved.Add(new JObject { ["name"] = name, ["sha256"] = Hash(bytes) });
                                if (checkpoint.Boundary == DecisionBoundary.Action)
                                {
                                    startPhase = (int)observation["phaseIndex"]!;
                                    releaseDriver = new OrdinaryReleaseComparison(checkpoint, rules, damage, fixture, resumed: true);
                                }
                            }
                            if (startPhase == 0 || !prefix.ContainsKey("ordinary-retrieval-confirmed"))
                                throw new InvalidDataException("Resume requires the persisted post-retrieval checkpoint.");
                            row["resumedFrom"] = new JObject { ["phaseIndex"] = startPhase, ["prefixReportSha256"] = Hash(earlierReport), ["checkpoints"] = saved };
                        }
                        var predictions = releaseDriver.Run(frames, (JArray)arguments["inputs"]!, observations, output, startPhase);
                        var actualTerminal = Capture(item["after"]!).Snapshot;
                        var differences = new JArray();
                        var boundaries = new JArray();
                        var checkpointHashes = new JObject();
                        foreach (var observation in (JArray)arguments["observations"]!)
                        {
                            var name = (string)observation["name"]!;
                            var native = Capture(new JObject { ["path"] = name + ".aurabattle.json", ["sha256"] = observation["sha256"] }).Snapshot;
                            var differencesAtBoundary = OrdinaryReleaseComparison.CompareBoundary(predictions.TryGetValue(name, out var predictedBoundary)
                                ? predictedBoundary : prefix[name], native, name);
                            boundaries.Add(new JObject { ["id"] = name, ["differences"] = differencesAtBoundary.Count });
                            if (predictions.ContainsKey(name))
                                checkpointHashes[name] = Hash(File.ReadAllBytes(Path.Combine(output, name + ".aubs")));
                            foreach (var difference in differencesAtBoundary) differences.Add(difference);
                        }
                        var terminal = OrdinaryReleaseComparison.CompareTerminal(releaseDriver.Snapshot, actualTerminal);
                        if (fixture.HasEvergreen)
                        {
                            bool EmptyRoster(BattleSnapshot snapshot) => snapshot.Entities.Single(entity => entity.Kind == EntityKind.Battle)
                                .Fields["roster/enemies"].AsReferences().Count == 0;
                            row["finalEnemyRemoved"] = EmptyRoster(releaseDriver.Snapshot) && EmptyRoster(actualTerminal);
                            if ((bool?)row["finalEnemyRemoved"] != true) terminal.Add(new JObject { ["key"] = "final-enemy-removed" });
                        }
                        foreach (var difference in terminal) differences.Add(difference);
                        File.WriteAllText(Path.Combine(output, id + "-diff.json"), differences.ToString());
                        row["differences"] = differences.Count;
                        row["restores"] = releaseDriver.Restores;
                        row["restoredSelectionInPrefix"] = prefix.ContainsKey("ordinary-retrieval-cancelled") && prefix.ContainsKey("ordinary-retrieval-confirmed");
                        row["equivalentIdlePhases"] = releaseDriver.IdlePhases;
                        row["boundaryComparisons"] = boundaries;
                        row["checkpointSha256"] = checkpointHashes;
                        row["terminalDifferences"] = terminal.Count;
                        row["boundary"] = releaseDriver.Snapshot.Boundary.ToString();
                        row["success"] = differences.Count == 0 && (releaseDriver.Restores > 0 || (bool)row["restoredSelectionInPrefix"]!);
                    }
                    else if ((string?)item["operation"] == "ordinary-evergreen-expiry")
                    {
                        if (!fixture.HasEvergreen) throw new InvalidDataException("Unexpected evergreen expiry case.");
                        var admitted = releaseDriver.Snapshot;
                        releaseDriver.Run(frames, (JArray)item["arguments"]!["inputs"]!, new JArray(), output, caseName: id);
                        var predictedExpiry = releaseDriver.Snapshot;
                        var observed = Capture(item["after"]!).Snapshot;
                        var differences = OrdinaryReleaseComparison.CompareBoundary(predictedExpiry, observed, id);
                        row["evergreenExpired"] = OrdinaryReleaseComparison.EvergreenExpired(admitted, predictedExpiry) &&
                            OrdinaryReleaseComparison.EvergreenExpired(before.Snapshot, observed);
                        var snapshotBytes = SnapshotCodec.Encode(predictedExpiry);
                        File.WriteAllBytes(Path.Combine(output, id + ".aubs"), snapshotBytes);
                        row["checkpointSha256"] = Hash(snapshotBytes);
                        File.WriteAllText(Path.Combine(output, id + "-diff.json"), differences.ToString());
                        row["boundary"] = predictedExpiry.Boundary.ToString();
                        row["differences"] = differences.Count;
                        row["success"] = differences.Count == 0 && (bool)row["evergreenExpired"]!;
                    }
                    else if ((string?)item["operation"] == "ordinary-defeat")
                    {
                        releaseDriver.Run(frames, (JArray)item["arguments"]!["inputs"]!, new JArray(), output, caseName: "ordinary-defeat");
                        var observed = Capture(item["after"]!).Snapshot;
                        var differences = OrdinaryReleaseComparison.CompareDefeat(releaseDriver.Snapshot, observed);
                        File.WriteAllText(Path.Combine(output, id + "-diff.json"), differences.ToString());
                        row["boundary"] = releaseDriver.Snapshot.Boundary.ToString();
                        row["differences"] = differences.Count;
                        row["success"] = differences.Count == 0;
                    }
                    else
                    {
                        if (ordinaryStart == null) throw new InvalidDataException("Missing the preceding encounter's stamp.");
                        var rejection = releaseDriver.VerifyAdmissionRejections(ordinaryStart, before.Snapshot.Execution);
                        if (item["arguments"]!["handWindow"] is JObject handWindowFile)
                        {
                            var window = Capture(handWindowFile);
                            var confirmed = Capture(item["arguments"]!["handConfirmed"]!).Snapshot;
                            var card = (long)item["arguments"]!["handCard"]!;
                            // The raw capture carries the native choice boundary. Handback must not import an unowned window's active tweens.
                            rejection["nativeHandWindowRejected"] = releaseDriver.VerifyHandWindowRejection(window.Snapshot);
                            var hand = window.Snapshot.Zones.Single(zone => zone.Kind == CardZoneKind.Hand).Cards;
                            rejection["nativeHandWindowRetainedOwnership"] = hand.Contains(card) &&
                                !confirmed.Zones.Single(zone => zone.Kind == CardZoneKind.Hand).Cards.Contains(card) &&
                                confirmed.Execution.RunId == window.Snapshot.Execution.RunId && confirmed.Execution.BattleId == window.Snapshot.Execution.BattleId;
                        }
                        var native = Capture(item["after"]!).Snapshot;
                        var nativeMap = native.Entities.Single(entity => entity.Kind == EntityKind.Adventure).Fields;
                        var mapReady = native.Execution.RunId == before.Snapshot.Execution.RunId &&
                            nativeMap[NativeAdventureContract.Stage].AsText() is "map-ready" or "map-layout";
                        row["boundaryChecks"] = rejection;
                        row["nativeMapReady"] = mapReady;
                        row["differences"] = mapReady && rejection.Properties().All(check => (bool)check.Value) ? 0 : 1;
                        row["success"] = (int)row["differences"]! == 0;
                    }
                    row["sourceUnchanged"] = original == SnapshotCodec.SemanticFingerprint(before.Snapshot);
                    row["success"] = (bool)row["success"]! && (bool)row["sourceUnchanged"]!;
                    continue;
                }
                if ((string?)item["operation"] == "reward-money")
                {
                    var predictedReward = CompareRewardMoney.Predict(Admit(before, true), rules, damage, frames, row);
                    File.WriteAllBytes(Path.Combine(output, id + ".aubs"), SnapshotCodec.Encode(predictedReward));
                    var actualReward = Capture(item["after"]!);
                    var differences = CompareRewardMoney.Differences(predictedReward, actualReward.Snapshot);
                    File.WriteAllText(Path.Combine(output, id + "-diff.json"), differences.ToString());
                    row["differences"] = differences.Count;
                    row["sourceUnchanged"] = original == SnapshotCodec.SemanticFingerprint(before.Snapshot);
                    row["success"] = differences.Count == 0 && (bool)row["sourceUnchanged"]!;
                    if (singleCase == null && chained != null)
                    {
                        try
                        {
                            chained = CompareRewardMoney.Predict(chained, rules, damage, frames, new JObject());
                            var chainedDifferences = CompareRewardMoney.Differences(chained, actualReward.Snapshot);
                            File.WriteAllText(Path.Combine(output, id + "-chain-diff.json"), chainedDifferences.ToString());
                            row["continuousSuccess"] = chainedDifferences.Count == 0;
                        }
                        catch (Exception error) { row["continuousError"] = error.ToString(); chained = null; }
                    }
                    continue;
                }
                if ((string?)item["operation"] is "fight-win" or "reward-close-next")
                {
                    if (singleCase == "adventure-next") chained = Admit(before, true);
                    if (chained == null) throw new InvalidOperationException("The preceding independent transition has no state to continue.");
                    var operation = (string)item["operation"]!;
                    var priorEpoch = chained.Execution;
                    var transition = new AdventureTransitionComparison(chained, rules, damage);
                    chained = operation == "fight-win"
                        ? transition.Settle(frames, item["arguments"]!)
                        : transition.InitializeNext(frames, item["arguments"]!);
                    File.WriteAllBytes(Path.Combine(output, id + ".aubs"), SnapshotCodec.Encode(chained));
                    var observed = Capture(item["after"]!).Snapshot;
                    var diff = operation == "fight-win"
                        ? CompareRewardMoney.Differences(chained, observed)
                        : AdventureTransitionComparison.NextBattleDifferences(chained, observed, priorEpoch);
                    File.WriteAllText(Path.Combine(output, id + "-diff.json"), diff.ToString());
                    row["differences"] = diff.Count; row["instructions"] = transition.Instructions;
                    row["phases"] = frames.Count; row["boundary"] = chained.Boundary.ToString(); row["success"] = diff.Count == 0;
                    continue;
                }
                var world = Admit(before, adventure); var environment = new NativeBattleEnvironment(world, rules, damage); var args = item["arguments"]!;
                if ((string?)item["operation"] == "play")
                {
                    var rejected = false; try { environment.Play((long)args["card"]!, 0); } catch (NotSupportedException) { rejected = true; }
                    if (!rejected) throw new InvalidOperationException("An unbound target was accepted."); row["invalidTargetRejected"] = true;
                }
                var session = (string)item["operation"]! switch {
                    "play" => environment.Start((long)args["card"]!, (long)args["target"]!),
                    "burn-confirm" => ConfirmBurn(environment, world, (long)args["card"]!),
                    "hit" => environment.StartHit(world, (long)args["owner"]!, (int)args["amount"]!, (string)args["damageType"]!, (string)args["sourceDefinition"]!, (string)args["sourceUnit"]!),
                    "state" => environment.StartStateChange(world, (long)args["owner"]!, (long)args["value"]!),
                    "intent/execute" => environment.StartIntentAction(world, (long)args["owner"]!),
                    "intent/end-round" => environment.StartOtherEndRound(world, (long)args["owner"]!),
                    "intent/update-cooldowns" => environment.StartIntentCooldowns(world, (long)args["owner"]!),
                    "intent/plan" => environment.StartIntentPlanning(world, (long)args["owner"]!),
                    _ => throw new NotSupportedException("Unknown recorded operation.") };
                var instructions = 0; var restores = 0;
                while (true)
                {
                    var progress = session.Advance(restores == 0 ? 1 : 4096); instructions += progress.Instructions;
                    if (progress.Kind == RuleAdvanceKind.Completed) break;
                    if (progress.Kind != RuleAdvanceKind.BudgetIncomplete || instructions > 200000) throw new InvalidOperationException(progress.Kind + ":" + progress.Detail);
                    if (restores == 0) { session = environment.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(session.Snapshot()))); restores++; }
                }
                if (session.Faults.Count != 0) throw new InvalidOperationException(string.Join("\n", session.Faults));
                var driver = new NativeBattleDriver(session.Snapshot(), rules, damage);
                foreach (var frame in frames)
                {
                    float Float(string name) => StateValue.Float32Bits((int)frame[name]!).AsFloat32();
                    driver.BeginFramePhase((string)frame["phase"]!, new NativeFrameClock((int)frame["frame"]!, Float("deltaBits"), Float("unscaledBits"), Float("scaledTimeBits"), Float("unscaledTimeBits")));
                    var work = 0;
                    while (driver.HasActiveOperation)
                    {
                        var progress = driver.Advance(4096); work += progress.Instructions; instructions += progress.Instructions;
                        if (progress.Kind == RuleAdvanceKind.Completed) break;
                        if (progress.Kind != RuleAdvanceKind.BudgetIncomplete || work > 200000) throw new InvalidOperationException(progress.Kind + ":" + progress.Detail);
                    }
                }
                var predicted = driver.Snapshot;
                if (adventure) chained = predicted;
                if (original != SnapshotCodec.SemanticFingerprint(before.Snapshot)) throw new InvalidOperationException("Prediction mutated its source.");
                File.WriteAllBytes(Path.Combine(output, id + ".aubs"), SnapshotCodec.Encode(predicted));
                // The native outcome is read only after prediction has finished.
                var after = Capture(item["after"]!); var afterWorld = Admit(after, adventure);
                var expected = NativeActionComparison.Project(NativeMechanicalSurface.Project(predicted), before.Snapshot, rules.Programs);
                var actualSurface = after.Snapshot;
                if (adventure)
                {
                    var observation = actualSurface.Fork();
                    var admittedRole = afterWorld.Entities.Single(entity => entity.Kind == EntityKind.Adventure);
                    var originalRole = observation.Entities[admittedRole.Id];
                    foreach (var key in new[] { NativeAdventureContract.Admitted, "map/layoutVisualCount", "destiny/baseCost" })
                        originalRole = originalRole.WithField(key, admittedRole.Fields[key]);
                    observation.Entities[originalRole.Id] = originalRole;
                    actualSurface = observation.Build();
                }
                var actual = NativeActionComparison.Project(NativeMechanicalSurface.Project(actualSurface), before.Snapshot, rules.Programs);
                foreach (var pair in NativeAsyncProjection.Project(predicted)) expected["async/" + pair.Key] = pair.Value;
                foreach (var pair in NativeAsyncProjection.Project(afterWorld)) actual["async/" + pair.Key] = pair.Value;
                var diffs = expected.Keys.Concat(actual.Keys).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal)
                    .Where(k => !expected.TryGetValue(k, out var left) || !actual.TryGetValue(k, out var right) || left != right)
                    .Select(k => new { key = k, expected = expected.TryGetValue(k, out var left) ? left : null, actual = actual.TryGetValue(k, out var right) ? right : null }).ToArray();
                File.WriteAllText(Path.Combine(output, id + "-diff.json"), JArray.FromObject(diffs).ToString());
                var geometry = NativeActionComparison.CompareRenderGeometry(predicted, after.Snapshot);
                File.WriteAllText(Path.Combine(output, id + "-geometry.json"), JArray.FromObject(geometry).ToString());
                row["differences"] = diffs.Length; row["geometryPassed"] = geometry.All(g => g.WithinTolerance);
                row["restores"] = restores; row["instructions"] = instructions; row["phases"] = frames.Count; row["sourceUnchanged"] = true;
                row["boundary"] = predicted.Boundary.ToString(); row["success"] = diffs.Length == 0 && geometry.All(g => g.WithinTolerance) && restores > 0 && predicted.Boundary == DecisionBoundary.Action;
            }
            catch (Exception error) { row["error"] = error.ToString(); if (adventure) chained = null; }
            finally
            {
                row["milliseconds"] = watch.Elapsed.TotalMilliseconds; row["profile"] = JArray.FromObject(profile.Samples); rows.Add(row);
                File.WriteAllText(Path.Combine(output, id + "-report.json"), row.ToString());
                Console.WriteLine(id + ": " + ((bool)row["success"]! ? "passed" : "FAILED") + "; " + row["differences"] + " differences; " + row["error"]);
            }
        }
        var expectedIds = new[] { "card_2", "card_1", "perceivecard_1", "card_1-with-buff", "intent-execute", "intent-end-round", "intent-update-cooldowns", "intent-plan", "state-NoAction", "state-Default", "lifecycle", "enemy-death" };
        var expectedCases = singleCase != null ? new[] { singleCase } : adventure
            ? new[] { "adventure-burn", "adventure-victory", "adventure-gold", "adventure-next" }
            : ordinaryRelease && fixtureLevel == OrdinaryReleaseFixture.EvergreenLevel
                ? new[] { "ordinary-complete", "ordinary-handback", "ordinary-evergreen-expiry", "ordinary-defeat" }
            : ordinaryRelease ? recorded.Any(row => (string?)row["operation"] == "ordinary-defeat")
                ? new[] { "ordinary-complete", "ordinary-handback", "ordinary-defeat" }
                : new[] { "ordinary-complete", "ordinary-handback" }
            : expectedIds;
        var success = ids.SetEquals(expectedCases) && rows.All(r => (bool?)r["success"] == true) &&
            (!adventure || singleCase != null || rows.Any(row => (bool?)row["continuousSuccess"] == true));
        var comparisonKind = adventure ? "independent-adventure-comparison" : ordinaryRelease ? "independent-ordinary-combat-comparison" :
            singleCase is "ordinary-defeat" or "ordinary-handback" or "ordinary-evergreen-expiry" ?
            "independent-" + singleCase + "-comparison" : "independent-world-comparison";
        var report = new JObject { ["schemaVersion"] = 1, ["kind"] = comparisonKind, ["success"] = success, ["qualified"] = false,
            ["trainingEligible"] = false, ["nativeOutcomeInjected"] = false, ["inputManifestSha256"] = Hash(manifestBytes), ["cases"] = rows };
        if (ordinaryRelease) report["ordinaryFixtureLevel"] = fixtureLevel;
        if (ordinaryRelease && fixtureVariant != null) report["ordinaryFixtureVariant"] = fixtureVariant;
        File.WriteAllText(Path.Combine(output, "report.json"), report.ToString()); return success ? 0 : 1;
    }

    private static NativeActionSession ConfirmBurn(NativeBattleEnvironment environment, BattleSnapshot world, long card)
    {
        var choice = NativeCoroutineState.Choices(world.Fork()).Single();
        var view = choice.Prompt.Selected.Single();
        if (world.Entities.Single(entity => entity.Id == view).Fields["config"].AsReference() != card)
            throw new InvalidDataException("The confirmed card differs from the captured burn selection.");
        return environment.ResumeCoroutineChoice(world, choice.Task, choice.Prompt.Id, SelectionEndReason.Confirmed, new[] { view });
    }
}
