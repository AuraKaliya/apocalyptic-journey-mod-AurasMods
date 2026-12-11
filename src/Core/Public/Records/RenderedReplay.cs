using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Records;

public enum ReplayPictureSource { NativeScene, BattleSummary, HistoricalNativePrefabs, StructuredBattle }

/// <summary>Pixels and original observation (when available) for a single authorized playback position. Reasons describe why the panel was used.</summary>
public sealed class RenderedReplayPicture
{
    public ReplayPictureSource Source { get; }
    public string? ObservationId { get; }
    public long Sequence { get; }
    public long PresentationMilliseconds { get; }
    public ViewBitmap Image { get; }
    public IReadOnlyList<string> Reasons { get; }
    internal RenderedReplayPicture(ReplayFrame frame, ViewBitmap image, string? id, bool native, IEnumerable<string> reasons,bool historical=false,bool structured=false)
    {
        Source = !native ? ReplayPictureSource.BattleSummary : structured ? ReplayPictureSource.StructuredBattle :
            historical ? ReplayPictureSource.HistoricalNativePrefabs : ReplayPictureSource.NativeScene;
        ObservationId = id; Sequence = frame.Sequence; PresentationMilliseconds = frame.PresentationMilliseconds;
        Image = image; Reasons = Array.AsReadOnly(new List<string>(reasons).ToArray());
    }
}

/// <summary>Additional read capability on IReplayApi. The displayed position and archive belong to this module and local player.</summary>
public interface IReplayPictureApi
{
    Result<RenderedReplayPicture> GetCurrentPicture(PlaybackSession session, int width, int height);
}
