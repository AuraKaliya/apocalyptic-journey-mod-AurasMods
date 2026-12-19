using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

public enum WorkPortKind { Execution, Number, Boolean, Actor, Actors }

public sealed class WorkPort
{
    public string Id { get; internal set; } = "";
    public string Label { get; internal set; } = "";
    public WorkPortKind Kind { get; internal set; }
    public bool Output { get; internal set; }
    public bool Required { get; internal set; }
}

/// <summary>Literal unit accepted before wiring. Mixed operations also check the other inputs on compilation.</summary>
public enum WorkNumberUnit { Either, Amount, Ratio }

public sealed class WorkNodeDefinition
{
    public string TypeId { get; internal set; } = "";
    public string Title { get; internal set; } = "";
    public string Category { get; internal set; } = "";
    public string Description { get; internal set; } = "";
    public int Version { get; internal set; }
    public bool RequiresStatus { get; internal set; }
    public WorkNumberUnit NumberUnit { get; internal set; }
    public IReadOnlyList<WorkPort> Ports { get; internal set; } = Array.Empty<WorkPort>();
    public IReadOnlyList<string> DefaultActors { get; internal set; } = Array.Empty<string>();
}

/// <summary>A percentage is stored as its numeric ratio. A displayed 25% has Value 0.25.</summary>
public sealed class WorkOperand
{
    public double Value { get; set; }
    public bool Filled { get; set; }
    public bool Ratio { get; set; }
    public bool Percent { get; set; }
}

public sealed class WorkBlueprintNode
{
    public string Id { get; set; } = "";
    public string TypeId { get; set; } = "";
    public int Version { get; set; } = 2;
    public string Actor { get; set; } = "Self";
    public string StatusId { get; set; } = "";
    public string Label { get; set; } = "";
    public string VariableName { get; set; } = "";
    public Dictionary<string, WorkOperand> Numbers { get; set; } = new(StringComparer.Ordinal);
    public double X { get; set; }
    public double Y { get; set; }
    public double NoteWidth { get; set; } = 320;
    public double NoteHeight { get; set; } = 160;
    public string Group { get; set; } = "";
}

public sealed class WorkBlueprintGroup
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public bool Collapsed { get; set; }
    public List<WorkGroupParameter> Exposed { get; set; } = new();
}

/// <summary>References a member's real input or editable field. Its value is always stored on that node.</summary>
public sealed class WorkGroupParameter
{
    public string NodeId { get; set; } = "";
    /// <summary>Non-execution input ID, "a" on a literal, "status" on a state node or "variable" on a capture or picker.</summary>
    public string PortId { get; set; } = "";
}

/// <summary>Ordered manual bend in canvas coordinates. A bend is never a node or a junction.</summary>
public sealed class WorkWaypoint
{
    public double X { get; set; }
    public double Y { get; set; }
}

public sealed class WorkBlueprint
{
    public bool Targeted { get; set; } = true;
    public List<WorkBlueprintNode> Nodes { get; set; } = new();
    public List<WorkEdge> Edges { get; set; } = new();
    public List<WorkBlueprintGroup> Groups { get; set; } = new();
}

public interface IWorkshopBlueprintApi
{
    Result<IReadOnlyList<WorkNodeDefinition>> GetNodeCatalog();
    Result<WorkBlueprintNode> CreateNode(string typeId, string nodeId);
    /// <summary>Returns a typed copy of the draft's three flow chains. The caller can accept it and save the original draft revision.</summary>
    Result<WorkBlueprint> ConvertGraph(WorkDraft draft);
}
