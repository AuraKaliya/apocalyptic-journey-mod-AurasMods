using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AuraToolsExp.BattleCore;

/// <summary>Versioned, bounded and checksummed state transport. It never executes content.</summary>
public static class SnapshotCodec
{
    public const ushort Version = 4;
    public const int MaximumBytes = 32 * 1024 * 1024;
    private const int HeaderBytes = 42;
    private const int MaximumCollection = 65536;
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly byte[] Magic = { 65, 85, 66, 83 }; // AUBS

    public static byte[] Encode(BattleSnapshot state)
    {
        var payload = Payload(state, includeExecution: true);
        using var result = new MemoryStream(HeaderBytes + payload.Length);
        using var writer = new BinaryWriter(result, Utf8, leaveOpen: true);
        writer.Write(Magic); writer.Write(Version); writer.Write(payload.Length);
        using var sha = SHA256.Create();
        writer.Write(sha.ComputeHash(payload)); writer.Write(payload); writer.Flush();
        return result.ToArray();
    }

    public static string SemanticFingerprint(BattleSnapshot state, ushort protocolVersion = Version)
    {
        if (protocolVersion < 1 || protocolVersion > Version) throw new InvalidDataException("Unsupported semantic fingerprint version.");
        RequireVersion(state,protocolVersion);
        using var sha = SHA256.Create();
        using var data = new MemoryStream();
        using (var writer = new BinaryWriter(data, Utf8, leaveOpen: true))
        {
            WriteText(writer, "aura.battle.semantic"); writer.Write(protocolVersion);
            writer.Write(Payload(state, includeExecution: false)); writer.Flush();
        }
        return BitConverter.ToString(sha.ComputeHash(data.ToArray())).Replace("-", "").ToLowerInvariant();
    }

    public static BattleSnapshot Decode(byte[] bytes) => Decode(bytes, out _);

    // Retain read-only support for already exported v1 diagnostics. New writes
    // use v4; adventure decisions cannot be misread as battle decisions by older readers.
    public static BattleSnapshot Decode(byte[] bytes, out ushort protocolVersion)
    {
        if (bytes == null) throw new ArgumentNullException(nameof(bytes));
        if (bytes.Length < HeaderBytes || bytes.Length > MaximumBytes) throw new InvalidDataException("Snapshot size is invalid.");
        using var input = new MemoryStream(bytes, writable: false);
        using var reader = new BudgetedReader(input);
        if (!reader.ReadBytes(4).SequenceEqual(Magic)) throw new InvalidDataException("Unsupported snapshot protocol.");
        protocolVersion = reader.ReadUInt16();
        if (protocolVersion < 1 || protocolVersion > Version) throw new InvalidDataException("Unsupported snapshot protocol.");
        var length = reader.ReadInt32();
        if (length != bytes.Length - HeaderBytes) throw new InvalidDataException("Snapshot length does not match its frame.");
        var checksum = reader.ReadBytes(32);
        using var sha = SHA256.Create();
        if (!checksum.SequenceEqual(sha.ComputeHash(bytes, HeaderBytes, length))) throw new InvalidDataException("Snapshot checksum mismatch.");
        try
        {
            var rules = new RuleIdentity(ReadText(reader), ReadText(reader), ReadText(reader));
            var execution = new ExecutionStamp(ReadText(reader), ReadText(reader), ReadText(reader), reader.ReadInt64());
            var boundary = (DecisionBoundary)reader.ReadByte();
            var entities = ReadList(reader, r => new StateEntity(r.ReadInt64(), (EntityKind)r.ReadByte(), ReadText(r), r.ReadInt64(), (StateLifetime)r.ReadByte(), ReadFields(r)));
            var zones = ReadList(reader, r => new CardZone(r.ReadInt64(), (CardZoneKind)r.ReadByte(), ReadReferences(r)));
            if (protocolVersion == 1 && zones.Any(x => x.Cards.Distinct().Count() != x.Cards.Count)) throw new InvalidDataException("Repeated pile occurrences require snapshot v2.");
            var random = ReadList(reader, r => new RandomStreamState(r.ReadInt32(), ReadText(r), ReadBytes(r)));
            var aliases = ReadList(reader, r => new KeyValuePair<string, int>(ReadText(r), r.ReadInt32()));
            var frames = ReadList(reader, ReadFrame);
            if (input.Position != input.Length) throw new InvalidDataException("Trailing snapshot data.");
            var result=new BattleSnapshot(rules, execution, boundary, entities, zones, random, aliases, frames);RequireVersion(result,protocolVersion);return result;
        }
        catch (Exception ex) when (ex is ArgumentException || ex is EndOfStreamException || ex is OverflowException)
        { throw new InvalidDataException("Malformed snapshot state.", ex); }
    }

    private static void RequireVersion(BattleSnapshot state,ushort version)
    {
        if(version<4&&state.Boundary>DecisionBoundary.AdventureTerminal)throw new InvalidDataException("Adventure input boundaries require snapshot v4.");
        if(version<3&&state.Entities.SelectMany(e=>e.Fields.Values).Concat(state.Frames.SelectMany(f=>f.Locals.Values.Concat(f.CommittedEffects.Values))).Any(v=>v.Kind==StateValueKind.Float64))throw new InvalidDataException("Float64 continuation cells require snapshot v3.");
    }
    private static byte[] Payload(BattleSnapshot state, bool includeExecution)
    {
        if (state == null) throw new ArgumentNullException(nameof(state));
        using var stream = new BoundedBuffer(MaximumBytes - HeaderBytes);
        using var writer = new BudgetedWriter(stream);
        WriteText(writer, state.Rules.UniverseHash); WriteText(writer, state.Rules.EncodingHash); WriteText(writer, state.Rules.ScenarioHash);
        if (includeExecution)
        {
            WriteText(writer, state.Execution.RunId); WriteText(writer, state.Execution.BattleId);
            WriteText(writer, state.Execution.ControlSessionId); writer.Write(state.Execution.Revision);
        }
        writer.Write((byte)state.Boundary);
        WriteList(writer, state.Entities, (w, e) =>
        {
            if (e.Fields.Count > 1024) throw new InvalidDataException("Entity field limit exceeded: " + e.Id + "/" + e.Definition + "/" + e.Fields.Count);
            w.Write(e.Id); w.Write((byte)e.Kind); WriteText(w, e.Definition); w.Write(e.OwnerId); w.Write((byte)e.Lifetime); WriteFields(w, e.Fields);
        });
        WriteList(writer, state.Zones, (w, z) => { w.Write(z.OwnerId); w.Write((byte)z.Kind); WriteReferences(w, z.Cards); });
        WriteList(writer, state.RandomStreams, (w, s) => { w.Write(s.Id); WriteText(w, s.Algorithm); WriteBytes(w, s.State.ToArray()); });
        WriteList(writer, state.RandomAliases.OrderBy(x => x.Key, StringComparer.Ordinal).ToArray(), (w, a) => { WriteText(w, a.Key); w.Write(a.Value); });
        WriteList(writer, state.Frames, WriteFrame);
        writer.Flush();
        return stream.ToArray();
    }

    private static void WriteFrame(BinaryWriter w, ContinuationFrame f)
    {
        w.Write(f.Id); WriteText(w, f.Program); w.Write(f.Instruction); w.Write(f.OwnerId); WriteText(w, f.ParentActionId);
        WriteFields(w, f.Locals); WriteFields(w, f.CommittedEffects); w.Write(f.Prompt != null);
        if (f.Prompt == null) return;
        w.Write(f.Prompt.Id); WriteReferences(w, f.Prompt.Candidates); WriteReferences(w, f.Prompt.Selected); w.Write(f.Prompt.Minimum); w.Write(f.Prompt.Maximum);
        w.Write(f.Prompt.Ordered); w.Write(f.Prompt.CanCancel);
    }
    private static ContinuationFrame ReadFrame(BinaryReader r)
    {
        var id = r.ReadInt64(); var program = ReadText(r); var pc = r.ReadInt32(); var owner = r.ReadInt64(); var action = ReadText(r);
        var locals = ReadFields(r); var effects = ReadFields(r); SelectionPrompt? prompt = null;
        if (ReadBoolean(r))
        {
            var promptId = r.ReadInt64(); var candidates = ReadReferences(r); var selected = ReadReferences(r);
            prompt = new SelectionPrompt(promptId, candidates, r.ReadInt32(), r.ReadInt32(), ReadBoolean(r), ReadBoolean(r), selected);
        }
        return new ContinuationFrame(id, program, pc, owner, action, locals, effects, prompt);
    }

    private static void WriteFields(BinaryWriter w, IReadOnlyDictionary<string, StateValue> fields) =>
        WriteList(w, fields.OrderBy(x => x.Key, StringComparer.Ordinal).ToArray(), (writer, f) => { WriteText(writer, f.Key); WriteValue(writer, f.Value); }, 4096);
    private static KeyValuePair<string, StateValue>[] ReadFields(BinaryReader r) =>
        ReadList(r, reader => new KeyValuePair<string, StateValue>(ReadText(reader), ReadValue(reader)), 4096);
    private static void WriteValue(BinaryWriter w, StateValue v)
    {
        w.Write((byte)v.Kind);
        switch (v.Kind)
        {
            case StateValueKind.Boolean: w.Write(v.AsBoolean()); break;
            case StateValueKind.Int32: w.Write(v.AsInt32()); break;
            case StateValueKind.Int64: w.Write(v.AsInt64()); break;
            case StateValueKind.Float32: w.Write(v.AsFloat32Bits()); break;
            case StateValueKind.Float64:w.Write(v.AsFloat64Bits());break;
            case StateValueKind.Text: case StateValueKind.Symbol: WriteText(w, v.AsText()); break;
            case StateValueKind.EntityReference: w.Write(v.AsReference()); break;
            case StateValueKind.ReferenceList: WriteReferences(w, v.AsReferences()); break;
            default: throw new InvalidDataException("Unknown state value kind.");
        }
    }
    private static StateValue ReadValue(BinaryReader r)
    {
        switch ((StateValueKind)r.ReadByte())
        {
            case StateValueKind.Boolean: return StateValue.Boolean(ReadBoolean(r));
            case StateValueKind.Int32: return StateValue.Int32(r.ReadInt32());
            case StateValueKind.Int64: return StateValue.Int64(r.ReadInt64());
            case StateValueKind.Float32: return StateValue.Float32Bits(r.ReadInt32());
            case StateValueKind.Float64:return StateValue.Float64Bits(r.ReadInt64());
            case StateValueKind.Text: return StateValue.Text(ReadText(r));
            case StateValueKind.Symbol: return StateValue.Symbol(ReadText(r));
            case StateValueKind.EntityReference: return StateValue.Reference(r.ReadInt64());
            case StateValueKind.ReferenceList: return StateValue.References(ReadReferences(r));
            default: throw new InvalidDataException("Unknown state value kind.");
        }
    }
    private static bool ReadBoolean(BinaryReader r)
    {
        var value = r.ReadByte();
        if (value > 1) throw new InvalidDataException("Noncanonical Boolean.");
        return value == 1;
    }
    private static void WriteReferences(BinaryWriter w, IReadOnlyList<long> ids) => WriteList(w, ids, (writer, id) => writer.Write(id));
    private static long[] ReadReferences(BinaryReader r) => ReadList(r, reader => reader.ReadInt64(), minimumBytes: 8);
    private static void WriteText(BinaryWriter w, string value) => WriteBytes(w, Utf8.GetBytes(value));
    private static string ReadText(BinaryReader r) => Utf8.GetString(ReadBytes(r));
    private static void WriteBytes(BinaryWriter w, byte[] bytes)
    {
        if (bytes.Length > MaximumCollection) throw new InvalidDataException("Field exceeds protocol limit.");
        w.Write(bytes.Length); w.Write(bytes);
    }
    private static byte[] ReadBytes(BinaryReader r)
    {
        var count = ReadCount(r, MaximumCollection, 1);
        var result = r.ReadBytes(count);
        if (result.Length != count) throw new EndOfStreamException();
        return result;
    }
    private static void WriteList<T>(BinaryWriter w, IReadOnlyCollection<T> list, Action<BinaryWriter, T> write, int maximum = MaximumCollection)
    {
        if (list.Count > maximum) throw new InvalidDataException("Collection exceeds protocol limit.");
        if (w is BudgetedWriter budget) budget.Reserve(list.Count);
        w.Write(list.Count); foreach (var item in list) write(w, item);
    }
    private static T[] ReadList<T>(BinaryReader r, Func<BinaryReader, T> read, int maximum = MaximumCollection, int minimumBytes = 1)
    {
        var count = ReadCount(r, maximum, minimumBytes);
        if (r is BudgetedReader budget) budget.Reserve(count);
        var result = new T[count];
        for (var i = 0; i < result.Length; i++) result[i] = read(r);
        return result;
    }
    private static int ReadCount(BinaryReader r, int maximum, int minimumBytes)
    {
        var count = r.ReadInt32();
        if (count < 0 || count > maximum || (long)count * minimumBytes > r.BaseStream.Length - r.BaseStream.Position)
            throw new InvalidDataException("Invalid or truncated collection length.");
        return count;
    }

    private sealed class BoundedBuffer : MemoryStream
    {
        private readonly int maximum;
        public BoundedBuffer(int maximum) { this.maximum = maximum; }
        private void Check(int count)
        { if (count < 0 || Position > maximum - (long)count) throw new InvalidDataException("Snapshot exceeds transport budget."); }
        public override void Write(byte[] buffer, int offset, int count) { Check(count); base.Write(buffer, offset, count); }
        public override void WriteByte(byte value) { Check(1); base.WriteByte(value); }
#if NET8_0_OR_GREATER
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); base.Write(buffer); }
#endif
    }

    private sealed class BudgetedReader : BinaryReader
    {
        private int remainingItems = 262144;
        public BudgetedReader(Stream stream) : base(stream, Utf8, leaveOpen: true) { }
        public void Reserve(int count)
        {
            if (count > remainingItems) throw new InvalidDataException("Decoded state exceeds the collection-item budget.");
            remainingItems -= count;
        }
    }

    private sealed class BudgetedWriter : BinaryWriter
    {
        private int remainingItems = 262144;
        public BudgetedWriter(Stream stream) : base(stream, Utf8, leaveOpen: true) { }
        public void Reserve(int count)
        {
            if (count > remainingItems) throw new InvalidDataException("Encoded state exceeds the collection-item budget.");
            remainingItems -= count;
        }
    }
}
