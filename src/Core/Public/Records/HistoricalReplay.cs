using System;
using System.Collections.Generic;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Records;

/// <summary>A read-only candidate from this installation's V17 exports, imports or sealed historical database.</summary>
public sealed class HistoricalReplay
{
    public string RecordId {get;}
    public string DocumentRoot {get;}
    public string Perspective {get;}
    public string Title {get;}
    public string Source {get;}
    public string GameBuild {get;}
    public string CreatedUtc {get;}
    internal HistoricalReplay(string id,string root,string owner,string title,string source,string build,string created)
    {RecordId=id;DocumentRoot=root;Perspective=owner;Title=title;Source=source;GameBuild=build;CreatedUtc=created;}
}
public sealed class HistoricalReplayList
{
    public IReadOnlyList<HistoricalReplay> Items {get;}
    public IReadOnlyList<string> Issues {get;}
    internal HistoricalReplayList(IReadOnlyList<HistoricalReplay> items,IReadOnlyList<string> issues){Items=items;Issues=issues;}
}
public sealed class HistoricalReplayAsset
{
    public string Sha256 {get;}
    public string MediaType {get;}
    public string Usage {get;}
    public long Bytes {get;}
    public int Width {get;}public int Height {get;}
    public int Channels {get;}public int Frequency {get;}
    public long SampleFrames {get;}
    internal HistoricalReplayAsset(string sha,string type,string usage,long bytes,int width,int height,int channels,int frequency,long frames)
    {Sha256=sha;MediaType=type;Usage=usage;Bytes=bytes;Width=width;Height=height;Channels=channels;Frequency=frequency;SampleFrames=frames;}
}
/// <summary>Additional contract on IReplayApi. Input capabilities are valid only for the same module and authenticated local perspective.</summary>
public interface IHistoricalReplayApi
{
    /// <summary>Reads the current player's catalogue in the background. Dispose to cancel delivery; completion runs on the host thread.</summary>
    Result<IDisposable> ListV17(Action<Result<HistoricalReplayList>> completed);
    /// <summary>Verifies the selected original and freezes a read-only playback session. The callback can present it for a later user action.</summary>
    Result<IDisposable> OpenV17(HistoricalReplay original,Action<Result<PlaybackSession>> completed);
    Result<IReadOnlyList<HistoricalReplayAsset>> GetV17Assets(PlaybackSession session);
    Result<byte[]> ReadV17Asset(PlaybackSession session,string sha256);
}
