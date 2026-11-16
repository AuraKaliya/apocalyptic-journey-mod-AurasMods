using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>Frozen executable metadata shared by machines, never by mutable worlds.</summary>
public sealed class RuleProgramSet : IReadOnlyCollection<RuleProgram>
{
    internal IReadOnlyDictionary<string, RuleProgram> ById { get; }
    internal IReadOnlyDictionary<string, RuleProgram> ByContinuation { get; }
    internal IReadOnlyDictionary<string, CilHeapLayout> Layouts { get; }
    internal bool LegacyEvents { get; }
    internal string Bundle { get; }
    public RuleProgramSet(IEnumerable<RuleProgram> programs)
    {
        var values = programs.ToDictionary(p => p.Id, StringComparer.Ordinal);
        ById = new ReadOnlyDictionary<string, RuleProgram>(values);
        ByContinuation = new ReadOnlyDictionary<string, RuleProgram>(values.Values.ToDictionary(p => p.ContinuationKey, StringComparer.Ordinal));
        var layouts = new Dictionary<string, CilHeapLayout>(StringComparer.Ordinal);
        foreach (var instruction in values.Values.SelectMany(p => p.Instructions))
        {
            if (instruction.Code == RuleCode.Invoke && (instruction.Key == "native.events.add" || instruction.Key == "native.events.add-temporary")) LegacyEvents = true;
            if (instruction.Code != RuleCode.HeapNew && instruction.Code != RuleCode.HeapRead && instruction.Code != RuleCode.HeapWrite) continue;
            var descriptor = instruction.Value?.AsText() ?? throw new InvalidOperationException("Missing heap layout.");
            if (!layouts.ContainsKey(descriptor)) layouts.Add(descriptor, CilHeapLayout.Decode(descriptor));
        }
        Layouts = new ReadOnlyDictionary<string, CilHeapLayout>(layouts);
        using var sha = SHA256.Create(); Bundle = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(string.Join("\n", values.Values.Select(p => p.ContinuationKey).OrderBy(s => s, StringComparer.Ordinal))))).Replace("-", "").ToLowerInvariant();
    }
    internal static RuleProgramSet Freeze(IEnumerable<RuleProgram> programs) => programs as RuleProgramSet ?? new RuleProgramSet(programs);
    public int Count => ById.Count;
    public IEnumerator<RuleProgram> GetEnumerator() => ById.Values.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
