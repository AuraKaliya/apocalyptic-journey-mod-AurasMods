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

public interface IWorkshopBlueprintEditingApi
{
    const string Prefix = "{\"Format\":\"AuraTools.CardFragment\",";
    /// <summary>Checks a proposed wire on a copy. Existing, unrelated draft errors do not prevent a repair.</summary>
    Result<WorkBlueprintConnection> ConnectNodes(WorkDraft draft,WorkEdge proposed);
    Result<string> CopyNodes(WorkDraft draft,IReadOnlyCollection<string> selected);
    /// <summary>Returns an edited copy. The caller may put it in the same undo history and save with the original draft revision.</summary>
    Result<WorkFragmentPaste> PasteNodes(WorkDraft draft,string fragment,double offsetX,double offsetY);
}
