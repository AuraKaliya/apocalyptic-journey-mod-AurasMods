using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

namespace AuraToolsExp.BattleCore;

public enum StateValueKind : byte { Boolean, Int32, Int64, Float32, Text, Symbol, EntityReference, ReferenceList, Float64 }

/// <summary>Lossless mechanical values. Missing fields are not represented as zero.</summary>
public sealed class StateValue
{
    private readonly long bits;
    private readonly string text;
    private readonly ReadOnlyCollection<long> references;

    private StateValue(StateValueKind kind, long bits = 0, string text = "", IEnumerable<long>? references = null)
    {
        Kind = kind;
        this.bits = bits;
        this.text = text;
        this.references = Array.AsReadOnly(references?.ToArray() ?? Array.Empty<long>());
    }

    public StateValueKind Kind { get; }
    public static StateValue Boolean(bool value) => new(StateValueKind.Boolean, value ? 1 : 0);
    public static StateValue Int32(int value) => new(StateValueKind.Int32, value);
    public static StateValue Int64(long value) => new(StateValueKind.Int64, value);
    public static StateValue Float32(float value) => Float32Bits(BitConverter.ToInt32(BitConverter.GetBytes(value), 0));
    public static StateValue Float32Bits(int bits) => new(StateValueKind.Float32, bits);
    public static StateValue Float64(double value)=>Float64Bits(BitConverter.DoubleToInt64Bits(value));
    public static StateValue Float64Bits(long bits)=>new(StateValueKind.Float64,bits);
    public static StateValue Text(string value) => new(StateValueKind.Text, text: value ?? throw new ArgumentNullException(nameof(value)));
    public static StateValue Symbol(string value) => new(StateValueKind.Symbol, text: Require.Text(value, nameof(value)));
    public static StateValue Reference(long id)
    {
        if (id < 0) throw new ArgumentOutOfRangeException(nameof(id));
        return new StateValue(StateValueKind.EntityReference, id);
    }
    public static StateValue References(IEnumerable<long> ids)
    {
        if (ids == null) throw new ArgumentNullException(nameof(ids));
        var values = ids.ToArray();
        if (values.Any(id => id < 0)) throw new ArgumentOutOfRangeException(nameof(ids));
        return new StateValue(StateValueKind.ReferenceList, references: values);
    }

    public bool AsBoolean() { Expect(StateValueKind.Boolean); return bits != 0; }
    public int AsInt32() { Expect(StateValueKind.Int32); return (int)bits; }
    public long AsInt64() { Expect(StateValueKind.Int64); return bits; }
    public int AsFloat32Bits() { Expect(StateValueKind.Float32); return (int)bits; }
    public float AsFloat32() => BitConverter.ToSingle(BitConverter.GetBytes(AsFloat32Bits()), 0);
    public long AsFloat64Bits(){Expect(StateValueKind.Float64);return bits;}
    public double AsFloat64()=>BitConverter.Int64BitsToDouble(AsFloat64Bits());
    public string AsText()
    {
        if (Kind != StateValueKind.Text && Kind != StateValueKind.Symbol) throw new InvalidOperationException("Value is not text.");
        return text;
    }
    public long AsReference() { Expect(StateValueKind.EntityReference); return bits; }
    public IReadOnlyList<long> AsReferences() { Expect(StateValueKind.ReferenceList); return references; }
    private void Expect(StateValueKind kind)
    {
        if (Kind != kind) throw new InvalidOperationException("State value type mismatch: " + Kind + " / " + kind);
    }
}

internal static class Require
{
    public static string Text(string value, string parameter)
    {
        if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("A stable identity is required.", parameter);
        return value;
    }

    public static string Hash(string value, string parameter)
    {
        if (value == null || value.Length != 64 || value.Any(c => !Uri.IsHexDigit(c)))
            throw new ArgumentException("Expected a SHA-256 identity.", parameter);
        return value.ToLowerInvariant();
    }

    public static T Defined<T>(T value) where T : struct, Enum
    {
        if (!Enum.IsDefined(typeof(T), value)) throw new ArgumentOutOfRangeException(nameof(value));
        return value;
    }

    public static IReadOnlyDictionary<string, StateValue> Fields(IEnumerable<KeyValuePair<string, StateValue>> fields)
    {
        if (fields == null) throw new ArgumentNullException(nameof(fields));
        var copy = new SortedDictionary<string, StateValue>(StringComparer.Ordinal);
        foreach (var pair in fields)
            copy.Add(Text(pair.Key, "field"), pair.Value ?? throw new ArgumentException("Null field value."));
        return new ReadOnlyDictionary<string, StateValue>(copy);
    }

    public static ReadOnlyCollection<T> Freeze<T>(IEnumerable<T> items) => Array.AsReadOnly(
        (items ?? throw new ArgumentNullException(nameof(items))).ToArray());
}
