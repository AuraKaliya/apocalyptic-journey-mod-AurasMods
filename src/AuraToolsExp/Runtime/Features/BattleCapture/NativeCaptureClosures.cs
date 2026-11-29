using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using AuraToolsExp.BattleCore;

namespace AuraToolsExp.Dll.Features.BattleCapture;

internal sealed partial class NativeCapturePass
{
    private long StatusReference(object? status)
    {
        if (status == null) return 0;
        var unit = ReadField(status, "fatherObject");
        if (unit != null) return Unit(unit, status);
        return Opaque(status, "status-without-unit");
    }

    private long CaptureExecutor(object executor, long owner)
    {
        var nativeConfig = ReadField(executor, "dataConfig");
        if (nativeConfig != null && ReadField(nativeConfig, "_Vars") is IDictionary<string, string> vars) configVariableOwners[vars] = identities.Get(nativeConfig);
        var id = identities.Get(executor);
        if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue>();
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:ScriptExecutor", owner, StateLifetime.Instance, fields);
        if (executor is VisualScriptExecutor visual) return CaptureLuaExecutor(visual, id, owner);
        if (executor is not ScriptExecutor)
        { Gap("unsupported-executor", "entity/" + id, executor.GetType().FullName ?? "unknown"); return id; }
        foreach (var name in new[] { "Self", "Target", "status" }) fields[name] = StateValue.Reference(StatusReference(ReadField(executor, name)));
        if (ReadField(executor, "handlers") is System.Collections.Generic.List<System.ComponentModel.PropertyChangedEventHandler> watchers)
        {
            fields["handlers/count"] = StateValue.Int32(watchers.Count);
            fields["handlers/items"] = StateValue.References(watchers.Select(CapturePropertyHandler));
        }
        var targets = ReadField(executor, "Object");
        fields["ObjectList"] = StateValue.Reference(targets == null ? 0 : CaptureStatusList(targets, owner));
        var data = ReadField(executor, "dataConfig");
        if (data != null) fields["config"] = StateValue.Reference(Data(data, EntityKind.StateBlock, owner));
        if (ReadField(executor, "ScriptDict") is IDictionary programs)
            foreach (DictionaryEntry entry in programs)
                if (entry.Key is string key && entry.Value is Delegate callback)
                    fields["program/" + key] = StateValue.Reference(CaptureDelegate(callback, id, 0));
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:ScriptExecutor", owner, StateLifetime.Instance, fields);
        return id;
    }

    private long CaptureStatusList(object value, long owner)
    {
        if (value.GetType() != typeof(List<IStatusManager>)) return Opaque(value, "unsupported-status-list");
        var id = identities.Get(value);
        if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue>();
        entities[id] = new StateEntity(id, EntityKind.StateBlock, AuraToolsExp.BattleCore.Rules.NativeStatusLists.Definition, owner, StateLifetime.Instance, fields);
        fields["items"] = StateValue.References(((List<IStatusManager>)value).Select(StatusReference));
        PutScalar(fields,"version",ReadField(value,"_version"));
        entities[id] = new StateEntity(id, EntityKind.StateBlock, AuraToolsExp.BattleCore.Rules.NativeStatusLists.Definition, owner, StateLifetime.Instance, fields);
        return id;
    }

    private long CaptureDelegate(Delegate callback, long owner, int depth, long fixedIdentity = 0)
    {
        var id = fixedIdentity == 0 ? identities.Get(callback) : fixedIdentity;
        if (entities.ContainsKey(id)) return id;
        var method = callback.Method;
        // A stateless cached function can be shared by many config instances.
        // Its first traversal parent is not native ownership.
        if (method.IsStatic && callback.Target == null) owner = 0;
        var fields = new Dictionary<string, StateValue>
        {
            ["method"] = StateValue.Text(method.DeclaringType?.FullName + "." + method.Name),
            ["assembly"] = StateValue.Text(method.DeclaringType?.Assembly.GetName().Name ?? ""),
            ["static"] = StateValue.Boolean(method.IsStatic), ["delegateType"] = StateValue.Text(callback.GetType().FullName!)
        };
        // A body consisting only of nop/ret has no observable invocation effects.
        // This evidence admits the native DiceWrapper's empty callbacks without invoking them.
        bool EmptyBody(MethodInfo body)
        {
            var il = body.GetMethodBody()?.GetILAsByteArray();
            return body.Module.Assembly.GetName().Name == "Witch" && body.ReturnType == typeof(void) && il != null && il.Length > 0 && il[il.Length - 1] == 0x2a && il.Take(il.Length - 1).All(op => op == 0x00);
        }
        fields["noOp"] = StateValue.Boolean(callback.GetInvocationList().All(part => EmptyBody(part.Method)));
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Delegate", owner, StateLifetime.Instance, fields);
        if(callback.GetInvocationList().Length==1&&AuraToolsExp.BattleCore.Rules.CilRuleCompiler.IsInstantCardCallback(method)&&ClosureField(callback.Target,"card",0) is CardItem instantCard)
        {
            var context=identities.GetPart(callback,"instant-context");var data=ReadField(instantCard,"dataConfig")!;var enchantment=ReadField(instantCard,"enchScriptExecutor");
            entities[context]=new StateEntity(context,EntityKind.StateBlock,"aura:instant-card-context/v1",0,StateLifetime.Continuation,new Dictionary<string,StateValue>{["view"]=StateValue.Reference(CaptureCardView(instantCard,owner))});
            fields["recipe"]=StateValue.Text("instant-use/v2");fields["recipeContext"]=StateValue.Reference(context);
        }
        if (!method.IsStatic && method.Module.Assembly.GetName().Name == "AllScripts")
        {
            fields["moduleMvid"] = StateValue.Text(method.Module.ModuleVersionId.ToString("N"));
            fields["metadataToken"] = StateValue.Int32(method.MetadataToken);
        }
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Delegate", owner, StateLifetime.Instance, fields);
        if (callback.Target != null) fields["target"] = StateValue.Reference(CapturedObject(callback.Target, owner, depth + 1));
        var invocation = callback.GetInvocationList();
        if (invocation.Length > 1)
        {
            // GetInvocationList returns new delegate wrappers; use stable slots for the invocation metadata.
            var parts = new List<long>();
            for (var i = 0; i < invocation.Length; i++)
            {
                var part = identities.GetPart(callback, "invocation/" + i.ToString(CultureInfo.InvariantCulture));
                CaptureDelegate(invocation[i], owner, depth + 1, part); parts.Add(part);
            }
            fields["invocation"] = StateValue.References(parts);
        }
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Delegate", owner, StateLifetime.Instance, fields);
        return id;
    }

    private long CapturedObject(object value, long owner, int depth)
    {
        if (value is GameRuntimeData) return CaptureRuntimeData(value);
        if(value is CardItem)return CaptureCardView(value,owner);
        if (value is ScriptExecutor.DiceWrapper || value is Dice || value is Dice.State) return CaptureDiceObject(value);
        if (value is IDictionary<string, string> strings) return CaptureStringMap(strings);
        if(value is Witch.UI.Window.ShopUI shop)return CaptureShop(shop);
        if (value is Witch.UI.Window.TopBarUI topBar) return CaptureTopBar(topBar);
        if (value is Dictionary<string, float> floats) return CaptureFloatMap(floats);
        if (value is Dictionary<string, int> integers) return CaptureIntegerMap(integers);
        if (ReferenceEquals(value, RoleTable.Instance)) return 1;
        if (value is DataConfig) return Data(value, EntityKind.StateBlock, owner);
        if (value is StatusManager) return StatusReference(value);
        if (value is FightObject) return Unit(value);
        if (value is ScriptExecutor) return CaptureExecutor(value, owner);
        if (value is MapTree.Node) return MapNode(value);
        if (value is Delegate callback) return CaptureDelegate(callback, owner, depth);
        if (value.GetType() == typeof(List<IStatusManager>)) return CaptureStatusList(value, owner);
        if(IsReferenceCollection(value))return CaptureReferenceCollection(value,owner,depth);
        var id = identities.Get(value);
        if (entities.ContainsKey(id)) return id;
        var type = value.GetType();
        var assembly = type.Assembly.GetName().Name;
        if (depth > 8) return Opaque(value, "closure-depth-limit");
        var nativeRecord = assembly == "Witch" && (type.FullName == "StatusDataTransfer" ||
            (type.Namespace ?? "").StartsWith("Fight.StatusCommand", StringComparison.Ordinal) ||
            (type.Namespace ?? "").StartsWith("Fight.ActionCommand", StringComparison.Ordinal) ||
            (type.Namespace ?? "").StartsWith("Fight.ObjTarget", StringComparison.Ordinal));
        if (nativeRecord) return CaptureNativeRecord(value, owner, depth);
        if (!type.IsDefined(typeof(CompilerGeneratedAttribute), false) || assembly != "AllScripts" && assembly != "Witch" && assembly != "Witch.Core")
            return Opaque(value, "unsupported-captured-object");
        var fields = new Dictionary<string, StateValue> { ["type"] = StateValue.Text(type.FullName ?? type.Name) };
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Closure", owner, StateLifetime.Instance, fields);
        foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            // The reviewed status enum occupies an i4 CIL field. Native command
            // records retain their existing enum representation below.
            if (assembly == "AllScripts" && field.FieldType == typeof(IStatusManager.State)) fields[field.Name] = StateValue.Int32((int)(IStatusManager.State)field.GetValue(value)!);
            else CapturedValue(fields, field.Name, field.GetValue(value), owner, depth + 1);
        }
        entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Closure", owner, StateLifetime.Instance, fields);
        return id;
    }

    private long CaptureNativeRecord(object value, long owner, int depth)
    {
        var id = identities.Get(value);
        if (entities.ContainsKey(id)) return id;
        var fields = new Dictionary<string, StateValue> { ["type"] = StateValue.Text(value.GetType().FullName ?? value.GetType().Name) };
        entities[id] = new StateEntity(id, EntityKind.PendingEffect, "native:CommandRecord", owner, StateLifetime.Battle, fields);
        for (var type = value.GetType(); type != null && type != typeof(object); type = type.BaseType)
            foreach (var field in type.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly).OrderBy(x => x.Name, StringComparer.Ordinal))
                CapturedValue(fields, type.FullName + "/" + field.Name, field.GetValue(value), owner, depth + 1);
        entities[id] = new StateEntity(id, EntityKind.PendingEffect, "native:CommandRecord", owner, StateLifetime.Battle, fields);
        return id;
    }

    private void CapturedValue(Dictionary<string, StateValue> fields, string key, object? value, long owner, int depth)
    {
        if (value is IDictionary<string, string> strings) { fields[key] = StateValue.Reference(CaptureStringMap(strings)); return; }
        if (value is Dictionary<string, float> floats) { fields[key] = StateValue.Reference(CaptureFloatMap(floats)); return; }
        if (value is Dictionary<string, int> integers) { fields[key] = StateValue.Reference(CaptureIntegerMap(integers)); return; }
        if (value == null || value is bool || value is int || value is long || value is float || value is double || value is string || value is Enum)
        { PutScalar(fields, key, value); return; }
        if (depth > 8) { fields[key] = StateValue.Reference(Opaque(value, "closure-depth-limit")); return; }
        if (value.GetType().IsValueType)
        {
            var type = value.GetType();
            if (type.IsGenericType && (type.GetGenericTypeDefinition().FullName ?? "").StartsWith("System.ValueTuple`", StringComparison.Ordinal))
            {
                foreach (var part in type.GetFields(BindingFlags.Instance | BindingFlags.Public))
                    CapturedValue(fields, key + "/" + part.Name, part.GetValue(value), owner, depth + 1);
            }
            else
            {
                fields[key + "/unsupportedValueType"] = StateValue.Text(type.FullName ?? type.Name);
                Gap("unsupported-closure-value", key, type.FullName ?? type.Name);
            }
            return;
        }
        if (value.GetType() == typeof(List<IStatusManager>))
        { fields[key] = StateValue.Reference(CaptureStatusList(value, owner)); return; }
        if(IsReferenceCollection(value)){fields[key]=StateValue.Reference(CaptureReferenceCollection(value,owner,depth));return;}
        if (NativeFieldReader.IsFrameworkCollection(value) && value is IEnumerable sequence)
        {
            // Closure dictionaries need named keys, not incidental KeyValuePair enumeration.
            if (value is IDictionary dictionary)
            {
                if (depth > 8) { fields[key] = StateValue.Reference(Opaque(value, "closure-depth-limit")); return; }
                foreach (DictionaryEntry item in dictionary)
                {
                    if (item.Key is not string name) { fields[key] = StateValue.Reference(Opaque(value, "unsupported-closure-map-key")); return; }
                    CapturedValue(fields, key + "/" + name, item.Value, owner, depth + 1);
                }
                fields[key + "/count"] = StateValue.Int32(dictionary.Count); return;
            }
            var index = 0;
            foreach (var item in sequence)
            {
                if (index >= 1024) { fields[key + "/overflow"] = StateValue.Boolean(true); Gap("closure-collection-limit", key, "Collection is not a certified resumable closure."); break; }
                CapturedValue(fields, key + "/" + index++, item, owner, depth + 1);
            }
            fields[key + "/capturedCount"] = StateValue.Int32(index); return;
        }
        fields[key] = StateValue.Reference(CapturedObject(value, owner, depth));
    }

    private long Opaque(object value, string reason)
    {
        var id = identities.Get(value);
        if (!entities.ContainsKey(id)) entities[id] = new StateEntity(id, EntityKind.StateBlock, "native:Opaque", 0, StateLifetime.Instance,
            new Dictionary<string, StateValue> { ["type"] = StateValue.Text(value.GetType().FullName ?? value.GetType().Name), ["unsupported"] = StateValue.Symbol(reason) });
        Gap(reason, "entity/" + id, value.GetType().FullName ?? "unknown");
        return id;
    }
}
