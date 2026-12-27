using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Records
{
    public sealed class ReplaySegment
    {
        public string BattleId { get; }
        public long FirstSequence { get; }
        public long LastSequence { get; }
        public long StartMilliseconds { get; }
        public long EndMilliseconds { get; }
        internal ReplaySegment(string battle, long first, long last, long start, long end)
        { BattleId = battle; FirstSequence = first; LastSequence = last; StartMilliseconds = start; EndMilliseconds = end; }
    }

    /// <summary>Immutable view of the authorized recording head at open. Sequences are inclusive.</summary>
    public sealed class PlaybackSession
    {
        public string Id { get; }
        public string RecordId { get; }
        public string Perspective { get; }
        public bool IsPlaying { get; internal set; }
        public IReadOnlyList<ReplaySegment> Segments { get; }
        public IReadOnlyList<RecordGap> Gaps { get; }
        internal PlaybackSession(string record, string perspective, IList<ReplaySegment> segments, IList<RecordGap> gaps)
        {
            Id = Guid.NewGuid().ToString("N"); RecordId = record; Perspective = perspective;
            Segments = new List<ReplaySegment>(segments).AsReadOnly(); Gaps = new List<RecordGap>(gaps).AsReadOnly();
        }
    }

    public sealed class ReplayFrame
    {
        public long Sequence { get; }
        public long PresentationMilliseconds { get; }
        public string BattleId { get; }
        public string? RoundId { get; }
        public IReadOnlyList<RecordedUnit> Units { get; }
        public RecordFact Fact { get; }
        internal ReplayFrame(long milliseconds, string? round, IReadOnlyList<RecordedUnit> units, RecordFact fact)
        { Sequence = fact.Sequence; PresentationMilliseconds = milliseconds; BattleId = fact.BattleId; RoundId = round; Units = units; Fact = fact; }
    }

    public enum PlaybackState { Paused, Playing }
    public sealed class ReplayRandomEvidence
    {
        public long Sequence { get; }
        public string Operation { get; }
        public bool Personal { get; }
        public RecordedDraw Draw { get; }
        internal ReplayRandomEvidence(long sequence,string operation,bool personal,RecordedDraw draw)
        { Sequence=sequence; Operation=operation; Personal=personal; Draw=draw; }
    }
    public sealed class ReplayRecordedPlay
    {
        public RecordFact Payment { get; }
        public string? PhysicalCard { get; }
        public IReadOnlyList<RecordFact> Settlements { get; }
        public RecordCheckpoint? ClosingCheckpoint { get; }
        public string? Gap { get; }
        internal ReplayRecordedPlay(RecordFact payment,string? card,IEnumerable<RecordFact> settlements,RecordCheckpoint? closing,string? gap)
        { Payment=payment; PhysicalCard=card; Settlements=new List<RecordFact>(settlements).AsReadOnly(); ClosingCheckpoint=closing; Gap=gap; }
    }
    /// <summary>One observed payment versus an isolated alternative from the same authorized checkpoint.</summary>
    public sealed class ReplayDecision
    {
        internal ReplayDecision(){}
        public long Sequence {get;internal set;}
        public long Milliseconds {get;internal set;}
        public string Played {get;internal set;}="";
        public string Observed {get;internal set;}="";
        public string Alternative {get;internal set;}="";
        public string Comparison {get;internal set;}="";
    }

    public sealed class ReplayReview
    {
        internal ReplayReview(){}
        public IReadOnlyList<ReplayDecision> Decisions {get;internal set;}=Array.Empty<ReplayDecision>();
        public int Examined {get;internal set;}
        public int Missing {get;internal set;}
        public int Partial {get;internal set;}
        public long? Next {get;internal set;}
    }

    /// <summary>Optional local review. Does not seek playback or share the original random outcomes.</summary>
    public interface IReplayReviewApi
    {
        Result<ReplayReview> Review(PlaybackSession session,long start);
    }

    public sealed class ReplayAnalysisPoint
    {
        public RecordCheckpoint Checkpoint { get; }
        public IReadOnlyList<ReplayRandomEvidence> Random { get; }
        public ReplayRecordedPlay? OriginalPlay { get; }
        internal ReplayAnalysisPoint(RecordCheckpoint checkpoint,IList<ReplayRandomEvidence> random,ReplayRecordedPlay? play)
        { Checkpoint=checkpoint; Random=new List<ReplayRandomEvidence>(random).AsReadOnly(); OriginalPlay=play; }
    }
    public enum ExportState { Queued, Encoding, Completed, Canceled, Failed }

    public sealed class VideoProfile
    {
        public int Width { get; }
        public int Height { get; }
        public int FramesPerSecond { get; }
        public bool IncludeAudio { get; }
        public bool IncludeHud { get; }
        public VideoProfile(int width = 1280, int height = 720, int framesPerSecond = 30,bool includeAudio=true,bool includeHud=true)
        { Width = width; Height = height; FramesPerSecond = framesPerSecond; IncludeAudio=includeAudio; IncludeHud=includeHud; }
    }

    public sealed class VideoPlan
    {
        public long FirstSequence { get; }
        public long LastSequence { get; }
        public int TotalFrames { get; }
        public IReadOnlyList<string> MissingMedia { get; }
        internal object Token { get; }
        internal VideoPlan(long first, long last, int frames, IList<string> missing, object token)
        { FirstSequence = first; LastSequence = last; TotalFrames = frames; MissingMedia = new List<string>(missing).AsReadOnly(); Token = token; }
    }

    public sealed class VideoExport
    {
        public string Id { get; } = Guid.NewGuid().ToString("N");
        public ExportState State { get; internal set; }
        public int FramesWritten { get; internal set; }
        public int TotalFrames { get; }
        public string? OutputPath { get; internal set; }
        public string? Reason { get; internal set; }
        internal VideoExport(int frames) { TotalFrames = frames; }
    }

    public interface IReplayApi
    {
        Result<PlaybackSession> RequestReplay(string recordId, OwnerRef perspective);
        Result<ReplayFrame> ReadFrame(PlaybackSession session, long sequence);
        Result<ReplayAnalysisPoint> GetAnalysisPoint(PlaybackSession session, long sequence);
        Result<ReplayFrame> Seek(PlaybackSession session, long sequence);
        Result<ReplayFrame> SeekTime(PlaybackSession session, ReplaySegment segment, long presentationMilliseconds);
        Result<ReplayFrame> GetPosition(PlaybackSession session);
        Result<Unit> SetPlayback(PlaybackSession session, PlaybackState state, double speed = 1);
        Result<IDisposable> ObservePosition(PlaybackSession session, Action<ReplayFrame> changed);
        /// <summary>Release this client's local playback and cancel its unfinished exports. Allowed during lifecycle callbacks.
        /// The module, player and live runtime must still own the session. Saved records remain unchanged.</summary>
        Result<Unit> CloseReplay(PlaybackSession session);
        /// <summary>Build a media inventory for one contiguous, restorable range. The destination name is relative to the current player's export directory.</summary>
        Result<VideoPlan> PlanVideo(PlaybackSession session, long firstSequence, long lastSequence, VideoProfile profile);
        Result<VideoExport> ExportVideo(PlaybackSession session, VideoPlan plan, string destinationName, bool acceptMissingMedia);
        Result<IDisposable> ObserveExport(VideoExport job, Action<VideoExport> changed);
        Result<Unit> CancelExport(VideoExport job);
    }
}
