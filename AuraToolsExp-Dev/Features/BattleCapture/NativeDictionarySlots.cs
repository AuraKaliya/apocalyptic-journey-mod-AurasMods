using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.Dll.Features.BattleCapture;

/// <summary>Read-only Mono Dictionary slot/free-list capture. Enumeration order alone cannot reproduce remove/re-add.</summary>
public sealed class NativeDictionarySlots
{
    private NativeDictionarySlots(object?[] keys, int[] free) { Keys = Array.AsReadOnly(keys); FreeSlotsTopFirst = Array.AsReadOnly(free); }
    public IReadOnlyList<object?> Keys { get; }
    public IReadOnlyList<int> FreeSlotsTopFirst { get; }
    public static NativeDictionarySlots Read(IDictionary dictionary)
    {
        var type = dictionary.GetType();
        if (!type.IsGenericType || type.GetGenericTypeDefinition() != typeof(Dictionary<,>)) throw new NotSupportedException("Unmapped event dictionary implementation.");
        object? Field(object target, string name) => NativeFieldReader.TryRead(target, name, out var value) ? value : null;
        var count = Field(dictionary, "_count") is int size ? size : throw new NotSupportedException("Unmapped native dictionary count.");
        var freeCount = Field(dictionary, "_freeCount") is int freeSize ? freeSize : throw new NotSupportedException("Unmapped native dictionary free count.");
        var freeHead = Field(dictionary, "_freeList") is int head ? head : throw new NotSupportedException("Unmapped native dictionary free list.");
        if (count < 0 || count > 65536 || freeCount < 0 || freeCount > count) throw new InvalidOperationException("Invalid native dictionary size.");
        var entries = Field(dictionary, "_entries") as Array;
        if (count > 0 && (entries == null || entries.Length < count)) throw new NotSupportedException("Missing native dictionary entries.");
        var keys = new object?[count]; var freeSlots = new List<int>(); var seen = new HashSet<int>();
        var position = freeHead;
        for (var i = 0; i < freeCount; i++)
        {
            if (position < 0 || position >= count || !seen.Add(position)) throw new InvalidOperationException("Invalid native dictionary free chain.");
            freeSlots.Add(position);
            var entry = entries!.GetValue(position)!;
            if (Field(entry, "hashCode") is not int hash || hash >= 0 || Field(entry, "next") is not int next)
                throw new NotSupportedException("Unmapped Mono dictionary vacant entry layout.");
            position = next;
        }
        if (freeCount > 0 && position != -1) throw new InvalidOperationException("Native free chain did not terminate.");
        for (var i = 0; i < count; i++)
        {
            if (seen.Contains(i)) continue;
            var entry = entries!.GetValue(i)!;
            if (Field(entry, "hashCode") is not int hash || hash < 0) throw new NotSupportedException("Unmapped Mono dictionary active entry layout.");
            keys[i] = Field(entry, "key") ?? throw new InvalidOperationException("Native dictionary has a null active key.");
        }
        var actual = new List<object>(); foreach (DictionaryEntry entry in dictionary) actual.Add(entry.Key);
        if (keys.Where(x => x != null).Count() != dictionary.Count || !keys.Where(x => x != null).Zip(actual, ReferenceEquals).All(x => x))
            throw new InvalidOperationException("Native dictionary slots disagree with enumeration.");
        return new NativeDictionarySlots(keys, freeSlots.ToArray());
    }
}
