using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

namespace AuraToolsBattleProbe;

public static class RuleArchiveScenario
{
    public static int Verify()
    {
        var count = 0;
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); count++; }
        void Reject(Action action, string name)
        {
            try { action(); } catch (InvalidDataException) { count++; return; }
            throw new InvalidOperationException("Expected rule transport rejection: " + name);
        }
        var program = new RuleProgram("transport-fixture", Array.Empty<string>(), new[]
        {
            new RuleInstruction(RuleCode.Constant, output:"large", value:StateValue.Int64(long.MaxValue)),
            new RuleInstruction(RuleCode.Constant, output:"bits", value:StateValue.Float32Bits(unchecked((int)0x80000000))),
            new RuleInstruction(RuleCode.Return)
        });
        var encoded = RuleProgramJson.Encode(program); var decoded = RuleProgramJson.Decode(encoded);
        Check(decoded.Fingerprint == program.Fingerprint && decoded.Instructions[0].Value!.AsInt64() == long.MaxValue &&
            decoded.Instructions[1].Value!.AsFloat32Bits() == unchecked((int)0x80000000), "Rule JSON preserves exact integer and floating bit values.");
        var json = Encoding.UTF8.GetString(encoded);
        Reject(() => RuleProgramJson.Decode(Encoding.UTF8.GetBytes(json.Replace("\"Constant\"", "\"RunArbitraryCode\""))), "unknown opcode");
        Reject(() => RuleProgramJson.Decode(Encoding.UTF8.GetBytes(json.Replace("\"id\":\"transport-fixture\"", "\"id\":\"transport-fixture\",\"id\":\"other\""))), "duplicate property");
        Reject(() => RuleProgramJson.Decode(Encoding.UTF8.GetBytes(json.Replace("\"fingerprint\":", "\"unknown\":0,\"fingerprint\":"))), "unknown field");
        Reject(() => RuleProgramJson.Decode(Encoding.UTF8.GetBytes(json + "{}")), "trailing document");
        Reject(() => RuleProgramJson.Decode(Encoding.UTF8.GetBytes("// ignored\n" + json)), "comments");
        var files = RuleArchive.MemberNames.ToDictionary(x => x, x => Encoding.UTF8.GetBytes(x.EndsWith(".jsonl", StringComparison.Ordinal) ? "{}\n" : "{}"), StringComparer.Ordinal);
        files["programs.jsonl"] = encoded;
        files["scenario.json"] = Encoding.UTF8.GetBytes("{\"mode\":\"fixture-a\"}");
        var assemblies = new Dictionary<string, string> { ["fixture"] = new string('a', 64) };
        var archive = RuleArchive.CreateCandidate("fixture-only", files, assemblies);
        var candidate = RuleArchive.ReadCandidate(archive);
        Check(candidate.Programs.Single().Fingerprint == program.Fingerprint && !candidate.TrainingEligible && candidate.NativeAssemblies["fixture"] == assemblies["fixture"], "An intact candidate archive remains explicitly non-executable.");
        files["scenario.json"] = Encoding.UTF8.GetBytes("{\"mode\":\"fixture-b\"}");
        var other = RuleArchive.ReadCandidate(RuleArchive.CreateCandidate("fixture-only", files, assemblies));
        Check(other.UniverseHash == candidate.UniverseHash && other.ScenarioHash != candidate.ScenarioHash, "Changing scenario does not reorder the shared rule universe.");
        Reject(() => RuleArchive.ReadCandidate(Rewrite(archive, (name, bytes) => (name, name == "campaign.json" ? Encoding.UTF8.GetBytes("{\"tampered\":true}") : bytes))), "member hash mismatch");
        Reject(() => RuleArchive.ReadCandidate(Rewrite(archive, (name, bytes) => (name == "programs.jsonl" ? "../programs.jsonl" : name, bytes))), "path traversal");
        Reject(() => RuleArchive.ReadCandidate(Rewrite(archive, (name, bytes) => (name == "campaign.json" ? "scenario.json" : name, bytes))), "duplicate entry");
        Reject(() => RuleArchive.ReadCandidate(Rewrite(archive, (name, bytes) => (name, name == "manifest.json" ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("\"candidate\"", "\"ready\"")) : bytes))), "self-promotion");
        return count;
    }
    private static byte[] Rewrite(byte[] source, Func<string, byte[], (string Name, byte[] Data)> transform)
    {
        using var input = new MemoryStream(source, false); using var read = new ZipArchive(input, ZipArchiveMode.Read);
        using var output = new MemoryStream();
        using (var write = new ZipArchive(output, ZipArchiveMode.Create, true))
            foreach (var entry in read.Entries)
            {
                using var stream = entry.Open(); using var data = new MemoryStream(); stream.CopyTo(data);
                var changed = transform(entry.FullName, data.ToArray()); var target = write.CreateEntry(changed.Name);
                using var destination = target.Open(); destination.Write(changed.Data, 0, changed.Data.Length);
            }
        return output.ToArray();
    }
}
