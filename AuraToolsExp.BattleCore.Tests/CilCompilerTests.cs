using System.Reflection;
using System.Reflection.Emit;
using System.Globalization;
using AuraToolsExp.BattleCore;
using AuraToolsExp.BattleCore.Rules;

internal static class CilCompilerTests
{
    internal static int Run(BattleSnapshot source)
    {
        var checks = 0;
        void Check(bool value, string name) { if (!value) throw new InvalidOperationException(name); checks++; }
        var state = source.Fork(); state.Frames.Clear(); state.Boundary = DecisionBoundary.Action;
        var adventure = state.Entities.Values.Single(e => e.Kind == EntityKind.Adventure);
        state.Entities[adventure.Id] = adventure.WithField(NativeDifficultyPrograms.CultureField, StateValue.Text("en-US"));
        var owner = 5L;
        state.Entities[owner] = state.Entities[owner].WithField("vars/count", StateValue.Text("7"));
        var input = state.Build();
        CilCompilation Compile(MethodInfo method) => CilRuleCompiler.Compile(method, "test:" + method.Name, method.GetParameters().Select((_, i) => "arg" + i).ToArray(), new Bindings());
        RuleMachine Machine(CilCompilation compilation, params StateValue[] args)
        {
            Check(compilation.Program != null, "CIL compile: " + string.Join(";", compilation.Issues));
            var encoded = RuleProgramJson.Encode(compilation.Program!);
            var decoded = RuleProgramJson.Decode(encoded);
            Check(decoded.Fingerprint == compilation.Program!.Fingerprint, "Typed IR roundtrip");
            return RuleMachine.Start(input, new[] { decoded }, decoded.Id, owner, args, "typed-cil-test", NativeScalarPrimitives.All);
        }
        MethodInfo Method(string name) => typeof(CilCompilerTests).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static)!;
        var loop = Compile(Method(nameof(Loop)));
        foreach (var n in new[] { -1, 0, 1, 5, 31 })
        {
            var machine = Machine(loop, StateValue.Int32(n)); var result = machine.Advance(10000);
            Check(result.Kind == RuleAdvanceKind.Completed && machine.ReturnValue!.AsInt32() == Loop(n), "Loop fixed point and mutable local values");
        }
        var resumable = Machine(loop, StateValue.Int32(20));
        Check(resumable.Advance(17).Kind == RuleAdvanceKind.BudgetIncomplete, "Loop honors the instruction budget");
        var resumed = RuleMachine.Restore(SnapshotCodec.Decode(SnapshotCodec.Encode(resumable.Snapshot())), new[] { loop.Program! }, NativeScalarPrimitives.All);
        Check(resumed.Advance(10000).Kind == RuleAdvanceKind.Completed && resumed.ReturnValue!.AsInt32() == Loop(20), "Loop continuation preserves stack and merged locals");
        foreach (var n in new[] { int.MinValue, -3, 0, 2, 17, int.MaxValue })
        {
            var machine = Machine(Compile(Method(nameof(Branch))), StateValue.Int32(n));
            Check(machine.Advance(1000).Kind == RuleAdvanceKind.Completed && machine.ReturnValue!.AsInt32() == Branch(n), "Conditional join and overflow wrap");
        }
        foreach (var n in new[] { -1, 0, 1, 2, 3, 4, 99 })
        {
            var machine = Machine(Compile(Method(nameof(Switch))), StateValue.Int32(n));
            Check(machine.Advance(1000).Kind == RuleAdvanceKind.Completed && machine.ReturnValue!.AsInt32() == Switch(n), "Switch branches and default");
        }
        var dictionary = Machine(Compile(Method(nameof(DictionaryLoop))), StateValue.Reference(owner));
        Check(dictionary.Advance(2000).Kind == RuleAdvanceKind.Completed && dictionary.ReturnValue!.AsInt32() == 21 && dictionary.Snapshot().Entities.Single(e => e.Id == owner).Fields["vars/result"].AsText() == "21", "Dictionary out parameter, parsing and loop effects");
        Check(input.Entities.Single(e => e.Id == owner).Fields.ContainsKey("vars/result") == false, "Compiled effects remain branch-local");
        var address = Build("Address", typeof(string), Type.EmptyTypes, il => {
            il.DeclareLocal(typeof(int)); il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Stloc_0); il.Emit(OpCodes.Ldloca_S, (byte)0);
            il.Emit(OpCodes.Ldc_I4_7); il.Emit(OpCodes.Stloc_0); il.Emit(OpCodes.Call, typeof(int).GetMethod(nameof(int.ToString), Type.EmptyTypes)!); il.Emit(OpCodes.Ret);
        });
        var addressMachine = Machine(Compile(address));
        Check(addressMachine.Advance(100).Kind == RuleAdvanceKind.Completed && addressMachine.ReturnValue!.AsText() == "7", "Managed address reads the live local, not its old value");
        var badJoin = Build("BadJoin", typeof(void), new[] { typeof(int) }, il => {
            var right = il.DefineLabel(); var join = il.DefineLabel(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Brfalse_S, right);
            il.Emit(OpCodes.Ldc_I4_1); il.Emit(OpCodes.Br_S, join); il.MarkLabel(right); il.Emit(OpCodes.Ldstr, "text"); il.MarkLabel(join); il.Emit(OpCodes.Pop); il.Emit(OpCodes.Ret);
        });
        Check(Compile(badJoin).Program == null && Compile(badJoin).Issues.Any(i => i.Contains("join")), "Incompatible stack types cannot be compiled");
        var unassigned = Build("Unassigned", typeof(int), new[] { typeof(int) }, il => {
            il.DeclareLocal(typeof(int)); var read = il.DefineLabel(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Brfalse_S, read); il.Emit(OpCodes.Ldc_I4_7); il.Emit(OpCodes.Stloc_0);
            il.MarkLabel(read); il.Emit(OpCodes.Ldloc_0); il.Emit(OpCodes.Ret);
        }, false);
        Check(Compile(unassigned).Program == null && Compile(unassigned).Issues.Any(i => i.Contains("unassigned-local")), "Definite assignment uses intersection at merges");
        var gaps = Compile(Method(nameof(Unsupported)));
        Check(gaps.Program == null && gaps.Issues.Count >= 2, "Whole-method preflight records multiple unsupported operations");
        var unknownSchema = System.Text.Encoding.UTF8.GetString(RuleProgramJson.Encode(loop.Program!)).Replace("aura.rule-program.v2", "aura.rule-program.v1");
        var rejected = false; try { RuleProgramJson.Decode(System.Text.Encoding.UTF8.GetBytes(unknownSchema)); } catch (System.IO.InvalidDataException) { rejected = true; }
        Check(rejected, "v2 instructions cannot be mislabeled as legacy v1");
        Check(CilScalar.Evaluate("truth", new[] { StateValue.Text("") }).AsBoolean(), "An empty string is a nonnull CLR reference");
        var nullJoin = Build("NullJoin", typeof(string), new[] { typeof(int) }, il => {
            var empty = il.DefineLabel(); var end = il.DefineLabel(); il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Brfalse_S, empty);
            il.Emit(OpCodes.Ldstr, "value"); il.Emit(OpCodes.Br_S, end); il.MarkLabel(empty); il.Emit(OpCodes.Ldnull); il.MarkLabel(end); il.Emit(OpCodes.Ret);
        });
        var nullMachine = Machine(Compile(nullJoin), StateValue.Int32(0));
        Check(nullMachine.Advance(100).Kind == RuleAdvanceKind.Completed && nullMachine.ReturnValue!.AsReference() == 0, "Reference joins retain the null path");
        var nullable = Build("Nullable", typeof(int), new[] { typeof(string) }, il => { il.Emit(OpCodes.Ldarg_0); il.Emit(OpCodes.Ldnull); il.Emit(OpCodes.Cgt_Un); il.Emit(OpCodes.Ret); });
        foreach (var value in new[] { StateValue.Text(""), StateValue.Reference(0) })
        {
            var machine = Machine(Compile(nullable), value);
            Check(machine.Advance(100).Kind == RuleAdvanceKind.Completed && machine.ReturnValue!.AsInt32() == (value.Kind == StateValueKind.Text ? 1 : 0), "CIL unsigned null comparison tests identity, not string emptiness");
        }
        var nullDictionary = Machine(Compile(Method(nameof(DictionaryLoop))), StateValue.Reference(0));
        var fault = nullDictionary.Advance(100);
        Check(fault.Kind == RuleAdvanceKind.Faulted && fault.FaultType == typeof(NullReferenceException).FullName, "callvirt faults before dereferencing a missing native receiver");
        var restoredFault = RuleMachine.Restore(nullDictionary.Snapshot(), new[] { Compile(Method(nameof(DictionaryLoop))).Program! }, NativeScalarPrimitives.All).Advance(100);
        Check(restoredFault.FaultType == fault.FaultType, "Halted continuation retains the fault type");
        Check(CilRuleCompiler.Compile(Method(nameof(Loop)), "collision", new[] { "l0" }, new Bindings()).Program == null, "Entry names cannot overwrite compiler locals");
        return checks;
    }
    private static int Loop(int n) { var total = 0; for (var i = 0; i < n; i++) total += i; return total; }
    private static int Branch(int n) { int result; if (n > 2) result = unchecked(n * 3); else result = unchecked(n - 5); return unchecked(result + 4); }
    private static int Switch(int n) => n switch { 0 => 4, 1 => 8, 2 => 15, 3 => 16, 4 => 23, _ => 42 };
    private static int DictionaryLoop(IDictionary<string, string> values)
    {
        if (!values.TryGetValue("count", out var text)) return -1;
        var count = int.Parse(text); var total = 0;
        for (var i = 0; i < count; i++) total += i;
        values["result"] = total.ToString(); return total;
    }
    private static void Unsupported() { _ = DateTime.UtcNow; _ = new object(); }
    private static MethodInfo Build(string name, Type result, Type[] args, Action<ILGenerator> emit, bool initLocals = true)
    {
        var module = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("CilTests" + Guid.NewGuid().ToString("N")), AssemblyBuilderAccess.Run).DefineDynamicModule("main");
        var type = module.DefineType("Cases", TypeAttributes.Public); var method = type.DefineMethod(name, MethodAttributes.Public | MethodAttributes.Static, result, args);
        method.InitLocals = initLocals; emit(method.GetILGenerator()); return type.CreateType()!.GetMethod(name)!;
    }
    private sealed class Bindings : ICilEffectBindings
    {
        public string TypeOf(Type type) => type.IsByRef ? "&" + TypeOf(type.GetElementType()!) : type == typeof(int) || type == typeof(bool) ? "i4" : type == typeof(string) ? "text" : type == typeof(IDictionary<string, string>) ? "vars" : "opaque:" + type.FullName;
        public CilEffectBinding? Resolve(MemberInfo member)
        {
            if (member is not MethodInfo m) return null;
            var inputs = (m.IsStatic ? Array.Empty<string>() : new[] { m.DeclaringType!.IsValueType ? "&" + TypeOf(m.DeclaringType) : TypeOf(m.DeclaringType!) }).Concat(m.GetParameters().Select(p => TypeOf(p.ParameterType))).ToArray();
            var result = m.ReturnType == typeof(void) ? null : TypeOf(m.ReturnType);
            if (m.DeclaringType == typeof(int) && m.Name == "ToString") return new CilEffectBinding(inputs, result, "native.scalar.int-to-text");
            if (m.DeclaringType == typeof(int) && m.Name == "Parse") return new CilEffectBinding(inputs, result, "native.cil.int-parse");
            if (m.DeclaringType == typeof(IDictionary<string, string>) && m.Name == "set_Item") return new CilEffectBinding(inputs, result, "native.cil.vars-set");
            if (m.DeclaringType == typeof(IDictionary<string, string>) && m.Name == "TryGetValue") return new CilEffectBinding(inputs, result, "native.scalar.vars-has", booleanResult: true, outArgument: 2, outPrimitive: "native.cil.vars-get-or-null", runtimeArguments: new[] { 0, 1 });
            return null;
        }
    }
}
