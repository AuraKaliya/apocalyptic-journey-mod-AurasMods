using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

internal sealed record AuditResult(JObject Summary, JObject[] Nodes, JObject[] Edges);

internal static class ScopeAudit
{
    internal static AuditResult Build(JObject baseline, JObject effective)
    {
        foreach (var input in new[] { baseline, effective })
            if ((string?)input["schema"] != "aura.rule-provenance-inventory.v1" || (bool?)input["trainingEligible"] != false)
                throw new InvalidDataException("Unsupported or improperly qualified inventory.");
        if ((string?)baseline["mode"] != "native" || (string?)effective["mode"] != "effective") throw new InvalidDataException("Baseline/effective roles differ.");
        if (Rows(baseline, "patches").Any()) throw new InvalidDataException("Clean native baseline contains unreviewed Harmony patches.");
        var baselineMethods = Index(baseline, "methods");
        foreach (var hook in Rows(baseline, "nativeModHooks"))
            foreach (var callback in Rows(hook, "delegates"))
                if (!baselineMethods.TryGetValue((string)callback["method"]!, out var method) ||
                    !new[] { "Witch", "Witch.Core", "AllScripts" }.Contains((string?)method["assembly"]) ||
                    (string?)callback["ilHash"] != (string?)method["ilHash"])
                    throw new InvalidDataException("Baseline hook is not attributable to a fingerprinted native method.");
        if (!JToken.DeepEquals(baseline["nativeAssemblies"], effective["nativeAssemblies"])) throw new InvalidDataException("Native assembly fingerprints differ.");
        if (!JToken.DeepEquals(baseline["roots"], effective["roots"]) || (string?)baseline["scopeRevision"] != (string?)effective["scopeRevision"])
            throw new InvalidDataException("Scope root revisions differ.");
        var nodes = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
        var edges = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
        var baseDefinitions = Index(baseline, "definitions"); var actualDefinitions = Index(effective, "definitions");
        var baseBindings = Index(baseline, "bindings"); var actualBindings = Index(effective, "bindings");
        var methodRows = Index(effective, "methods");
        var idIndex = actualDefinitions.Values.GroupBy(d => (string)d["id"]!, StringComparer.Ordinal)
            .ToDictionary(g => g.Key, g => g.Select(d => (string)d["key"]!).ToArray(), StringComparer.Ordinal);
        void Node(string key, string kind, string source, string need, string disposition, string reason, JObject? evidence = null)
        {
            if (nodes.ContainsKey(key)) throw new InvalidDataException("Duplicate audit identity: " + key);
            nodes.Add(key, new JObject { ["key"] = key, ["kind"] = kind, ["source"] = source, ["need"] = need,
                ["disposition"] = disposition, ["reason"] = reason, ["qualified"] = false, ["evidence"] = evidence });
        }
        void Edge(string from, string to, string kind, bool resolved)
        {
            var identity = from + "\n" + to + "\n" + kind;
            edges[identity] = new JObject { ["from"] = from, ["to"] = to, ["kind"] = kind, ["resolved"] = resolved };
        }
        void Obligation(string owner, string category, string reason)
        {
            var key = "unresolved:" + owner + "/" + category;
            if (!nodes.ContainsKey(key)) Node(key, "obligation", "unknown", "U", "blocking", reason);
            Edge(owner, key, category, false);
        }
        void StringClues(string owner, IEnumerable<string> values)
        {
            foreach (var value in values)
                foreach (Match token in Regex.Matches(value, @"[\p{L}\p{N}_]+"))
                    if (idIndex.TryGetValue(token.Value, out var targets))
                        foreach (var target in targets) Edge(owner, target, "literal-id-candidate", false);
        }
        foreach (var pair in actualDefinitions)
        {
            var row = pair.Value; baseDefinitions.TryGetValue(pair.Key, out var original);
            var source = original != null ? DefinitionMatches(original, row) ? "verified-native-definition" : "overridden-native-definition"
                : row["nativeOwner"]?.Type == JTokenType.String ? "known-extension-definition" : "unknown";
            // Even a verified native ID does not establish ordinary-mode reachability.
            // Acquisition, dynamic generation and mode gates are separate obligations.
            Node(pair.Key, "definition", source, "U", source == "known-extension-definition" ? "extension-adaptation-pending" : "conservative-required-pending",
                "Compare raw/effective rows, lock state and loader owner with clean runtime; ordinary-mode reachability is not inferred from table or ID.", row);
            Obligation(pair.Key, "membership-and-acquisition", "Resolve visible, obtainable, generated and mode-gated membership plus implicit/global dependencies.");
            StringClues(pair.Key, ((JObject)row["fields"]!).Properties().Where(p => p.Name != "Id").Select(p => (string?)p.Value ?? ""));
        }
        foreach (var pair in baseDefinitions.Where(p => !actualDefinitions.ContainsKey(p.Key)))
            Node(pair.Key, "definition", "missing-native-definition", "U", "blocking", "An effective catalogue removed a clean native definition.", pair.Value);
        foreach (var pair in actualBindings)
        {
            var row = pair.Value; baseBindings.TryGetValue(pair.Key, out var original);
            var owner = (string)row["definition"]!;
            if (!nodes.ContainsKey(owner)) throw new InvalidDataException("Orphan binding: " + pair.Key);
            var definitionSource = (string)nodes[owner]["source"]!;
            var source = original != null && BindingMatches(original, row) && definitionSource == "verified-native-definition" ? "verified-native-dispatch"
                : original != null ? "overridden-native-dispatch" : definitionSource == "known-extension-definition" ? "known-extension-dispatch" : "unknown";
            var empty = (string?)row["dispatch"] == "empty" && (string?)row["text"] == "" && !Rows(row, "delegates").Any();
            Node(pair.Key, "binding", source, "U", "conservative-required-pending", "Dispatch equality proves source identity, not executable dependency closure.", row);
            nodes[pair.Key]["explicitEmpty"] = empty;
            Edge(owner, pair.Key, "script-field", true);
            foreach (var callback in Rows(row, "delegates")) Edge(pair.Key, (string)callback["method"]!, "actual-delegate", true);
            if ((bool?)row["targetEnvironmentResolved"] != true)
                Obligation(pair.Key, "closure-or-lua-environment", "Wrapper identity does not describe Lua or closure state, shared upvalues or actual function source.");
            if (!empty) Obligation(pair.Key, "effect-and-dynamic-dispatch", "Static calls alone do not resolve virtual dispatch, event registration, scheduling or effect semantics.");
        }
        foreach (var pair in baseBindings.Where(p => !actualBindings.ContainsKey(p.Key)))
            Node(pair.Key, "binding", "missing-native-binding", "U", "blocking", "An effective catalogue removed a clean native script binding.", pair.Value);
        foreach (var row in Rows(effective, "compiled"))
        {
            var key = (string)row["key"]!;
            Node(key, "compiled-entry", "native-assembly-inventory", "U", "conservative-required-pending", "Retained even without table binding; indirect reachability remains unresolved.", row);
            foreach (var callback in Rows(row, "delegates")) Edge(key, (string)callback["method"]!, "compiled-delegate", true);
        }
        foreach (var pair in methodRows)
        {
            var row = pair.Value;
            Node(pair.Key, "method", "fingerprinted-runtime-method", "U", "analysis-pending", "CIL operands are dependency clues; CFG, types and effects are not yet certified.", row);
            foreach (var reference in Rows(row, "references"))
            {
                var target = (string)reference["member"]!;
                if (!methodRows.ContainsKey(target) && !nodes.ContainsKey(target))
                    Node(target, "native-member", "fingerprinted-reference", "U", "effect-binding-pending", "Requires an explicit value, object or native-effect contract.");
                Edge(pair.Key, target, (string)reference["opcode"]!, false);
            }
            StringClues(pair.Key, ((JArray)row["strings"]!).Select(s => (string)s!));
            if ((int?)row["exceptionRegions"] > 0) Obligation(pair.Key, "exception-regions", "Exception/finally regions need control-flow and unwind semantics.");
            foreach (var unresolved in Rows(row, "unresolved")) Obligation(pair.Key, "operand-" + unresolved["offset"], "Unresolved metadata operand: " + unresolved.ToString(Formatting.None));
        }
        foreach (var row in Rows(effective, "roots"))
        {
            var key = (string)row["key"]!;
            Node(key, "profile-root", "declared-ordinary-native-profile", (string)row["need"]!, "required", (string)row["reason"]!, row);
            if (row["method"]?.Type == JTokenType.String) Edge(key, (string)row["method"]!, "host-operation", true);
            if (row["methods"] is JArray rootMethods)
                foreach (var entry in rootMethods.Cast<JObject>()) Edge(key, (string)entry["key"]!, (string?)entry["role"] == "state-machine-body" ? "state-machine-entry" : "host-operation", true);
            var candidates = ((JArray)row["candidateTables"]!).Select(t => (string)t!).ToHashSet(StringComparer.Ordinal);
            foreach (var definition in actualDefinitions)
                if (candidates.Contains("*") || candidates.Contains((string)definition.Value["type"]!)) Edge(key, definition.Key, "conservative-table-candidate", false);
            Obligation(key, "dynamic-membership", "Resolve eligibility and dynamic dependencies before reducing this conservative candidate set.");
            if (key == "root:adventure/global-and-external-effects")
                Obligation(key, "remaining-host-entrypoints", "Initial roots are seeds: enumerate attack-card overrides, target/choice cancellation, damage/death scheduling, eligibility and external-choice entrypoints before root qualification.");
        }
        var originalHooks = Rows(baseline, "nativeModHooks").ToDictionary(r => (string)r["key"]!, StringComparer.Ordinal);
        foreach (var group in new[] { "patches", "nativeModHooks" })
            foreach (var row in Rows(effective, group))
            {
                var key = "runtime-modification:" + group + ":" + (string?)(row["method"] ?? row["key"]);
                var matchesNative = group == "nativeModHooks" && originalHooks.TryGetValue((string)row["key"]!, out var original) && JToken.DeepEquals(original["delegates"], row["delegates"]);
                Node(key, "runtime-modification", matchesNative ? "verified-native-hook" : "effective-modification", "U", "blocking", "Native hooks also carry mechanics (including achievements); resolve semantics and effective changes separately.", row);
                foreach (var root in Rows(effective, "roots")) Edge((string)root["key"]!, key, "unreviewed-runtime-impact", false);
            }
        foreach (var original in originalHooks)
        {
            var key = "runtime-modification:nativeModHooks:" + original.Key;
            if (nodes.ContainsKey(key)) continue;
            Node(key, "runtime-modification", "missing-native-hook", "U", "blocking", "Effective runtime removed a native registration.", original.Value);
            foreach (var root in Rows(effective, "roots")) Edge((string)root["key"]!, key, "removed-native-registration", false);
        }
        foreach (var edge in edges.Values)
            if (!nodes.ContainsKey((string)edge["from"]!) || !nodes.ContainsKey((string)edge["to"]!)) throw new InvalidDataException("Dangling dependency edge: " + edge);
        var bindingNodes = nodes.Values.Where(n => (string?)n["kind"] == "binding").ToArray();
        var summary = new JObject { ["schema"] = "aura.rule-scope-audit.v1", ["scopeRevision"] = effective["scopeRevision"],
            ["profile"] = "ordinary-native", ["auditDispositionComplete"] = true, ["semanticClosureComplete"] = false,
            ["rootDiscoveryComplete"] = false,
            ["trainingEligible"] = false, ["rawCatalogueCountsAreQualification"] = false,
            ["counts"] = new JObject { ["definitions"] = actualDefinitions.Count, ["bindings"] = actualBindings.Count,
                ["explicitEmptyBindings"] = bindingNodes.Count(n => (bool?)n["explicitEmpty"] == true),
                ["nativeDispatchMatches"] = bindingNodes.Count(n => (string?)n["source"] == "verified-native-dispatch"),
                ["roots"] = Rows(effective, "roots").Count(), ["nodes"] = nodes.Count, ["edges"] = edges.Count,
                ["unresolvedEdges"] = edges.Values.Count(e => !(bool)e["resolved"]!),
                ["blockingObligations"] = nodes.Values.Count(n => (string?)n["disposition"] == "blocking"),
                ["presentationExclusions"] = 0, ["otherProfileExclusions"] = 0,
                ["qualifiedCombatRoots"] = 0, ["qualifiedAdventureRoots"] = 0 },
            ["bindingSourceCounts"] = JObject.FromObject(bindingNodes.GroupBy(n => (string)n["source"]!).ToDictionary(g => g.Key, g => g.Count())),
            ["nextWork"] = "Resolve required-root membership, dynamic Lua/callback edges and semantic bindings using provenance evidence; independent native scenario qualification remains a separate gate" };
        return new AuditResult(summary, nodes.Values.ToArray(), edges.Values.ToArray());
    }

    private static bool DefinitionMatches(JObject a, JObject b) => new[] { "hash", "fields", "tableFields", "locked", "nativeOwner" }.All(k => JToken.DeepEquals(a[k], b[k]));
    private static bool BindingMatches(JObject a, JObject b) => new[] { "definitionHash", "textHash", "text", "dispatch", "delegates" }.All(k => JToken.DeepEquals(a[k], b[k]));
    private static IEnumerable<JObject> Rows(JObject value, string key) => (value[key] as JArray ?? throw new InvalidDataException("Missing inventory array: " + key)).Cast<JObject>();
    private static Dictionary<string, JObject> Index(JObject value, string key) => Rows(value, key).ToDictionary(r => (string)r["key"]!, StringComparer.Ordinal);
    internal static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
}
