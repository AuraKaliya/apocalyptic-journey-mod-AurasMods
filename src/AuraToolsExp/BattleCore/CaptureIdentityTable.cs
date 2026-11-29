using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace AuraToolsExp.BattleCore;

/// <summary>Reference identity, never a definition name, mutable GUID or Equals implementation.</summary>
public sealed class CaptureIdentityTable
{
    private readonly ConditionalWeakTable<object, Identity> identities = new();
    private readonly ConditionalWeakTable<object, Dictionary<string, Identity>> parts = new();
    private long next = 4; // Four global entities are reserved by the capture contract.
    public long Get(object instance)
    {
        if (instance == null) throw new ArgumentNullException(nameof(instance));
        return identities.GetValue(instance, _ => new Identity(checked(++next))).Value;
    }
    public long GetPart(object instance, string slot)
    {
        if (instance == null) throw new ArgumentNullException(nameof(instance));
        Require.Text(slot, nameof(slot));
        var entries = parts.GetValue(instance, _ => new Dictionary<string, Identity>(StringComparer.Ordinal));
        if (!entries.TryGetValue(slot, out var identity)) entries.Add(slot, identity = new Identity(checked(++next)));
        return identity.Value;
    }
    private sealed class Identity
    {
        public Identity(long value) { Value = value; }
        public long Value { get; }
    }
}
