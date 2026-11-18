using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsBattleProbe;
using Newtonsoft.Json.Linq;

internal static class WorldBatch
{
    internal static int Run(string evidenceDirectory, string outputDirectory, string? singleAdventureCase = null)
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
        var cases = singleAdventureCase != null ? new JArray(recorded.Single(row => (string?)row["id"] == singleAdventureCase)) : recorded;
        var adventure = cases.Any(c => ((string?)c["id"])?.StartsWith("adventure-", StringComparison.Ordinal) == true);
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
                if (frames.Count == 0 || frames.Count > 20000) throw new InvalidDataException("Invalid clock trace extent.");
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
                    if (singleAdventureCase == null && chained != null)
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
                    if (singleAdventureCase == "adventure-next") chained = Admit(before, true);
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
        var expectedCases = singleAdventureCase != null ? new[] { singleAdventureCase } : adventure
            ? new[] { "adventure-burn", "adventure-victory", "adventure-gold", "adventure-next" } : expectedIds;
        var success = ids.SetEquals(expectedCases) && rows.All(r => (bool?)r["success"] == true) &&
            (!adventure || singleAdventureCase != null || rows.Any(row => (bool?)row["continuousSuccess"] == true));
        var report = new JObject { ["schemaVersion"] = 1, ["kind"] = adventure ? "independent-adventure-comparison" : "independent-world-comparison", ["success"] = success, ["qualified"] = false,
            ["trainingEligible"] = false, ["nativeOutcomeInjected"] = false, ["inputManifestSha256"] = Hash(manifestBytes), ["cases"] = rows };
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
