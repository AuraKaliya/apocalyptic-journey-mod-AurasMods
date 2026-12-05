using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Records;

/// <summary>An original normalized or exported MP4 bound by the player's archive to this historical battle.</summary>
public sealed class HistoricalReplayMovie
{
    public HistoricalMovieOrigin Origin {get;}
    public string Id {get;}
    public string CreatedUtc {get;}
    public long DurationMilliseconds {get;}
    public int Width {get;}
    public int Height {get;}
    public double FramesPerSecond {get;}
    public long Bytes {get;}
    public string Sha256 {get;}
    internal HistoricalReplayMovie(string id,string created,long duration,int width,int height,double rate,long bytes,string sha,HistoricalMovieOrigin origin)
    {Id=id;CreatedUtc=created;DurationMilliseconds=duration;Width=width;Height=height;FramesPerSecond=rate;Bytes=bytes;Sha256=sha;Origin=origin;}
}

public enum HistoricalMovieOrigin { Registered, OriginalExport, NormalizedImport }

public sealed class HistoricalReplayMovieList
{
    public IReadOnlyList<HistoricalReplayMovie> Items {get;}
    public IReadOnlyList<string> Issues {get;}
    internal HistoricalReplayMovieList(IEnumerable<HistoricalReplayMovie> items,IEnumerable<string> issues)
    {Items=Array.AsReadOnly(items.ToArray());Issues=Array.AsReadOnly(issues.ToArray());}
}

public enum HistoricalMoviePhase { Preparing, Paused, Playing, Ended, Failed }

/// <summary>One authenticated module and one original playback session own the decoder.</summary>
public sealed class HistoricalMoviePlayback
{
    public HistoricalReplayMovie Movie {get;}
    internal HistoricalMoviePlayback(HistoricalReplayMovie movie){Movie=movie;}
}

public sealed class HistoricalMovieStatus
{
    public HistoricalMoviePhase Phase {get;}
    public long Milliseconds {get;}
    public bool Muted {get;}
    public string Reason {get;}
    internal HistoricalMovieStatus(HistoricalMoviePhase phase,long time,bool mute,string reason)
    {Phase=phase;Milliseconds=time;Muted=mute;Reason=reason;}
}

/// <summary>Optional on IReplayApi. All actions apply to a single private record, separate from its reconstructed timeline.</summary>
public interface IHistoricalReplayMovieApi
{
    Result<IDisposable> ListV17Movies(PlaybackSession session,Action<Result<HistoricalReplayMovieList>> completed);
    Result<IDisposable> OpenV17Movie(PlaybackSession session,HistoricalReplayMovie original,Action<Result<HistoricalMoviePlayback>> completed);
    Result<HistoricalMovieStatus> GetV17MovieStatus(PlaybackSession session,HistoricalMoviePlayback movie);
    Result<ViewBitmap> GetV17MoviePicture(PlaybackSession session,HistoricalMoviePlayback movie);
    Result<Unit> SetV17MoviePlayback(PlaybackSession session,HistoricalMoviePlayback movie,bool playing,bool muted);
    Result<Unit> SeekV17Movie(PlaybackSession session,HistoricalMoviePlayback movie,long milliseconds);
    Result<IDisposable> ObserveV17Movie(PlaybackSession session,HistoricalMoviePlayback movie,Action<HistoricalMovieStatus> listener);
    Result<Unit> CloseV17Movie(PlaybackSession session,HistoricalMoviePlayback movie);
}
