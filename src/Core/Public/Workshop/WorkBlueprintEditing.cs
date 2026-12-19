using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

/// <summary>A private blueprint copy with fresh identities for every inserted node and group.</summary>
public sealed class WorkFragmentPaste
{
    public WorkBlueprint Graph { get; }
    public IReadOnlyList<string> Inserted { get; }
    internal WorkFragmentPaste(WorkBlueprint graph,IReadOnlyList<string> inserted) { Graph = graph; Inserted = inserted; }
}

public sealed class WorkBlueprintConnection
{
    public WorkBlueprint Graph { get; }
    public bool Changed { get; }
    internal WorkBlueprintConnection(WorkBlueprint graph, bool changed) { Graph = graph; Changed = changed; }
}

/// <summary>Immutable snapshot from this provider's library for the current local author.</summary>
public sealed class WorkSavedFragment
{
    public string Id { get; }
    public string Name { get; }
    public int NodeCount { get; }
    public string Fragment { get; }
    internal WorkSavedFragment(string id, string name, int nodeCount, string fragment)
    { Id = id; Name = name; NodeCount = nodeCount; Fragment = fragment; }
}

public interface IWorkshopBlueprintEditingApi
{
    const string Prefix = "{\"Format\":\"AuraTools.CardFragment\",";
    const int MaxWaypoints = 32;
    const int MaxExposedParameters = 32;
    const int MaxFragmentNameLength = 64;
    /// <summary>Checks a proposed wire on a copy. Existing, unrelated draft errors do not prevent a repair.</summary>
    Result<WorkBlueprintConnection> ConnectNodes(WorkDraft draft,WorkEdge proposed);
    /// <summary>Move one end of an existing wire without removing any other readers of a data output.</summary>
    Result<WorkBlueprintConnection> ConnectNodes(WorkDraft draft, WorkEdge proposed, WorkEdge? original);
    Result<WorkBlueprint> DisconnectNodes(WorkDraft draft, WorkEdge edge);
    /// <summary>Adds a new node and a wire to it in one edit. The returned graph owns both copies.</summary>
    Result<WorkBlueprint> AddConnectedNode(WorkDraft draft, WorkBlueprintNode node, WorkEdge edge);
    /// <summary>Replaces one execution wire with the new node's input and completion. Validates the final graph.</summary>
    Result<WorkBlueprint> InsertNode(WorkDraft draft, WorkEdge edge, WorkBlueprintNode node);
    /// <summary>Ordinary deletion disconnects all incident wires. Reconnection requires one unambiguous execution path.</summary>
    Result<WorkBlueprint> DeleteNodes(WorkDraft draft, IReadOnlyCollection<string> selected, bool reconnect = false);
    Result<string> CopyNodes(WorkDraft draft,IReadOnlyCollection<string> selected);
    /// <summary>Validate and encode a provider's node combination without opening an editor or touching the clipboard.</summary>
    Result<string> CreateFragment(WorkBlueprint combination);
    /// <summary>Returns an edited copy. The caller may put it in the same undo history and save with the original draft revision.</summary>
    Result<WorkFragmentPaste> PasteNodes(WorkDraft draft,string fragment,double offsetX,double offsetY);
    Result<IReadOnlyList<WorkSavedFragment>> ListFragments();
    Result<WorkSavedFragment> SaveFragment(WorkDraft draft, IReadOnlyCollection<string> selected, string name);
    Result<Unit> DeleteFragment(string id);
}
