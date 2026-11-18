using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

/// <summary>Freeze evidence-backed entry identities and conservative domains without certifying unknown semantics.</summary>
internal static class RequiredScope
{
    internal static JObject Build(JObject baseline, JObject effective, JObject compilation, JObject contract, string contractHash,
        RewardMoneyQualification? rewardMoney = null)
    {
        _ = ScopeAudit.Build(baseline, effective); // Provenance/type/root inventory checks are shared with discovery.
        if ((int?)contract["schemaVersion"] != 1 || (string?)contract["kind"] != "native-required-root-contract" ||
            (string?)effective["scopeRevision"] != (string?)contract["scopeRevision"] || (string?)effective["rootContractSha256"] != contractHash ||
            (string?)baseline["rootContractSha256"] != contractHash || (string?)compilation["phase"] != "P5") throw new InvalidDataException("Scope contract, evidence or full compilation revision differs.");
        Dictionary<string, JObject> Index(JObject value, string field, string key) => ((JArray)value[field]!).Cast<JObject>().ToDictionary(r => (string)r[key]!, StringComparer.Ordinal);
        var definitions = Index(effective, "definitions", "key"); var originalDefinitions = Index(baseline, "definitions", "key");
        var bindings = Index(effective, "bindings", "key"); var originalBindings = Index(baseline, "bindings", "key");
        var compiled = Index(compilation, "bindings", "binding"); var frozenDefinitions = Index(compilation, "definitionInventory", "key");
        if (!definitions.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(frozenDefinitions.Keys) || !bindings.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(compiled.Keys))
            throw new InvalidDataException("The compiler denominator does not match the effective native inventory.");
        foreach (var item in definitions) if ((string?)item.Value["hash"] != (string?)frozenDefinitions[item.Key]["hash"])
            throw new InvalidDataException("The compiled content differs from the effective definition: " + item.Key);
        foreach (var assembly in new[] { "Witch", "Witch.Core", "AllScripts" })
        {
            var observed = ((JArray)effective["nativeAssemblies"]!).Single(a => (string?)a["name"] == assembly);
            if (!string.Equals((string?)observed["sha256"], (string?)compilation["nativeAssemblies"]?[assembly], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Compilation and native host identities differ: " + assembly);
        }
        var methods = Index(effective, "methods", "key"); var originalMethods = Index(baseline, "methods", "key");
        var declarations = Index(contract, "roots", "id"); var roots = Index(effective, "roots", "key");
        if (!roots.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(declarations.Keys.Select(id => "root:" + id))) throw new InvalidDataException("Native operation roots are missing or undeclared.");
        var operations = ((JArray)compilation["externalOperations"]!).Values<string>().Select(s => s!).ToHashSet(StringComparer.Ordinal);
        var covered = declarations.Values.SelectMany(r => ((JArray)r["externalOperations"]!).Values<string>()).Select(s => s!).ToHashSet(StringComparer.Ordinal);
        if (!operations.SetEquals(covered)) throw new InvalidDataException("The declared external-operation names are not completely mapped to native entry groups.");
        bool NativeDefinition(string key) => originalDefinitions.TryGetValue(key, out var original) &&
            new[] { "hash", "locked", "nativeOwner", "tableFields" }.All(field => JToken.DeepEquals(original[field], definitions[key][field]));
        bool NativeBinding(string key) => originalBindings.TryGetValue(key, out var original) &&
            new[] { "definitionHash", "textHash", "dispatch", "delegates" }.All(field => JToken.DeepEquals(original[field], bindings[key][field]));
        var rows = new JArray();
        foreach (var pair in bindings.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var binding = pair.Value; var conversion = compiled[pair.Key]; var owner = (string)binding["definition"]!;
            if ((string?)conversion["definitionHash"] != (string?)binding["definitionHash"])
                throw new InvalidDataException("Compilation/effective dispatch differs: " + pair.Key);
            var delegates = (JArray)binding["delegates"]!;
            var materialized = delegates.Count == 0 && conversion["sourceMethod"] is JObject;
            var dispatchResolved = !materialized;
            if (delegates.Count == 1)
            {
                var observed = methods[(string)delegates[0]["method"]!]; var actual = conversion["sourceMethod"];
                if (actual is not JObject || (int?)actual["invocationCount"] != 1 ||
                    !JToken.DeepEquals(actual["targetType"], delegates[0]["targetType"]) ||
                    new[] { ("assembly", "assembly"), ("type", "type"), ("method", "name"), ("token", "token"), ("ilHash", "ilHash") }
                        .Any(keys => !JToken.DeepEquals(actual[keys.Item1], observed[keys.Item2])))
                    throw new InvalidDataException("Compiler did not inspect the actually dispatched native method: " + pair.Key);
            }
            else if (materialized)
            {
                var phase = pair.Key.Substring(pair.Key.LastIndexOf('/') + 1);
                dispatchResolved = AuraToolsExp.BattleCore.Rules.NativeLuaDispatch.Verify(conversion["luaSource"], phase) &&
                    (string?)conversion["luaSource"]?["sourceSha256"] == (string?)binding["textHash"] &&
                    (string?)conversion["shape"] == "lua-observed-source";
                // Lazy Lua/function environments are not captured at the same load
                // boundary as the battle catalogue. Preserve both observations;
                // never convert an initially empty text field into a proven no-op.
                if ((string?)binding["dispatch"] is not ("empty" or "unresolved-lua") || (string?)conversion["dispatch"] != "cached-delegate")
                    throw new InvalidDataException("Unreviewed dispatch transition: " + pair.Key);
            }
            else if (delegates.Count != 0 || conversion["sourceMethod"]?.Type != JTokenType.Null)
                throw new InvalidDataException("Unsupported or mismatched multicast dispatch identity: " + pair.Key);
            var verified = NativeDefinition(owner) && NativeBinding(pair.Key);
            var empty = verified && dispatchResolved && delegates.Count == 0 && (string?)binding["dispatch"] == "empty" && (string?)conversion["dispatch"] == "empty" && (string?)binding["text"] == "";
            rows.Add(new JObject { ["id"] = pair.Key, ["definition"] = owner, ["definitionHash"] = binding["definitionHash"], ["sourceVerified"] = verified,
                ["dispatch"] = binding["dispatch"], ["compilerCaptureDispatch"] = conversion["dispatch"], ["dispatchIdentityResolved"] = dispatchResolved,
                ["laterMethod"] = conversion["sourceMethod"], ["luaSource"] = conversion["luaSource"], ["emptyVerified"] = empty, ["compiled"] = conversion["compiled"], ["program"] = conversion["program"],
                ["issues"] = conversion["issues"], ["semanticQualified"] = empty, ["membership"] = "conservative-candidate" });
        }
        var rootRows = new JArray();
        foreach (var pair in roots.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            var declaration = declarations[pair.Key.Substring(5)]; var entries = (JArray)pair.Value["methods"]!;
            var selectors = entries.Where(e => (string?)e["role"] == "entry").Select(e => (string)e["selector"]!).ToHashSet(StringComparer.Ordinal);
            if (!selectors.SetEquals(((JArray)declaration["methods"]!).Values<string>().Select(s => s!))) throw new InvalidDataException("Native method selector was not resolved: " + pair.Key);
            var callbacks = entries.Where(e => (string?)e["role"] == "registered-callback").Select(e => (string)e["selector"]!).ToHashSet(StringComparer.Ordinal);
            if (!callbacks.SetEquals(declaration["callbacks"]?.Values<string>().Select(s => s!) ?? Enumerable.Empty<string>()))
                throw new InvalidDataException("Native registered callback was not resolved: " + pair.Key);
            foreach (var entry in entries)
            {
                var key = (string)entry["key"]!;
                if (!methods.TryGetValue(key, out var method) || !originalMethods.TryGetValue(key, out var original) ||
                    (string?)entry["ilHash"] != (string?)method["ilHash"] || (string?)method["ilHash"] != (string?)original["ilHash"])
                    throw new InvalidDataException("A native root body differs from the clean baseline: " + key);
            }
            var tables = ((JArray)declaration["candidateTables"]!).Values<string>().Select(t => t!).ToArray();
            if (tables.Any(t => t != "*" && !definitions.Values.Any(d => (string?)d["type"] == t))) throw new InvalidDataException("A declared candidate table was not captured.");
            var rewardReviewed = pair.Key == RewardMoneyQualification.Root && rewardMoney != null;
            rootRows.Add(new JObject { ["id"] = pair.Key, ["need"] = declaration["need"], ["nativeMethods"] = entries,
                ["entryIdentityVerified"] = entries.Count > 0, ["externalOperations"] = declaration["externalOperations"], ["candidateTables"] = new JArray(tables),
                ["membershipComplete"] = rewardReviewed, ["requiredCapabilities"] = new JArray(new[] { "host-semantics:" + pair.Key, "membership:" + pair.Key,
                        rewardReviewed ? RewardMoneyQualification.Hooks : "runtime-hooks" }
                    .Concat(tables.Select(t => "domain:" + t))) });
        }
        var acquisition = (JArray)compilation["acquisitionInventory"]!;
        foreach (var candidate in acquisition)
        {
            var key = "definition:" + candidate["type"] + "/" + candidate["id"];
            if (!definitions.TryGetValue(key, out var definition) || (string?)definition["hash"] != (string?)candidate["definitionHash"])
                throw new InvalidDataException("Acquisition candidate does not belong to the frozen content.");
        }
        var scope = new JObject { ["schemaVersion"] = 1, ["kind"] = "aura-frozen-required-scope", ["profile"] = contract["profile"], ["scopeRevision"] = contract["scopeRevision"],
            ["rootContractSha256"] = contractHash, ["archiveSha256"] = compilation["archiveSha256"], ["declaredEntryInventoryComplete"] = true,
            ["rootDiscoveryComplete"] = false, ["semanticClosureComplete"] = false, ["modelDecisionReady"] = false, ["rawCatalogueCountsAreQualification"] = false,
            ["roots"] = rootRows, ["definitions"] = new JArray(definitions.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => new JObject {
                ["id"] = p.Key, ["type"] = p.Value["type"], ["hash"] = p.Value["hash"], ["sourceVerified"] = NativeDefinition(p.Key), ["membership"] = "conservative-candidate" })),
            ["bindings"] = rows, ["acquisitionCandidates"] = acquisition, ["literalDependencyCandidates"] = compilation["literalDependencyEdges"],
            ["counts"] = new JObject { ["rootGroups"] = rootRows.Count, ["nativeEntries"] = rootRows.Sum(r => ((JArray)r["nativeMethods"]!).Count),
                ["externalOperations"] = operations.Count, ["definitions"] = definitions.Count, ["bindings"] = rows.Count,
                ["compiledBindings"] = rows.Count(r => (bool)r["compiled"]!), ["uncompiledBindings"] = rows.Count(r => !(bool)r["compiled"]!),
                ["verifiedEmptyCallbacks"] = rows.Count(r => (bool)r["emptyVerified"]!), ["dispatchEvolutionPending"] = rows.Count(r => !(bool)r["dispatchIdentityResolved"]!), ["acquisitionCandidates"] = acquisition.Count },
            ["remaining"] = new JArray("Root/member reachability is not implied by an entry method or candidate table.",
                "Dynamic selection, effective Lua environments, virtual calls and global hook semantics remain explicit obligations.",
                "Compiled bodies require independent behavior evidence; empty callback bodies are counted separately.") };
        scope["requiredDependencies"] = DependencyMap(scope); return scope;
    }

    private static JObject DependencyMap(JObject scope)
    {
        var result = new JObject(); var definitions = ((JArray)scope["definitions"]!).Cast<JObject>().ToArray(); var bindings = (JArray)scope["bindings"]!;
        void Add(string id, IEnumerable<string> dependencies) => result.Add(id, new JArray(dependencies.Distinct(StringComparer.Ordinal).OrderBy(s => s, StringComparer.Ordinal)));
        foreach (var binding in bindings) { var id = (string)binding["id"]!; Add("dispatch:" + id, Array.Empty<string>()); Add("static:" + id, new[] { "dispatch:" + id }); Add("semantic:" + id, new[] { "static:" + id }); }
        var names = definitions.ToDictionary(d => ((string)d["id"]!).Substring(((string)d["id"]!).IndexOf('/') + 1), d => (string)d["id"]!);
        foreach (var definition in definitions)
        {
            var id = (string)definition["id"]!; var literals = ((JArray)scope["literalDependencyCandidates"]!).Where(e => (string?)e["from"] == id.Substring(id.IndexOf('/') + 1)).Select(e => names[(string)e["to"]!]);
            Add(id, bindings.Where(b => (string?)b["definition"] == id).Select(b => "semantic:" + b["id"]).Concat(literals));
        }
        foreach (var group in definitions.GroupBy(d => (string)d["type"]!)) Add("domain:" + group.Key, group.Select(d => (string)d["id"]!));
        Add("domain:*", definitions.Select(d => (string)d["id"]!)); Add("runtime-hooks", Array.Empty<string>());
        foreach (var root in (JArray)scope["roots"]!)
        {
            var id = (string)root["id"]!;
            Add("entry-identity:" + id, Array.Empty<string>()); Add("host-semantics:" + id, new[] { "entry-identity:" + id }); Add("membership:" + id, Array.Empty<string>());
            if (((JArray)root["requiredCapabilities"]!).Values<string>().Contains(RewardMoneyQualification.Hooks))
                Add(RewardMoneyQualification.Hooks, new[] { "entry-identity:" + id });
        }
        return result;
    }

    internal static JObject Ledger(JObject scope, JObject scopeFile, JObject compileFile, JObject compilation, JArray identities,
        JObject? rewardMoneyEvidence = null)
    {
        JObject Proof(JObject file, string select, JToken expected) { var result = (JObject)file.DeepClone(); result["select"] = select; result["expected"] = expected; return result; }
        JObject Capability(string id, string disposition, IEnumerable<string> dependencies, JArray evidence, string reason = "")
        {
            var required = scope["requiredDependencies"]![id] as JArray ?? throw new InvalidDataException("Missing frozen dependency contract: " + id);
            if (!required.Values<string>().ToHashSet(StringComparer.Ordinal).SetEquals(dependencies)) throw new InvalidDataException("Generated capability dependencies differ from the frozen scope.");
            return new() { ["id"] = id, ["disposition"] = disposition, ["dependencies"] = required.DeepClone(), ["evidence"] = evidence, ["rationale"] = reason };
        }
        var capabilities = new JArray(); var bindings = ((JArray)scope["bindings"]!).Cast<JObject>().ToArray();
        var compileIndexes = ((JArray)compilation["bindings"]!).Select((r, i) => ((string)r["binding"]!, i)).ToDictionary(p => p.Item1, p => p.i);
        for (var i = 0; i < bindings.Length; i++)
        {
            var binding = bindings[i]; var key = (string)binding["id"]!;
            capabilities.Add(Capability("dispatch:" + key, "required", Array.Empty<string>(), new JArray(Proof(scopeFile, "bindings[" + i + "].dispatchIdentityResolved", true))));
            capabilities.Add(Capability("static:" + key, "required", new[] { "dispatch:" + key }, new JArray(Proof(compileFile, "bindings[" + compileIndexes[key] + "].compiled", true))));
            var empty = (bool)binding["emptyVerified"]!;
            capabilities.Add(Capability("semantic:" + key, empty ? "required" : "unknown", new[] { "static:" + key },
                empty ? new JArray(Proof(scopeFile, "bindings[" + i + "].emptyVerified", true)) : new JArray(), "Nonempty behavior requires independent scenario evidence; compilation alone does not qualify it."));
        }
        var definitions = ((JArray)scope["definitions"]!).Cast<JObject>().ToArray();
        var idLookup = definitions.ToDictionary(d => ((string)d["id"]!).Substring(((string)d["id"]!).IndexOf('/') + 1), d => (string)d["id"]!);
        for (var i = 0; i < definitions.Length; i++)
        {
            var definition = definitions[i]; var key = (string)definition["id"]!;
            var literals = ((JArray)scope["literalDependencyCandidates"]!).Where(e => (string?)e["from"] == key.Substring(key.IndexOf('/') + 1))
                .Select(e => idLookup[(string)e["to"]!]);
            capabilities.Add(Capability(key, "required", bindings.Where(b => (string?)b["definition"] == key).Select(b => "semantic:" + b["id"]).Concat(literals).Distinct(),
                new JArray(Proof(scopeFile, "definitions[" + i + "].sourceVerified", true))));
        }
        foreach (var group in definitions.GroupBy(d => (string)d["type"]!)) capabilities.Add(Capability("domain:" + group.Key, "required", group.Select(d => (string)d["id"]!), new JArray(Proof(scopeFile, "declaredEntryInventoryComplete", true))));
        capabilities.Add(Capability("domain:*", "required", definitions.Select(d => (string)d["id"]!), new JArray(Proof(scopeFile, "declaredEntryInventoryComplete", true))));
        capabilities.Add(Capability("runtime-hooks", "unknown", Array.Empty<string>(), new JArray(), "Native and effective global hooks need semantic review."));
        var roots = new JArray(); var sourceRoots = (JArray)scope["roots"]!;
        for (var i = 0; i < sourceRoots.Count; i++)
        {
            var root = sourceRoots[i]; var id = (string)root["id"]!;
            var reviewed = (bool)root["membershipComplete"]!;
            capabilities.Add(Capability("entry-identity:" + id, "required", Array.Empty<string>(), new JArray(Proof(scopeFile, "roots[" + i + "].entryIdentityVerified", true))));
            var rewardProof = reviewed && id == RewardMoneyQualification.Root
                ? rewardMoneyEvidence ?? throw new InvalidDataException("Reviewed money reward scope lacks its evidence.")
                : null;
            capabilities.Add(Capability("host-semantics:" + id, rewardProof == null ? "unknown" : "required", new[] { "entry-identity:" + id },
                rewardProof == null ? new JArray() : new JArray(Proof(rewardProof, "nativeBehaviorMatched", true))));
            capabilities.Add(Capability("membership:" + id, rewardProof == null ? "unknown" : "required", Array.Empty<string>(),
                rewardProof == null ? new JArray() : new JArray(Proof(rewardProof, "membershipComplete", true))));
            if (rewardProof != null)
                capabilities.Add(Capability(RewardMoneyQualification.Hooks, "required", new[] { "entry-identity:" + id },
                    new JArray(Proof(rewardProof, "effectiveHooksReviewed", true))));
            roots.Add(new JObject { ["id"] = id, ["scopeRoot"] = id, ["membershipComplete"] = reviewed, ["capabilities"] = root["requiredCapabilities"] });
        }
        return new JObject { ["schemaVersion"] = 1, ["kind"] = "aura-qualification-ledger", ["profile"] = scope["profile"], ["scopeRevision"] = scope["scopeRevision"],
            ["scope"] = scopeFile.DeepClone(), ["identities"] = identities, ["capabilities"] = capabilities, ["roots"] = roots,
            ["profileRoots"] = new JArray(sourceRoots.Select(r => (string)r["id"]!)), ["modelGateRoots"] = new JArray(sourceRoots.Select(r => (string)r["id"]!)) };
    }
}
