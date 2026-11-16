using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>One CIL frontend for reviewed display classes. Layouts and callback programs travel in the rule artifact.</summary>
public sealed class CilClosureBindings : ICilInstructionBindings
{
    private readonly ICilEffectBindings effects;
    private readonly Func<Type, bool> permitted;
    private readonly Func<MethodInfo, bool> permittedStatic;
    private readonly Dictionary<Type, CilHeapLayout> layouts = new();
    private readonly Dictionary<string, RuleProgram> callbacks = new(StringComparer.Ordinal);
    private readonly HashSet<MethodInfo> compiling = new();
    public static bool IsStatelessSingleton(Type type)
    {
        if (type.Name != "<>c" || type.BaseType != typeof(object) || type.ContainsGenericParameters || type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Length != 0) return false;
        var initializer = type.TypeInitializer; var il = initializer?.GetMethodBody()?.GetILAsByteArray();
        if (il == null || il.Length != 11 || il[0] != 0x73 || il[5] != 0x80 || il[10] != 0x2a) return false;
        var constructor = initializer!.Module.ResolveMethod(BitConverter.ToInt32(il, 1)) as ConstructorInfo;
        var field = initializer.Module.ResolveField(BitConverter.ToInt32(il, 6)); var ctor = constructor?.GetMethodBody()?.GetILAsByteArray();
        return constructor != null && constructor.DeclaringType == type && constructor.GetParameters().Length == 0 && field != null && ctor != null && ctor.Length == 7 && ctor[0] == 0x02 && ctor[1] == 0x28 && ctor[6] == 0x2a &&
            constructor.Module.ResolveMethod(BitConverter.ToInt32(ctor, 2)) == typeof(object).GetConstructor(Type.EmptyTypes) && field.DeclaringType == type && field.FieldType == type && field.Name == "<>9" && field.IsStatic && field.IsInitOnly;
    }
    public CilClosureBindings(ICilEffectBindings effects, Func<Type, bool> permitted, Func<MethodInfo, bool>? permittedStatic = null)
    { this.effects = effects; this.permitted = permitted; this.permittedStatic = permittedStatic ?? (_ => false); }
    public IReadOnlyList<RuleProgram> Programs => callbacks.Values.OrderBy(p => p.Id, StringComparer.Ordinal).ToArray();
    public bool SupportsInstance(Type type) => permitted(type) && !type.IsValueType && type.BaseType == typeof(object);
    public string TypeOf(Type type)
    {
        if (type == typeof(object)) return "object";
        if (type == typeof(IntPtr)) return "method";
        if (SupportsInstance(type)) return "heap:" + type.AssemblyQualifiedName;
        if (typeof(Delegate).IsAssignableFrom(type)) return "delegate:" + type.AssemblyQualifiedName;
        return effects.TypeOf(type);
    }
    public CilEffectBinding? Resolve(MemberInfo member) => effects.Resolve(member);
    private CilHeapLayout Layout(Type type)
    {
        if (layouts.TryGetValue(type, out var found)) return found;
        if (!SupportsInstance(type) || type.ContainsGenericParameters) throw new NotSupportedException("unreviewed-closure-type:" + type);
        StateValueKind Kind(Type field)
        {
            var mapped = TypeOf(field);
            if (mapped == "i4") return StateValueKind.Int32;
            if (mapped == "f4") return StateValueKind.Float32;
            if (mapped == "f8") return StateValueKind.Float64;
            if (mapped == "text") return StateValueKind.Text;
            if (!field.IsValueType && !mapped.StartsWith("opaque:", StringComparison.Ordinal)) return StateValueKind.EntityReference;
            throw new NotSupportedException("unbound-closure-field:" + field);
        }
        found = new CilHeapLayout(type.AssemblyQualifiedName!, type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)
            .Select(f => new CilHeapField(f.Name, Kind(f.FieldType))));
        layouts.Add(type, found); return found;
    }
    private RuleProgram Callback(MethodInfo method)
    {
        var id = "cil:callback/" + method.Module.ModuleVersionId.ToString("N") + "/" + method.MetadataToken + "/" + method.DeclaringType!.FullName + "." + method.Name;
        if (callbacks.TryGetValue(id, out var existing)) return existing;
        if (method.IsVirtual || (method.IsStatic ? !permittedStatic(method) : !SupportsInstance(method.DeclaringType!)) || method.ContainsGenericParameters)
            throw new NotSupportedException("unbound-delegate-method:" + method);
        if (!compiling.Add(method)) throw new NotSupportedException("recursive-callback-dependency:" + method);
        try
        {
            if (!method.IsStatic) _ = Layout(method.DeclaringType!);
            var parameters = (method.IsStatic ? Array.Empty<string>() : new[] { "receiver" }).Concat(method.GetParameters().Select((_, i) => "argument" + i)).ToArray();
            var compiled = CilRuleCompiler.Compile(method, id, parameters, this);
            if (compiled.Program == null) throw new NotSupportedException("callback:" + method.Name + ":" + string.Join(";", compiled.Issues));
            callbacks.Add(id, compiled.Program); return compiled.Program;
        }
        finally { compiling.Remove(method); }
    }
    public CilEffectBinding? ResolveInstruction(OpCode operation, MemberInfo member)
    {
        if (member is FieldInfo cached && cached.IsStatic && SupportsInstance(cached.DeclaringType!) && IsStatelessSingleton(cached.DeclaringType!) && (operation == OpCodes.Ldsfld || operation == OpCodes.Stsfld))
        {
            var singleton = cached.Name == "<>9" && cached.FieldType == cached.DeclaringType;
            if (!singleton && !typeof(Delegate).IsAssignableFrom(cached.FieldType) || operation == OpCodes.Stsfld && (singleton || cached.IsInitOnly)) return null;
            var key = cached.Module.ModuleVersionId.ToString("N") + "/" + cached.DeclaringType!.MetadataToken;
            return new CilEffectBinding(operation == OpCodes.Ldsfld ? Array.Empty<string>() : new[] { TypeOf(cached.FieldType) }, operation == OpCodes.Ldsfld ? TypeOf(cached.FieldType) : null,
                operation: operation == OpCodes.Ldsfld ? RuleCode.StaticRead : RuleCode.StaticWrite, descriptor: StateValue.Text(CilStaticCells.Describe(Layout(cached.DeclaringType), key, key + "/" + cached.Name, singleton)));
        }
        if (operation == OpCodes.Newobj && member is ConstructorInfo constructor)
        {
            var type = constructor.DeclaringType!;
            if (SupportsInstance(type))
            {
                // Display-class constructors must do exactly object::.ctor and return.
                var body = constructor.GetMethodBody(); var il = body?.GetILAsByteArray();
                if (constructor.GetParameters().Length != 0 || body == null || body.ExceptionHandlingClauses.Count != 0 || il == null ||
                    il.Length != 7 || il[0] != 0x02 || il[1] != 0x28 || il[6] != 0x2a ||
                    constructor.Module.ResolveMethod(BitConverter.ToInt32(il, 2)) != typeof(object).GetConstructor(Type.EmptyTypes))
                    throw new NotSupportedException("nontrivial-closure-constructor:" + type);
                return new CilEffectBinding(Array.Empty<string>(), TypeOf(type), operation: RuleCode.HeapNew, descriptor: StateValue.Text(Layout(type).Encode()));
            }
            if (typeof(Delegate).IsAssignableFrom(type) && constructor.GetParameters().Select(p => p.ParameterType).SequenceEqual(new[] { typeof(object), typeof(IntPtr) }))
            {
                var invoke = type.GetMethod("Invoke")!; var arity = invoke.GetParameters().Length;
                string? Validate(IReadOnlyList<CilValue> values)
                {
                    if (values[1].Literal == null || !callbacks.TryGetValue(values[1].Literal!, out var program)) return "delegate-method-not-content-bound";
                    if (!values[0].Type.StartsWith("heap:", StringComparison.Ordinal) || program.Parameters.Count != arity + 1) return "delegate-signature-or-target-mismatch";
                    // Parameter and return signatures are checked against the method, not just arity.
                    return methodSignatures.TryGetValue(program.Id, out var method) && values[0].Type == TypeOf(method.DeclaringType!) &&
                        method.ReturnType == invoke.ReturnType && method.GetParameters().Select(p => p.ParameterType).SequenceEqual(invoke.GetParameters().Select(p => p.ParameterType))
                        ? null : "delegate-signature-or-target-mismatch";
                }
                return new CilEffectBinding(new[] { "object", "method" }, TypeOf(type), operation: RuleCode.BindDelegate,
                    validate: Validate, runtimeArguments: new[] { 0 }, selectPrimitive: v => v[1].Literal!, arity: arity, calleeParameters: arity + 1, descriptor: StateValue.Text(type.FullName!));
            }
            return effects is ICilInstructionBindings nativeConstructor ? nativeConstructor.ResolveInstruction(operation, member) : null;
        }
        if (operation == OpCodes.Ldftn && member is MethodInfo method)
        {
            var program = Callback(method); methodSignatures[program.Id] = method;
            return new CilEffectBinding(Array.Empty<string>(), "method", constant: StateValue.Symbol(program.Id), resultLiteral: program.Id);
        }
        if (operation == OpCodes.Call && member is MethodInfo staticLocal && staticLocal.IsStatic && permittedStatic(staticLocal))
        {
            var program = Callback(staticLocal);
            return new CilEffectBinding(staticLocal.GetParameters().Select(p => TypeOf(p.ParameterType)), staticLocal.ReturnType == typeof(void) ? null : TypeOf(staticLocal.ReturnType), program.Id, operation: RuleCode.Call);
        }
        if((operation==OpCodes.Call||operation==OpCodes.Callvirt)&&member is MethodInfo local&&!local.IsStatic&&SupportsInstance(local.DeclaringType!)&&local.Name.Contains(">g__"))
        {var program=Callback(local);return new CilEffectBinding(new[]{TypeOf(local.DeclaringType!)}.Concat(local.GetParameters().Select(p=>TypeOf(p.ParameterType))),local.ReturnType==typeof(void)?null:TypeOf(local.ReturnType),program.Id,operation:RuleCode.Call);}
        if (member is FieldInfo field && SupportsInstance(field.DeclaringType!) && !field.IsStatic && (operation == OpCodes.Ldfld || operation == OpCodes.Stfld))
        {
            var inputs = operation == OpCodes.Ldfld ? new[] { TypeOf(field.DeclaringType!) } : new[] { TypeOf(field.DeclaringType!), TypeOf(field.FieldType) };
            return new CilEffectBinding(inputs, operation == OpCodes.Ldfld ? TypeOf(field.FieldType) : null, field.Name,
                operation: operation == OpCodes.Ldfld ? RuleCode.HeapRead : RuleCode.HeapWrite, descriptor: StateValue.Text(Layout(field.DeclaringType!).Encode()));
        }
        if (member is MethodInfo called && called.Name == "Invoke" && typeof(Delegate).IsAssignableFrom(called.DeclaringType!) && operation == OpCodes.Callvirt)
            return new CilEffectBinding(new[] { TypeOf(called.DeclaringType!) }.Concat(called.GetParameters().Select(p => TypeOf(p.ParameterType))),
                called.ReturnType == typeof(void) ? null : TypeOf(called.ReturnType), operation: RuleCode.CallDelegate);
        if (effects is ICilInstructionBindings native) return native.ResolveInstruction(operation, member);
        if (operation == OpCodes.Stfld || operation == OpCodes.Ldftn || operation == OpCodes.Newobj) return null;
        return effects.Resolve(member);
    }
    private readonly Dictionary<string, MethodInfo> methodSignatures = new(StringComparer.Ordinal);
}
