#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Replay.Contract;
using Aura.Core.Api.Diagnostics;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Simulation;
using Aura.Core.Hosting.Modules;
using Aura.Core.Records;
using Aura.Core.Replay;
using Aura.Core.Simulation;

namespace Aura.Services.Tests;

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
        var policy = LocalRow(RecordObservationKind.RecordingPolicy, "policy", 4);
        policy.Source = "Basic";
        book.PutObservation(policy);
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
        var reviews=(IReplayReviewApi)replay;
        Require(!reviews.Review(partial,6).IsSuccess&&Ok(reviews.Review(session,4)).Missing>0&&
            Ok(reviews.Review(session,4)).Decisions.Count==0,"missing rules and non-contiguous replay cannot manufacture a comparison");
        var earlierVisual = partial.Gaps.Single(g => g.Kind == RecordGapKind.Visual);
        var missingBattle = Ok(records.GetCoverage(Adventure)).Gaps.Single(g => g.Kind == RecordGapKind.Visual && g.FromSequence == 10);
        Require(earlierVisual.FromSequence == 1 && earlierVisual.ThroughSequence == 9 &&
            earlierVisual.Reason == ContributionStatistics.NoSceneReason &&
            session.Gaps.Single(g => g.Kind == RecordGapKind.Visual).Reason == ContributionStatistics.BasicReason &&
            missingBattle.ThroughSequence == 13 && missingBattle.Reason == ContributionStatistics.NoSceneReason &&
            Ok(records.QueryContributions(Adventure, new ContributionRange(Battle))).Gaps.Any(g =>
                g.Kind == RecordGapKind.Visual && g.Reason == ContributionStatistics.BasicReason) &&
            Ok(records.QueryContributions(Adventure, new ContributionRange("battle-2"))).Gaps.Any(g =>
                g.Kind == RecordGapKind.Visual && g.Reason == ContributionStatistics.NoSceneReason),
            "sealed and live visual coverage distinguishes basic recording from absent local presentation");
        var basic = Ok(replay.PlanVideo(session, 4, 5, new VideoProfile()));
        Require(!basic.MissingMedia.Contains(earlierVisual.Reason) &&
            basic.MissingMedia.Count(reason => reason == ContributionStatistics.BasicReason) == 1,
            "a summary-only battle reports a single explicit downgrade reason");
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
        var visual = world.Records.FreezePresentation(Player, complete, 9, observed);
        Require(!visual.Has(Battle), "basic recordings cannot supply a structured display");
        Throws<InvalidDataException>(() => world.Records.FreezePresentation(Player, complete, 10, observed),
            "presentation cannot exceed the sealed sequence");
        var plan = Ok(replay.PlanVideo(session, 1, 9, new VideoProfile(640, 360, 15)));
        Require(plan.TotalFrames == 13 && plan.MissingMedia.Any(x => x.Contains("audio-without-original")) &&
            replay.ExportVideo(session, plan, "missing", false).Error.Code == CoreErrorCode.Conflict, "inclusive end frame and explicit fallback");
        var diagnostics=world.Bind("AuraTools","ReplayDiagnostics");
        var settings=Ok(diagnostics.GetService<IDiagnosticSettingsApi>());
        var query=Ok(diagnostics.GetService<IDiagnosticQueryApi>());
        Ok(settings.StartTrace(world.Scopes.Root,TraceWindow.Manual,new DiagnosticFilter {System="Core.Replay",Minimum=LogLevel.Debug}));
        var job = Ok(replay.ExportVideo(session, plan, "canceled", true));
        int notices=0;
        using(Ok(replay.ObserveExport(job,_=>notices++)))
        {
            Ok(replay.CancelExport(job));
            Ok(replay.CancelExport(job));
        }
        Require(notices==1,"duplicate cancellation must not notify listeners twice");
        Require(job.State == ExportState.Canceled && job.FramesWritten == 0 && job.OutputPath == null, "cancel before renderer starts");
        var sibling = Ok(world.Bind("Archive", "ReaderB").GetService<IReplayApi>());
        Require(!sibling.GetPosition(session).IsSuccess, "different module cannot control this player");
        Ok(replay.CloseReplay(partial));
        Require(!((IReplayReviewApi)sibling).Review(session,4).IsSuccess,"another module cannot read a personal review");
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
        Require(!reviews.Review(session,4).IsSuccess&&!replay.ReadFrame(session, 2).IsSuccess, "closed replay cannot be reused");
        var starts=Ok(query.Query(world.Scopes.Root,new DiagnosticFilter {Event="replay.export-start"})).Entries;
        var ends=Ok(query.Query(world.Scopes.Root,new DiagnosticFilter {Event="replay.export-end"})).Entries;
        Require(starts.Count==2&&ends.Count==2&&starts.Select(row=>row.Operation).Distinct().Count()==2&&
            starts.All(row=>row.Operation.Length>0&&ends.Count(end=>end.Operation==row.Operation&&end.Result==nameof(OperationStatus.Cancelled))==1),
            "user cancel and session close each end their own traced export exactly once");
        Ok(settings.StopTrace());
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
        CheckDecisions(cold,frames,timeline);
        var point = Ok(timeline.Analysis(6, cold.Observations.Values.ToArray()));
        var play = point.OriginalPlay!;
        Require(play.PhysicalCard == "physical-1" && play.Gap == null && play.Settlements.Single().Sequence == 6 &&
            play.ClosingCheckpoint?.Sequence == 7 && point.Random.Single().Personal, "physical play, observed random result and closing check");
        var unproven = Ok(timeline.Analysis(6, Array.Empty<RecordObservation>())).OriginalPlay!;
        Require(unproven.Gap != null && unproven.ClosingCheckpoint == null, "same card definition alone cannot prove a physical play");
        var payments=cold.Facts.Values.Select(x=>RecordJson.Decode<RecordFact>(RecordJson.Encode(x.Fact))).ToArray();
        payments.Single(f=>f.Sequence==5).OwnerId=Ally;
        var peer=new ReplayTimeline(cold.Info(null),payments,frames,ContributionStatistics.Coverage(cold,cold.Head));
        Require(Ok(peer.Analysis(6,cold.Observations.Values.ToArray())).OriginalPlay==null,
            "analysis cannot project a teammate's card or cost from a payment");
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

    private static void CheckDecisions(RecordBook book,Dictionary<long,RecordCheckpoint> frames,ReplayTimeline random)
    {
        var observations=book.Observations.Values.ToArray();
        Require(Ok(random.Review(4,observations)).Decisions.Count==0,"known future draw was reused during review");
        var state=frames[4].Simulation!;
        var hand=new[]{new VisibleHandCard("physical-1","strike","原牌",2,1,true,SimulationTarget.Selected),
            new VisibleHandCard("physical-2","guard","护身",1,1,true,SimulationTarget.Self)};
        var empty=new Dictionary<string,float>();
        var rules=new BattleRules(new object(),0,0,1,hand.ToDictionary(c=>c.InstanceId,c=>CardRule.Read(
            c.DefinitionId=="strike"?"Damage(\"3\");":"ChangeDefence(\"6\");",c.Target,false,1,null)),
            state.Units.ToDictionary(u=>u.InstanceId,u=>new UnitRule(u.Side==VisibleSide.LocalPlayer,empty,empty,null)));
        var start=new BattleSnapshot(state.Battle,state.Player,state.Revision,state.ActorUnitId,true,3,5,2,hand,state.Units,rules);
        var sim=new IsolatedBattle(start);
        var end=Ok(sim.Step(sim.Candidates().First(x=>x.CardInstance=="physical-1"&&x.TargetInstance=="enemy"),Array.Empty<string>())).Snapshot;
        var copy=new Dictionary<long,RecordCheckpoint>(frames);
        void Attach(long seq,BattleSnapshot snapshot)
        {
            var cp=frames[seq];
            copy[seq]=new RecordCheckpoint(cp.RecordId,cp.BattleId,seq,cp.PresentationMilliseconds,cp.Digest,cp.Units,snapshot,cp.Gaps);
        }
        Attach(4,start);Attach(7,end);
        var facts=book.Facts.Values.Select(x=>x.Fact).ToArray();
        var timeline=new ReplayTimeline(book.Info(null),facts,copy,ContributionStatistics.Coverage(book,book.Head));
        var result=Ok(timeline.Review(4,observations));
        Require(result.Decisions.Count==1&&result.Decisions[0].Played.Contains("实付 1")&&result.Decisions[0].Observed.Contains("3")&&
            result.Decisions[0].Alternative.Contains("护身")&&result.Decisions[0].Alternative.Contains("6")&&
            Ok(timeline.Review(4,observations)).Decisions.Single().Sequence==4&&start.Hand.Count==2,
            "review should separate a verified payment and actual effect from a deterministic alternative");
        Require(Ok(timeline.Review(4,Array.Empty<RecordObservation>())).Decisions.Count==0,"review guessed a physical card");
        var partial=copy[4];
        copy[4]=new RecordCheckpoint(partial.RecordId,partial.BattleId,4,partial.PresentationMilliseconds,partial.Digest,
            partial.Units,start,new[]{RecordGapKind.Rules});
        var covered=Ok(timeline.Review(4,observations));
        Require(covered.Decisions.Count==1&&covered.Partial==1,"a local rule gap hid independently verified steps");
        Attach(7,start);
        Require(Ok(timeline.Review(4,observations)).Decisions.Count==0,"review accepted a mismatched closing state");
    }

    private static void CheckSameTimeEndpoints(RecordBook book, Dictionary<long, RecordCheckpoint> frames)
    {
        var info = book.Info(null);
        var facts = book.Facts.Values.Select(x => RecordJson.Decode<RecordFact>(RecordJson.Encode(x.Fact))).ToArray();
        facts.Single(f => f.Sequence == 5).PresentationMilliseconds = 400;
        var timeline = new ReplayTimeline(info, facts, frames, ContributionStatistics.Coverage(book, book.Head));
        var span = timeline.Segment(4)!;
        (RecordObservation, SceneCommit) Sample(long sequence) =>
            (new RecordObservation { Kind=RecordObservationKind.BattlePresentation, BattleId=Battle,
                 AfterSequence=sequence, PresentationMilliseconds=400 },
             new SceneCommit { Build="fixture", Catalog=new ReplayPresentationCapsule(),
                 State=new ReplayVisibleState(), Layout=new ReplayPresentationCheckpoint() });
        var take = new StructuredTrack.Take(new[] { Sample(4), Sample(5) });
        Require(take.At(span, 3, 400) == -1 && take.At(span, 4, 400) == 0 &&
            take.At(span, 5, 400) == 1 && take.At(span, 5, 399) == -1,
            "equal-clock layouts are pinned to each step and never visible ahead of the clock");
        VideoPlan Plan(long last) => Ok(VideoRequest.Prepare(timeline, Array.Empty<RecordObservation>(), 4, last, new VideoProfile()));
        Require(Plan(4).TotalFrames == 1 && Plan(5).TotalFrames == 2,
            "one still frame versus two separate equal-clock endpoints");
    }
}
