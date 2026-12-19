using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

/// <summary>Provider-owned editor state. Selection is ordered. Fields describe personal navigation and pending inputs.</summary>
public sealed class WorkEditorView
{
    public string Page { get; set; } = "Card";
    public List<string> Selected { get; set; } = new();
    public Dictionary<string,string> Fields { get; set; } = new(StringComparer.Ordinal);
}

public sealed class WorkEditSession
{
    public WorkDraft Draft { get; }
    public WorkEditorView View { get; }
    public Revision Revision { get; }
    internal string Stamp { get; }
    public bool Dirty { get; }
    public bool SavedChanged { get; }
    public bool CanUndo { get; }
    public bool CanRedo { get; }
    internal WorkEditSession(WorkDraft draft,WorkEditorView view,Revision revision,string stamp,bool dirty,bool undo,bool redo,bool savedChanged)
    { Draft = draft; View = view; Revision = revision; Stamp = stamp; Dirty = dirty; CanUndo = undo; CanRedo = redo; SavedChanged = savedChanged; }
}

/// <summary>Personal workspace of a provider and a local author. Edits survive restart independently of published originals.</summary>
public interface IWorkshopEditHistoryApi
{
    Result<WorkEditSession> OpenEditor(WorkDraft original);
    Result<WorkEditSession?> ResumeLastEditor(WorkKind kind);
    /// <summary>Expand the current card's simple chains for editing, keeping both history stacks and the saved original.
    /// The editor supplies layout only. Core derives the executable graph from the accepted checkpoint.</summary>
    Result<WorkEditSession> ConvertEditorChains(WorkEditSession original, IReadOnlyDictionary<string,(double X,double Y)> positions);
    Result<WorkEditSession> RecordEdit(WorkEditSession original,WorkContent current,WorkEditorView view);
    Result<WorkEditSession> MoveHistory(WorkEditSession original,bool redo,WorkEditorView view);
    Result<WorkEditSession> SaveEditor(WorkEditSession original,WorkEditorView view);
    Result<Unit> DiscardEditor(WorkEditSession original);
}
