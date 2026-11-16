using System.Security.Cryptography;
using Newtonsoft.Json.Linq;

namespace AuraToolsRuleAudit;

/// <summary>Evidence evaluation is separate from conservative discovery. Unknown scope never passes.</summary>
internal static class QualificationLedger
{
    internal static JObject Evaluate(JObject ledger, string workspace)
    {
        if ((int?)ledger["schemaVersion"] != 1 || (string?)ledger["kind"] != "aura-qualification-ledger") throw new InvalidDataException("Unknown qualification ledger.");
        var root = Path.GetFullPath(workspace).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        string PathOf(string relative)
        {
            if (Path.IsPathRooted(relative)) throw new InvalidDataException("Evidence paths must be workspace-relative.");
            var path = Path.GetFullPath(Path.Combine(root, relative));
            if (!path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Evidence path escaped its workspace.");
            return path;
        }
        string Verify(JObject file)
        {
            var path = PathOf((string?)file["path"] ?? throw new InvalidDataException("Missing evidence path."));
            var hash = (string?)file["sha256"];
            if (hash == null || hash.Length != 64 || hash.Any(c => !Uri.IsHexDigit(c))) throw new InvalidDataException("Invalid evidence hash.");
            if (!File.Exists(path)) return "missing";
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream)).Equals(hash, StringComparison.OrdinalIgnoreCase) ? "current" : "stale";
        }
        JArray Rows(string name) => ledger[name] as JArray ?? throw new InvalidDataException("Missing ledger section: " + name);
        var identities = Rows("identities").Cast<JObject>().Select(f => new JObject { ["path"] = f["path"], ["status"] = Verify(f) }).ToArray();
        var identityReady = identities.Length > 0 && identities.All(f => (string?)f["status"] == "current");
        var capabilities = Rows("capabilities").Cast<JObject>().ToDictionary(c => (string)c["id"]!, StringComparer.Ordinal);
        var results = new Dictionary<string, JObject>(StringComparer.Ordinal);
        foreach (var pair in capabilities)
        {
            var node = pair.Value; var checks = new JArray(); var evidence = node["evidence"] as JArray ?? throw new InvalidDataException("Missing capability evidence list.");
            foreach (var proof in evidence.Cast<JObject>())
            {
                var status = Verify(proof);
                if (status == "current")
                {
                    var document = JToken.Parse(File.ReadAllText(PathOf((string)proof["path"]!)));
                    var selector = (string?)proof["select"] ?? throw new InvalidDataException("Missing result selector.");
                    var value = document.SelectToken(selector, false);
                    status = value != null && proof["expected"] != null && JToken.DeepEquals(value, proof["expected"]) ? "passed" : "failed";
                }
                checks.Add(new JObject { ["path"] = proof["path"], ["status"] = status });
            }
            var disposition = (string?)node["disposition"];
            if (disposition is not ("required" or "presentation-only" or "other-profile" or "unknown")) throw new InvalidDataException("Invalid capability disposition.");
            var statusValue = !identityReady ? "stale" : disposition == "unknown" || checks.Count == 0 ? "pending" :
                checks.Any(c => (string?)c["status"] is "stale" or "missing") ? "stale" : checks.Any(c => (string?)c["status"] == "failed") ? "failed" :
                disposition == "required" ? "passed" : string.IsNullOrWhiteSpace((string?)node["rationale"]) ? "pending" : "excluded-with-evidence";
            results.Add(pair.Key, new JObject { ["id"] = pair.Key, ["status"] = statusValue, ["disposition"] = disposition, ["checks"] = checks });
        }
        var roots = new JArray(); var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Rows("roots").Cast<JObject>())
        {
            var id = (string)entry["id"]!; if (!ids.Add(id)) throw new InvalidDataException("Duplicate qualification root.");
            var pending = new Stack<string>(((JArray)entry["capabilities"]!).Values<string>().Select(s => s!)); var seen = new HashSet<string>(); var blocked = new JArray();
            while (pending.Count != 0)
            {
                var capability = pending.Pop(); if (!seen.Add(capability)) continue;
                if (!capabilities.TryGetValue(capability, out var node)) { blocked.Add(new JObject { ["id"] = capability, ["reason"] = "missing-capability" }); continue; }
                var status = (string)results[capability]["status"]!;
                if (status != "passed" && status != "excluded-with-evidence") blocked.Add(new JObject { ["id"] = capability, ["reason"] = status });
                foreach (var dependency in ((JArray)node["dependencies"]!).Values<string>()) pending.Push(dependency!);
            }
            var complete = (bool?)entry["membershipComplete"] == true && seen.Count != 0 && identityReady && blocked.Count == 0;
            roots.Add(new JObject { ["id"] = id, ["qualified"] = complete, ["membershipComplete"] = (bool?)entry["membershipComplete"] == true,
                ["reachableCapabilities"] = seen.Count, ["blockers"] = blocked });
        }
        var gateRoots = Rows("profileRoots").Values<string>().Select(s => s!).ToArray();
        var qualified = gateRoots.Length > 0 && gateRoots.All(id => roots.Any(r => (string?)r["id"] == id && (bool?)r["qualified"] == true));
        var modelRoots = (ledger["modelGateRoots"] as JArray)?.Values<string>().ToArray() ?? Array.Empty<string?>();
        var modelReady = qualified && modelRoots.Length > 0 && modelRoots.All(id => roots.Any(r => (string?)r["id"] == id && (bool?)r["qualified"] == true));
        return new JObject { ["schemaVersion"] = 1, ["kind"] = "aura-qualification-evaluation", ["profile"] = ledger["profile"], ["scopeRevision"] = ledger["scopeRevision"],
            ["profileQualified"] = qualified, ["modelDecisionReady"] = modelReady, ["identities"] = new JArray(identities), ["capabilities"] = new JArray(results.Values), ["roots"] = roots };
    }
}
