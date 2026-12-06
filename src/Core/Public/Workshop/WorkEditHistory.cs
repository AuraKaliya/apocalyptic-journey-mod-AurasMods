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

/// <summary>A historical document's states, oldest first. The last item on either stack is the next undo or redo.</summary>
public sealed class WorkEditArchive
{
    public WorkContent Current { get; }
    public WorkContent Baseline { get; }
    public IReadOnlyList<WorkContent> Undo { get; }
    public IReadOnlyList<WorkContent> Redo { get; }
    public WorkEditorView View { get; }
    public WorkEditArchive(WorkContent current,WorkContent baseline,IReadOnlyList<WorkContent> undo,IReadOnlyList<WorkContent> redo,WorkEditorView view)
    { Current = current; Baseline = baseline; Undo = undo; Redo = redo; View = view; }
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
    Result<WorkEditSession> ImportEditor(WorkDraft fresh,WorkEditArchive archive);
    Result<WorkEditSession> RecordEdit(WorkEditSession original,WorkContent current,WorkEditorView view);
    Result<WorkEditSession> MoveHistory(WorkEditSession original,bool redo,WorkEditorView view);
    Result<WorkEditSession> SaveEditor(WorkEditSession original,WorkEditorView view);
    Result<Unit> DiscardEditor(WorkEditSession original);
}
