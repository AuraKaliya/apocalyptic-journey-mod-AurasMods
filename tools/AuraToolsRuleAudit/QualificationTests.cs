using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

internal static class QualificationTests
{
    internal static void Run()
    {
        var folder = Path.Combine(Path.GetTempPath(), "aura-ledger-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(folder);
        var count = 0;
        void Check(bool yes, string why) { if (!yes) throw new Exception(why); count++; }
        void Reject(Action action) { try { action(); } catch (InvalidDataException) { count++; return; } throw new Exception("Invalid ledger accepted."); }
        try
        {
            File.WriteAllText(Path.Combine(folder, "source.txt"), "frozen source"); File.WriteAllText(Path.Combine(folder, "proof.json"), "{\"success\":true}");
            JObject FileRow(string path) => new() { ["path"] = path, ["sha256"] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(folder, path)))).ToLowerInvariant() };
            var proof = FileRow("proof.json"); proof["select"] = "success"; proof["expected"] = true;
            var ledger = new JObject { ["schemaVersion"] = 1, ["kind"] = "aura-qualification-ledger", ["profile"] = "test", ["scopeRevision"] = "fixture-v1",
                ["identities"] = new JArray(FileRow("source.txt")),
                ["capabilities"] = new JArray(new JObject { ["id"] = "action", ["disposition"] = "required", ["dependencies"] = new JArray(), ["evidence"] = new JArray(proof) }),
                ["roots"] = new JArray(new JObject { ["id"] = "combat", ["membershipComplete"] = true, ["capabilities"] = new JArray("action") }), ["profileRoots"] = new JArray("combat") };
            JObject Evaluate(JObject? value = null) => QualificationLedger.Evaluate(value ?? ledger, folder);
            Check((bool)Evaluate()["profileQualified"]!, "Current complete evidence qualifies its declared root.");
            Check(!(bool)Evaluate()["modelDecisionReady"]!, "A component profile cannot implicitly grant the model gate.");
            var pending = (JObject)ledger.DeepClone(); pending["roots"]![0]!["membershipComplete"] = false;
            Check(!(bool)Evaluate(pending)["profileQualified"]!, "Passing examples cannot close unknown membership.");
            pending = (JObject)ledger.DeepClone(); pending["capabilities"]![0]!["dependencies"] = new JArray("missing");
            Check(!(bool)Evaluate(pending)["profileQualified"]!, "An unresolved dependency blocks the root.");
            pending = (JObject)ledger.DeepClone(); pending["capabilities"]![0]!["dependencies"] = new JArray("action");
            Check((bool)Evaluate(pending)["profileQualified"]!, "A proven recursive capability is not an unresolved graph edge.");
            pending = (JObject)ledger.DeepClone(); pending["capabilities"]![0]!["evidence"] = new JArray();
            Check(!(bool)Evaluate(pending)["profileQualified"]!, "Missing tests cannot pass vacuously.");
            pending = (JObject)ledger.DeepClone(); pending["capabilities"]![0]!["disposition"] = "presentation-only";
            Check(!(bool)Evaluate(pending)["profileQualified"]!, "Presentation exclusion requires a rationale and evidence.");
            pending["capabilities"]![0]!["rationale"] = "Reviewed fixture has no mechanical effects.";
            Check((bool)Evaluate(pending)["profileQualified"]!, "Evidence-backed exclusion closes only its declared capability.");
            pending = (JObject)ledger.DeepClone(); pending["profileRoots"] = new JArray("combat", "adventure");
            Check(!(bool)Evaluate(pending)["modelDecisionReady"]!, "A missing required adventure root blocks the model gate.");
            var scope = new JObject { ["schemaVersion"] = 1, ["kind"] = "aura-frozen-required-scope", ["profile"] = "test", ["scopeRevision"] = "fixture-v1",
                ["roots"] = new JArray(new JObject { ["id"] = "combat", ["membershipComplete"] = false, ["requiredCapabilities"] = new JArray("action") }),
                ["requiredDependencies"] = new JObject { ["action"] = new JArray("missing-dynamic-target") } };
            void SaveScope(JObject target) { File.WriteAllText(Path.Combine(folder, "scope.json"), scope.ToString()); target["scope"] = FileRow("scope.json"); }
            var bound = (JObject)ledger.DeepClone(); bound["roots"]![0]!["scopeRoot"] = "combat"; SaveScope(bound);
            Check(!(bool)Evaluate(bound)["roots"]![0]!["membershipComplete"]!, "A ledger cannot override incomplete frozen membership.");
            scope["roots"]![0]!["membershipComplete"] = true; SaveScope(bound);
            Check(((JArray)Evaluate(bound)["roots"]![0]!["blockers"]!).Any(b => (string?)b["id"] == "missing-dynamic-target"), "Frozen transitive edges survive deletion from the editable ledger.");
            pending = (JObject)bound.DeepClone(); ((JObject)pending["roots"]![0]!).Remove("scopeRoot"); Reject(() => Evaluate(pending));
            pending = (JObject)bound.DeepClone(); pending["roots"] = new JArray(); pending["profileRoots"] = new JArray(); Reject(() => Evaluate(pending));
            pending = (JObject)bound.DeepClone(); pending["profileRoots"] = new JArray("substitute-root"); Reject(() => Evaluate(pending));
            pending = (JObject)bound.DeepClone(); pending["scopeRevision"] = "another-scope"; Reject(() => Evaluate(pending));
            scope["requiredDependencies"]!["action"] = new JArray(); SaveScope(bound);
            Check((bool)Evaluate(bound)["profileQualified"]!, "A complete frozen graph with current passing evidence can qualify.");
            File.AppendAllText(Path.Combine(folder, "scope.json"), " ");
            Check((string?)Evaluate(bound)["scopeStatus"] == "stale" && !(bool)Evaluate(bound)["profileQualified"]!, "A changed scope invalidates the whole bound profile.");
            File.WriteAllText(Path.Combine(folder, "proof.json"), "{\"success\":false}");
            Check((string?)Evaluate()["capabilities"]![0]!["status"] == "stale", "Changing evidence invalidates the receipt.");
            ledger["capabilities"]![0]!["evidence"]![0]!["sha256"] = FileRow("proof.json")["sha256"];
            Check((string?)Evaluate()["capabilities"]![0]!["status"] == "failed", "A current failed test is not qualification.");
            File.WriteAllText(Path.Combine(folder, "source.txt"), "changed source");
            Check((string?)Evaluate()["capabilities"]![0]!["status"] == "stale", "Source edits invalidate downstream evidence.");
            pending = (JObject)ledger.DeepClone(); pending["identities"]![0]!["path"] = "../outside"; Reject(() => Evaluate(pending));
            pending = (JObject)ledger.DeepClone(); pending["identities"]![0]!["sha256"] = "invalid"; Reject(() => Evaluate(pending));
            Console.WriteLine("Qualification ledger: " + count + " assertions passed.");
        }
        finally { File.Delete(Path.Combine(folder, "source.txt")); File.Delete(Path.Combine(folder, "proof.json")); File.Delete(Path.Combine(folder, "scope.json")); Directory.Delete(folder); }
    }
}
