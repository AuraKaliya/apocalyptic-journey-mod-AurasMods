using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>
/// Lowered Hard UseScript entries from build 25641160. These are executable programs,
/// not certificates for their downstream battle/map consumers. Bind by native delegate
/// and assembly identity before use; a matching display ID alone is insufficient.
/// </summary>
public static class NativeDifficultyPrograms
{
    public const string AssemblyHash = "8887d333db482ad066f1e6dfab77ff89a7412c4800a50c1131d9def71c94e90d";
    public const string GameVarPrefix = "save/gameVars/";
    public const string CultureField = "native/numericCulture";
    private static readonly IReadOnlyList<RuleProgram> programs = Array.AsReadOnly(Build().ToArray());
    public static IReadOnlyList<RuleProgram> Programs => programs;

    // Explicit numerical behavior is shared by Mono and the external .NET trainer.
    // Unity Mono's Single.ToString() uses G7, while modern .NET defaults differ.
    public static IReadOnlyDictionary<string, RulePrimitive> Primitives { get; } =
        new System.Collections.ObjectModel.ReadOnlyDictionary<string, RulePrimitive>(new Dictionary<string, RulePrimitive>(StringComparer.Ordinal)
        {
            ["native.number.add-int-text"] = (state, args) =>
            {
                Arity(args, 3);
                var culture = Culture(state, args[0]);
                var value = int.Parse(args[1].AsText(), NumberStyles.Integer, culture);
                return StateValue.Text(unchecked(value + args[2].AsInt32()).ToString(culture));
            },
            ["native.number.add-single-text"] = (state, args) =>
            {
                Arity(args, 3);
                var culture = Culture(state, args[0]);
                var value = float.Parse(args[1].AsText(), NumberStyles.Float | NumberStyles.AllowThousands, culture);
                var result = value + args[2].AsFloat32();
                if (float.IsInfinity(result) || float.IsNaN(result)) throw new NotSupportedException("Non-finite native game variable.");
                return StateValue.Text(result.ToString("G7", culture));
            }
        });

    public static string ProgramId(int number, string phase = "UseScript") => "native:Hard_" + number + "/" + phase;
    public static RuleProgram ComposeUse(IEnumerable<int> orderedInstances)
    {
        var ids = orderedInstances.ToArray();
        if (ids.Length > 4096) throw new ArgumentException("Difficulty instance limit exceeded.");
        var known = new HashSet<string>(Programs.Select(x => x.Id), StringComparer.Ordinal);
        var code = new List<RuleInstruction>();
        foreach (var id in ids)
        {
            if (!known.Contains(ProgramId(id))) throw new NotSupportedException("Unmapped native difficulty: Hard_" + id);
            // Preserve multiplicity and order. A later set overwrites, an increment accumulates.
            code.Add(new RuleInstruction(RuleCode.Call, key: ProgramId(id), arguments: new[] { "adventure" }));
        }
        code.Add(new RuleInstruction(RuleCode.Return));
        return new RuleProgram("native:HardTags/ordered-use", new[] { "adventure" }, code);
    }

    private static IEnumerable<RuleProgram> Build()
    {
        var increments = new Dictionary<int, (string Field, int Increment)>
        {
            [1] = ("ExDeleteDes", 1), [2] = ("ExLockDes", 1), [3] = ("EXEnemyHp", 10), [4] = ("EXEnemyAtk", 10),
            [5] = ("Difficulty", 1), [6] = ("PriceMul", 30), [20] = ("HighExHp", 100)
        };
        var sets = new Dictionary<int, (string Field, string Value)>
        {
            [11] = ("RefreshCount", "3"), [15] = ("LateThrow", "True"), [16] = ("UselessWis", "True"),
            [17] = ("ExpensiveCard", "30"), [18] = ("TombUse", "True"), [21] = ("ExBless", "0")
        };
        for (var number = 1; number <= 22; number++)
        {
            if (number == 12) continue; // There is no Hard_12 entry in this native assembly.
            var code = new List<RuleInstruction>();
            if (increments.TryGetValue(number, out var increment))
                AddNumber(code, increment.Field, StateValue.Int32(increment.Increment), "native.number.add-int-text");
            else if (sets.TryGetValue(number, out var set))
            {
                code.Add(new RuleInstruction(RuleCode.Constant, "value", value: StateValue.Text(set.Value)));
                code.Add(new RuleInstruction(RuleCode.WriteField, input: "adventure", other: "value", key: GameVarPrefix + set.Field));
            }
            else if (number == 9 || number == 10)
            {
                AddNumber(code, number == 9 ? "普通" : "精英", StateValue.Float32(.05f), "native.number.add-single-text");
                AddNumber(code, number == 9 ? "普通事件" : "建筑", StateValue.Float32(-.05f), "native.number.add-single-text");
            }
            code.Add(new RuleInstruction(RuleCode.Return));
            yield return new RuleProgram(ProgramId(number), new[] { "adventure" }, code);
        }
        // Only the empty FightScript bodies in this assembly. The remaining six need real
        // target, buff, defence, creation and Action/death programs, never a no-op.
        foreach (var number in Enumerable.Range(1, 22).Except(new[] { 7, 8, 12, 13, 14, 19, 22 }))
            yield return new RuleProgram(ProgramId(number, "FightScript"), new[] { "adventure" }, new[] { new RuleInstruction(RuleCode.Return) });
    }
    private static void AddNumber(List<RuleInstruction> code, string field, StateValue delta, string primitive)
    {
        code.Add(new RuleInstruction(RuleCode.ReadFieldOr, "previous", "adventure", key: GameVarPrefix + field, value: StateValue.Text("0")));
        code.Add(new RuleInstruction(RuleCode.Constant, "delta", value: delta));
        code.Add(new RuleInstruction(RuleCode.Invoke, "next", key: primitive, arguments: new[] { "adventure", "previous", "delta" }));
        code.Add(new RuleInstruction(RuleCode.WriteField, input: "adventure", other: "next", key: GameVarPrefix + field));
    }
    private static CultureInfo Culture(SnapshotBuilder state, StateValue reference)
    {
        var entity = state.Entities[reference.AsReference()];
        if (entity.Kind != EntityKind.Adventure) throw new ArgumentException("Native numerical context must be the adventure.");
        return CultureInfo.GetCultureInfo(entity.Fields[CultureField].AsText());
    }
    private static void Arity(IReadOnlyList<StateValue> values, int expected)
    { if (values.Count != expected) throw new ArgumentException("Invalid native number arguments."); }
}
