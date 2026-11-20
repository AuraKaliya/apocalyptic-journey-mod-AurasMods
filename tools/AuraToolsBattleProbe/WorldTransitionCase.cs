using System;
using System.IO;
using System.Security.Cryptography;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private readonly JArray worldTransitions = new JArray();
    private void RecordWorldTransition(string id, string operation, string before, string after, NativeFrameTrace frames, JObject arguments)
    {
        if (frames.Overflowed || frames.Samples.Count == 0) throw new InvalidOperationException("Incomplete native frame inputs.");
        var frameName = id + "-world-frames.json";
        File.WriteAllText(Path.Combine(Output, frameName), JsonConvert.SerializeObject(frames.Samples, Formatting.Indented));
        JObject FileRow(string name)
        {
            using var sha = SHA256.Create();
            return new JObject { ["path"] = name, ["sha256"] = BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(Path.Combine(Output, name)))).Replace("-", "").ToLowerInvariant() };
        }
        worldTransitions.Add(new JObject { ["id"] = id, ["operation"] = operation, ["arguments"] = arguments,
            ["before"] = FileRow(before + ".aurabattle.json"), ["after"] = FileRow(after + ".aurabattle.json"), ["frames"] = FileRow(frameName) });
        var manifest = new JObject { ["schemaVersion"] = 1, ["kind"] = "native-world-transitions", ["trainingEligible"] = false,
            ["catalogue"] = FileRow("action-catalogue.aurarules"), ["damageAssets"] = JObject.FromObject(details["damageAssets"]), ["cases"] = worldTransitions };
        if (details.TryGetValue("ordinaryFixtureLevel", out var fixture))
            manifest["ordinaryFixtureLevel"] = (string)fixture;
        if (details.TryGetValue("ordinaryFixtureVariant", out var variant))
            manifest["ordinaryFixtureVariant"] = (string)variant;
        File.WriteAllText(Path.Combine(Output, "world-transitions.json"), manifest.ToString(Formatting.Indented));
        details["nativeWorldTransitions"] = worldTransitions.Count;
        details["independentComparisonsDeferred"] = true;
    }
}
