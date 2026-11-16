using System.Text.Json;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class NativeCilGoldenTests
{
    internal static int Run(BattleSnapshot snapshot)
    {
        var assertions = 0;
        using (var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures/native-presentation-random-v25641160.json"))))
        {
            foreach (var row in document.RootElement.GetProperty("rows").EnumerateArray())
            {
                var unity = row.GetProperty("kind").GetString() == "unity-word";
                var branch = snapshot.Fork(); branch.RandomStreams.Clear(); branch.RandomAliases.Clear();
                var alias = unity ? "unity" : "fight/ui";
                branch.RandomAliases.Add(alias, 1);
                branch.RandomStreams.Add(new RandomStreamState(1, unity ? "unity-state-raw" : "system-random-raw", row.GetProperty("before").GetBytesFromBase64()));
                if (unity) _ = NativeCapturedRandom.UnityWord(branch);
                else
                {
                    var value = NativeCapturedRandom.SystemNext(branch, alias, row.GetProperty("minimum").GetInt32(), row.GetProperty("maximum").GetInt32());
                    if (value != row.GetProperty("value").GetInt32()) throw new InvalidOperationException("Native Mono random value differs on .NET.");
                    assertions++;
                }
                if (!branch.RandomStreams[0].State.SequenceEqual(row.GetProperty("after").GetBytesFromBase64())) throw new InvalidOperationException("Native random state differs on .NET.");
                assertions++;
            }
        }
        using (var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Fixtures/native-cil-scalars-v25641160.json"))))
        {
            foreach (var row in document.RootElement.GetProperty("rows").EnumerateArray())
            {
                var operation = row.GetProperty("operation").GetString()!;
                var args = row.GetProperty("unary").GetBoolean() ? new[] { StateValue.Int32(row.GetProperty("left").GetInt32()) }
                    : new[] { StateValue.Int32(row.GetProperty("left").GetInt32()), StateValue.Int32(row.GetProperty("right").GetInt32()) };
                int? value = null; string? fault = null;
                try { value = CilScalar.Evaluate(operation, args).AsInt32(); } catch (Exception error) { fault = error.GetType().FullName; }
                var expectedFault = row.GetProperty("faultType").GetString();
                if (fault != expectedFault || fault == null && value != row.GetProperty("value").GetInt32())
                    throw new InvalidOperationException($"Native CIL scalar differs: {operation}({row.GetProperty("left")},{row.GetProperty("right")}) native={row.GetProperty("value")}/{expectedFault} model={value}/{fault}");
                assertions++;
            }
        }
        return assertions;
    }
}
