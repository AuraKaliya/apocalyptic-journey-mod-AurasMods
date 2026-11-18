using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class CilValue
{
    public CilValue(string type, string? literal = null, int address = -1) { Type = type; Literal = literal; Address = address; }
    public string Type { get; }
    public string? Literal { get; }
    public int Address { get; }
    internal bool Same(CilValue value) => Type == value.Type && Literal == value.Literal && Address == value.Address;
}

/// <summary>Trusted compile-time ABI. It emits an explicit IR primitive, identity or immutable value; never invokes native code.</summary>
public sealed class CilEffectBinding
{
    public CilEffectBinding(IEnumerable<string> inputs, string? result, string primitive = "", int identityArgument = -1,
        StateValue? constant = null, bool booleanResult = false, Func<IReadOnlyList<CilValue>, string?>? validate = null,
        int outArgument = -1, string outPrimitive = "", IEnumerable<int>? runtimeArguments = null, Func<IReadOnlyList<CilValue>, string>? selectPrimitive = null,
        RuleCode operation = RuleCode.Invoke, StateValue? descriptor = null, string? resultLiteral = null, int arity = 0, int calleeParameters = -1)
    { Inputs = inputs.ToArray(); Result = result; Primitive = primitive; IdentityArgument = identityArgument; Constant = constant; BooleanResult = booleanResult; Validate = validate;
        OutArgument = outArgument; OutPrimitive = outPrimitive; RuntimeArguments = runtimeArguments?.ToArray(); SelectPrimitive = selectPrimitive;
        Operation = operation; Descriptor = descriptor; ResultLiteral = resultLiteral; Arity = arity; CalleeParameters = calleeParameters; }
    public IReadOnlyList<string> Inputs { get; }
    public string? Result { get; }
    public string Primitive { get; }
    public int IdentityArgument { get; }
    public StateValue? Constant { get; }
    public bool BooleanResult { get; }
    public Func<IReadOnlyList<CilValue>, string?>? Validate { get; }
    public int OutArgument { get; }
    public string OutPrimitive { get; }
    public IReadOnlyList<int>? RuntimeArguments { get; }
    public Func<IReadOnlyList<CilValue>, string>? SelectPrimitive { get; }
    public RuleCode Operation { get; }
    public StateValue? Descriptor { get; }
    public string? ResultLiteral { get; }
    public int Arity { get; }
    public int CalleeParameters { get; }
}

public interface ICilEffectBindings
{
    string TypeOf(Type type);
    CilEffectBinding? Resolve(MemberInfo member);
}

public interface ICilInstructionBindings : ICilEffectBindings
{
    CilEffectBinding? ResolveInstruction(OpCode operation, MemberInfo member);
    bool SupportsInstance(Type type);
}

public sealed class CilCompilation
{
    internal CilCompilation(RuleProgram? program, IEnumerable<string> issues, int instructions, int blocks)
    { Program = program; Issues = Array.AsReadOnly(issues.Distinct(StringComparer.Ordinal).OrderBy(x => x, StringComparer.Ordinal).ToArray()); InstructionCount = instructions; BlockCount = blocks; }
    public RuleProgram? Program { get; }
    public IReadOnlyList<string> Issues { get; }
    public int InstructionCount { get; }
    public int BlockCount { get; }
    public bool TypesValidated => Program != null;
    public IReadOnlyList<RuleProgram> Dependencies { get; internal set; } = Array.Empty<RuleProgram>();
    public CilCompilation WithDependencies(IEnumerable<RuleProgram> dependencies)
    { Dependencies = Program == null ? Array.Empty<RuleProgram>() : Array.AsReadOnly(dependencies.ToArray()); return this; }
}

/// <summary>Whole-method CIL decode, fixed-point stack/local joins, then one Rule IR lowering path.</summary>
public static class CilRuleCompiler
{
    public static bool IsInstantCardCallback(MethodInfo method)
    {
        if(method.Module.Assembly.GetName().Name!="Witch"||method.DeclaringType?.FullName?.StartsWith("CommonCardItem+",StringComparison.Ordinal)!=true)return false;
        var bytes=method.GetMethodBody()?.GetILAsByteArray();if(bytes==null)return false;var instructions=Decode(method,bytes);
        var strings=instructions.Where(i=>i.Code==OpCodes.Ldstr).Select(i=>i.Text).ToArray();var calls=instructions.Where(i=>i.Code==OpCodes.Call||i.Code==OpCodes.Callvirt).Select(i=>i.Member as MethodInfo).ToArray();
        return strings.Length==2&&strings.All(s=>s=="UseScript")&&calls.Count(m=>m?.Name=="RunScript")==2&&calls.All(m=>m!=null&&(m.Name=="RunScript"&&m.DeclaringType?.Name=="IScriptExecutor"||m.Name=="get_scriptExecutor"&&m.DeclaringType?.Name=="CardItem"));
    }
    public static CilCompilation Reject(string reason) => new(null, new[] { reason }, 0, 0);
    private sealed class Op
    {
        internal int Offset, Next, Number; internal long Wide; internal OpCode Code; internal string? Text; internal MemberInfo? Member;
        internal int[] Targets = Array.Empty<int>(); internal CilEffectBinding? Binding;
    }
    private sealed class Flow
    {
        internal readonly List<CilValue> Stack; internal readonly CilValue?[] Locals;
        internal Flow(IEnumerable<CilValue> stack, CilValue?[] locals) { Stack = new List<CilValue>(stack); Locals = (CilValue?[])locals.Clone(); }
        internal Flow Copy() => new(Stack, Locals);
    }
    private sealed class Emission
    { internal RuleInstruction Instruction = null!; internal int? CilTarget; }
    private static readonly Dictionary<short, OpCode> Codes = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!).GroupBy(c => c.Value).ToDictionary(g => g.Key, g => g.First());
    private static readonly HashSet<string> Simple = new(StringComparer.Ordinal) {
        "nop", "starg", "starg.s", "ldarg.0", "ldarg.1", "ldarg.2", "ldarg.3", "ldarg", "ldarg.s", "ldstr", "ldnull", "pop", "dup", "ret",
        "ldc.i4.m1", "ldc.i4.0", "ldc.i4.1", "ldc.i4.2", "ldc.i4.3", "ldc.i4.4", "ldc.i4.5", "ldc.i4.6", "ldc.i4.7", "ldc.i4.8", "ldc.i4", "ldc.i4.s",
        "ldloc.0", "ldloc.1", "ldloc.2", "ldloc.3", "ldloc", "ldloc.s", "stloc.0", "stloc.1", "stloc.2", "stloc.3", "stloc", "stloc.s", "ldloca", "ldloca.s",
        "add", "sub", "mul", "div", "div.un", "rem", "rem.un", "and", "or", "xor", "neg", "not", "shl", "shr", "shr.un", "ceq", "clt", "clt.un", "cgt", "cgt.un",
        "conv.i4", "conv.u4", "conv.r4", "conv.r8", "ldc.r8", "br", "br.s", "brtrue", "brtrue.s", "brfalse", "brfalse.s", "beq", "beq.s", "bne.un", "bne.un.s",
        "bge", "bge.s", "bge.un", "bge.un.s", "bgt", "bgt.s", "bgt.un", "bgt.un.s", "ble", "ble.s", "ble.un", "ble.un.s", "blt", "blt.s", "blt.un", "blt.un.s", "switch",
        "call", "callvirt", "ldfld", "ldsfld", "stfld", "stsfld", "newobj", "ldftn", "initobj", "castclass", "isinst", "ldlen", "ldelem.ref", "ldc.r4" };

    public static CilCompilation Compile(MethodInfo method, string programId, IReadOnlyList<string> parameters, ICilEffectBindings bindings,
        IReadOnlyList<string[]>? parameterFieldPaths = null)
    {
        var issues = new List<string>(); var ops = new List<Op>(); var blocks = 0;
        try
        {
            if ((!method.IsStatic && (bindings is not ICilInstructionBindings extended || !extended.SupportsInstance(method.DeclaringType!))) || method.ContainsGenericParameters || parameters.Count != method.GetParameters().Length + (method.IsStatic ? 0 : 1))
                throw new NotSupportedException("unbound-method-signature");
            if (parameters.Any(p => p == "predicate" || p == "predicate-int" || p == "case" ||
                p.Length > 1 && (p[0] == 's' || p[0] == 'l' || p[0] == 'p') && p.Skip(1).All(char.IsDigit)))
                throw new ArgumentException("Entry parameter collides with compiler registers.");
            var body = method.GetMethodBody() ?? throw new NotSupportedException("no-method-body");
            var bytes = body.GetILAsByteArray() ?? throw new NotSupportedException("no-il");
            if (bytes.Length == 0 || bytes.Length > 65536 || body.LocalVariables.Count + body.MaxStackSize + parameters.Count > 900)
                throw new NotSupportedException("method-or-local-budget");
            ops = Decode(method, bytes);
            foreach (var clause in body.ExceptionHandlingClauses)
            {
                var handler = ops.Where(op => op.Offset >= clause.HandlerOffset && op.Offset < clause.HandlerOffset + clause.HandlerLength).Where(op => op.Code != OpCodes.Nop).ToArray();
                var enumeratorType = handler.Length == 4 && handler[1].Code == OpCodes.Constrained ? handler[1].Member as Type : null;
                var dispose = enumeratorType?.GetMethod("Dispose", BindingFlags.Instance | BindingFlags.Public)?.GetMethodBody()?.GetILAsByteArray();
                if (clause.Flags != ExceptionHandlingClauseOptions.Finally || handler.Length != 4 || !handler[0].Code.Name!.StartsWith("ldloca", StringComparison.Ordinal) ||
                    handler[0].Number<0 || handler[0].Number>=body.LocalVariables.Count || body.LocalVariables[handler[0].Number].LocalType!=enumeratorType || enumeratorType?.IsGenericType != true || enumeratorType.GetGenericTypeDefinition().FullName != "System.Collections.Generic.List`1+Enumerator" ||
                    handler[2].Member is not MethodInfo called || called.DeclaringType != typeof(IDisposable) || called.Name != "Dispose" || handler[3].Code != OpCodes.Endfinally || dispose == null || dispose.Any(code => code != 0x00 && code != 0x2a))
                { issues.Add("exception-regions-require-unwind-binding"); continue; }
                // List<T>.Enumerator.Dispose is proven empty. Eliminating this exact finally has no exceptional or normal-path effect.
                ops.RemoveAll(op => op.Offset >= clause.HandlerOffset && op.Offset < clause.HandlerOffset + clause.HandlerLength);
                foreach (var op in ops.Where(op => op.Offset >= clause.TryOffset && op.Offset < clause.TryOffset + clause.TryLength && (op.Code == OpCodes.Leave || op.Code == OpCodes.Leave_S))) op.Code = OpCodes.Br;
            }
            var byOffset = ops.ToDictionary(o => o.Offset);
            var leaders = new HashSet<int> { 0 };
            foreach (var op in ops)
            {
                foreach (var target in op.Targets)
                { if (!byOffset.ContainsKey(target)) throw new InvalidOperationException("branch-target-not-instruction:" + target); leaders.Add(target); }
                if ((op.Targets.Length != 0 || op.Code.FlowControl == FlowControl.Return || op.Code.FlowControl == FlowControl.Throw) && byOffset.ContainsKey(op.Next)) leaders.Add(op.Next);
                if (!Simple.Contains(op.Code.Name!)) issues.Add(op.Offset + ":unmapped-opcode:" + op.Code.Name);
                if (op.Member != null && (op.Code == OpCodes.Call || op.Code == OpCodes.Callvirt || op.Code == OpCodes.Castclass || op.Code == OpCodes.Isinst || op.Code == OpCodes.Ldfld || op.Code == OpCodes.Ldsfld || op.Code == OpCodes.Stsfld || op.Code == OpCodes.Stfld || op.Code == OpCodes.Newobj || op.Code == OpCodes.Ldftn))
                {
                    try
                    {
                        op.Binding = bindings is ICilInstructionBindings instructions ? instructions.ResolveInstruction(op.Code, op.Member) :
                            op.Code == OpCodes.Newobj || op.Code == OpCodes.Stfld || op.Code == OpCodes.Ldftn ? null : bindings.Resolve(op.Member);
                        if (op.Binding == null) issues.Add(op.Offset + ":unmapped-call-or-field:" + op.Member.DeclaringType?.FullName + "." + op.Member.Name);
                        else ValidateAbi(op, bindings);
                    }
                    catch (Exception error) when (error is NotSupportedException || error is ArgumentException || error is InvalidOperationException)
                    { issues.Add(op.Offset + ":binding:" + error.Message); }
                }
            }
            blocks = leaders.Count;
            if (issues.Count != 0) return new CilCompilation(null, issues, ops.Count, blocks);
            var localTypes = body.LocalVariables.Select(v => bindings.TypeOf(v.LocalType)).ToArray();
            if (body.LocalVariables.Any(v => v.IsPinned || v.LocalType.IsByRef || v.LocalType.IsPointer)) throw new NotSupportedException("persistent-managed-address-local");
            var args = (method.IsStatic ? Array.Empty<CilValue>() : new[] { new CilValue(bindings.TypeOf(method.DeclaringType!)) }).Concat(method.GetParameters().Select(p => new CilValue(bindings.TypeOf(p.ParameterType)))).ToArray();
            if (parameterFieldPaths != null && parameterFieldPaths.Count != parameters.Count) throw new ArgumentException("Entry parameter paths differ.");
            var argumentRegisters = parameters.Select((name, i) => parameterFieldPaths != null && parameterFieldPaths[i].Length > 0 ? "p" + i : name).ToArray();
            var initial = new Flow(Array.Empty<CilValue>(), localTypes.Select(t => body.InitLocals ? new CilValue(t) : null).ToArray());
            var incoming = new Dictionary<int, Flow> { [0] = initial }; var pending = new Queue<int>(); pending.Enqueue(0);
            var emitted = new Dictionary<int, List<Emission>>(); var iterations = 0;
            while (pending.Count > 0)
            {
                if (++iterations > Math.Max(1024, ops.Count * 64)) throw new NotSupportedException("type-analysis-budget");
                var offset = pending.Dequeue(); var op = byOffset[offset]; var flow = incoming[offset].Copy();
                var code = new List<Emission>(); var successors = Transfer(op, flow, args, localTypes, method, bindings, argumentRegisters, code);
                if (flow.Stack.Count > body.MaxStackSize) throw new InvalidOperationException("declared-max-stack-exceeded:" + offset);
                emitted[offset] = code;
                foreach (var next in successors)
                {
                    if (!byOffset.ContainsKey(next)) throw new InvalidOperationException("method-falls-through:" + offset);
                    if (!incoming.TryGetValue(next, out var previous)) { incoming.Add(next, flow.Copy()); pending.Enqueue(next); }
                    else if (Merge(previous, flow, next)) pending.Enqueue(next);
                }
            }
            // An unreachable block is not silently erased: its typed entry has no
            // proof yet. This also prevents dead code from hiding unsupported effects.
            foreach (var op in ops) if (!incoming.ContainsKey(op.Offset)) issues.Add(op.Offset + ":unproved-unreachable-entry");
            if (issues.Count != 0) return new CilCompilation(null, issues, ops.Count, blocks);
            var output = new List<Emission>();
            if (parameterFieldPaths != null)
                for (var i = 0; i < parameters.Count; i++)
                {
                    var source = parameters[i];
                    foreach (var field in parameterFieldPaths[i])
                    {
                        output.Add(new Emission { Instruction = new RuleInstruction(RuleCode.ReadField, argumentRegisters[i], source, key: field) });
                        source = argumentRegisters[i];
                    }
                }
            if (body.InitLocals)
                for (var i = 0; i < localTypes.Length; i++)
                    output.Add(new Emission { Instruction = new RuleInstruction(RuleCode.Constant, "l" + i,
                        value: localTypes[i] == "i4" ? StateValue.Int32(0) : localTypes[i] == "f4" ? StateValue.Float32(0) : localTypes[i] == "f8" ? StateValue.Float64(0) : StateValue.Reference(0)) });
            var starts = new Dictionary<int, int>();
            foreach (var op in ops) { starts.Add(op.Offset, output.Count); output.AddRange(emitted[op.Offset]); }
            // Keep an explicit final Return even when the final lexical instruction
            // is a back edge. Branch targets still map to exact original instructions.
            output.Add(new Emission { Instruction = new RuleInstruction(RuleCode.Return) });
            var final = output.Select(item => item.CilTarget.HasValue
                ? new RuleInstruction(item.Instruction.Code, input: item.Instruction.Input, target: starts[item.CilTarget.Value]) : item.Instruction).ToArray();
            return new CilCompilation(new RuleProgram(programId, parameters, final), issues, ops.Count, blocks);
        }
        catch (Exception error) when (error is NotSupportedException || error is ArgumentException || error is InvalidOperationException || error is BadImageFormatException || error is OverflowException)
        { issues.Add(error.Message); return new CilCompilation(null, issues, ops.Count, blocks); }
    }

    private static void ValidateAbi(Op op, ICilEffectBindings bindings)
    {
        var binding = op.Binding!; string[] expected; string? result;
        if (op.Code == OpCodes.Ldftn && op.Member is MethodInfo)
        { expected = Array.Empty<string>(); result = "method"; }
        else if ((op.Code == OpCodes.Castclass||op.Code==OpCodes.Isinst) && op.Member is Type castType) { expected = new[] { "object" }; result = bindings.TypeOf(castType); }
        else if (op.Code == OpCodes.Newobj && op.Member is ConstructorInfo constructor)
        { expected = constructor.GetParameters().Select(p => bindings.TypeOf(p.ParameterType)).ToArray(); result = bindings.TypeOf(constructor.DeclaringType!); }
        else if ((op.Code == OpCodes.Stfld || op.Code == OpCodes.Stsfld) && op.Member is FieldInfo written)
        { expected = (written.IsStatic ? Array.Empty<string>() : new[] { bindings.TypeOf(written.DeclaringType!) }).Concat(new[] { bindings.TypeOf(written.FieldType) }).ToArray(); result = null; }
        else if (op.Member is MethodInfo method)
        {
            expected = (method.IsStatic ? Array.Empty<string>() : new[] { method.DeclaringType!.IsValueType ? "&" + bindings.TypeOf(method.DeclaringType) : bindings.TypeOf(method.DeclaringType!) })
                .Concat(method.GetParameters().Select(p => bindings.TypeOf(p.ParameterType))).ToArray();
            result = method.ReturnType == typeof(void) ? null : bindings.TypeOf(method.ReturnType);
        }
        else if (op.Member is FieldInfo field)
        { expected = field.IsStatic ? Array.Empty<string>() : new[] { bindings.TypeOf(field.DeclaringType!) }; result = bindings.TypeOf(field.FieldType); }
        else throw new NotSupportedException("unsupported-member-abi");
        if (!expected.SequenceEqual(binding.Inputs) || result != binding.Result) throw new InvalidOperationException("effect-abi-mismatch:" + op.Member);
        if (binding.IdentityArgument >= binding.Inputs.Count || binding.OutArgument >= binding.Inputs.Count ||
            binding.RuntimeArguments?.Any(i => i < 0 || i >= binding.Inputs.Count) == true ||
            binding.OutArgument >= 0 && (!binding.Inputs[binding.OutArgument].StartsWith("&", StringComparison.Ordinal) || binding.OutPrimitive.Length == 0))
            throw new InvalidOperationException("effect-argument-map-mismatch:" + op.Member);
        if (binding.Operation == RuleCode.Invoke && binding.Primitive.Length == 0 && binding.IdentityArgument < 0 && binding.Constant == null) throw new InvalidOperationException("effect-has-no-implementation:" + op.Member);
    }

    private static bool Merge(Flow current, Flow next, int offset)
    {
        if (current.Stack.Count != next.Stack.Count) throw new InvalidOperationException("incompatible-stack-height:" + offset);
        bool changed = false;
        CilValue Join(CilValue left, CilValue right)
        {
            if (left.Type == "null" && Reference(right.Type)) return new CilValue(right.Type);
            if (right.Type == "null" && Reference(left.Type)) return new CilValue(left.Type);
            if (left.Type != right.Type || left.Address != right.Address) throw new NotSupportedException("incompatible-type-or-address-join:" + offset + ":" + left.Type + "/" + right.Type);
            return new CilValue(left.Type, left.Literal == right.Literal ? left.Literal : null, left.Address);
        }
        for (var i = 0; i < current.Stack.Count; i++) { var joined = Join(current.Stack[i], next.Stack[i]); if (!joined.Same(current.Stack[i])) { current.Stack[i] = joined; changed = true; } }
        for (var i = 0; i < current.Locals.Length; i++)
        {
            var left = current.Locals[i]; var right = next.Locals[i]; var joined = left == null || right == null ? null : Join(left, right);
            if (left != null && (joined == null || !left.Same(joined))) { current.Locals[i] = joined; changed = true; }
        }
        return changed;
    }

    private static int[] Transfer(Op op, Flow flow, CilValue[] args, string[] locals, MethodInfo method, ICilEffectBindings bindings,
        IReadOnlyList<string> parameterNames, List<Emission> code)
    {
        string S(int index) => "s" + index;
        void Emit(RuleInstruction instruction, int? target = null) => code.Add(new Emission { Instruction = instruction, CilTarget = target });
        void Copy(string target, string source) => Emit(new RuleInstruction(RuleCode.Copy, target, source));
        void Constant(string target, StateValue value) => Emit(new RuleInstruction(RuleCode.Constant, target, value: value));
        void Scalar(string key, string target, params string[] inputs) => Emit(new RuleInstruction(RuleCode.Scalar, target, key: key, arguments: inputs));
        CilValue Pop() { if (flow.Stack.Count == 0) throw new InvalidOperationException("stack-underflow:" + op.Offset); var last = flow.Stack[flow.Stack.Count - 1]; flow.Stack.RemoveAt(flow.Stack.Count - 1); return last; }
        void Need(CilValue value, string type) { if (value.Type != type && !(value.Type == "null" && Reference(type)) && !(type == "object" && Reference(value.Type)) && !(type.EndsWith("-list",StringComparison.Ordinal)&&value.Type=="array:"+type.Substring(0,type.Length-5)) && !(type=="unity-object"&&(value.Type=="card-view"||value.Type=="actor")) && !(type.StartsWith("delegate:System.Delegate", StringComparison.Ordinal) && value.Type.StartsWith("delegate:", StringComparison.Ordinal)) && !(type == "method" && value.Type == "method")) throw new NotSupportedException("operand-type:" + op.Offset + ":" + value.Type + "/" + type); }
        void Push(CilValue value) => flow.Stack.Add(value);
        var name = op.Code.Name!; var height = flow.Stack.Count;
        var fallthrough = new[] { op.Next };
        if (name == "nop") return fallthrough;
        if (name == "starg" || name == "starg.s")
        {
            if (op.Number < 0 || op.Number >= args.Length) throw new InvalidOperationException("invalid-argument-index");
            var value = Pop(); Need(value, args[op.Number].Type);
            if (value.Type == "f4") Scalar("f4.store", parameterNames[op.Number], S(height - 1));
            else Copy(parameterNames[op.Number], S(height - 1));
            return fallthrough;
        }
        if (name.StartsWith("ldarg", StringComparison.Ordinal))
        { if (op.Number >= args.Length) throw new InvalidOperationException("invalid-argument-index"); Copy(S(height), parameterNames[op.Number]); Push(args[op.Number]); return fallthrough; }
        if (name.StartsWith("ldc.i4", StringComparison.Ordinal)) { Constant(S(height), StateValue.Int32(op.Number)); Push(new CilValue("i4")); return fallthrough; }
        if (name == "ldc.r8") { Constant(S(height), StateValue.Float64Bits(op.Wide)); Push(new CilValue("f8")); return fallthrough; }
        if (name == "ldc.r4") { Constant(S(height), StateValue.Float32Bits(op.Number)); Push(new CilValue("f4")); return fallthrough; }
        if (name == "ldstr") { Constant(S(height), StateValue.Text(op.Text!)); Push(new CilValue("text", op.Text)); return fallthrough; }
        if (name == "ldnull") { Constant(S(height), StateValue.Reference(0)); Push(new CilValue("null")); return fallthrough; }
        if (name == "initobj")
        {
            var address = Pop(); if (op.Member is not Type initialized || bindings.TypeOf(initialized) != "nullable-i4" || address.Address < 0 || address.Type != "&nullable-i4") throw new NotSupportedException("Unbound value initialization.");
            Constant("l" + address.Address, StateValue.Reference(0)); flow.Locals[address.Address] = new CilValue("nullable-i4"); return fallthrough;
        }
        if (name == "ldlen") { var array = Pop(); if (!array.Type.StartsWith("array:", StringComparison.Ordinal)) throw new NotSupportedException("Unbound array length."); Emit(new RuleInstruction(RuleCode.Invoke, S(height-1), key:"native.collection.array-count", arguments:new[]{S(height-1)})); Push(new CilValue("i4")); return fallthrough; }
        if (name == "ldelem.ref") { Need(Pop(), "i4"); var array = Pop(); if (!array.Type.StartsWith("array:", StringComparison.Ordinal)) throw new NotSupportedException("Unbound array element."); Emit(new RuleInstruction(RuleCode.Invoke, S(height-2), key:"native.collection.array-at", arguments:new[]{S(height-2),S(height-1)})); Push(new CilValue(array.Type.Substring(6))); return fallthrough; }
        if (name == "pop") { Pop(); return fallthrough; }
        if (name == "dup") { var value = Pop(); Push(value); Copy(S(height), S(height - 1)); Push(value); return fallthrough; }
        if (name == "ret")
        {
            if (method.ReturnType != typeof(void)) { Need(Pop(), bindings.TypeOf(method.ReturnType)); if(bindings.TypeOf(method.ReturnType)=="f4")Scalar("f4.store",S(0),S(0)); Emit(new RuleInstruction(RuleCode.Return, input: S(0))); }
            else Emit(new RuleInstruction(RuleCode.Return));
            if (flow.Stack.Count != 0) throw new InvalidOperationException("nonempty-return-stack:" + op.Offset);
            return Array.Empty<int>();
        }
        if (name.StartsWith("ldloc", StringComparison.Ordinal) || name.StartsWith("stloc", StringComparison.Ordinal))
        {
            var index = op.Number; if (index < 0 || index >= locals.Length) throw new InvalidOperationException("invalid-local-index");
            if (name.StartsWith("stloc", StringComparison.Ordinal)) { var value = Pop(); Need(value, locals[index]); if(locals[index]=="f4")Scalar("f4.store","l"+index,S(height-1));else Copy("l" + index, S(height - 1)); flow.Locals[index] = value.Type == "null" ? new CilValue(locals[index]) : value; }
            else if (name.StartsWith("ldloca", StringComparison.Ordinal))
            { Constant(S(height), StateValue.Int32(index)); Push(new CilValue("&" + locals[index], address: index)); }
            else { var value = flow.Locals[index] ?? throw new NotSupportedException("unassigned-local:" + op.Offset); Copy(S(height), "l" + index); Push(value); }
            return fallthrough;
        }
        if (op.Binding != null)
        {
            var binding = op.Binding; var arguments = new CilValue[binding.Inputs.Count]; var registers = new string[arguments.Length];
            for (var i = arguments.Length - 1; i >= 0; i--)
            {
                arguments[i] = Pop(); Need(arguments[i], binding.Inputs[i]);
                registers[i] = arguments[i].Address >= 0 ? "l" + arguments[i].Address : S(height - arguments.Length + i);
                if(binding.Inputs[i]=="f4")Scalar("f4.store",registers[i],registers[i]);
                if (arguments[i].Address >= 0 && i != binding.OutArgument && flow.Locals[arguments[i].Address] == null) throw new NotSupportedException("read-through-unassigned-address:" + op.Offset);
            }
            var rejected = binding.Validate?.Invoke(arguments); if (rejected != null) throw new NotSupportedException(op.Offset + ":" + rejected);
            if (op.Code == OpCodes.Callvirt || op.Code == OpCodes.Ldfld || op.Code == OpCodes.Stfld)
                Scalar("check-ref", registers[0], registers[0]);
            var result = S(flow.Stack.Count);
            var runtimeRegisters = binding.RuntimeArguments == null ? registers : binding.RuntimeArguments.Select(i => registers[i]).ToArray();
            if (binding.OutArgument >= 0)
            {
                var address = arguments[binding.OutArgument].Address;
                if (address < 0 || binding.OutPrimitive.Length == 0) throw new NotSupportedException("out-argument-needs-local-cell");
                Emit(new RuleInstruction(RuleCode.Invoke, "l" + address, key: binding.OutPrimitive, arguments: runtimeRegisters));
                flow.Locals[address] = new CilValue(locals[address]);
            }
            if (binding.Constant != null) Constant(result, binding.Constant);
            else if (binding.IdentityArgument >= 0) Copy(result, registers[binding.IdentityArgument]);
            else Emit(new RuleInstruction(binding.Operation, binding.Result == null ? "" : result, key: binding.SelectPrimitive?.Invoke(arguments) ?? binding.Primitive,
                arguments: runtimeRegisters, value: binding.Descriptor, minimum: binding.Arity, maximum: Math.Max(1, binding.Arity), target: binding.CalleeParameters));
            if (binding.BooleanResult) Scalar("to-i4", result, result);
            if (binding.Result != null) Push(new CilValue(binding.Result, binding.ResultLiteral));
            return fallthrough;
        }
        if (name == "br" || name == "br.s") { Emit(new RuleInstruction(RuleCode.Jump), op.Targets[0]); return op.Targets; }
        if (name.StartsWith("brtrue", StringComparison.Ordinal) || name.StartsWith("brfalse", StringComparison.Ordinal))
        {
            var value = Pop(); if (value.Type != "i4" && !Reference(value.Type)) throw new NotSupportedException("unbound-truth-type:" + value.Type);
            Scalar(name.StartsWith("brfalse", StringComparison.Ordinal) ? "not-truth" : "truth", "predicate", S(height - 1));
            Emit(new RuleInstruction(RuleCode.Branch, input: "predicate"), op.Targets[0]); return new[] { op.Targets[0], op.Next };
        }
        if (name == "switch")
        {
            Need(Pop(), "i4");
            for (var i = 0; i < op.Targets.Length; i++)
            { Constant("case", StateValue.Int32(i)); Scalar("i4.eq", "predicate-int", S(height - 1), "case"); Scalar("truth", "predicate", "predicate-int"); Emit(new RuleInstruction(RuleCode.Branch, input: "predicate"), op.Targets[i]); }
            return op.Targets.Concat(new[] { op.Next }).Distinct().ToArray();
        }
        if(name=="conv.r8"){var value=Pop();if(value.Type!="i4"&&value.Type!="f4"&&value.Type!="f8")throw new NotSupportedException("Unbound Double conversion.");Scalar(value.Type=="i4"?"f8.from-i4":"f8.store",S(height-1),S(height-1));Push(new CilValue("f8"));return fallthrough;}
        if(name=="conv.r4"){var value=Pop();if(value.Type!="i4"&&value.Type!="f4"&&value.Type!="f8")throw new NotSupportedException("Unbound Single conversion.");Scalar(value.Type=="i4"?"f4.from-i4":"f4.store",S(height-1),S(height-1));Push(new CilValue("f4"));return fallthrough;}
        if (name == "conv.i4" || name == "conv.u4") { var value=Pop();if((value.Type=="f4"||value.Type=="f8")&&name=="conv.i4")Scalar("f4.to-i4",S(height-1),S(height-1));else Need(value, "i4"); Push(new CilValue("i4")); return fallthrough; }
        if (name == "neg" || name == "not") { var value=Pop();if((value.Type=="f4"||value.Type=="f8")&&name=="neg"){Scalar("f4.neg",S(height-1),S(height-1));Push(value);return fallthrough;}Need(value, "i4"); Scalar("i4." + name, S(height - 1), S(height - 1)); Push(new CilValue("i4")); return fallthrough; }
        var right = Pop(); var left = Pop();
        var branch = op.Code.FlowControl == FlowControl.Cond_Branch;
        var baseName = name.EndsWith(".s", StringComparison.Ordinal) ? name.Substring(0, name.Length - 2) : name;
        var equal = baseName == "ceq" || baseName == "beq" || baseName == "bne.un";
        if ((left.Type == "f4" || left.Type == "f8") && left.Type == right.Type)
        {
            if(!new[]{"add","sub","mul","div","rem","ceq","clt","cgt","clt.un","cgt.un","beq","bne.un","blt","bgt","bge","ble","blt.un","bgt.un","bge.un","ble.un"}.Contains(baseName))throw new NotSupportedException("floating-evaluation-stack-operation-requires-binding");
            Scalar("f4." + baseName, S(height - 2), S(height - 2), S(height - 1));
            if (branch) { Scalar("truth", "predicate", S(height - 2)); Emit(new RuleInstruction(RuleCode.Branch, input:"predicate"), op.Targets[0]); return new[] { op.Targets[0], op.Next }; }
            Push(new CilValue(new[]{"add","sub","mul","div","rem"}.Contains(baseName)?left.Type:"i4")); return fallthrough;
        }
        var reference = Reference(left.Type) && Reference(right.Type) && (left.Type == right.Type || left.Type == "null" || right.Type == "null");
        if (reference && (baseName == "cgt.un" && right.Type == "null" || baseName == "clt.un" && left.Type == "null"))
        {
            Scalar("truth", "predicate", baseName == "cgt.un" ? S(height - 2) : S(height - 1));
            Scalar("to-i4", S(height - 2), "predicate"); Push(new CilValue("i4")); return fallthrough;
        }
        string operation; var invert = false;
        if (equal && reference && (left.Type != "text" || right.Type == "null") && (right.Type != "text" || left.Type == "null")) operation = "ref.eq";
        else
        {
            Need(left, "i4"); Need(right, "i4");
            operation = baseName switch { "ceq" or "beq" or "bne.un" => "eq", "clt" or "blt" or "bge" => "lt", "cgt" or "bgt" or "ble" => "gt",
                "clt.un" or "blt.un" or "bge.un" => "lt.un", "cgt.un" or "bgt.un" or "ble.un" => "gt.un", _ => baseName };
            operation = "i4." + operation;
        }
        Scalar(operation, S(height - 2), S(height - 2), S(height - 1));
        if (branch)
        {
            invert = baseName == "bne.un" || baseName.StartsWith("bge", StringComparison.Ordinal) || baseName.StartsWith("ble", StringComparison.Ordinal);
            Scalar(invert ? "not-truth" : "truth", "predicate", S(height - 2)); Emit(new RuleInstruction(RuleCode.Branch, input: "predicate"), op.Targets[0]);
            return new[] { op.Targets[0], op.Next };
        }
        Push(new CilValue("i4")); return fallthrough;
    }
    private static bool Reference(string type) => type == "null" || type == "text" || type == "object" || type.StartsWith("heap:", StringComparison.Ordinal) || type.StartsWith("delegate:", StringComparison.Ordinal) || type.StartsWith("array:", StringComparison.Ordinal) || type.EndsWith("-list",StringComparison.Ordinal) || new[]{"runtime-data","actor","card-manager","role","card-view","unity-object","string-set","float-map"}.Contains(type) || type == "config" || type == "executor" || type == "vars" || type == "int-map" || type == "status" || type == "buff" || type == "dice-wrapper" || type == "dice" || type == "dice-state";

    private static List<Op> Decode(MethodInfo method, byte[] bytes)
    {
        var result = new List<Op>(); var position = 0;
        int Read(int count) { if (count < 0 || position > bytes.Length - count) throw new InvalidOperationException("truncated-il"); var start = position; position += count; return start; }
        int I4() => BitConverter.ToInt32(bytes, Read(4));
        while (position < bytes.Length)
        {
            var op = new Op { Offset = position }; short key = bytes[Read(1)]; if (key == 0xfe) key = unchecked((short)(0xfe00 | bytes[Read(1)]));
            if (!Codes.TryGetValue(key, out op.Code)) throw new InvalidOperationException("invalid-opcode");
            switch (op.Code.OperandType)
            {
                case OperandType.InlineNone: break;
                case OperandType.ShortInlineI: op.Number = unchecked((sbyte)bytes[Read(1)]); break;
                case OperandType.InlineI: op.Number = I4(); break;
                case OperandType.ShortInlineVar: op.Number = bytes[Read(1)]; break;
                case OperandType.InlineVar: op.Number = BitConverter.ToUInt16(bytes, Read(2)); break;
                case OperandType.InlineString: op.Text = method.Module.ResolveString(I4()); break;
                case OperandType.InlineMethod: case OperandType.InlineField: case OperandType.InlineType: case OperandType.InlineTok:
                    op.Member = method.Module.ResolveMember(I4(), method.DeclaringType?.GetGenericArguments(), method.GetGenericArguments()); break;
                case OperandType.ShortInlineBrTarget: { var delta = unchecked((sbyte)bytes[Read(1)]); op.Targets = new[] { checked(position + delta) }; break; }
                case OperandType.InlineBrTarget: { var delta = I4(); op.Targets = new[] { checked(position + delta) }; break; }
                case OperandType.InlineSwitch:
                { var count = I4(); if (count < 0 || count > 16384) throw new InvalidOperationException("invalid-switch-size"); var deltas = new int[count]; for (var i = 0; i < count; i++) deltas[i] = I4(); op.Targets = deltas.Select(d => checked(position + d)).ToArray(); break; }
                case OperandType.InlineI8: case OperandType.InlineR: op.Wide = BitConverter.ToInt64(bytes, Read(8)); break;
                case OperandType.ShortInlineR: op.Number = I4(); break;
                case OperandType.InlineSig: Read(4); break;
                default: throw new NotSupportedException("unsupported-operand-shape");
            }
            op.Next = position;
            var name = op.Code.Name!;
            if (op.Code.Value >= OpCodes.Ldc_I4_M1.Value && op.Code.Value <= OpCodes.Ldc_I4_8.Value) op.Number = op.Code.Value - OpCodes.Ldc_I4_0.Value;
            if (name.Length == 7 && (name.StartsWith("ldarg.", StringComparison.Ordinal) || name.StartsWith("ldloc.", StringComparison.Ordinal) || name.StartsWith("stloc.", StringComparison.Ordinal)) && char.IsDigit(name[6])) op.Number = name[6] - '0';
            result.Add(op);
        }
        return result;
    }
}
