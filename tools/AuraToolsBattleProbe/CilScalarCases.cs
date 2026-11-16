using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection.Emit;
using AuraToolsExp.BattleCore.Rules;
using Newtonsoft.Json.Linq;

namespace AuraToolsBattleProbe;

public sealed partial class Probe
{
    private void CaptureNativeCilScalars()
    {
        var operations = new Dictionary<string, OpCode> {
            ["add"] = OpCodes.Add, ["sub"] = OpCodes.Sub, ["mul"] = OpCodes.Mul, ["div"] = OpCodes.Div, ["rem"] = OpCodes.Rem,
            ["div.un"] = OpCodes.Div_Un, ["rem.un"] = OpCodes.Rem_Un, ["and"] = OpCodes.And, ["or"] = OpCodes.Or, ["xor"] = OpCodes.Xor,
            ["shl"] = OpCodes.Shl, ["shr"] = OpCodes.Shr, ["shr.un"] = OpCodes.Shr_Un, ["eq"] = OpCodes.Ceq, ["lt"] = OpCodes.Clt,
            ["lt.un"] = OpCodes.Clt_Un, ["gt"] = OpCodes.Cgt, ["gt.un"] = OpCodes.Cgt_Un, ["neg"] = OpCodes.Neg, ["not"] = OpCodes.Not };
        var values = new[] { int.MinValue, int.MinValue + 1, -129, -1, 0, 1, 2, 31, 32, 63, int.MaxValue };
        var rows = new JArray();
        foreach (var operation in operations)
        {
            var unary = operation.Key == "neg" || operation.Key == "not";
            var method = new DynamicMethod("NativeCilScalar", typeof(int), new[] { typeof(int), typeof(int) }, typeof(Probe).Module, true);
            var il = method.GetILGenerator(); il.Emit(OpCodes.Ldarg_0); if (!unary) il.Emit(OpCodes.Ldarg_1); il.Emit(operation.Value); il.Emit(OpCodes.Ret);
            var run = (Func<int, int, int>)method.CreateDelegate(typeof(Func<int, int, int>));
            foreach (var left in values)
                foreach (var right in unary ? new[] { 0 } : values)
                {
                    int? value = null; string? fault = null;
                    try { value = run(left, right); } catch (Exception error) { fault = error.GetType().FullName; }
                    rows.Add(new JObject { ["operation"] = "i4." + operation.Key, ["left"] = left, ["right"] = right, ["unary"] = unary,
                        ["value"] = value.HasValue ? new JValue(value.Value) : JValue.CreateNull(), ["faultType"] = fault });
                }
        }
        File.WriteAllText(Path.Combine(Output, "native-cil-scalars.json"), new JObject { ["schema"] = "aura.native-cil-scalars.v1", ["build"] = "25641160", ["rows"] = rows }.ToString());
        details["nativeCilScalarCases"] = rows.Count;
        Check(rows.Count == 2200, "native Mono CIL scalar values and fault types are frozen");
    }
}
