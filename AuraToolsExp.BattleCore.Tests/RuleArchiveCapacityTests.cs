using System.IO.Compression;
using System.Text;
using AuraToolsExp.BattleCore.Rules;

internal static class RuleArchiveCapacityTests
{
    internal static int Run()
    {
        var checks = 0;
        void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); checks++; }
        void Reject(Action action, string why) { try { action(); } catch (InvalidDataException) { checks++; return; } throw new InvalidOperationException(why); }
        var rule = new RuleProgram("capacity:fixture", Array.Empty<string>(), new[] { new RuleInstruction(RuleCode.Return) });
        var program = RuleProgramJson.Encode(rule);
        var files = RuleArchive.MemberNames.ToDictionary(name => name, name => Encoding.UTF8.GetBytes(name.EndsWith(".jsonl") ? "{}\n" : "{}"));
        var padded = new byte[33 * 1024 * 1024]; Array.Fill(padded, (byte)' '); program.CopyTo(padded, 0); padded[program.Length] = (byte)'\n';
        files["programs.jsonl"] = padded;
        var encoded = RuleArchive.CreateCandidate("capacity-fixture", files);
        var decoded = RuleArchive.ReadCandidate(encoded);
        Check(decoded.Programs.Single().Fingerprint == rule.Fingerprint && decoded.Files["programs.jsonl"].Count == padded.Length && !decoded.TrainingEligible,
            "A valid program catalogue above the former 32 MiB ceiling round-trips without becoming qualified");
        files["coverage.jsonl"] = padded;
        Reject(() => RuleArchive.CreateCandidate("capacity-fixture", files), "Other catalogue members retain their original bound");
        files["coverage.jsonl"] = Encoding.UTF8.GetBytes("{}\n");
        files["programs.jsonl"] = new byte[RuleArchive.MaximumProgramMemberBytes + 1];
        Reject(() => RuleArchive.CreateCandidate("capacity-fixture", files), "Program writer must still enforce its finite capacity");
        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, true))
        {
            foreach (var name in RuleArchive.MemberNames.Prepend("manifest.json"))
            {
                using var stream = zip.CreateEntry(name).Open();
                var bytes = name == "programs.jsonl" ? files[name] : Encoding.UTF8.GetBytes("{}"); stream.Write(bytes);
            }
        }
        Reject(() => RuleArchive.ReadCandidate(zipBytes.ToArray()), "Reader rejects an oversized program member before parsing its body");
        return checks;
    }
}
