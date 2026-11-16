using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace AuraToolsExp.BattleCore.Rules;

public sealed class CilHeapField
{
    public CilHeapField(string name, StateValueKind kind)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 256 || !Enum.IsDefined(typeof(StateValueKind), kind) || kind == StateValueKind.Symbol || kind == StateValueKind.ReferenceList)
            throw new ArgumentException("Unsupported CLR heap field.");
        Name = name; Kind = kind;
    }
    public string Name { get; }
    public StateValueKind Kind { get; }
    internal StateValue Default => Kind switch {
        StateValueKind.Boolean => StateValue.Boolean(false), StateValueKind.Int32 => StateValue.Int32(0), StateValueKind.Int64 => StateValue.Int64(0),
        StateValueKind.Float32 => StateValue.Float32(0), StateValueKind.Float64 => StateValue.Float64(0), StateValueKind.Text or StateValueKind.EntityReference => StateValue.Reference(0),
        _ => throw new NotSupportedException("Unsupported heap storage type.") };
}

public sealed class CilHeapLayout
{
    public CilHeapLayout(string type, IEnumerable<CilHeapField> fields)
    {
        if (string.IsNullOrWhiteSpace(type) || type.Length > 1024) throw new ArgumentException("Invalid CLR type identity.");
        Type = type;
        var values = fields.OrderBy(f => f.Name, StringComparer.Ordinal).ToArray();
        if (values.Length > 256 || values.Select(f => f.Name).Distinct(StringComparer.Ordinal).Count() != values.Length) throw new ArgumentException("Duplicate or excessive fields.");
        Fields = Array.AsReadOnly(values);
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("aura.cil-heap-layout.v1"); writer.Write(type);
        foreach (var field in values) { writer.Write(field.Name); writer.Write((byte)field.Kind); }
        writer.Flush(); using var sha = SHA256.Create(); Fingerprint = BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-", "").ToLowerInvariant();
    }
    public string Type { get; }
    public string Fingerprint { get; }
    public IReadOnlyList<CilHeapField> Fields { get; }
    public string Definition => "cil:heap/" + Fingerprint;
    public string Encode() => new JObject { ["type"] = Type, ["fingerprint"] = Fingerprint,
        ["fields"] = new JArray(Fields.Select(f => new JObject { ["name"] = f.Name, ["kind"] = f.Kind.ToString() })) }.ToString(Formatting.None);
    public static CilHeapLayout Decode(string text)
    {
        var root = RuleProgramJson.StrictObject(Encoding.UTF8.GetBytes(text), 65536);
        RuleProgramJson.Keys(root, "type", "fingerprint", "fields");
        var fields = RuleProgramJson.Array(root, "fields").Select(token => {
            var field = token as JObject ?? throw new InvalidDataException("Invalid heap field descriptor.");
            RuleProgramJson.Keys(field, "name", "kind");
            if (!Enum.TryParse<StateValueKind>(RuleProgramJson.Text(field, "kind"), out var kind)) throw new InvalidDataException("Invalid heap field kind.");
            return new CilHeapField(RuleProgramJson.Text(field, "name"), kind);
        });
        var layout = new CilHeapLayout(RuleProgramJson.Text(root, "type"), fields);
        if (layout.Fingerprint != RuleProgramJson.Text(root, "fingerprint")) throw new InvalidDataException("Heap layout content changed.");
        return layout;
    }
}

public sealed class CilBoundDelegate
{
    internal CilBoundDelegate(RuleProgram program, long target, int arity) { Program = program; Target = target; Arity = arity; }
    public RuleProgram Program { get; }
    public long Target { get; }
    public int Arity { get; }
    public IReadOnlyList<StateValue> Arguments(IReadOnlyList<StateValue> explicitArguments)
    {
        if (explicitArguments.Count != Arity) throw new ArgumentException("Delegate argument count differs.");
        return Array.AsReadOnly((Target == 0 ? Array.Empty<StateValue>() : new[] { StateValue.Reference(Target) }).Concat(explicitArguments).ToArray());
    }
}

/// <summary>
/// Branch-local typed CLR closure cells and content-bound delegates. No CLR
/// objects or native function pointers enter a saved state.
/// </summary>
public static class CilHeap
{
    public static long Allocate(SnapshotBuilder state, CilHeapLayout layout)
    {
        var fields = layout.Fields.ToDictionary(f => "field/" + f.Name, f => f.Default, StringComparer.Ordinal);
        fields["clrType"] = StateValue.Text(layout.Type); fields["layout"] = StateValue.Symbol(layout.Fingerprint);
        var id = Next(state);
        state.Entities.Add(id, new StateEntity(id, EntityKind.StateBlock, layout.Definition, 0, StateLifetime.Instance, fields));
        return id;
    }
    public static StateValue Read(SnapshotBuilder state, long id, CilHeapLayout layout, string field)
    { var entity = Object(state, id, layout); _ = Field(layout, field); return entity.Fields["field/" + field]; }
    public static void Write(SnapshotBuilder state, long id, CilHeapLayout layout, string field, StateValue value)
    {
        var entity = Object(state, id, layout); var definition = Field(layout, field);
        var nullText = definition.Kind == StateValueKind.Text && value.Kind == StateValueKind.EntityReference && value.AsReference() == 0;
        if (value.Kind != definition.Kind && !nullText) throw new InvalidOperationException("Heap assignment type differs.");
        if (value.Kind == StateValueKind.EntityReference && value.AsReference() != 0 && !state.Entities.ContainsKey(value.AsReference())) throw new InvalidOperationException("Heap assignment references an absent object.");
        state.Entities[id] = entity.WithField("field/" + field, value);
    }
    public static long CreateDelegate(SnapshotBuilder state, RuleProgram program, long target, int arity)
    {
        if (arity < 0 || program.Parameters.Count != arity + (target == 0 ? 0 : 1) || target != 0 && !state.Entities.ContainsKey(target))
            throw new ArgumentException("Delegate target/signature differs.");
        var id = Next(state);
        state.Entities.Add(id, new StateEntity(id, EntityKind.StateBlock, "cil:delegate/v1", 0, StateLifetime.Instance, new Dictionary<string, StateValue> {
            ["program"] = StateValue.Symbol(program.Id), ["fingerprint"] = StateValue.Text(program.Fingerprint), ["target"] = StateValue.Reference(target), ["arity"] = StateValue.Int32(arity) }));
        return id;
    }
    public static CilBoundDelegate Resolve(SnapshotBuilder state, long id, IReadOnlyDictionary<string, RuleProgram> programs)
    {
        if (id == 0) throw new NullReferenceException();
        if(state.Entities.TryGetValue(id,out var empty)&&empty.Definition==NativeDiceRuntime.Empty){var expected=NativeDicePrograms.All.Single(p=>p.Id==NativeDicePrograms.Prefix+"empty");if(!programs.TryGetValue(expected.Id,out var frozen)||frozen.Fingerprint!=expected.Fingerprint)throw new NotSupportedException("The empty dice callback adapter changed.");return new CilBoundDelegate(frozen,0,1);}
        if (state.Entities.TryGetValue(id, out var passive) && NativeCapturedCallbacks.IsPassiveActionRouter(state, passive))
        {
            var expected = NativeActionPrograms.All.Single(p => p.Id == NativeActionPrograms.Prefix + "passive-router");
            if (!programs.TryGetValue(expected.Id, out var noOp) || noOp.Fingerprint != expected.Fingerprint) throw new NotSupportedException("Passive native action router needs its frozen adapter.");
            return new CilBoundDelegate(noOp, 0, 0);
        }
        if (state.Entities.TryGetValue(id, out var captured) && captured.Definition == "native:Delegate") NativeCapturedCallbacks.Import(state, id, programs);
        if (!state.Entities.TryGetValue(id, out var value) || value.Definition != "cil:delegate/v1") throw new InvalidOperationException("Expected a stored CLR delegate.");
        if (!programs.TryGetValue(value.Fields["program"].AsText(), out var program) || program.Fingerprint != value.Fields["fingerprint"].AsText())
            throw new NotSupportedException("Delegate program content changed or is absent.");
        var target = value.Fields["target"].AsReference(); var arity = value.Fields["arity"].AsInt32();
        if (arity < 0 || program.Parameters.Count != arity + (target == 0 ? 0 : 1) || target != 0 && !state.Entities.ContainsKey(target)) throw new InvalidOperationException("Stored delegate target/signature differs.");
        return new CilBoundDelegate(program, target, arity);
    }
    private static StateEntity Object(SnapshotBuilder state, long id, CilHeapLayout layout)
    {
        if (id == 0) throw new NullReferenceException();
        if (!state.Entities.TryGetValue(id, out var value) || value.Definition != layout.Definition || value.Fields["layout"].AsText() != layout.Fingerprint || value.Fields["clrType"].AsText() != layout.Type)
            throw new InvalidOperationException("Closure layout does not match the stored object.");
        return value;
    }
    private static CilHeapField Field(CilHeapLayout layout, string name) => layout.Fields.SingleOrDefault(f => f.Name == name) ?? throw new InvalidOperationException("Unknown closure field.");
    internal static long Next(SnapshotBuilder state)
    {
        var control = state.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
        var maximum = state.Entities.Keys.Concat(state.RandomStreams.Select(s => (long)s.Id)).Concat(state.Frames.Select(f => f.Id))
            .Concat(state.Frames.Where(f => f.Prompt != null).Select(f => f.Prompt!.Id)).DefaultIfEmpty(0).Max();
        var stored = control.Fields.TryGetValue("cil/nextObject", out var value) ? value.AsInt64() : 1;
        if (stored <= 0) throw new InvalidOperationException("Invalid heap allocation cursor.");
        if (maximum >= long.MaxValue - 1) throw new RuleBudgetExceededException();
        var next = Math.Max(stored, maximum + 1);
        if (next <= 0 || next == long.MaxValue || state.Entities.Count >= BattleSnapshot.MaximumEntities) throw new RuleBudgetExceededException();
        state.Entities[control.Id] = control.WithField("cil/nextObject", StateValue.Int64(next + 1)); return next;
    }
    internal static void ReserveThrough(SnapshotBuilder state, long maximum)
    {
        if (maximum >= long.MaxValue - 1) throw new RuleBudgetExceededException();
        var control = state.Entities.Values.Single(e => e.Kind == EntityKind.ControlBudget);
        var before = control.Fields.TryGetValue("cil/nextObject", out var value) ? value.AsInt64() : 1;
        if (before <= 0) throw new InvalidOperationException("Invalid heap allocation cursor.");
        state.Entities[control.Id] = control.WithField("cil/nextObject", StateValue.Int64(Math.Max(before, maximum + 1)));
    }
}
