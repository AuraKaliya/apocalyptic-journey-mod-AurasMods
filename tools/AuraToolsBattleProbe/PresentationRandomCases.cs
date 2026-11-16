using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private void VerifyPresentationRandom(BattleSnapshot snapshot)
    {
        var rows = new JArray(); var saved = UnityEngine.Random.state; var checks = 0;
        try
        {
            foreach (var seed in new[] { 0, 1, -1, 17, 1234567, int.MaxValue, int.MinValue, 8675309 })
            {
                UnityEngine.Random.InitState(seed); var nativeSystem = new System.Random(seed);
                for (var iteration = 0; iteration < 32; iteration++)
                {
                    var unityBefore = RandomBytes(UnityEngine.Random.state);
                    _ = UnityEngine.Random.Range(-10f, 10f);
                    var unityAfter = RandomBytes(UnityEngine.Random.state);
                    var model = snapshot.Fork(); var streamId = model.RandomAliases["unity"];
                    model.RandomStreams[model.RandomStreams.FindIndex(s => s.Id == streamId)] = new RandomStreamState(streamId, "unity-state-raw", unityBefore);
                    _ = NativeCapturedRandom.UnityWord(model);
                    if (!model.RandomStreams.Single(s => s.Id == streamId).State.SequenceEqual(unityAfter)) throw new InvalidOperationException("Unity captured RNG transition differs.");
                    rows.Add(new JObject { ["kind"] = "unity-word", ["seed"] = seed, ["iteration"] = iteration,
                        ["before"] = Convert.ToBase64String(unityBefore), ["after"] = Convert.ToBase64String(unityAfter) }); checks++;
                    var systemBefore = RandomBytes(nativeSystem); var minimum = iteration % 2 == 0 ? -200 : -100; var maximum = iteration % 2 == 0 ? 100 : 150;
                    var value = nativeSystem.Next(minimum, maximum); var systemAfter = RandomBytes(nativeSystem);
                    model = snapshot.Fork(); streamId = model.RandomAliases["fight/ui"];
                    model.RandomStreams[model.RandomStreams.FindIndex(s => s.Id == streamId)] = new RandomStreamState(streamId, "system-random-raw", systemBefore);
                    if (NativeCapturedRandom.SystemNext(model, "fight/ui", minimum, maximum) != value || !model.RandomStreams.Single(s => s.Id == streamId).State.SequenceEqual(systemAfter))
                        throw new InvalidOperationException("Mono captured RNG value/state differs.");
                    rows.Add(new JObject { ["kind"] = "system-next", ["seed"] = seed, ["iteration"] = iteration, ["minimum"] = minimum, ["maximum"] = maximum, ["value"] = value,
                        ["before"] = Convert.ToBase64String(systemBefore), ["after"] = Convert.ToBase64String(systemAfter) }); checks++;
                }
            }
        }
        finally { UnityEngine.Random.state = saved; }
        File.WriteAllText(Path.Combine(Output, "native-presentation-random.json"), new JObject { ["schema"] = "aura.presentation-rng-golden.v1", ["build"] = "25641160", ["rows"] = rows }.ToString());
        details["presentationRandomCases"] = checks;
        Check(RandomBytes(saved).SequenceEqual(RandomBytes(UnityEngine.Random.state)), "presentation RNG verification restores the native source state");
        Check(checks == 512, "captured Unity and Mono presentation random transitions match");
    }
    private static byte[] RandomBytes(object random)
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        foreach (var field in random.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(f => f.Name, StringComparer.Ordinal))
        {
            writer.Write(field.Name);
            switch (field.GetValue(random))
            {
                case int value: writer.Write((byte)1); writer.Write(value); break;
                case uint value: writer.Write((byte)2); writer.Write(value); break;
                case int[] values: writer.Write((byte)3); writer.Write(values.Length); foreach (var value in values) writer.Write(value); break;
                default: throw new NotSupportedException("Unreviewed native random field.");
            }
        }
        writer.Flush(); return stream.ToArray();
    }
}
