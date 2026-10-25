using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.Dll.Features.RandomRole;

// Session state, deliberately excluded from settings, presets and native saves.
internal sealed class RandomRoleSelection
{
    internal static IReadOnlyList<string> BuildPool(IEnumerable<string> selectable, IEnumerable<string> enabled,
        Func<string, bool> unlocked)
    {
        var active = new HashSet<string>(enabled, StringComparer.OrdinalIgnoreCase);
        return selectable.Where(id => !string.IsNullOrWhiteSpace(id) && active.Contains(id) && unlocked(id))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    internal string Token { get; private set; } = "";
    internal string RoleId { get; private set; } = "";
    internal bool Selected => Token.Length != 0;
    internal bool Pending => Selected && RoleId.Length == 0;
    internal int DrawCount { get; private set; }

    internal void SelectRandom()
    {
        Token = Guid.NewGuid().ToString("N");
        RoleId = "";
    }

    internal void SelectConcrete()
    {
        Token = "";
        RoleId = "";
    }

    internal bool Resolve(IReadOnlyList<string> candidates, Func<int, int> nextIndex)
    {
        if (!Selected) return true;
        // Losing a resolved candidate is an error, never permission to reroll.
        if (RoleId.Length != 0) return candidates.Contains(RoleId, StringComparer.OrdinalIgnoreCase);
        var pool = candidates.Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(id => id, StringComparer.Ordinal).ToArray();
        if (pool.Length == 0) return false;
        var index = nextIndex(pool.Length);
        if (index < 0 || index >= pool.Length) throw new ArgumentOutOfRangeException(nameof(nextIndex));
        RoleId = pool[index];
        DrawCount++;
        return true;
    }
}

internal sealed class RandomRoleStartBarrier
{
    private readonly Dictionary<string, string> expected;
    private readonly HashSet<string> accepted = new(StringComparer.Ordinal);
    internal RandomRoleStartBarrier(IReadOnlyDictionary<string, string> participants)
    {
        expected = participants.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        Token = Guid.NewGuid().ToString("N");
    }
    internal string Token { get; }
    internal bool Failed { get; private set; }
    internal bool Complete => !Failed && accepted.Count == expected.Count;
    internal IReadOnlyDictionary<string, string> Participants => expected;

    internal bool Accept(string attempt, string playerId, string selection, bool succeeded)
    {
        if (attempt != Token || !expected.TryGetValue(playerId, out var token) || token != selection) return false;
        if (!succeeded) Failed = true;
        else accepted.Add(playerId);
        return true;
    }
}
