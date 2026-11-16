using System.Globalization;
using AuraToolsExp.BattleCore.Rules;
using System.Text.Json;

internal static class NativeNumberGoldenTests
{
    internal static int Run()
    {
        using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-combat-numbers-v25641160.json")));
        var root = document.RootElement;
        if (root.GetProperty("nativeAssemblies").GetProperty("Witch").GetString() != "17f9f212b1dfea9d075e43393b2e83a0da1f1c15f2a54cdb36a432c8a305566b")
            throw new InvalidOperationException("Native numerical evidence has an unreviewed host identity.");
        var count = 0;
        foreach (var row in root.GetProperty("cases").EnumerateArray())
        {
            int Int(string key) => row.GetProperty(key).GetInt32();
            bool Bool(string key) => row.GetProperty(key).GetBoolean();
            float Float(string key) => BitConverter.Int32BitsToSingle(Int(key));
            var culture = CultureInfo.GetCultureInfo(row.TryGetProperty("culture", out var name) ? name.GetString()! : "en-US");
            var result = row.GetProperty("kind").GetString() switch
            {
                "text" => NativeCombatNumbers.TextToInt(row.GetProperty("text").GetString(), culture),
                "float-object" => NativeCombatNumbers.FloatObjectToInt(Float("valueBits"), culture),
                "damage" => NativeCombatNumbers.Damage(Int("basis"), Bool("true"), Bool("player"), Int("attribute"), Float("percentBits"), Float("additionBits"), Float("percentBits")),
                "defence" => NativeCombatNumbers.Defence(Int("basis"), Bool("player"), Int("attribute"), Float("percentBits"), Float("debugBits"), culture),
                "received" => NativeCombatNumbers.Received(Int("basis"), Float("additionBits"), Float("percentBits")),
                "map-positive" => BitConverter.SingleToInt32Bits(NativeEnemyGrowth.MapPositive(Int("layer"), Int("difficulty"))),
                "dice" => new PooledRandom(new[] { Float("sampleBits") }, new Dictionary<int,int> { [1] = 0 }, new Dictionary<string,int> { ["fixture"] = 1 }).RollDefault("fixture", Int("minimum"), Int("maximum")).Value,
                _ => throw new InvalidOperationException("Unknown native numerical evidence case.")
            };
            if (result != Int("actual")) throw new InvalidOperationException("External runtime differs from Unity Mono: " + row);
            count++;
        }
        if (count != 2418) throw new InvalidOperationException("Native numerical evidence is incomplete.");
        using var growthDocument = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "native-enemy-growth-v25641160.json")));
        var rows = growthDocument.RootElement;
        if (rows.GetArrayLength() != 9) throw new InvalidOperationException("Native enemy creation evidence is incomplete.");
        foreach (var row in rows.EnumerateArray())
        {
            int Int(string key) => row.GetProperty(key).GetInt32();
            float Float(string key) => BitConverter.Int32BitsToSingle(Int(key));
            var stats = NativeEnemyGrowth.Compute(Int("printedAttack"), Int("printedDefence"), Int("printedHp"), Int("actions"), Float("positiveBits"), Float("extraHpBits"),
                Int("layer"), Int("players"), 30, 20, 100, Float("growthBits"), Float("debugAttackBits"), Float("debugHpBits"));
            if (stats.Attack != Int("actualAttack") || stats.Defence != Int("actualDefence") || stats.MaxHp != Int("actualHp"))
                throw new InvalidOperationException("External enemy creation differs from native: " + row);
            count += 3;
        }
        return count;
    }
}
