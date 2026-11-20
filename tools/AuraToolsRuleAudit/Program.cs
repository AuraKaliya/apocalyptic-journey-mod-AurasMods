using System.IO.Compression;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using AuraToolsRuleAudit;

if (args.SequenceEqual(new[] { "--self-test" })) { AuditTests.Run(); QualificationTests.Run(); RequiredScopeTests.Run(); return; }
if (args.Length is >= 11 and <= 13 && args[0] == "--freeze-ordinary-combat")
{
    var native = ReadEvidence(args[3], "native");
    var ordinaryEffective = ReadEvidence(args[4], "effective");
    OrdinaryCombatQualification.Freeze(args[1], args[2], args[3], args[4], args[5], args[6], args[7], args[8], args[9], args[10], native, ordinaryEffective,
        args.ElementAtOrDefault(11), args.ElementAtOrDefault(12));
    return;
}
if (args.Length is 6 or 8 && args[0] == "--freeze-scope")
{
    var native = ReadEvidence(args[1], "native"); var runtime = ReadEvidence(args[2], "effective");
    var compilation = JObject.Parse(File.ReadAllText(args[3])); var contract = JObject.Parse(File.ReadAllText(args[4]));
    var rewardMoney = args.Length == 8 ? RewardMoneyQualification.Read(native, runtime, compilation, args[2], args[6], args[7]) : null;
    var scope = RequiredScope.Build(native, runtime, compilation, contract, FileHash(args[4]), rewardMoney);
    var directory = Path.GetFullPath(args[5]); if (Directory.Exists(directory)) throw new IOException("Use a new frozen scope directory.");
    Directory.CreateDirectory(directory);
    JObject FileIdentity(string path)
    {
        var relative = Path.GetRelativePath(Directory.GetCurrentDirectory(), Path.GetFullPath(path));
        if (relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative)) throw new InvalidDataException("Scope evidence must be within the workspace.");
        return new JObject { ["path"] = relative.Replace('\\', '/'), ["sha256"] = FileHash(path) };
    }
    var identities = new JArray(new[] { args[1], args[2] }.SelectMany(d => new[] { "inventory.json", "report.json", "environment-final.json", "mod-isolation-result.json", "probe-receipt.json" }.Select(f => FileIdentity(Path.Combine(d, f)))));
    identities.Add(FileIdentity(args[3])); identities.Add(FileIdentity(args[4]));
    foreach (var toolSource in new[] { "tools/AuraToolsRuleAudit/RequiredScope.cs", "tools/AuraToolsRuleAudit/ScopeAudit.cs", "tools/AuraToolsRuleAudit/QualificationLedger.cs", "tools/AuraToolsRuleAudit/RewardMoneyQualification.cs", "tools/AuraToolsRuleAudit/Program.cs", "tools/AuraToolsRuleAudit/AuraToolsRuleAudit.csproj",
        "tools/AuraToolsRuleCompiler/BindingSourceIdentity.cs", "tools/AuraToolsRuleCompiler/Program.cs", "tools/AuraToolsRuleCompiler/AuraToolsRuleCompiler.csproj" }) identities.Add(FileIdentity(toolSource));
    // Binding/compiler/runtime edits invalidate their prior compilation proof too,
    // even when the report file itself has not been regenerated yet.
    foreach (var sourceRoot in new[] { "AuraToolsExp.BattleCore", "AuraToolsExp-Dev/Features/BattleCapture", "AuraToolsExp-Dev/Features/BattlePresentation" })
        foreach (var source in Directory.EnumerateFiles(sourceRoot, "*.cs", SearchOption.AllDirectories)
            .Where(p => !p.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .OrderBy(p => p, StringComparer.Ordinal)) identities.Add(FileIdentity(source));
    identities.Add(FileIdentity("AuraToolsExp.BattleCore/AuraToolsExp.BattleCore.csproj"));
    identities.Add(FileIdentity("AuraToolsExp-Dev/AuraToolsExp.Dll.csproj"));
    identities.Add(FileIdentity("AuraToolsExp-Dev/Entry.cs"));
    JObject? rewardMoneyEvidence = null;
    if (rewardMoney != null)
    {
        foreach (var path in rewardMoney.Files.Concat(new[] { "tools/AuraToolsWorldProbe/Program.cs", "tools/AuraToolsWorldProbe/WorldBatch.cs", "tools/AuraToolsWorldProbe/CompareRewardMoney.cs", "tools/AuraToolsBattleProbe/AdventureCases.cs" }))
            identities.Add(FileIdentity(path));
        var pathToEvidence = Path.Combine(directory, "reward-money-evidence.json");
        File.WriteAllText(pathToEvidence, rewardMoney.Result.ToString(Formatting.Indented));
        rewardMoneyEvidence = FileIdentity(pathToEvidence);
        identities.Add(rewardMoneyEvidence.DeepClone());
    }
    scope["inputs"] = identities.DeepClone();
    var scopePath = Path.Combine(directory, "required-scope.json"); File.WriteAllText(scopePath, scope.ToString(Formatting.Indented));
    identities.Add(FileIdentity(scopePath));
    var ledger = RequiredScope.Ledger(scope, FileIdentity(scopePath), FileIdentity(args[3]), compilation, identities, rewardMoneyEvidence);
    File.WriteAllText(Path.Combine(directory, "qualification-ledger.json"), ledger.ToString(Formatting.Indented));
    Console.WriteLine(scope["counts"]!.ToString(Formatting.None)); return;
}
if (args.Length == 4 && args[0] == "--qualify")
{
    var evaluation = QualificationLedger.Evaluate(JObject.Parse(File.ReadAllText(args[1])), args[2]);
    if (File.Exists(args[3])) throw new IOException("Use a new qualification report path.");
    File.WriteAllText(args[3], evaluation.ToString(Formatting.Indented)); Console.WriteLine(evaluation.ToString(Formatting.None)); return;
}
if (args.Length is not (3 or 4)) throw new ArgumentException("Usage: AuraToolsRuleAudit <native evidence directory> <effective evidence directory> <new output directory> [historical candidate .aurarules]");
var baseline = ReadEvidence(args[0], "native");
var effective = ReadEvidence(args[1], "effective");
var result = ScopeAudit.Build(baseline, effective);
var output = Path.GetFullPath(args[2]);
if (Directory.Exists(output)) throw new IOException("Scope revision output already exists; use a new evidence directory.");
Directory.CreateDirectory(output);
WriteLines("nodes.jsonl", result.Nodes);
WriteLines("edges.jsonl", result.Edges);
WriteLines("pending.jsonl", result.Nodes.Where(n => (string?)n["disposition"] == "blocking"));
var analyses = ((JArray)effective["methods"]!).Cast<JObject>().Select(ControlFlowAudit.Analyze).ToArray();
WriteLines("control-flow.jsonl", analyses);
var worklist = ControlFlowAudit.Worklist(effective, analyses);
File.WriteAllText(Path.Combine(output, "compiler-worklist.json"), worklist.ToString(Formatting.Indented));
File.WriteAllText(Path.Combine(output, "roots.json"), effective["roots"]!.ToString(Formatting.Indented));
result.Summary["inputs"] = new JArray(new[] { args[0], args[1] }.Select(path => new JObject {
    ["directory"] = Path.GetFullPath(path), ["inventorySha256"] = FileHash(Path.Combine(path, "inventory.json")),
    ["reportSha256"] = FileHash(Path.Combine(path, "report.json")), ["modIsolationSha256"] = FileHash(Path.Combine(path, "mod-isolation-result.json")),
    ["probeReceiptSha256"] = FileHash(Path.Combine(path, "probe-receipt.json")) }));
if (args.Length == 4) CompareHistorical(args[3]);
result.Summary["outputs"] = new JArray(Directory.GetFiles(output).OrderBy(p => p, StringComparer.Ordinal).Select(p => new JObject {
    ["file"] = Path.GetFileName(p), ["sha256"] = FileHash(p), ["bytes"] = new FileInfo(p).Length }));
File.WriteAllText(Path.Combine(output, "scope-audit.json"), result.Summary.ToString(Formatting.Indented));
Console.WriteLine(result.Summary["counts"]!.ToString(Formatting.None));
Console.WriteLine("Scope audit written. Required semantic closure and training remain unqualified.");

static JObject ReadEvidence(string directory, string mode)
{
    var report = JObject.Parse(File.ReadAllText(Path.Combine(directory, "report.json")));
    var isolation = JObject.Parse(File.ReadAllText(Path.Combine(directory, "mod-isolation-result.json")));
    var environment = JObject.Parse(File.ReadAllText(Path.Combine(directory, "environment.json")));
    var final = JObject.Parse(File.ReadAllText(Path.Combine(directory, "environment-final.json")));
    var policy = JObject.Parse(File.ReadAllText(Path.Combine(directory, "mod-isolation-input.json")));
    if ((bool?)report["success"] != true || (bool?)report["trainingEligible"] != false || (string?)report["scenario"] != "rule-audit-" + mode ||
        (bool?)isolation["passed"] != true || (int?)isolation["loadedCount"] != (mode == "native" ? 1 : 2) ||
        (string?)environment["profileSeed"] != "empty" || (bool?)final["isolated"] != true || (bool?)final["userProfileUnchanged"] != true || ((JArray)final["unhandledExceptions"]!).Count != 0 ||
        (bool?)policy["nativeAssembliesModified"] != false || !string.Equals((string?)isolation["policyInputSha256"], FileHash(Path.Combine(directory, "mod-isolation-input.json")), StringComparison.OrdinalIgnoreCase))
        throw new InvalidDataException("Unqualified provenance evidence: " + directory);
    var inventory = JObject.Parse(File.ReadAllText(Path.Combine(directory, "inventory.json")));
    if ((string?)inventory["mode"] != mode || (int?)report["details"]?["definitions"] != ((JArray)inventory["definitions"]!).Count ||
        (int?)report["details"]?["bindings"] != ((JArray)inventory["bindings"]!).Count) throw new InvalidDataException("Evidence/inventory mismatch.");
    return inventory;
}
static string FileHash(string path) => ScopeAudit.Hash(File.ReadAllBytes(path));
void WriteLines(string name, IEnumerable<JObject> values) => File.WriteAllLines(Path.Combine(output, name), values.Select(v => v.ToString(Formatting.None)), new UTF8Encoding(false));
void CompareHistorical(string candidate)
{
    using var zip = ZipFile.OpenRead(candidate);
    JObject[] ReadRows(string name)
    {
        var entry = zip.GetEntry(name) ?? throw new InvalidDataException("Missing historical candidate entry.");
        if (entry.Length > 128 * 1024 * 1024) throw new InvalidDataException("Historical candidate exceeds audit limit.");
        using var reader = new StreamReader(entry.Open());
        return reader.ReadToEnd().Split('\n').Where(line => !string.IsNullOrWhiteSpace(line)).Select(JObject.Parse).ToArray();
    }
    var definitions = ReadRows("definitions.jsonl"); var coverage = ReadRows("coverage.jsonl").Where(r => ((string)r["id"]!).StartsWith("binding:", StringComparison.Ordinal)).ToArray();
    var current = ((JArray)baseline["definitions"]!).Cast<JObject>().ToDictionary(r => (string)r["key"]!, StringComparer.Ordinal);
    var prior = definitions.ToDictionary(r => "definition:" + r["type"] + "/" + r["id"], StringComparer.Ordinal);
    var extra = prior.Where(p => !current.ContainsKey(p.Key)).Select(p => p.Key).ToHashSet(StringComparer.Ordinal);
    var changed = prior.Where(p => current.TryGetValue(p.Key, out var row) && (string?)row["hash"] != (string?)p.Value["hash"]).Select(p => p.Key).ToArray();
    var extraBindings = coverage.Where(r => extra.Contains("definition:" + ((string)r["id"]!).Substring("binding:".Length, ((string)r["id"]!).LastIndexOf('/') - "binding:".Length))).ToArray();
    var unlowered = coverage.Count(r => r["loweredProgram"]?.Type == JTokenType.Null);
    result.Summary["historicalComparison"] = new JObject { ["candidateSha256"] = FileHash(candidate), ["rawBindings"] = coverage.Length,
        ["rawUnlowered"] = unlowered, ["definitionsAbsentFromCleanBaseline"] = extra.Count, ["nativeDefinitionDifferences"] = new JArray(changed),
        ["bindingsAbsentFromCleanBaseline"] = extraBindings.Length, ["unloweredAbsentFromCleanBaseline"] = extraBindings.Count(r => r["loweredProgram"]?.Type == JTokenType.Null),
        ["remainingRawUnlowered"] = unlowered - extraBindings.Count(r => r["loweredProgram"]?.Type == JTokenType.Null),
        ["remainingRawUnloweredIsRequiredScope"] = false, ["historicalEvidenceQualification"] = "archive-only; provenance must be established by separate runtime evidence, never inferred from the archive" };
    WriteLines("historical-nonnative-candidates.jsonl", prior.Where(p => extra.Contains(p.Key)).Select(p => new JObject {
        ["key"] = p.Key, ["disposition"] = "absent-from-clean-native-baseline", ["source"] = "historical-effective-inventory; owner-chain not captured",
        ["definition"] = p.Value }));
}
