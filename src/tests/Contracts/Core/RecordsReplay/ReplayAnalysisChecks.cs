#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Records;
using Aura.Core.Replay;
using Aura.Core.Simulation;

namespace Aura.Product.Tests;

internal static partial class RecordsReplayChecks
{
    private static BattleSnapshot Snapshot(bool after)
    {
        var units = new[]
        {
            new VisibleUnit("actor", "甲", VisibleSide.LocalPlayer, 20, 30, 0, true, selectableByCard: false),
            new VisibleUnit("enemy", "乙", VisibleSide.Enemy, after ? 9 : 12, 18, 0, true, selectableByCard: true)
        };
        var hand = after ? Array.Empty<VisibleHandCard>() :
            new[] { new VisibleHandCard("physical-1", "strike", "试算", 2, 1, true, SimulationTarget.RandomEnemy) };
        var empty = new Dictionary<string, float>();
        var rules = new BattleRules(new object(), 0, 0, 1,
            hand.ToDictionary(c => c.InstanceId, c => CardRule.Read("SetStatus(\"AllRandomTarget\");Damage(\"3\");", c.Target, false, 1, null)),
            units.ToDictionary(u => u.InstanceId, u => new UnitRule(u.Side == VisibleSide.LocalPlayer, empty, empty, null)));
        return new BattleSnapshot(new ScopeRef(ScopeKind.Battle, Battle, 1, OwnerRef.System), Local, new Revision(after ? 2 : 1),
            "actor", true, after ? 2 : 3, 5, after ? 3 : 2, hand, units, rules);
    }

    private static void AddObservations(RecordBook book)
    {
        RecordObservation LocalRow(RecordObservationKind kind, string step, int seq) => new()
        {
            Kind = kind, AdventureId = Adventure, BattleId = Battle, Player = Player, AfterSequence = seq,
            OperationId = "card-op", StepId = step, PresentationMilliseconds = seq * 100, ObservedUtc = RecordJson.Stamp(),
            Id = RecordJson.Key(Player, Battle, "card-op", step, kind.ToString())
        };
        var proof = LocalRow(RecordObservationKind.PhysicalCardPlay, "proof", 5);
        proof.Source = "strike";
        proof.PlayId = "play-id";
        proof.Target = "enemy";
        proof.CardInstance = "physical-1";
        book.PutObservation(proof);
        book.PutObservation(proof);
        var foreign = LocalRow(RecordObservationKind.PhysicalCardPlay, "foreign", 5);
        foreign.Player = Ally;
        foreign.Id = RecordJson.Key(Ally, Battle, foreign.OperationId, foreign.StepId, foreign.Kind.ToString());
        Throws<InvalidDataException>(() => book.PutObservation(foreign), "foreign private play");
        var random = LocalRow(RecordObservationKind.PersonalDraw, "pick", 5);
        random.Draw = new RecordedDraw { Stream = "target", CursorBefore = 1, CursorAfter = 2, ChargedUses = 1,
            Selected = new[] { "enemy" }, Samples = new ulong[] { 17 } };
        book.PutObservation(random);
        var scene = LocalRow(RecordObservationKind.NativeScene, "picture", 4);
        var geometry = new RecordedVisualGeometry { Positions = new float[] { 0,0,0, 1,0,0, 0,1,0 }, Triangles = new[] { 0,1,2 } };
        string mesh = book.SaveVisual(Encoding.UTF8.GetBytes(RecordJson.Encode(geometry)));
        scene.Scene = new RecordedNativeScene { Width = 640, Height = 360, HoldMilliseconds = 100,
            Pieces = new[] { new RecordedVisualPiece { Instance = "actor", Geometry = mesh } } };
        book.PutObservation(scene);
        var sound = LocalRow(RecordObservationKind.MediaCue, "audio", 5);
        sound.Media = new RecordedMediaCue { Channel = "voice", Kind = "Start", ResourceKey = "unavailable", DurationSeconds = 1,
            Reason = "audio-without-original", Resolvable = false, Volume = 1 };
        book.PutObservation(sound);
    }

    private static void CheckReplay(RoundServices world, IRecordApi records, IReplayApi replay, IScopeLifecycle scopes, string missing, string complete)
    {
        Require(replay.RequestReplay(complete, Other).Error.Code == CoreErrorCode.NotAuthorized, "foreign perspective rejected");
        var partial = Ok(replay.RequestReplay(missing, Local));
        Require(partial.Segments.Select(s => (s.FirstSequence, s.LastSequence)).SequenceEqual(new[] { (1L, 4L), (7L, 9L) }) &&
            partial.Gaps.Any(g => g.FromSequence == 5 && g.NextCheckpoint == 7) &&
            Ok(records.GetLocalObservations(missing, 0, 9)).Count == 0, "late payment and media cannot rewrite the earlier seal");
        Require(!replay.ReadFrame(partial, 6).IsSuccess && !replay.PlanVideo(partial, 4, 7, new VideoProfile()).IsSuccess &&
            Ok(replay.Seek(partial, 7)).Units.Single(u => u.Id == "enemy").Health == 9, "resume only from a verified checkpoint");
        Require(Ok(records.QueryContributions(missing, new ContributionRange())).Team.OutputDpt == null, "unseen page invalidates the denominator");

        var session = Ok(replay.RequestReplay(complete, Local));
        var segment = session.Segments.Single();
        var earlierVisual = partial.Gaps.Single(g => g.Kind == RecordGapKind.Visual);
        var missingBattle = Ok(records.GetCoverage(Adventure)).Gaps.Single(g => g.Kind == RecordGapKind.Visual);
        Require(earlierVisual.FromSequence == 1 && earlierVisual.ThroughSequence == 9 &&
            session.Gaps.All(g => g.Kind != RecordGapKind.Visual) &&
            missingBattle.FromSequence == 10 && missingBattle.ThroughSequence == 13 &&
            Ok(records.QueryContributions(Adventure, new ContributionRange(Battle))).Gaps.All(g => g.Kind != RecordGapKind.Visual) &&
            Ok(records.QueryContributions(Adventure, new ContributionRange("battle-2"))).Gaps.Any(g => g.Kind == RecordGapKind.Visual),
            "sealed and live visual coverage is specific to the perspective and battle");
        var covered = Ok(replay.PlanVideo(session, 4, 5, new VideoProfile()));
        var expired = Ok(replay.PlanVideo(session, 4, 6, new VideoProfile()));
        Require(!covered.MissingMedia.Contains(earlierVisual.Reason) &&
            !covered.MissingMedia.Any(reason => reason.Contains("原画面") || reason.Contains("原生画面")) &&
            expired.MissingMedia.Any(reason => reason.Contains("有效时间")),
            "the original scene covers 400 through 500 ms, then its actual hold expires inside the next export");
        Require(segment.FirstSequence == 1 && segment.LastSequence == 9 && !replay.SeekTime(session, partial.Segments[0], 200).IsSuccess,
            "timeline bound to one opened view");
        var firstHit = Ok(replay.ReadFrame(session, 3));
        Require(firstHit.RoundId == "r1" && firstHit.Units.Single(u => u.Id == "enemy") is { Health: 12, Shield: 0 },
            "settlement from opening state");
        long last = 0;
        using (Ok(replay.ObservePosition(session, f => last = f.Sequence)))
        {
            var before = Ok(replay.SeekTime(session, segment, 599));
            Require(before.Sequence == 5 && last == 5 && before.PresentationMilliseconds == 599, "seek just before damage");
            Require(Ok(replay.SeekTime(session, segment, 600)).Units.Single(u => u.Id == "enemy").Health == 9 && last == 6,
                "inclusive timestamp consumes payment effect");
        }
        Require(Ok(replay.Seek(session, 2)).Units.Single(u => u.Id == "enemy").Shield == 4 && last == 6,
            "backwards seek restores shield, detached listener stays silent");
        var cp = Ok(records.GetCheckpoint(complete, 6));
        Require(cp.Sequence == 4 && cp.Simulation == null && cp.Gaps.Contains(RecordGapKind.Rules) &&
            !replay.GetAnalysisPoint(session, 6).IsSuccess, "no live rules attached, public state remains readable");

        var observed = Ok(records.GetLocalObservations(complete, 0, 9));
        var row = observed.Single(o => o.Scene != null);
        var visual = new ReplaySceneTrack(Ok(records.ListRecords()).Single(r => r.Id == complete), observed,
            world.Records.FreezeSceneFiles(Player, complete, 9, observed));
        Require(visual.At(segment, 3, 400) == null && ReplaySceneTrack.Gaps(visual.At(segment, 5, 500), 500).Length == 0 &&
            ReplaySceneTrack.Gaps(visual.At(segment, 5, 501), 501).Length > 0, "frame requires its sequence and expires after its own hold");
        string mesh = row.Scene!.Pieces.Single().Geometry;
        var sceneApi = (IRecordNativeSceneApi)records;
        Require(Ok(sceneApi.GetOriginalGeometry(complete, row.Id, mesh)).Triangles.SequenceEqual(new[] { 0, 1, 2 }) &&
            !sceneApi.GetOriginalGeometry(missing, row.Id, mesh).IsSuccess &&
            !sceneApi.GetOriginalTexturePng(complete, row.Id, mesh).IsSuccess, "media gated by view, observation and role");
        var plan = Ok(replay.PlanVideo(session, 1, 9, new VideoProfile(640, 360, 15)));
        Require(plan.TotalFrames == 13 && plan.MissingMedia.Any(x => x.Contains("audio-without-original")) &&
            replay.ExportVideo(session, plan, "missing", false).Error.Code == CoreErrorCode.Conflict, "inclusive end frame and explicit fallback");
        var job = Ok(replay.ExportVideo(session, plan, "canceled", true));
        Ok(replay.CancelExport(job));
        Require(job.State == ExportState.Canceled && job.FramesWritten == 0 && job.OutputPath == null, "cancel before renderer starts");
        var sibling = Ok(world.Bind("Archive", "ReaderB").GetService<IReplayApi>());
        Require(!sibling.GetPosition(session).IsSuccess, "different module cannot control this player");
        Ok(replay.CloseReplay(partial));
        Require(!sibling.CloseReplay(session).IsSuccess,"another module cannot dispose a personal replay");
        var queued=Ok(replay.ExportVideo(session,plan,"lifetime",true));
        var window=Ok(scopes.OpenInteraction(world.Scopes.Root,Local,"ReplayWindow"));
        bool closed=false,controlDenied=false;
        using(Ok(scopes.Observe(change=>
        {
            if(change.Kind!=ScopeChangeKind.Closed||!window.Equals(change.Scope))return;
            controlDenied=!replay.Seek(session,3).IsSuccess;
            closed=replay.CloseReplay(session).IsSuccess;
        })))Ok(scopes.CloseInteraction(window));
        Require(closed&&controlDenied&&queued.State==ExportState.Canceled,"window exit must release playback without allowing commands");
        Require(!replay.ReadFrame(session, 2).IsSuccess, "closed replay cannot be reused");
    }

    private static void CheckAnalysis(RecordBook cold, RoundServices world, ISimulationApi api)
    {
        // Exercise the stored rule codec independently of Unity's game-build gate, which is tested above.
        var frames = cold.Checkpoints.Values.ToDictionary(p => p.Sequence, p => new RecordCheckpoint(Adventure, p.Battle,
            p.Sequence, p.Milliseconds, RecordJson.Key(RecordJson.Encode(p)), p.Units,
            p.Simulation == null ? null : RecordedSimulation.Restore(p.Simulation, Player, world.Simulation), p.Gaps));
        Throws<InvalidDataException>(() => RecordedSimulation.Restore(cold.Checkpoints[4].Simulation!, Ally, world.Simulation),
            "private simulation belongs to its original player");
        var timeline = new ReplayTimeline(cold.Info(null), cold.Facts.Values.Select(x => x.Fact).ToArray(), frames,
            ContributionStatistics.Coverage(cold, cold.Head));
        CheckSameTimeEndpoints(cold, frames);
        var point = Ok(timeline.Analysis(6, cold.Observations.Values.ToArray()));
        var play = point.OriginalPlay!;
        Require(play.PhysicalCard == "physical-1" && play.Gap == null && play.Settlements.Single().Sequence == 6 &&
            play.ClosingCheckpoint?.Sequence == 7 && point.Random.Single().Personal, "physical play, observed random result and closing check");
        var unproven = Ok(timeline.Analysis(6, Array.Empty<RecordObservation>())).OriginalPlay!;
        Require(unproven.Gap != null && unproven.ClosingCheckpoint == null, "same card definition alone cannot prove a physical play");
        var start = point.Checkpoint.Simulation!;
        var sim = Ok(api.CreateSimulation(start));
        try
        {
            var action = Ok(api.ListCandidates(sim)).Single();
            var missing = Ok(api.StepSimulation(sim, action, Array.Empty<string>()));
            Require(missing.FirstGap != null && missing.Changes.Count == 0, "missing personal draw does not advance historical state");
            var actual = Ok(api.StepSimulation(sim, action, point.Random.Single().Draw.Selected));
            Require(actual.FirstGap == null && actual.Snapshot.Power == 2 && start.Power == 3 && start.Hand.Count == 1 &&
                Ok(api.CompareStep(play.ClosingCheckpoint!.Simulation!, actual.Snapshot)).Count == 0, "replayed action matches independently recorded hand, power, HP and discard");
        }
        finally { Ok(api.CloseSimulation(sim)); }
    }

    private static void CheckSameTimeEndpoints(RecordBook book, Dictionary<long, RecordCheckpoint> frames)
    {
        var info = book.Info(null);
        var facts = book.Facts.Values.Select(x => RecordJson.Decode<RecordFact>(RecordJson.Encode(x.Fact))).ToArray();
        facts.Single(f => f.Sequence == 5).PresentationMilliseconds = 400;
        var timeline = new ReplayTimeline(info, facts, frames, ContributionStatistics.Coverage(book, book.Head));
        var scene = book.Observations.Values.Single(x => x.Kind == RecordObservationKind.NativeScene);
        const string reason = "same-instant-foreground";
        var covered = new RecordObservation { Kind=scene.Kind, Player=Player, BattleId=Battle, AdventureId=Adventure,
            Id="later-visible-state", AfterSequence=5, PresentationMilliseconds=400,
            Scene=new RecordedNativeScene { Width=640, Height=360, HoldMilliseconds=100, Gaps=new[]{reason} } };
        var rows = new[]{scene, covered};
        var track = new ReplaySceneTrack(info, rows, book.ReadVisual);
        VideoPlan Plan(long last) => Ok(VideoRequest.Prepare(timeline, rows, 4, last, new VideoProfile(), track));
        var single = Plan(4);
        var both = Plan(5);
        Require(single.TotalFrames == 1 && !single.MissingMedia.Contains(reason) &&
            both.TotalFrames == 2 && both.MissingMedia.Count(r => r==reason) == 1 && Plan(6).MissingMedia.Contains(reason),
            "same-clock first and last video frames keep separate observation limits, including later samples after the pinned start");
    }
}
