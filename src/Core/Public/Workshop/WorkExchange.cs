using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

public sealed class OriginalWorkReference
{
    public string Kind { get; set; } = "";
    public string Id { get; set; } = "";
    public string OwnerId { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public string Name { get; set; } = "";
    public string ObservedVersion { get; set; } = "";
}

/// <summary>A row from the selected file. Ordinals refer to that exact file digest, including unreadable rows.</summary>
public sealed class WorkImportRow
{
    public int Index { get; }
    public string SuggestedId { get; }
    public string Name { get; }
    public WorkKind Kind { get; }
    public string Issue { get; }
    public PublishedResourceRef? OriginalRelease { get; }
    internal WorkImportRow(int index,string local,string name,WorkKind kind,string issue,PublishedResourceRef? release)
    {Index=index;SuggestedId=local;Name=name;Kind=kind;Issue=issue;OriginalRelease=release;}
}

/// <summary>An explicit file selection, scoped to this frontend, local profile and unchanged original bytes.</summary>
public sealed class WorkImportFile
{
    public string Sha256 { get; }
    public IReadOnlyList<WorkImportRow> Rows { get; }
    internal object Original { get; }
    internal WorkImportFile(string sha,IReadOnlyList<WorkImportRow> rows,object original)
    {Sha256=sha;Rows=rows;Original=original;}
}

/// <summary>Explicit import-and-save for programmatic exchange. The card editor uses ICardCollection.ImportCard to open an unsaved workspace.</summary>
public interface IWorkshopExchangeApi
{
    Result<IDisposable> ChooseWorkFile(Action<Result<WorkImportFile>> completed);
    Result<WorkImportFile> InspectWorkFile(byte[] original);
    Result<WorkDraft> ImportWork(WorkImportFile selected,int index,string localId);
    Result<string> ExportOriginal(WorkImportFile selected);
    Result<string> ExportImportedOriginal(WorkDraft draft);
    Result<string> ExportDraft(WorkDraft draft);
    Result<string> ExportRelease(PublishedResourceRef release);
    Result<string> CurrentStatusSource(string statusId);
}
