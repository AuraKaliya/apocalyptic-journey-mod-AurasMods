using System.Security.Cryptography;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

// Reproduce a captured input offline. No after-state is accepted or injected.
// Passing this probe is diagnostic evidence, never native transition qualification.
if (args.Length == 3 && args[0] == "--batch") { Environment.ExitCode = WorldBatch.Run(args[1], args[2]); return; }
if (args.Length == 4 && args[0] == "--review-ordinary")
{ Environment.ExitCode = OrdinaryFixtureReview.Run(args[1], args[2], args[3]); return; }
if (args.Length == 4 && args[0] == "--resume-ordinary") { Environment.ExitCode = WorldBatch.Run(args[1], args[2], ordinaryResume: args[3]); return; }
if (args.Length == 4 && args[0] == "--adventure-case" && args[1] is "adventure-gold" or "adventure-next")
{ Environment.ExitCode = WorldBatch.Run(args[2], args[3], args[1]); return; }
if (args.Length == 4 && args[0] == "--ordinary-case" && args[1] is "ordinary-defeat" or "ordinary-handback" or "ordinary-evergreen-expiry")
{ Environment.ExitCode = WorldBatch.Run(args[2], args[3], args[1]); return; }
if (args.Length == 6 && args[0] == "--compare")
{
    BattleSnapshot Read(string path) => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ? SnapshotCodec.Decode(Convert.FromBase64String((string)JObject.Parse(File.ReadAllText(path))["SnapshotBase64"]!)) : SnapshotCodec.Decode(File.ReadAllBytes(path));
    var source = Read(args[2]); var actual = Read(args[3]); var predicted = Read(args[1]); var rules = RuleArchive.ReadCandidate(File.ReadAllBytes(args[4]));
    var expected = AuraToolsBattleProbe.NativeActionComparison.Project(AuraToolsBattleProbe.NativeMechanicalSurface.Project(predicted), source, rules.Programs);
    var observed = AuraToolsBattleProbe.NativeActionComparison.Project(AuraToolsBattleProbe.NativeMechanicalSurface.Project(actual), source, rules.Programs);
    var afterDocument = JObject.Parse(File.ReadAllText(args[3]));
    var admittedAfter = NativeBattleWorldImport.Import(actual, rules, (JObject)afterDocument["AsyncInventory"]!, ((JObject)afterDocument["Blobs"]!).Properties().ToDictionary(p => p.Name, p => (string)p.Value!));
    foreach (var pair in AuraToolsBattleProbe.NativeAsyncProjection.Project(predicted)) expected["async/" + pair.Key] = pair.Value;
    foreach (var pair in AuraToolsBattleProbe.NativeAsyncProjection.Project(admittedAfter)) observed["async/" + pair.Key] = pair.Value;
    var differences = expected.Keys.Concat(observed.Keys).Distinct(StringComparer.Ordinal).OrderBy(k => k, StringComparer.Ordinal)
        .Where(k => !expected.TryGetValue(k, out var left) || !observed.TryGetValue(k, out var right) || left != right)
        .Select(k => new { key = k, expected = expected.TryGetValue(k, out var left) ? left : null, actual = observed.TryGetValue(k, out var right) ? right : null }).ToArray();
    File.WriteAllText(args[5], JArray.FromObject(differences).ToString()); Console.WriteLine("Differences: " + differences.Length); return;
}
if (args.Length >= 3 && args[0] == "--inspect")
{
    var raw = File.ReadAllBytes(args[1]);
    if (args[1].EndsWith(".json", StringComparison.OrdinalIgnoreCase)) raw = Convert.FromBase64String((string)JObject.Parse(File.ReadAllText(args[1]))["SnapshotBase64"]!);
    var inspected = SnapshotCodec.Decode(raw); var ids = args.Skip(2).Select(long.Parse).ToHashSet();
    object Value(StateValue value) => value.Kind switch {
        StateValueKind.Boolean => value.AsBoolean(), StateValueKind.Int32 => value.AsInt32(), StateValueKind.Int64 => value.AsInt64(),
        StateValueKind.Float32 => value.AsFloat32(), StateValueKind.Float64 => value.AsFloat64(), StateValueKind.EntityReference => "ref:" + value.AsReference(),
        StateValueKind.ReferenceList => value.AsReferences(), _ => value.AsText() };
    foreach (var entity in inspected.Entities.Where(e => ids.Contains(e.Id)))
        Console.WriteLine(JObject.FromObject(new { entity.Id, entity.Kind, entity.Definition, entity.OwnerId, fields = entity.Fields.ToDictionary(p => p.Key, p => Value(p.Value)) }));
    foreach (var entity in inspected.Entities.Where(e => !ids.Contains(e.Id)))
    {
        var references = entity.Fields.Where(p => p.Value.Kind == StateValueKind.EntityReference && ids.Contains(p.Value.AsReference()) ||
            p.Value.Kind == StateValueKind.ReferenceList && p.Value.AsReferences().Any(ids.Contains)).ToDictionary(p => p.Key, p => Value(p.Value));
        if (references.Count != 0) Console.WriteLine(JObject.FromObject(new { entity.Id, entity.Definition, references }));
    }
    return;
}
if (args.Length is < 5 or > 6) throw new ArgumentException("Usage: AuraToolsWorldProbe <capture.json> <catalogue.aurarules> <native-report.json> <card definition id> <new output directory> [frame-inputs.json]");
var output = Path.GetFullPath(args[4]);
if (Directory.Exists(output)) throw new IOException("Use a new diagnostic output directory.");
Directory.CreateDirectory(output);
var result = new JObject { ["kind"] = "captured-world-diagnostic", ["qualified"] = false, ["trainingEligible"] = false, ["success"] = false };
using var profiler = new RulePerformance();
var elapsed = System.Diagnostics.Stopwatch.StartNew();
try
{
    var document = JObject.Parse(File.ReadAllText(args[0]));
    if ((int?)document["SchemaVersion"] != 1 || (bool?)document["TrainingEligible"] != false || (string?)document["Purpose"] != "native-state-diagnostic")
        throw new InvalidDataException("Unknown capture contract.");
    var bytes = Convert.FromBase64String((string)document["SnapshotBase64"]!);
    string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    if (Hash(bytes) != (string?)document["SnapshotSha256"]) throw new InvalidDataException("Capture hash mismatch.");
    var snapshot = SnapshotCodec.Decode(bytes, out var version);
    if (SnapshotCodec.SemanticFingerprint(snapshot, version) != (string?)document["SemanticFingerprint"]) throw new InvalidDataException("Capture semantic fingerprint mismatch.");
    var blobs = ((JObject)document["Blobs"]!).Properties().ToDictionary(p => p.Name, p => (string)p.Value!);
    foreach (var blob in blobs) if (Hash(Convert.FromBase64String(blob.Value)) != blob.Key) throw new InvalidDataException("Capture blob hash mismatch.");
    var catalogueBytes = File.ReadAllBytes(args[1]);
    var catalogue = RuleArchive.ReadCandidate(catalogueBytes);
    var nativeReport = JObject.Parse(File.ReadAllText(args[2]));
    var types = ((JObject)nativeReport["details"]!["damageAssets"]!).Properties().ToDictionary(p => p.Name,
        p => new NativeDamageType((bool)p.Value["IgnoreDefend"]!, (bool)p.Value["CanUseTough"]!, (string)p.Value["PopUpType"]!));
    result["captureSha256"] = Hash(File.ReadAllBytes(args[0])); result["catalogueSha256"] = Hash(catalogueBytes);
    result["stage"] = "world-import";
    var admitted = NativeBattleWorldImport.Import(snapshot, catalogue, (JObject)document["AsyncInventory"]!, blobs);
    File.WriteAllBytes(Path.Combine(output, "admitted.aubs"), SnapshotCodec.Encode(admitted));
    var card = admitted.Entities.First(e => e.Kind == EntityKind.Card && e.Fields["definitionId"].AsText() == args[3] && e.Fields.ContainsKey("hand/viewIdentity")).Id;
    var target = admitted.Entities.Single(e => e.Kind == EntityKind.Battle).Fields["roster/enemies"].AsReferences().First();
    var driver = new NativeBattleDriver(admitted, catalogue, types);
    result["stage"] = "play"; driver.BeginPlay(card, target);
    var restores = 0; var instructions = 0;
    void Drain(bool restore)
    {
        var operationInstructions = 0;
        while (driver.HasActiveOperation)
        {
            var progress = driver.Advance(restore ? 97 : 8192); instructions += progress.Instructions; operationInstructions += progress.Instructions;
            if (progress.Kind == RuleAdvanceKind.Completed) break;
            if (progress.Kind != RuleAdvanceKind.BudgetIncomplete || operationInstructions > 200000)
            {
                File.WriteAllBytes(Path.Combine(output, "failed.aubs"), SnapshotCodec.Encode(driver.Snapshot));
                throw new InvalidOperationException(progress.Kind + ":" + progress.Detail);
            }
            if (restore) { driver = driver.Fork(); restores++; }
        }
    }
    Drain(true);
    if (args.Length == 6)
    {
        var frames = JArray.Parse(File.ReadAllText(args[5]));
        if (frames.Count > 20000) throw new InvalidDataException("Frame input limit exceeded.");
        var completed = 0;
        foreach (var frame in frames)
        {
            result["stage"] = "frame/" + completed + "/" + frame["phase"];
            float Number(string key) => StateValue.Float32Bits((int)frame[key]!).AsFloat32();
            driver.BeginFramePhase((string)frame["phase"]!, new NativeFrameClock((int)frame["frame"]!, Number("deltaBits"), Number("unscaledBits"), Number("scaledTimeBits"), Number("unscaledTimeBits")));
            Drain(false); result["completedPhases"] = ++completed;
            if (completed % 250 == 0)
            {
                Console.WriteLine("Advanced " + completed + "/" + frames.Count + " sampled phases in " + elapsed.Elapsed.TotalSeconds.ToString("F1") + "s.");
                File.WriteAllText(Path.Combine(output, "progress.json"), new JObject { ["completedPhases"] = completed, ["totalPhases"] = frames.Count, ["seconds"] = elapsed.Elapsed.TotalSeconds, ["profile"] = JArray.FromObject(profiler.Samples) }.ToString());
            }
        }
        if (frames.Count != 0)
        {
            var last = frames.Last!; var battle = driver.Snapshot.Entities.Single(e => e.Kind == EntityKind.Battle);
            if (battle.Fields["clock/frame"].AsInt32() != (int)last["frame"]! || battle.Fields["clock/scaledTime"].AsFloat32Bits() != (int)last["scaledTimeBits"]! ||
                battle.Fields["clock/unscaledTime"].AsFloat32Bits() != (int)last["unscaledTimeBits"]!) throw new InvalidOperationException("Absolute phase clock input was not retained exactly.");
            result["clockInputMatched"] = true;
        }
    }
    File.WriteAllBytes(Path.Combine(output, "predicted.aubs"), SnapshotCodec.Encode(driver.Snapshot));
    result["restores"] = restores; result["instructions"] = instructions; result["boundary"] = driver.Snapshot.Boundary.ToString(); result["success"] = true;
}
catch (Exception error) { result["error"] = error.ToString(); Environment.ExitCode = 1; }
finally { result["elapsedMilliseconds"] = elapsed.Elapsed.TotalMilliseconds; result["profile"] = JArray.FromObject(profiler.Samples); File.WriteAllText(Path.Combine(output, "report.json"), result.ToString()); Console.WriteLine(result.ToString()); }
