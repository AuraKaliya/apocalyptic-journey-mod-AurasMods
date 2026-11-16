using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class RuleArchiveCandidate
{
    internal RuleArchiveCandidate(string build, IReadOnlyDictionary<string, string> assemblies, IReadOnlyDictionary<string, byte[]> files, IReadOnlyList<RuleProgram> programs, string universe, string scenario)
    {
        GameBuild = build; Programs = programs; UniverseHash = universe; ScenarioHash = scenario;
        NativeAssemblies = new ReadOnlyDictionary<string, string>(assemblies.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal));
        Files = new ReadOnlyDictionary<string, IReadOnlyList<byte>>(files.ToDictionary(x => x.Key, x => (IReadOnlyList<byte>)Array.AsReadOnly((byte[])x.Value.Clone()), StringComparer.Ordinal));
    }
    public string GameBuild { get; }
    public IReadOnlyDictionary<string, string> NativeAssemblies { get; }
    public string UniverseHash { get; }
    public string ScenarioHash { get; }
    public IReadOnlyDictionary<string, IReadOnlyList<byte>> Files { get; }
    public IReadOnlyList<RuleProgram> Programs { get; }
    // Container/program integrity is not certification of definitions, acquisition pools, campaigns or adapters.
    public bool TrainingEligible => false;
}

/// <summary>All-or-nothing candidate archive transport. It never installs a package or trusts a readiness claim.</summary>
public static class RuleArchive
{
    public const int MaximumArchiveBytes = 64 * 1024 * 1024;
    public const int MaximumMemberBytes = 32 * 1024 * 1024;
    public const int MaximumProgramMemberBytes = 64 * 1024 * 1024;
    public const int MaximumExpandedBytes = 128 * 1024 * 1024;
    private static int MemberLimit(string name) => name == "manifest.json" ? RuleProgramJson.MaximumRecordBytes : name == "programs.jsonl" ? MaximumProgramMemberBytes : MaximumMemberBytes;
    public static readonly IReadOnlyList<string> MemberNames = Array.AsReadOnly(new[]
        { "definitions.jsonl", "programs.jsonl", "acquisition.jsonl", "campaign.json", "scenario.json", "coverage.jsonl", "encoding.json" });
    private static readonly UTF8Encoding Utf8 = new(false, true);

    public static byte[] CreateCandidate(string gameBuild, IReadOnlyDictionary<string, byte[]> files, IReadOnlyDictionary<string, string>? nativeAssemblies = null)
    {
        Require.Text(gameBuild, nameof(gameBuild));
        var assemblies = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in nativeAssemblies ?? new Dictionary<string, string>()) assemblies.Add(Require.Text(pair.Key, "assembly"), Require.Hash(pair.Value, "assembly hash"));
        ValidateInventory(files.Keys); var copy = new Dictionary<string, byte[]>(StringComparer.Ordinal); long total = 0;
        foreach (var name in MemberNames)
        {
            var bytes = files[name] ?? throw new InvalidDataException("Null rule member.");
            if (bytes.Length > MemberLimit(name)) throw new InvalidDataException("Rule member exceeds size limit: " + name + " (" + bytes.Length + "/" + MemberLimit(name) + ").");
            if ((total += bytes.Length) > MaximumExpandedBytes) throw new InvalidDataException("Rule members exceed total expanded size limit.");
            copy.Add(name, (byte[])bytes.Clone());
        }
        ValidateContent(copy);
        var inventory = new JArray(MemberNames.Select(name => new JObject { ["name"] = name, ["bytes"] = copy[name].Length, ["sha256"] = Hash(copy[name]) }));
        var manifest = new JObject
        {
            ["schema"] = "aura.battle.rules.v1", ["kind"] = "candidate", ["gameBuild"] = gameBuild,
            ["exporter"] = "aura.rules-candidate.v1", ["kernel"] = "aura.rule-machine.v1", ["assemblies"] = JObject.FromObject(assemblies),
            ["universeHash"] = Universe(gameBuild, assemblies, copy), ["scenarioHash"] = Hash(copy["scenario.json"]), ["members"] = inventory
        };
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        {
            Write(zip, "manifest.json", Utf8.GetBytes(manifest.ToString(Formatting.None)));
            foreach (var name in MemberNames) Write(zip, name, copy[name]);
        }
        if (stream.Length > MaximumArchiveBytes) throw new InvalidDataException("Compressed rule archive exceeds limit.");
        return stream.ToArray();
    }
    public static RuleArchiveCandidate ReadCandidate(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0 || bytes.Length > MaximumArchiveBytes) throw new InvalidDataException("Invalid archive length.");
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase); long expanded = 0;
        using var stream = new MemoryStream(bytes, false);
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Read, true))
        {
            if (zip.Entries.Count != MemberNames.Count + 1) throw new InvalidDataException("Unexpected archive member count.");
            foreach (var entry in zip.Entries)
            {
                var name = entry.FullName;
                if (name != "manifest.json" && !MemberNames.Contains(name) || !names.Add(name)) throw new InvalidDataException("Unknown, duplicate or noncanonical archive path.");
                if (entry.Length < 0 || entry.Length > MemberLimit(name))
                    throw new InvalidDataException("Expanded member exceeds limit.");
                using var input = entry.Open(); using var output = new MemoryStream(); var buffer = new byte[65536];
                int count;
                while ((count = input.Read(buffer, 0, buffer.Length)) != 0)
                {
                    expanded += count;
                    if (output.Length + count > MemberLimit(name) || expanded > MaximumExpandedBytes) throw new InvalidDataException("Expanded archive exceeds limit.");
                    output.Write(buffer, 0, count);
                }
                if (output.Length != entry.Length) throw new InvalidDataException("Archive member length changed while reading.");
                files.Add(name, output.ToArray());
            }
        }
        var manifest = RuleProgramJson.StrictObject(files["manifest.json"], RuleProgramJson.MaximumRecordBytes);
        RuleProgramJson.Keys(manifest, "schema", "kind", "gameBuild", "exporter", "kernel", "assemblies", "universeHash", "scenarioHash", "members");
        if (RuleProgramJson.Text(manifest, "schema") != "aura.battle.rules.v1" || RuleProgramJson.Text(manifest, "kind") != "candidate")
            throw new InvalidDataException("Unsupported or self-promoted rule archive.");
        if (RuleProgramJson.Text(manifest, "exporter") != "aura.rules-candidate.v1" || RuleProgramJson.Text(manifest, "kernel") != "aura.rule-machine.v1")
            throw new InvalidDataException("Unknown exporter or execution kernel.");
        var assemblies = new SortedDictionary<string, string>(StringComparer.Ordinal);
        if (manifest["assemblies"] is not JObject assemblyObject) throw new InvalidDataException("Missing native assembly identity.");
        foreach (var pair in assemblyObject.Properties()) assemblies.Add(Require.Text(pair.Name, "assembly"), Require.Hash(RuleProgramJson.Text(assemblyObject, pair.Name), "assembly hash"));
        var build = Require.Text(RuleProgramJson.Text(manifest, "gameBuild"), "gameBuild");
        var declared = new HashSet<string>(StringComparer.Ordinal);
        foreach (var token in RuleProgramJson.Array(manifest, "members"))
        {
            var member = token as JObject ?? throw new InvalidDataException("Invalid member declaration.");
            RuleProgramJson.Keys(member, "name", "bytes", "sha256"); var name = RuleProgramJson.Text(member, "name");
            if (!MemberNames.Contains(name) || !declared.Add(name) || files[name].Length != RuleProgramJson.Integer(member, "bytes") || Hash(files[name]) != RuleProgramJson.Text(member, "sha256"))
                throw new InvalidDataException("Rule member identity mismatch.");
        }
        ValidateInventory(declared); files.Remove("manifest.json");
        var universe = Universe(build, assemblies, files); var scenario = Hash(files["scenario.json"]);
        if (universe != RuleProgramJson.Text(manifest, "universeHash") || scenario != RuleProgramJson.Text(manifest, "scenarioHash")) throw new InvalidDataException("Rule/scenario fingerprint mismatch.");
        var programs = ValidateContent(files);
        return new RuleArchiveCandidate(build, assemblies, files, programs, universe, scenario);
    }
    private static IReadOnlyList<RuleProgram> ValidateContent(IReadOnlyDictionary<string, byte[]> files)
    {
        var programs = Lines(files["programs.jsonl"]).Select(RuleProgramJson.Decode).ToArray();
        var registry = programs.ToDictionary(x => x.Id, StringComparer.Ordinal);
        foreach (var program in programs)
            foreach (var call in program.Instructions.Where(x => x.Code == RuleCode.Call || x.Code == RuleCode.BindDelegate || x.Code == RuleCode.TryCall && x.Input.Length == 0))
                if (!registry.TryGetValue(call.Key, out var target) || (call.Code == RuleCode.BindDelegate ? call.Target : call.Arguments.Count) != target.Parameters.Count)
                    throw new InvalidDataException("Unresolved program call or argument count.");
        foreach (var name in new[] { "definitions.jsonl", "acquisition.jsonl", "coverage.jsonl" })
            foreach (var line in Lines(files[name])) RuleProgramJson.StrictObject(line, RuleProgramJson.MaximumRecordBytes);
        foreach (var name in new[] { "campaign.json", "scenario.json", "encoding.json" })
            RuleProgramJson.StrictObject(files[name], MaximumMemberBytes);
        // These remaining documents are preserved as candidates, not interpreted as certified game semantics.
        return Array.AsReadOnly(programs);
    }
    private static IEnumerable<byte[]> Lines(byte[] bytes)
    {
        string text;
        try { text = Utf8.GetString(bytes); } catch (DecoderFallbackException error) { throw new InvalidDataException("Invalid JSONL UTF-8.", error); }
        using var reader = new StringReader(text); string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (string.IsNullOrWhiteSpace(line)) continue;
            var encoded = Utf8.GetBytes(line);
            if (encoded.Length > RuleProgramJson.MaximumRecordBytes) throw new InvalidDataException("Oversized JSONL record.");
            yield return encoded;
        }
    }
    private static void ValidateInventory(IEnumerable<string> names)
    { if (!new HashSet<string>(names, StringComparer.Ordinal).SetEquals(MemberNames)) throw new InvalidDataException("Incomplete candidate archive inventory."); }
    private static string Universe(string build, IReadOnlyDictionary<string, string> assemblies, IReadOnlyDictionary<string, byte[]> files) => Hash(Utf8.GetBytes("aura.rule-universe.v1\naura.rule-machine.v1\n" + build + "\n" +
        string.Join("\n", assemblies.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => x.Key + ":" + x.Value)) + "\n" +
        string.Join("\n", MemberNames.Where(x => x != "scenario.json").OrderBy(x => x, StringComparer.Ordinal).Select(x => x + ":" + Hash(files[x])))));
    private static string Hash(byte[] bytes)
    { using var sha = SHA256.Create(); return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
    private static void Write(ZipArchive zip, string name, byte[] bytes)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal); entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
        using var output = entry.Open(); output.Write(bytes, 0, bytes.Length);
    }
}
