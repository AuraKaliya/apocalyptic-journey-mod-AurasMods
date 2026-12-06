using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

/// <summary>Read-only metadata from the original editor. Pan is in original screen units, before zoom.</summary>
public sealed class LegacyCardEditorViewport
{
    public int Page { get; internal set; }
    public int EditorPage { get; internal set; }
    public bool HasGraphView { get; internal set; }
    public bool CanApplyGraphView { get; internal set; }
    public double GraphPanX { get; internal set; }
    public double GraphPanY { get; internal set; }
    public double GraphZoom { get; internal set; } = 1;
    public double AppliedGraphZoom => Math.Clamp(GraphZoom,.4,1.6);
    public double OriginX => -GraphPanX / AppliedGraphZoom;
    public double OriginY => -GraphPanY / AppliedGraphZoom;
    public IReadOnlyList<string> Selection { get; internal set; } = Array.Empty<string>();
    public IReadOnlyDictionary<string,string> PendingInputs { get; internal set; } = new Dictionary<string,string>();
    public IReadOnlyDictionary<string,double> ScrollPositions { get; internal set; } = new Dictionary<string,double>();
    public IReadOnlyDictionary<string,double> InnerScrollPositions { get; internal set; } = new Dictionary<string,double>();
    public string GraphSearch { get; internal set; } = "";
    public string GraphCategory { get; internal set; } = "";
    public IReadOnlyList<string> CollapsedCategories { get; internal set; } = Array.Empty<string>();
    public bool PaletteCollapsed { get; internal set; }
    public bool InspectorCollapsed { get; internal set; }
    public double PixelZoom { get; internal set; } = 1;
    public double PixelPanX { get; internal set; }
    public double PixelPanY { get; internal set; }
    public int PixelTool { get; internal set; }
    public int PixelColor { get; internal set; } = 2;
    public uint PixelRgba { get; internal set; }
    public bool PixelGrid { get; internal set; } = true;
    public bool GameArtwork { get; internal set; }
    public string ArtworkSelection { get; internal set; } = "";
    public string LibrarySearch { get; internal set; } = "";
    public bool LibraryTemplates { get; internal set; }
    internal LegacyCardEditorViewport() { }
}

/// <summary>Detached personal snapshots read from the selected file. The last item on each stack is next.
/// Empty original editing sessions have no Current or Baseline. No object is saved by reading this result.</summary>
public sealed class LegacyCardEditorSession
{
    public OwnerRef Author { get; }
    public string SourceSha256 { get; }
    public long SourceRevision { get; }
    public string OriginalId { get; }
    public long OriginalRevision { get; }
    public WorkContent? Current { get; }
    public WorkContent? Baseline { get; }
    public IReadOnlyList<WorkContent> Undo { get; }
    public IReadOnlyList<WorkContent> Redo { get; }
    public LegacyCardEditorViewport Viewport { get; }

    internal LegacyCardEditorSession(OwnerRef author, string sourceSha256, long sourceRevision,
        string originalId, long originalRevision, WorkContent? current, WorkContent? baseline,
        IReadOnlyList<WorkContent> undo, IReadOnlyList<WorkContent> redo, LegacyCardEditorViewport viewport)
    {
        Author=author; SourceSha256=sourceSha256; SourceRevision=sourceRevision; OriginalId=originalId;
        OriginalRevision=originalRevision; Current=current; Baseline=baseline; Undo=undo; Redo=redo; Viewport=viewport;
    }
}

public interface IWorkshopLegacyEditorApi
{
    /// <summary>On an explicit local file selection, verify the legacy owner envelope and all snapshots
    /// before returning them to the same local author. Corruption, unsupported schemas, or a mismatched
    /// current document produce a failure. Closing the dialog or switching author cancels the request.</summary>
    Result<IDisposable> ChooseLegacyEditor(Action<Result<LegacyCardEditorSession>> completed);
}
