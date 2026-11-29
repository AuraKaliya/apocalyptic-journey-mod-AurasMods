using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AuraToolsExp.BattleCore.Rules;

public enum RuleCode : byte
{
    Constant, ReadField, ReadFieldOr, WriteField, AddInt32, SubtractInt32, Equal,
    ReadZone, WriteZone, CountReferences, Jump, Branch, Call, Choice,
    SelectionValues, SelectionCancelled, RecordCommitted, Invoke, Return, Unsupported,
    Copy, Scalar, HeapNew, HeapRead, HeapWrite, BindDelegate, CallDelegate, Event, DeferFieldWrite, DeferInvoke, TryCall, StaticRead, StaticWrite
}

public sealed class RuleInstruction
{
    public RuleInstruction(RuleCode code, string output = "", string input = "", string other = "", string key = "", int target = -1,
        StateValue? value = null, CardZoneKind zone = CardZoneKind.Draw, int minimum = 1, int maximum = 1,
        bool ordered = false, bool canCancel = true, IEnumerable<string>? arguments = null)
    {
        Code = Require.Defined(code); Output = output; Input = input; Other = other; Key = key; Target = target;
        Value = value; Zone = Require.Defined(zone); Minimum = minimum; Maximum = maximum; Ordered = ordered; CanCancel = canCancel;
        Arguments = Require.Freeze(arguments ?? Array.Empty<string>());
        if (minimum < 0 || maximum < minimum) throw new ArgumentOutOfRangeException(nameof(minimum));
        if (output.StartsWith("@", StringComparison.Ordinal)) throw new ArgumentException("Reserved interpreter local.");
    }
    public RuleCode Code { get; }
    public string Output { get; }
    public string Input { get; }
    public string Other { get; }
    public string Key { get; }
    public int Target { get; }
    public StateValue? Value { get; }
    public CardZoneKind Zone { get; }
    public int Minimum { get; }
    public int Maximum { get; }
    public bool Ordered { get; }
    public bool CanCancel { get; }
    public IReadOnlyList<string> Arguments { get; }
}

public sealed class RuleProgram
{
    public RuleProgram(string id, IEnumerable<string> parameters, IEnumerable<RuleInstruction> instructions)
    {
        Id = Require.Text(id, nameof(id)); Parameters = Require.Freeze(parameters); Instructions = Require.Freeze(instructions);
        if (Parameters.Count > 256 || Parameters.Distinct(StringComparer.Ordinal).Count() != Parameters.Count ||
            Parameters.Any(x => string.IsNullOrWhiteSpace(x) || x.StartsWith("@", StringComparison.Ordinal))) throw new ArgumentException("Invalid program parameters.");
        if (Instructions.Count == 0 || Instructions.Count > 65536 || Instructions.Any(x => x == null) || Instructions[Instructions.Count - 1].Code != RuleCode.Return)
            throw new ArgumentException("A bounded instruction inventory with a final Return is required.");
        foreach (var instruction in Instructions)
        {
            if ((instruction.Code == RuleCode.Jump || instruction.Code == RuleCode.Branch || instruction.Code == RuleCode.TryCall) && (instruction.Target < 0 || instruction.Target >= Instructions.Count))
                throw new ArgumentException("Jump leaves its program.");
            if (instruction.Code == RuleCode.Constant && instruction.Value == null) throw new ArgumentException("Constant is missing.");
            if (instruction.Code == RuleCode.TryCall && (string.IsNullOrWhiteSpace(instruction.Other) || instruction.Other.StartsWith("@", StringComparison.Ordinal) ||
                instruction.Value?.Kind != StateValueKind.Text || string.IsNullOrWhiteSpace(instruction.Value.AsText()) || instruction.Value.AsText().StartsWith("@", StringComparison.Ordinal)))
                throw new ArgumentException("Guarded call needs explicit fault type and message outputs.");
        }
        Fingerprint = Hash();
    }
    public string Id { get; }
    public IReadOnlyList<string> Parameters { get; }
    public IReadOnlyList<RuleInstruction> Instructions { get; }
    public string Fingerprint { get; }
    public int SchemaVersion => Instructions.Any(x=>x.Value?.Kind==StateValueKind.Float64||x.Code==RuleCode.Scalar&&new[]{"f4.store","f4.from-i4","f4.to-i4","f4.add","f4.sub","f4.mul","f4.div","f4.rem","f4.neg"}.Contains(x.Key))?10:Instructions.Any(x => x.Code == RuleCode.StaticRead || x.Code == RuleCode.StaticWrite) ? 9 : Instructions.Any(x => x.Code == RuleCode.Choice && x.Key.Length != 0) ? 8 : Instructions.Any(x => x.Code == RuleCode.Event && x.Key.StartsWith("task-", StringComparison.Ordinal)) ? 7 : Instructions.Any(x => x.Code == RuleCode.TryCall) ? 6 : Instructions.Any(x => x.Code == RuleCode.DeferFieldWrite || x.Code == RuleCode.DeferInvoke) ? 5 : Instructions.Any(x => x.Code == RuleCode.Event) ? 4 : Instructions.Any(x => x.Code >= RuleCode.HeapNew) ? 3 : Instructions.Any(x => x.Code == RuleCode.Copy || x.Code == RuleCode.Scalar) ? 2 : 1;
    public string ContinuationKey => Id + "#" + Fingerprint;
    private string Hash()
    {
        using var stream = new MemoryStream(); using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
        writer.Write("aura.rule-program.v" + SchemaVersion); writer.Write(Id); writer.Write(Parameters.Count);
        foreach (var parameter in Parameters) writer.Write(parameter);
        writer.Write(Instructions.Count);
        foreach (var instruction in Instructions)
        {
            writer.Write((byte)instruction.Code); writer.Write(instruction.Output); writer.Write(instruction.Input); writer.Write(instruction.Other); writer.Write(instruction.Key);
            writer.Write(instruction.Target); writer.Write((byte)instruction.Zone); writer.Write(instruction.Minimum); writer.Write(instruction.Maximum);
            writer.Write(instruction.Ordered); writer.Write(instruction.CanCancel); writer.Write(instruction.Arguments.Count);
            foreach (var argument in instruction.Arguments) writer.Write(argument);
            writer.Write(instruction.Value != null);
            if (instruction.Value == null) continue;
            var value = instruction.Value; writer.Write((byte)value.Kind);
            switch (value.Kind)
            {
                case StateValueKind.Boolean: writer.Write(value.AsBoolean()); break;
                case StateValueKind.Int32: writer.Write(value.AsInt32()); break;
                case StateValueKind.Int64: writer.Write(value.AsInt64()); break;
                case StateValueKind.Float32: writer.Write(value.AsFloat32Bits()); break;
                case StateValueKind.Float64:writer.Write(value.AsFloat64Bits());break;
                case StateValueKind.Text: case StateValueKind.Symbol: writer.Write(value.AsText()); break;
                case StateValueKind.EntityReference: writer.Write(value.AsReference()); break;
                case StateValueKind.ReferenceList: writer.Write(value.AsReferences().Count); foreach (var id in value.AsReferences()) writer.Write(id); break;
                default: throw new InvalidOperationException("Unsupported literal type.");
            }
        }
        writer.Flush(); using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream.ToArray())).Replace("-", "").ToLowerInvariant();
    }
}
