using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using AuraShared.Core;
using AuraToolsExp.BattleCore.Rules;
using AuraToolsExp.Dll.Infrastructure;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Witch;

namespace AuraToolsExp.Dll.Features.BattleCapture;

public sealed class BattleRulesExportResult
{
    internal BattleRulesExportResult(byte[] bytes, int definitions, int bindings, int lowered)
    { Bytes = bytes; DefinitionCount = definitions; ScriptBindingCount = bindings; LoweredProgramCount = lowered; }
    public byte[] Bytes { get; }
    public int DefinitionCount { get; }
    public int ScriptBindingCount { get; }
    public int LoweredProgramCount { get; }
}

/// <summary>Effective catalogue export, including resolved static presentation assets. It does not instantiate scene objects or execute battle actions.</summary>
public static class BattleRulesExport
{
    public static string DirectoryPath => AuraSharedPaths.OwnerSystemDataDirectory(AuraToolsIds.ModId, "BattleRules");
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static BattleRulesExportResult Capture()
    {
        // Reuses the initialized main-thread/battle guard and assembly identity.
        var context = BattleCaptureRuntime.CaptureCurrent();
        if (context.Document.NativeAssemblies["AllScripts"] != NativeDifficultyPrograms.AssemblyHash ||
            context.Document.NativeAssemblies["Witch"] != "17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b" ||
            context.Document.NativeAssemblies["Witch.Core"] != "435399e8c25dbb401bcf3ce64414a986eb8ba10d3521554f6d6e1c72bd986577" ||
            context.Document.NativeAssemblies["UniTask"] != NativeTimedWork.NativeSchedulerAssemblyHash)
            throw new NotSupportedException("Native rule export requires the reviewed game assembly version.");
        var manager = BattleCaptureRuntime.Raw(typeof(Singleton<GameConfigManager>), "Instance") ?? throw new InvalidOperationException("No native table manager.");
        var tables = BattleCaptureRuntime.Raw(manager, "_tables") as IDictionary ?? throw new InvalidOperationException("No native table inventory.");
        var cache = BattleCaptureRuntime.Raw(typeof(Globals), "DataConfigCache") as IDictionary ?? throw new InvalidOperationException("No native effective definition cache.");
        var nativeIds = BattleCaptureRuntime.Raw(manager, "NativeIds") as HashSet<string> ?? throw new InvalidOperationException("No native ID inventory.");
        var registry = BattleCaptureRuntime.Raw(typeof(ScriptExecutor), "AllScriptDict") as IDictionary ?? throw new InvalidOperationException("No native compiled-program inventory.");
        var definitions = new List<JObject>(); var coverage = new List<JObject>(); var acquisition = new List<JObject>();
        var compiled = new SortedDictionary<string, Delegate>(StringComparer.Ordinal);
        foreach (DictionaryEntry entry in registry)
            if (entry.Key is string key && entry.Value is Delegate callback) compiled.Add(key, callback);
            else throw new InvalidDataException("Unexpected compiled script registry entry.");
        var lowered = new SortedDictionary<string, RuleProgram>(StringComparer.Ordinal);
        void AddProgram(RuleProgram program)
        {
            if (lowered.TryGetValue(program.Id, out var previous) && previous.Fingerprint != program.Fingerprint)
                throw new InvalidDataException("Conflicting effective script bindings: " + program.Id);
            lowered[program.Id] = program;
        }
        foreach (var program in NativeActionPrograms.All.Concat(NativeAdventurePrograms.All).Concat(NativeAdventureScriptPrograms.All).Concat(NativeAdventureUiPrograms.All).Concat(NativeBattleEntryPrograms.All).Concat(NativeAdventureStoragePrograms.All).Concat(NativeAdventureRecoveryPrograms.All).Concat(NativeAsyncPrograms.All).Concat(NativeP2Programs.All).Concat(NativeSkillPrograms.Framework).Concat(NativeSkillEffectsPrograms.Framework).Concat(NativeIntentPrograms.All).Concat(NativeLifecyclePrograms.All).Concat(NativeEnemyDeathPrograms.All)
            .Concat(NativeVitalPrograms.All).Concat(NativeBuffPrograms.All).Concat(NativeRoleWatchers.Programs)) AddProgram(program);
        var known = NativeDifficultyPrograms.Programs.Concat(NativeSkillPrograms.Content).Concat(NativeSkillEffectsPrograms.Content).ToDictionary(x => x.Id, StringComparer.Ordinal);
        var bindings = 0;
        var tableCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var orderedTables = new List<DictionaryEntry>();
        foreach (DictionaryEntry table in tables) orderedTables.Add(table);
        foreach (var table in orderedTables.OrderBy(x => x.Key.ToString(), StringComparer.Ordinal))
        {
            var dataType = table.Key.ToString()!;
            var rows = BattleCaptureRuntime.Raw(table.Value!, "dataDic") as IDictionary ?? throw new InvalidDataException("Missing raw rows: " + dataType);
            var locked = BattleCaptureRuntime.Raw(table.Value!, "LockedIds") as HashSet<string> ?? throw new InvalidDataException("Missing raw locks: " + dataType);
            tableCounts.Add(dataType, rows.Count);
            var ordinal = 0;
            foreach (DictionaryEntry row in rows)
            {
                if (row.Key is not string id || row.Value is not IDictionary<string, string> raw) throw new InvalidDataException("Invalid native definition.");
                var tableFields = new SortedDictionary<string, string>(raw, StringComparer.Ordinal);
                var cached = cache[id];
                var effective = cached == null ? null : BattleCaptureRuntime.Raw(cached, "_data") as IDictionary<string, string>;
                var fields = new SortedDictionary<string, string>(effective ?? raw, StringComparer.Ordinal);
                var cachedExecutor = cached == null ? null : BattleCaptureRuntime.Raw(cached, "scriptExecutor");
                var cachedPrograms = cachedExecutor == null ? null : BattleCaptureRuntime.Raw(cachedExecutor, "ScriptDict") as IDictionary;
                if (!fields.TryGetValue("Id", out var declaredId) || declaredId != id) throw new InvalidDataException("Native definition identity differs from its table key.");
                var hash = BattleCaptureRuntime.HashText(dataType + "\n" + JsonConvert.SerializeObject(fields));
                var dependencies = new List<string>();
                foreach (var field in fields.Where(x => x.Key.EndsWith("Script", StringComparison.Ordinal)))
                {
                    bindings++;
                    var compiledKey = SafeIdentifier(id) + "_" + SafeIdentifier(field.Key);
                    var node = "binding:" + dataType + "/" + id + "/" + field.Key;
                    dependencies.Add(node);
                    compiled.TryGetValue(compiledKey, out var callback);
                    var cachedCallback = cachedPrograms?[field.Key];
                    if (cachedCallback != null && cachedCallback is not Delegate) throw new InvalidDataException("Unknown native cached script binding.");
                    if (cachedCallback is Delegate replacement) callback = replacement;
                    var candidateId = "native:" + id + "/" + field.Key;
                    var isKnown = callback != null && callback.GetInvocationList().Length == 1 && callback.Target == null &&
                        callback.Method.Name == "Execute" && callback.Method.DeclaringType?.FullName == "AllScripts.AllScripts+" + compiledKey &&
                        callback.Method.Module.Assembly.GetName().Name == "AllScripts" &&
                        context.Document.NativeAssemblies["AllScripts"] == NativeDifficultyPrograms.AssemblyHash && known.ContainsKey(candidateId);
                    if (isKnown) AddProgram(known[candidateId]);
                    var luaSource = callback == null ? null : NativeLuaSourceObserver.Describe(callback);
                    var compilation = luaSource != null ? NativeLuaDispatch.Compile(candidateId, field.Key, luaSource) :
                        !isKnown && callback != null ? NativeValueProgramLowerer.Analyze(candidateId, callback) : null;
                    var loweringReason = compilation == null ? "" : string.Join("; ", compilation.Issues);
                    var literalProgram = compilation?.Program;
                    var literal = literalProgram != null;
                    if (literal && literalProgram != null)
                    { AddProgram(literalProgram); foreach (var dependency in compilation!.Dependencies) AddProgram(dependency); }
                    var emptyScript = callback == null && field.Value.Length == 0 && effective != null;
                    if (emptyScript) AddProgram(new RuleProgram(candidateId, new[] { "config" }, new[] { new RuleInstruction(RuleCode.Return) }));
                    coverage.Add(new JObject
                    {
                        ["id"] = node, ["definitionHash"] = hash, ["scriptFieldHash"] = BattleCaptureRuntime.HashText(field.Value),
                        ["compiledKey"] = compiledKey, ["dispatch"] = cachedCallback != null ? "cached-delegate" : callback != null ? "compiled" : field.Value.Length == 0 ? "empty" : "unadapted-lua",
                        ["luaSource"] = luaSource,
                        ["method"] = callback == null ? JValue.CreateNull() : MethodIdentity(callback),
                        ["loweredProgram"] = isKnown || literal || emptyScript ? new JValue(candidateId) : JValue.CreateNull(),
                        ["support"] = isKnown || literal || emptyScript ? "implemented-awaiting-bound-certificate" : "unverified",
                        ["loweringReason"] = loweringReason,
                        ["loweringIssues"] = new JArray(compilation?.Issues ?? Array.Empty<string>()),
                        ["cilTypesValidated"] = luaSource == null && (compilation?.TypesValidated ?? false),
                        ["cilInstructions"] = compilation?.InstructionCount ?? 0, ["cilBlocks"] = compilation?.BlockCount ?? 0,
                        ["dependenciesComplete"] = false
                    });
                }
                definitions.Add(new JObject { ["schema"] = "aura.effective-definition.v1", ["type"] = dataType, ["id"] = id,
                    ["ordinal"] = ordinal++, ["hash"] = hash, ["locked"] = locked.Contains(id), ["fields"] = JObject.FromObject(fields),
                    ["localizedText"] = dataType == "Narration" ? new Dictionary<string, string>(fields).Localize("Text") : null,
                    ["localizedName"] = fields.ContainsKey("Name") ? new Dictionary<string, string>(fields).Localize("Name") : null,
                    ["origin"] = "effective-content-overrides-unproven", ["declaredNativeId"] = nativeIds.Contains(id),
                    ["cachedDefinition"] = effective != null, ["cacheCompiling"] = cached == null ? JValue.CreateNull() : JToken.FromObject(BattleCaptureRuntime.Raw(cached, "isCompiling") ?? throw new InvalidDataException("Missing cache compiling state.")),
                    ["cacheScripts"] = cachedPrograms == null ? JValue.CreateNull() : new JObject(cachedPrograms.Keys.Cast<string>().Select(key =>
                        new JProperty(key, cachedPrograms[key] is Delegate function ? MethodIdentity(function) : throw new InvalidDataException("Invalid cached delegate.")))),
                    ["tableFields"] = JObject.FromObject(tableFields), ["dependencies"] = new JArray(dependencies) });
                if (dataType == "Card" || dataType == "Relic" || dataType == "Bless" || dataType == "EnchTag" || dataType == "Partner" || dataType == "Career")
                    acquisition.Add(new JObject { ["type"] = dataType, ["id"] = id, ["definitionHash"] = hash, ["locked"] = locked.Contains(id),
                        ["availability"] = "channel-predicate-at-runtime",["contract"]=NativeAcquisition.Contract, ["visiblePoolCertified"] = false, ["autonomousAcquisitionCertified"] = false });
            }
        }
        // Keep native programs with no current table reference: an empty/disabled
        // table does not prove that a generator or indirect call cannot reach them.
        foreach (var pair in compiled)
            coverage.Add(new JObject { ["id"] = "compiled:" + pair.Key, ["method"] = MethodIdentity(pair.Value), ["support"] = "inventory-only", ["dependenciesComplete"] = false });
        var adventure = context.Snapshot.Entities.Single(x => x.Kind == AuraToolsExp.BattleCore.EntityKind.Adventure);
        var runtime = BattleCaptureRuntime.Raw(typeof(Singleton<GameRuntimeData>), "Instance") ?? throw new InvalidOperationException("Native runtime is absent.");
        var packs = BattleCaptureRuntime.Raw(runtime, "UseCardPack") as HashSet<string> ?? throw new InvalidOperationException("Enabled pack inventory is absent.");
        var unlocks = BattleCaptureRuntime.Raw(runtime, "UnLockDataConfigs") as HashSet<string> ?? throw new InvalidOperationException("Unlock inventory is absent.");
        var tableIds = new HashSet<string>(definitions.Select(x => (string)x["id"]!), StringComparer.Ordinal);
        var unlistedCacheIds = new List<string>();
        foreach (DictionaryEntry entry in cache)
            if (entry.Key is string id && !tableIds.Contains(id)) unlistedCacheIds.Add(id);
        var scenario = new JObject { ["schema"] = "aura.rule-scenario-candidate.v1", ["mode"] = adventure.Fields["save/modeType"].AsText(),
            ["completeNativeRequired"] = true, ["tableCounts"] = JObject.FromObject(tableCounts),
            ["enabledPacks"] = new JArray(packs.OrderBy(x => x, StringComparer.Ordinal)), ["unlocks"] = new JArray(unlocks.OrderBy(x => x, StringComparer.Ordinal)),
            ["numericCulture"] = adventure.Fields[NativeDifficultyPrograms.CultureField].AsText(),
            ["cacheEntries"] = cache.Count, ["unlistedCacheIds"] = new JArray(unlistedCacheIds.OrderBy(x => x, StringComparer.Ordinal)),
            ["instanceOverridesCertified"] = false, ["contentOriginsCertified"] = false };
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["definitions.jsonl"] = Lines(definitions), ["coverage.jsonl"] = Lines(coverage), ["acquisition.jsonl"] = Lines(acquisition),
            ["programs.jsonl"] = Utf8.GetBytes(string.Join("\n", lowered.Values.Select(x => Utf8.GetString(RuleProgramJson.Encode(x))))),
            ["scenario.json"] = Bytes(scenario),
            ["campaign.json"] = Bytes(NativeAdventureManifest.Create(NativeAdventureAssetCapture.Export(context.Snapshot))),
            ["encoding.json"] = Bytes(new JObject { ["schema"] = "aura.encoding-candidate.v1", ["status"] = "not-implemented",
                ["gameKernelArtifactSha256"] = BattleCaptureRuntime.Hash(File.ReadAllBytes(typeof(RuleMachine).Assembly.Location)),
                ["nativePresentationAssets"] = NativePresentationAssetCapture.Export(),
                ["numericProfile"] = "unity-mono-25641160-f-stack-v1" })
        };
        var bytes = RuleArchive.CreateCandidate("steam-build-25641160", files, context.Document.NativeAssemblies);
        var verified = RuleArchive.ReadCandidate(bytes);
        if (verified.TrainingEligible || verified.Programs.Count != lowered.Count) throw new InvalidDataException("Invalid candidate export postcondition.");
        return new BattleRulesExportResult(bytes, definitions.Count, bindings, lowered.Count);
    }

    public static string Write(BattleRulesExportResult result)
    {
        RuleArchive.ReadCandidate(result.Bytes);
        var path = Path.Combine(DirectoryPath, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" + Guid.NewGuid().ToString("N") + ".aurarules");
        AuraSharedFileStore.WriteAllBytes(AuraToolsIds.ModId, path, result.Bytes);
        if (BattleCaptureRuntime.Hash(File.ReadAllBytes(path)) != BattleCaptureRuntime.Hash(result.Bytes)) throw new IOException("Rule archive readback mismatch.");
        return path;
    }
    private static JObject MethodIdentity(Delegate callback) => new()
    {
        ["assembly"] = callback.Method.Module.Assembly.GetName().Name, ["type"] = callback.Method.DeclaringType?.FullName,
        ["method"] = callback.Method.Name, ["token"] = callback.Method.MetadataToken,
        ["ilHash"] = BattleCaptureRuntime.Hash(callback.Method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>()),
        ["targetType"] = callback.Target?.GetType().FullName, ["invocationCount"] = callback.GetInvocationList().Length
    };
    private static string SafeIdentifier(string input)
    {
        if (input.Length == 0) throw new InvalidDataException("Empty native script identifier.");
        var value = Regex.Replace(input, "[^\\w_]", "_");
        return char.IsDigit(value[0]) ? "_" + value : value;
    }
    private static byte[] Bytes(JObject value) => Utf8.GetBytes(value.ToString(Formatting.None));
    private static byte[] Lines(IEnumerable<JObject> values) => Utf8.GetBytes(string.Join("\n", values.Select(x => x.ToString(Formatting.None))));
}
