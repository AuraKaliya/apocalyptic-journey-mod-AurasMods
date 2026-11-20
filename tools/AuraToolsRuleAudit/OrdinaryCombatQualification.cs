using System.Security.Cryptography;
using AuraToolsBattleProbe;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

internal static class OrdinaryCombatQualification
{
    internal static void Freeze(string planPath, string freezePath, string cleanDirectory, string effectiveDirectory,
        string publicationPath, string nativeDirectory, string comparisonDirectory, string reviewPath, string compilationPath,
        string output, JObject clean, JObject effective, string? defeatReviewPath, string? handbackReviewPath)
    {
        var rootDirectory = Directory.GetCurrentDirectory();
        var identities = new SortedDictionary<string, JObject>(StringComparer.Ordinal);
        JObject Track(string path)
        {
            var relative = Path.GetRelativePath(rootDirectory, Path.GetFullPath(path)).Replace('\\', '/');
            if (Path.IsPathRooted(relative) || relative.StartsWith("../", StringComparison.Ordinal))
                throw new InvalidDataException("Ordinary evidence must be inside the workspace.");
            if (!identities.TryGetValue(relative, out var identity))
            {
                using var stream = File.OpenRead(path);
                identities.Add(relative, identity = new JObject { ["path"] = relative, ["sha256"] = Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant() });
            }
            return identity;
        }
        JObject Read(string path)
        {
            Track(path);
            return JObject.Parse(File.ReadAllText(path));
        }
        JObject From(string directory, string name) => Read(Path.Combine(directory, name));
        static void Require(bool condition, string detail)
        {
            if (!condition) throw new InvalidDataException(detail);
        }
        string Verify(string directory, JToken file)
        {
            var name = (string)file["path"]!;
            Require(Path.GetFileName(name) == name && !name.Contains('/') && !name.Contains('\\'), "Invalid ordinary evidence filename.");
            Require(JToken.DeepEquals(Track(Path.Combine(directory, name))["sha256"], file["sha256"]), "Ordinary capture changed: " + name);
            return name;
        }
        var plan = Read(planPath);
        var frozen = Read(freezePath);
        var fixture = OrdinaryReleaseFixture.Resolve((string)frozen["fixture"]!["level"]!, (string?)frozen["fixture"]!["variant"]);
        var baseline = plan["firstQualificationFixture"]!;
        var expectedFixture = baseline;
        if (fixture.HasEvergreen || fixture.HasDrawCard)
        {
            var source = frozen["fixturePlan"]!;
            var candidatePath = (string)source["path"]!;
            var candidate = Read(candidatePath);
            Require(JToken.DeepEquals(Track(candidatePath)["sha256"], source["sha256"]) &&
                (int?)candidate["schemaVersion"] == 1 && (string?)candidate["kind"] == "ordinary-combat-candidate" &&
                JToken.DeepEquals(candidate["profile"], plan["profile"]) && JToken.DeepEquals(candidate["scopeRevision"], plan["scopeRevision"]),
                "The ordinary candidate plan differs from the freeze.");
            expectedFixture = candidate["fixture"]!;
            Require(new[] { "career", "addedRelics", "addedBlessings", "addedDifficultyTags" }.All(field =>
                JToken.DeepEquals(expectedFixture[field], baseline[field])), "The ordinary candidate changed the reviewed career or modifiers.");
        }
        Require((string?)plan["scopeRevision"] == "ordinary-native-combat-release-r1" &&
            JToken.DeepEquals(expectedFixture, frozen["fixture"]) &&
            expectedFixture["permanentDeck"]!.Values<string>().SequenceEqual(fixture.PermanentDeck),
            "The planned and frozen ordinary configurations differ.");
        var freezeInputs = frozen["sourceInputs"]!.Concat(frozen["runtimeHookDependencies"]!
            .SelectMany(edge => edge["dependencyEvidence"]!));
        foreach (var input in freezeInputs)
            Require(JToken.DeepEquals(Track((string)input["path"]!)["sha256"], input["sha256"]),
                "A frozen dependency source has changed: " + (string?)input["path"]);
        var required = plan["requiredRoots"]!.Select(row => (string)row["id"]!).ToArray();
        Require(required.Length == 12 && required.Distinct().Count() == 12 &&
            required.SequenceEqual(frozen["formalRoots"]!.Values<string>()), "The ordinary scope requires all twelve declared roots.");
        foreach (var directory in new[] { cleanDirectory, effectiveDirectory })
        {
            foreach (var filename in new[] { "inventory.json", "report.json", "environment.json", "environment-final.json",
                "mod-isolation-input.json", "mod-isolation-result.json", "probe-receipt.json", "fixture-cleanup.json" })
                Track(Path.Combine(directory, filename));
            Require((string?)From(directory, "fixture-cleanup.json")["status"] == "removed",
                "An inventory fixture was not cleaned up: " + directory);
        }

        var publication = Read(publicationPath);
        var native = From(nativeDirectory, "report.json");
        var nativeEnvironment = From(nativeDirectory, "environment-final.json");
        var nativeReceipt = From(nativeDirectory, "probe-receipt.json");
        var effectiveReceipt = From(effectiveDirectory, "probe-receipt.json");
        var transaction = (string?)publication["transactionId"];
        Require(!string.IsNullOrEmpty(transaction) && (string?)nativeReceipt["packageTransactionId"] == transaction &&
            (string?)effectiveReceipt["packageTransactionId"] == transaction && publication["consumers"]!.Count() == 1 &&
            (string?)publication["consumers"]!.Single()["id"] == "AuraToolsExp",
            "Effective inventory and battle recordings must use the current AuraToolsExp-only package.");
        foreach (var file in publication["consumers"]!.Single()["files"]!)
            Require(string.Equals((string?)Track(Path.Combine(rootDirectory, (string)file["target"]!))["sha256"], (string?)file["sha256"], StringComparison.OrdinalIgnoreCase),
                "The current product byte identity differs from the capture.");
        Require((bool?)native["success"] == true && (bool?)native["trainingEligible"] == false &&
            (bool?)nativeEnvironment["isolated"] == true && (bool?)nativeEnvironment["userProfileUnchanged"] == true &&
            nativeEnvironment["unhandledExceptions"]!.Count() == 0 &&
            (bool?)From(nativeDirectory, "mod-isolation-result.json")["passed"] == true &&
            (string?)From(nativeDirectory, "fixture-cleanup.json")["status"] == "removed",
            "The ordinary combat must pass in its isolated fixture.");
        Track(Path.Combine(nativeDirectory, "mod-isolation-input.json"));
        Track(Path.Combine(nativeDirectory, "environment.json"));
        foreach (var input in nativeReceipt["inputs"]!)
            Require(string.Equals((string?)Track((string)input["path"]!)["sha256"], (string?)input["sha256"], StringComparison.OrdinalIgnoreCase),
                "The ordinary fixture source has changed since capture: " + (string?)input["path"]);

        var manifestPath = Path.Combine(nativeDirectory, "world-transitions.json");
        var manifest = Read(manifestPath);
        var comparisonPath = Path.Combine(comparisonDirectory, "report.json");
        var comparison = Read(comparisonPath);
        var review = Read(reviewPath);
        var compilation = Read(compilationPath);
        var archive = manifest["catalogue"]!;
        Verify(nativeDirectory, archive);
        Require((string?)comparison["kind"] == "independent-ordinary-combat-comparison" &&
            ((string?)manifest["ordinaryFixtureLevel"] ?? OrdinaryReleaseFixture.BaselineLevel) == fixture.Level &&
            ((string?)comparison["ordinaryFixtureLevel"] ?? OrdinaryReleaseFixture.BaselineLevel) == fixture.Level &&
            ((string?)review["ordinaryFixtureLevel"] ?? OrdinaryReleaseFixture.BaselineLevel) == fixture.Level &&
            (string?)manifest["ordinaryFixtureVariant"] == fixture.Variant &&
            (string?)comparison["ordinaryFixtureVariant"] == fixture.Variant &&
            (string?)review["ordinaryFixtureVariant"] == fixture.Variant &&
            (string?)native["details"]?["ordinaryFixtureVariant"] == fixture.Variant &&
            (!(fixture.HasEvergreen || fixture.HasDrawCard) || (bool?)comparison["success"] == true) &&
            (bool?)comparison["nativeOutcomeInjected"] == false && (bool?)comparison["trainingEligible"] == false &&
            JToken.DeepEquals(comparison["inputManifestSha256"], Track(manifestPath)["sha256"]) &&
            JToken.DeepEquals(review["sourceManifestSha256"], Track(manifestPath)["sha256"]) &&
            JToken.DeepEquals(review["independentReportSha256"], Track(comparisonPath)["sha256"]) &&
            (bool?)review["checkpointHashesVerified"] == true &&
            JToken.DeepEquals(archive["sha256"], compilation["archiveSha256"]),
            "Independent prediction, expanded review and rule compilation must bind the same input.");
        foreach (var file in review["inputs"]!)
            Require(JToken.DeepEquals(Track((string)file["path"]!)["sha256"], file["sha256"]), "An independently reviewed checkpoint changed.");

        var definitions = frozen["definitions"]!.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        var bindings = frozen["bindings"]!.ToDictionary(row => (string)row["id"]!, StringComparer.Ordinal);
        var compiled = compilation["bindings"]!.ToDictionary(row => (string)row["binding"]!, StringComparer.Ordinal);
        var cleanDefinitions = clean["definitions"]!.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        var liveDefinitions = effective["definitions"]!.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        var cleanBindings = clean["bindings"]!.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        var liveBindings = effective["bindings"]!.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        Require(JToken.DeepEquals(clean["nativeAssemblies"], effective["nativeAssemblies"]) &&
            definitions.All(pair => JToken.DeepEquals(pair.Value["hash"], cleanDefinitions[pair.Key]["hash"]) &&
                JToken.DeepEquals(pair.Value["hash"], liveDefinitions[pair.Key]["hash"])) &&
            bindings.All(pair => JToken.DeepEquals(cleanBindings[pair.Key], liveBindings[pair.Key]) &&
                (bool?)compiled[pair.Key]["compiled"] == true && JToken.DeepEquals(compiled[pair.Key]["definitionHash"], pair.Value["definitionHash"])),
            "The frozen bindings must compile against unchanged effective native definitions and dispatch.");
        var knownDefinitions = definitions.Values.Select(row => (string)row["hash"]!).ToHashSet(StringComparer.Ordinal);
        // Native status mirrors use one empty card definition without content scripts.
        var statusMirror = frozen["statusMirrorDefinition"]!;
        Require((string?)statusMirror["id"] == "" && (string?)statusMirror["dataType"] == "Card" &&
            (string?)statusMirror["hash"] == "0ac7473fb46092210ec3398779d31a5496b25b4fa93f212594514034bed4a6b9",
            "The pinned native status mirror changed.");
        knownDefinitions.Add((string)statusMirror["hash"]!);
        foreach (var row in manifest["cases"]!)
        {
            var handback = (string?)row["id"] == "ordinary-handback";
            var sealedCaptures = new List<JToken> { row["before"]! };
            if ((string?)row["id"] is "ordinary-complete" or "ordinary-evergreen-expiry") sealedCaptures.Add(row["after"]!);
            else Verify(nativeDirectory, row["after"]!);
            Verify(nativeDirectory, row["frames"]!);
            foreach (var observation in row["arguments"]?["observations"]?.AsEnumerable() ?? Enumerable.Empty<JToken>())
                sealedCaptures.Add(new JObject { ["path"] = (string)observation["name"]! + ".aurabattle.json", ["sha256"] = observation["sha256"] });
            foreach (var capture in sealedCaptures)
            {
                var file = From(nativeDirectory, Verify(nativeDirectory, capture));
                Require(((JObject)file["Definitions"]!).Properties().All(definition => knownDefinitions.Contains(definition.Name)),
                    "A combat capture used a definition beyond the reviewed closure.");
            }
            if (handback)
            {
                Verify(nativeDirectory, row["arguments"]!["handWindow"]!);
                Verify(nativeDirectory, row["arguments"]!["handConfirmed"]!);
            }
        }

        var cleanRoots = clean["roots"]!.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        var liveRoots = effective["roots"]!.ToDictionary(row => (string)row["key"]!, StringComparer.Ordinal);
        Require(required.All(id => JToken.DeepEquals(cleanRoots[id]["methods"], liveRoots[id]["methods"]) && liveRoots[id]["methods"]!.HasValues),
            "A declared combat host entry changed.");
        string[] PlayerTurnHooks(JObject inventory, string phase) => inventory["nativeModHooks"]!
            .Where(row => (string?)row["key"] == phase + ":Fight_PlayerTurn.Init")
            .SelectMany(row => row["delegates"]!).Select(entry => (string)entry["method"]!).ToArray();
        var nativeReset = PlayerTurnHooks(clean, "After");
        var effectiveReset = PlayerTurnHooks(effective, "After");
        const string sharedWrapper = "Witch:0600221C:Witch.Mod.ModConfig+<>c__DisplayClass33_0::<WrapModHook>b__0";
        Require(nativeReset.Length == 1 && nativeReset[0].EndsWith("AchievementRuntimeService::OnPlayerTurnStarted", StringComparison.Ordinal) &&
            effectiveReset.SequenceEqual(new[] { sharedWrapper, nativeReset[0] }) && PlayerTurnHooks(clean, "Before").Length == 0 &&
            PlayerTurnHooks(effective, "Before").SequenceEqual(new[] { sharedWrapper }), "The reviewed native player-turn account hook changed.");

        var observed = review["checks"]!;
        var nativeChecks = native["checks"]!.Values<string>().ToHashSet(StringComparer.Ordinal);
        bool Reviewed(params string[] keys) => keys.All(key => (bool?)observed[key] == true);
        var cases = comparison["cases"]!.ToDictionary(row => (string)row["id"]!);
        var complete = cases["ordinary-complete"];
        JToken Case(string id, string? recheckPath)
        {
            if (recheckPath == null) return cases[id];
            var recheck = Read(recheckPath);
            Require((string?)recheck["kind"] == "independent-" + id + "-comparison" && (bool?)recheck["success"] == true &&
                (bool?)recheck["nativeOutcomeInjected"] == false && (bool?)recheck["trainingEligible"] == false &&
                JToken.DeepEquals(recheck["inputManifestSha256"], Track(manifestPath)["sha256"]) && recheck["cases"]!.Count() == 1 &&
                (string?)recheck["cases"]!.Single()["id"] == id,
                "The isolated recheck must independently use the same native evidence: " + id);
            return recheck["cases"]!.Single();
        }
        var back = Case("ordinary-handback", handbackReviewPath);
        var loss = Case("ordinary-defeat", defeatReviewPath);
        var completePass = (bool?)complete["success"] == true && (bool?)complete["sourceUnchanged"] == true;
        var handbackPass = (bool?)back["success"] == true && (int?)back["differences"] == 0 && (bool?)back["sourceUnchanged"] == true;
        var lossPass = (string?)loss["id"] == "ordinary-defeat" && (string?)loss["boundary"] == "BattleSettlement" &&
            (bool?)loss["success"] == true && (int?)loss["differences"] == 0 && (bool?)loss["sourceUnchanged"] == true;
        var exactAdmission = !(fixture.HasEvergreen || fixture.HasDrawCard) ||
            (!fixture.HasDrawCard || (bool?)back["boundaryChecks"]?["unmodifiedDeckRejected"] == true &&
                nativeChecks.Contains("ordinary fixture has the reviewed permanent deck")) &&
            new[] { "staleEpochRejected", "unverifiedEncounterRejected", "unverifiedCareerRejected", "unverifiedDeckRejected",
                "unverifiedRosterRejected", "wrongAuthorityRejected", "unownedWindowRejected", "unverifiedRulesRejected", "noRuleWriterCalled" }
                .All(key => (bool?)back["boundaryChecks"]?[key] == true);
        if (fixture.HasEvergreen)
            Require(JToken.DeepEquals(Track(Path.Combine(comparisonDirectory, "ordinary-evergreen-expiry.aubs"))["sha256"],
                cases["ordinary-evergreen-expiry"]["checkpointSha256"]), "The independently predicted expiry checkpoint changed.");
        var evergreenPass = !fixture.HasEvergreen ||
            cases.TryGetValue("ordinary-evergreen-expiry", out var expiry) &&
            (bool?)expiry["success"] == true && (bool?)expiry["sourceUnchanged"] == true && (int?)expiry["differences"] == 0 &&
            (string?)expiry["boundary"] == "Action" && (bool?)expiry["evergreenExpired"] == true &&
            nativeChecks.Contains("native evergreen heals on its last turn and clears") && Reviewed("evergreenAppliedAndTicked");
        var drawCardPass = !fixture.HasDrawCard ||
            nativeChecks.Contains("native draw card adds two ordered physical cards at zero cost") &&
            nativeChecks.Contains("native consumed card leaves the battle and stays in the permanent deck") &&
            Reviewed("drawCardAddsTwoPhysicalCardsAtZeroCost", "drawCardConsumedFromCombat", "drawCardNativeBurnProgressMatches");
        var eligibility = new Dictionary<string, bool>(StringComparer.Ordinal)
        {
            ["start"] = handbackPass && exactAdmission && nativeChecks.Contains("ordinary start admits the ready player decision"),
            ["card-use"] = completePass && drawCardPass && Reviewed("defenceOneCostAndOneDiscard", "attackOneCostAndOneDiscard", "duplicateCardRejectedWithoutPayment", "accountProgressMatches"),
            ["attack-use"] = completePass && Reviewed(fixture.HasEvergreen ? "ordinaryAttackTargetIsolated" : "sameDefinitionEnemyTargetIsolated",
                "selfTargetRejectedWithoutPayment"),
            ["card-piles"] = completePass && drawCardPass && Reviewed("retainedAndRetrievedCardsPreservePhysicalIdentity", "roundAdvancesIntentAndRestoresPlayer"),
            ["card-lifetime"] = completePass && drawCardPass && Reviewed("retainedAndRetrievedCardsPreservePhysicalIdentity", "attackOneCostAndOneDiscard", "defenceOneCostAndOneDiscard"),
            ["skill-use"] = completePass && nativeChecks.Contains("retrieval achievement hooks match native routes") &&
                Reviewed("retrievalCostAndCooldown", "coolingDownSkillRejectedWithoutPayment", "unverifiedSkillHooksRejectedWithoutPayment",
                    "skillProgressPersistsThroughCancel"),
            ["hand-selection"] = handbackPass && exactAdmission && (bool?)back["boundaryChecks"]?["nativeHandWindowRejected"] == true &&
                (bool?)back["boundaryChecks"]?["nativeHandWindowRetainedOwnership"] == true,
            ["deck-selection"] = completePass && (int?)complete["restores"] >= 2 &&
                nativeChecks.Contains("native retrieval reached the same physical card") && Reviewed("retrievalCostAndCooldown", "skillProgressPersistsThroughCancel"),
            ["buff-lifetime"] = completePass && evergreenPass && Reviewed("activeBuffsMatch") && liveDefinitions.Values.Where(row =>
                    (string?)row["id"] is "buff_elements" or "buff_impregnable" or "buff_extraordinary")
                .All(row => new[] { "ReducePerUse", "ReducePerAttacked", "ReducePerTurn" }.All(field => (string?)row["fields"]![field] == "0")),
            ["turn-end"] = completePass && Reviewed("roundAdvancesIntentAndRestoresPlayer", "perTurnCardCountResets") &&
                nativeChecks.Contains("round lifecycle router has no gameplay subscribers"),
            ["status-and-death"] = completePass && lossPass && (fixture.HasEvergreen
                ? (bool?)complete["finalEnemyRemoved"] == true : Reviewed("firstEnemyDeathRemovesOnlyItsInstance")),
            ["settlement"] = completePass && handbackPass && (int?)complete["terminalDifferences"] == 0 &&
                nativeChecks.Contains("native ordinary battle reached victory before rewards") && nativeChecks.Contains("native escape returned control to the map")
        };
        Require(!Directory.Exists(output), "Use a new ordinary qualification output directory.");
        Directory.CreateDirectory(output);
        var proofPath = Path.Combine(output, "observed-fixture-proof.json");
        var proof = new JObject
        {
            ["schemaVersion"] = 1, ["kind"] = "ordinary-combat-observed-fixture", ["packageTransactionId"] = transaction,
            ["ordinaryFixtureLevel"] = fixture.Level,
            ["compiledClosure"] = true, ["bindingCount"] = bindings.Count, ["definitionCount"] = definitions.Count,
            ["nativeRootsVerified"] = new JArray(required.Select(id => liveRoots[id].DeepClone())),
            ["checkResults"] = JObject.FromObject(eligibility)
        };
        if (fixture.Variant != null) proof["ordinaryFixtureVariant"] = fixture.Variant;
        File.WriteAllText(proofPath, proof.ToString(Formatting.Indented));
        var proofId = Track(proofPath);
        var scopeRoots = new JArray();
        var ledgerRoots = new JArray();
        var capabilities = new JArray();
        var dependencies = new JObject();
        const string closure = "ordinary-combat:compiled-closure";
        JObject Check(string select) => new() { ["path"] = proofId["path"], ["sha256"] = proofId["sha256"], ["select"] = select, ["expected"] = true };
        capabilities.Add(new JObject { ["id"] = closure, ["disposition"] = "required", ["dependencies"] = new JArray(), ["evidence"] = new JArray(Check("compiledClosure")) });
        foreach (var id in required)
        {
            var name = id.Substring("root:combat/".Length);
            var capability = "fixture-evidence:" + id;
            var capabilityIds = new JArray(capability);
            scopeRoots.Add(new JObject { ["id"] = id, ["membershipComplete"] = true, ["requiredCapabilities"] = capabilityIds });
            ledgerRoots.Add(new JObject { ["id"] = id, ["scopeRoot"] = id, ["membershipComplete"] = true, ["capabilities"] = capabilityIds.DeepClone() });
            dependencies[capability] = new JArray(closure);
            capabilities.Add(new JObject { ["id"] = capability, ["disposition"] = eligibility[name] ? "required" : "unknown",
                ["dependencies"] = new JArray(), ["evidence"] = eligibility[name] ? new JArray(Check("checkResults['" + name + "']")) : new JArray() });
        }
        foreach (var directory in new[] { "AuraToolsExp.BattleCore", "AuraToolsExp-Dev/Features/BattleCapture",
            "tools/AuraToolsWorldProbe", "tools/AuraToolsRuleAudit", "tools/AuraToolsRuleCompiler" })
            foreach (var file in Directory.EnumerateFiles(directory, "*.*", SearchOption.AllDirectories)
                .Where(path => Path.GetExtension(path) is ".cs" or ".csproj" &&
                    !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(component => component is "bin" or "obj")))
                Track(file);
        var scopePath = Path.Combine(output, "required-scope.json");
        File.WriteAllText(scopePath, new JObject
        {
            ["schemaVersion"] = 1, ["kind"] = "aura-frozen-required-scope", ["profile"] = plan["profile"], ["scopeRevision"] = plan["scopeRevision"],
            ["candidate"] = frozen["fixture"], ["archiveSha256"] = archive["sha256"], ["roots"] = scopeRoots,
            ["requiredDependencies"] = dependencies, ["bindingFreeze"] = Track(freezePath).DeepClone(), ["runtimeEvidence"] = proofId.DeepClone()
        }.ToString(Formatting.Indented));
        Track(scopePath);
        var ledger = new JObject
        {
            ["schemaVersion"] = 1, ["kind"] = "aura-qualification-ledger", ["profile"] = plan["profile"], ["scopeRevision"] = plan["scopeRevision"],
            ["scope"] = Track(scopePath).DeepClone(), ["identities"] = new JArray(identities.Values.Select(value => value.DeepClone())),
            ["capabilities"] = capabilities, ["roots"] = ledgerRoots, ["profileRoots"] = new JArray(required), ["modelGateRoots"] = new JArray()
        };
        File.WriteAllText(Path.Combine(output, "qualification-ledger.json"), ledger.ToString(Formatting.Indented));
        File.WriteAllText(Path.Combine(output, "qualification-evaluation.json"), QualificationLedger.Evaluate(ledger, rootDirectory).ToString(Formatting.Indented));
        Console.WriteLine("Qualified ordinary combat roots: " + eligibility.Count(pair => pair.Value) + "/" + required.Length);
    }
}
