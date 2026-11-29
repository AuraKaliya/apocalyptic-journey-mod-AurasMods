using System;
using System.Collections.Generic;
using System.Linq;

namespace AuraToolsExp.BattleCore.Rules;

/// <summary>One entity per physical native List&lt;IStatusManager&gt;. Closures and executors share its identity.</summary>
public static class NativeStatusLists
{
    public const string Definition = "native:StatusList";
    public static long ObjectList(SnapshotBuilder state, long executor) => state.Entities[executor].Fields["ObjectList"].AsReference();
    public static IReadOnlyList<long> Read(SnapshotBuilder state, long list)
    {
        if (list == 0) throw new NativeRuleFaultException("Native status list is null.");
        var entity = state.Entities[list];
        if (entity.Definition != Definition) throw new NotSupportedException("Unbound native status-list type.");
        return entity.Fields["items"].AsReferences();
    }
    public static void ReplaceContents(SnapshotBuilder state, long list, IEnumerable<long> values)
    {
        _ = Read(state, list);
        // Enumerate before mutation, matching SetStatus(IEnumerable)'s explicit copy.
        var copy = values.ToArray();
        // Reviewed Mono Clear + ICollection AddRange each increment the version,
        // including an empty range. Enumerators must observe those mutations.
        state.Entities[list] = state.Entities[list].WithField("items", StateValue.References(copy))
            .WithField("version",StateValue.Int32(unchecked(state.Entities[list].Fields["version"].AsInt32()+2)));
    }
    public static void Clear(SnapshotBuilder state, long list)
    {
        _=Read(state,list);
        state.Entities[list]=state.Entities[list].WithField("items",StateValue.References(Array.Empty<long>()))
            .WithField("version",StateValue.Int32(unchecked(state.Entities[list].Fields["version"].AsInt32()+1)));
    }
}
