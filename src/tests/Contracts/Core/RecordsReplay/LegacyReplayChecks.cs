#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Aura.Core.Api.Records;
using Aura.Core.Records;
using Aura.Core.Replay;
using Aura.Core.Replay.LegacyV17;
using Aura.Core.Replay.LegacyV17.Contract;
using Aura.Core.Replay.LegacyV17.Movies;
using Aura.Core.Replay.LegacyV17.Native;
using static Aura.Core.Replay.LegacyV17.Contract.ReplayCanonicalJsonV17;
using static Aura.Core.Replay.LegacyV17.Contract.ReplayEventTypesV17;

namespace Aura.Product.Tests;

internal static partial class RecordsReplayChecks
{
    private static void CheckLegacy(string root)
    {
        // Only scan the isolated test profile. The old exporter and the new importer have separate roots.
        string gameData = Path.Combine(root, "game");
        string oldDir = Directory.CreateDirectory(Path.Combine(LegacyRecordPaths.OriginalDirectory(gameData), "Exports")).FullName;
        string original = Path.Combine(oldDir, "sample.aurareplay");
        WritePackage(original, LegacyDocument());
        var bytes = File.ReadAllBytes(original);
        string imports = Directory.CreateDirectory(Path.Combine(root, "ReplayImports")).FullName;
        File.WriteAllBytes(Path.Combine(imports, "copy.aurareplay"), bytes);
        File.WriteAllBytes(Path.Combine(imports, "broken.aurareplay"), Array.Empty<byte>());
        var library = new V17Library(root, gameData);
        Require(library.List(Ally).Items.Count == 0, "legacy archive belongs to its original perspective");
        var list = library.List(Player);
        var old = list.Items.Single(r => r.Source == "旧导出目录");
        Require(list.Items.Count == 2 && list.Issues.Count == 1 &&
            list.Items.Single(r => r.Source == "当前导入目录").DocumentRoot == old.DocumentRoot, "old directory, imports, isolated invalid package");
        Throws<UnauthorizedAccessException>(() => library.Read(old, Ally), "cannot borrow the original player's file selection");
        var doc = library.Read(old, Player);
        Require(doc.TruthCheckpoints.Single().State.BattlePhase == "Finalized" && doc.Assets.Single().Payload.Length == 140,
            "authenticated original state and wave attachment");
        using (var archive = new V17Package(original))
            Throws<InvalidDataException>(() => archive.ReadDocument(Player, new string('0', 64)), "selection pinned to original document root");
        var track = new V17Timeline(doc, old.DocumentRoot);
        var cue = track.Events.Single(e => e.EventType == AudioPresented);
        long sequence = Array.IndexOf(track.Events, cue) + 1;
        Require(track.Timeline.Time(sequence) == 1750 && cue.Presentation!.Audio!.StartSample == 84000 &&
            doc.PresentationEvents.Single(e => e.EventType == AudioPresented).Presentation!.Audio!.StartSample == 204000,
            "3s decision wait becomes 0.5s on both clocks, preserving original timestamps");
        var soundtrack = new ReplaySoundtrack(Array.Empty<RecordObservation>(), track.Record, 0, 2000, true, track);
        byte[] pcm = soundtrack.Mix(47, 4, 1749); // starts exactly one 48 kHz frame before this cue
        Require(soundtrack.HasAudio && soundtrack.Missing.Count == 0 && pcm.Length == 16 &&
            BitConverter.ToInt32(pcm, 0) == 0 && BitConverter.ToInt16(pcm, 4) == 0 &&
            BitConverter.ToInt16(pcm, 6) == 16384 && BitConverter.ToInt16(pcm, 10) == -16384 && BitConverter.ToInt32(pcm, 12) == 0,
            "legacy mono samples aligned and panned to the right export channel");
        Require(File.ReadAllBytes(original).SequenceEqual(bytes), "replay and export planning preserve original bytes");
        Require(ReplayAudioResourceIdentityV17.ResourcePath(new ReplayAudioCueV17 { ProviderId = "Native.Effect", ResourcePath = "Click" }) == "Sounds/Click",
            "short native effect name uses original resolver");
        const string profile = "mp4-mpeg4-aac-bt709.v1.1280x720.decisions-v1.30fps.audio.hud";
        Require(V17MovieStore.Origin(profile, 1280, 720, 29.995) == HistoricalMovieOrigin.OriginalExport &&
            V17MovieStore.Origin(profile, 1920, 1080, 30) == HistoricalMovieOrigin.Registered &&
            V17MovieStore.Origin(profile, 1280, 720, 29.97) == HistoricalMovieOrigin.Registered &&
            V17MovieStore.Origin("mp4-mpeg4-aac-bt709.import.v1", 1280, 720, 30) == HistoricalMovieOrigin.NormalizedImport,
            "MP4 export profile, frame-rate tolerance, size and imported origin");
        CheckLegacyBirths();
    }

    private static void CheckLegacyBirths()
    {
        V17Timeline Track(Action<ReplayDocumentV17>? change = null)
        {
            var envelope = LegacyDocument(true);
            change?.Invoke(envelope.Document);
            return new V17Timeline(envelope.Document, envelope.DeclaredDocumentRoot);
        }
        static VideoPlan Plan(V17Timeline source, long first)
        {
            var visual = new ReplaySceneTrack(source.Record, Array.Empty<RecordObservation>(), source.ReadAsset, source);
            return Ok(VideoRequest.Prepare(source.Timeline, Array.Empty<RecordObservation>(), first, source.Record.LastSequence,
                new VideoProfile(), visual));
        }
        var valid = Track();
        var step = new V17FrameState(valid);
        step.Advance(1);
        step.RequireBindings();
        Require(step.Cursor == 1 && step.Checkpoint(0).EntityBindings.Count == 2 &&
            step.Checkpoint(0).EntityBindings.Single(b => b.EntityId == Ally).WorldPosition.X == 4 * 65536 &&
            step.Current.Entities.Single(b => b.EntityId == Ally).CurrentHp == 17,
            "same-tick measured spawns supply positions only, not a later pose or settlement");
        int delivered = 0;
        step.Advance(4, (item, _, _) => { if (item.EventType == EntityPresented) delivered++; });
        Require(delivered == 0 && step.Cursor == 4, "the observed birth is not rendered twice");
        step.Advance(6);
        Require(step.Checkpoint(0).EntityBindings.Single(b => b.EntityId == Ally).WorldPosition.X == 7 * 65536 &&
            step.Current.Entities.Single(b => b.EntityId == Ally).CurrentHp == 17 &&
            Ok(valid.Timeline.Frame(6)).Units.Single(b => b.Id == Ally).Health == 0,
            "subsequent pose follows its event and the truth change waits for the visual commit");
        step.Advance(7);
        Require(step.Current.Entities.Single(b => b.EntityId == Ally).CurrentHp == 0, "only the original commit changes visible HP");
        var shown = new List<string>();
        step.Advance(10, (item, _, _) => shown.Add(item.EventType),
            (body, _) => shown.Add("bind:" + body.EntityId));
        step.RequireBindings();
        var jumped = new V17FrameState(valid);
        jumped.Advance(10);
        jumped.RequireBindings();
        Require(step.Cursor == 10 && shown.SequenceEqual(new[] { EntitySpawned, "bind:guest", ActorAnimationPresented, DamageTextPresented }) &&
            step.Checkpoint(50000).EntityBindings.Single(b => b.EntityId == "guest").WorldPosition.X ==
            jumped.Checkpoint(50000).EntityBindings.Single(b => b.EntityId == "guest").WorldPosition.X,
            "continuous playback establishes the original spawn before animation and damage, just as direct positioning does");
        step.Advance(11, (item, _, _) => shown.Add(item.EventType), (body, _) => shown.Add("bind:" + body.EntityId));
        Require(shown.Count == 4, "the subsequent physical birth must not replace the animated body again");
        step.Advance(1);
        step.RequireBindings();
        Require(step.Current.Entities.Single(b => b.EntityId == Ally).CurrentHp == 17 && Plan(valid, 1).MissingMedia.Count == 0,
            "rewind and whole-file strict export both resolve the first frame");

        foreach (var missing in new[]
        {
            Track(doc => doc.PresentationEvents[1].Presentation!.EntityBinding!.SpawnGeneration++),
            Track(doc => doc.PresentationEvents[1].Presentation!.EntityBinding!.DescriptorId = "other"),
            Track(doc => doc.PresentationEvents[1].Presentation!.EntityBinding!.HasMeasuredLayout = false),
            Track(doc => doc.PresentationEvents[1].EventType = EntityPresentationChanged),
            Track(doc => doc.PresentationEvents[1].Presentation!.DelayTicks = 1),
            Track(doc =>
            {
                // A 3 s input wait cut to 0.5 s collapses its first two source microseconds.
                doc.PresentationEvents.Single(e => e.EventType == InputWaitStarted).TimeTicks = 0;
                doc.PresentationEvents[1].Presentation!.DelayTicks = 1;
            })
        })
        {
            var frame = new V17FrameState(missing);
            frame.Advance(1);
            Throws<InvalidOperationException>(() => frame.RequireBindings(), "never borrow a later, changed or unrelated body");
            Require(Plan(missing, 1).MissingMedia.Any(v => v.Contains("出生")), "missing first-frame geometry must be known before export");
        }
        var delayed = Track(doc => doc.PresentationEvents[1].Presentation!.DelayTicks = 1);
        Require(Plan(delayed, delayed.Events.Length).MissingMedia.Count == 0, "a later fully observed selection is still exportable");
    }

    private static ReplayDocumentEnvelopeV17 LegacyDocument(bool bodies = false)
    {
        var doc = new ReplayDocumentV17();
        var h = doc.Header;
        h.RecordId = "legacy-1";
        h.BattleSessionId = Battle;
        h.AdventureId = Adventure;
        h.PerspectivePlayerId = doc.InitialState.PerspectivePlayerId = Player;
        h.LevelId = doc.InitialState.LevelId = "test-level";
        doc.InitialState.BattlePhase = "Materialized";
        doc.Presentation.Scene.SceneResourceId = h.LevelId;
        doc.Presentation.Scene.SceneResourcePath = "Scene/Fixture";
        doc.Presentation.Ui.DecisionTimingContract = ReplayDecisionTimelineV17.Contract;
        if (bodies)
        {
            h.GameBuildProvenance = ReplayResourceCompatibilityApi.CurrentGameBuild;
            foreach (string id in new[] { Player, Ally })
            {
                doc.InitialState.Entities.Add(new ReplayEntityStateV17 { EntityId=id, DescriptorId=id, CurrentHp=17, MaxHp=17 });
                doc.Presentation.Entities.Add(new ReplayEntityDescriptorV17 { DescriptorId=id, Name=id });
            }
        }
        var samples = new byte[96];
        samples[1] = 0x40;
        samples[3] = 0xc0;
        var wave = ReplayPcm16WaveContractV17.BuildPayload(new[] { samples }, 48, 1, 48000);
        var asset = new ReplayAssetV17 { Payload = wave, ByteLength = wave.Length, Sha256 = Sha256(wave),
            SampleRate = 48000, Channels = 1, SampleFrames = 48, MediaType = "audio/wav", Extension = ".wav" };
        doc.Assets.Add(asset);
        var reducer = new ReplayStateReducerV17();
        reducer.Reset(doc.InitialState);
        int ordinal = 0;
        void Add(string kind, int ms, ReplayPresentationMessageV17? message = null, ReplayStateDeltaV17? delta = null,
            ReplayEntityStateV17? spawn = null)
        {
            var lane = message == null ? doc.TruthEvents : doc.PresentationEvents;
            var ev = new ReplayJournalEventV17
            {
                Lane = message == null ? ReplayJournalLanesV17.Truth : ReplayJournalLanesV17.Presentation,
                EventType = kind, TransactionId = "system-phase", StepOrdinal = ordinal, EventId = "step-" + ordinal,
                Sequence = ++ordinal, TimeTicks = ms * 1000L, Presentation = message, Delta = delta,
                PreviousLaneEventHash = lane.LastOrDefault()?.EventHash ?? ""
            };
            if (spawn != null) { ev.Entity = spawn; ev.EntityId = spawn.EntityId; ev.SpawnGeneration = spawn.SpawnGeneration; }
            if (kind == TransactionStarted) ev.Transaction = new ReplayCausalTransactionV17();
            if (message == null)
            {
                ev.StateHashBefore = reducer.CurrentStateHash;
                reducer.Apply(ev);
                ev.StateHashAfter = reducer.CurrentStateHash;
            }
            ev.EventHash = EventHash(ev);
            lane.Add(ev);
        }
        Add(TransactionStarted, 0);
        Add(BattleMaterialized, 0);
        if (bodies)
        {
            void Birth(string kind, string id, int x, int ms = 0) => Add(kind, ms, new ReplayPresentationMessageV17
            {
                ActorId=id, DescriptorId=id, EntityBinding=new ReplayEntityPresentationBindingV17
                { EntityId=id, DescriptorId=id, HasMeasuredLayout=true, WorldPosition=new ReplayVector3Q16V17 { X=x*65536 } }
            });
            Birth(EntityPresented, Player, -4);
            Birth(EntityPresented, Ally, 4);
            Birth(EntityPresentationChanged, Ally, 7);
            var hit = reducer.Current;
            var target = hit.Entities.Single(b => b.EntityId == Ally);
            target.CurrentHp = 0; target.IsAlive = false;
            Add(StateDeltaApplied, 0, delta:reducer.Diff(hit).Delta);
            Add(VisualStateCommitted, 10, new ReplayPresentationMessageV17 { TruthEventSequence=ordinal });
            doc.Presentation.Entities.Add(new ReplayEntityDescriptorV17 { DescriptorId="guest", Name="guest" });
            Add(EntitySpawned, 50, spawn:new ReplayEntityStateV17 { EntityId="guest", DescriptorId="guest", MaxHp=10, CurrentHp=10 });
            Add(ActorAnimationPresented, 50, new ReplayPresentationMessageV17 { ActorId="guest", AnimationState="Attack", DurationTicks=100000 });
            Add(DamageTextPresented, 50, new ReplayPresentationMessageV17 { ActorId="guest", DisplayText="2", DurationTicks=100000 });
            Birth(EntityPresented, "guest", 9, 50);
        }
        Add(FightStartSignaled, 100);
        Add(RoundStarted, 200);
        Add(InputWaitStarted, 1000, new ReplayPresentationMessageV17 { SourceInstanceId = "choice", Kind = "Player" });
        Add(InputWaitEnded, 4000, new ReplayPresentationMessageV17 { SourceInstanceId = "choice", Kind = "Committed" });
        Add(DecisionCommitted, 4000, new ReplayPresentationMessageV17 { SourceInstanceId = "choice", Kind = "EndTurn" });
        Add(AudioPresented, 4250, new ReplayPresentationMessageV17 { Audio = new ReplayAudioCueV17
            { AssetSha256 = asset.Sha256, StartSample = 204000, DurationSamples = 48, PanQ16 = 65536 } });
        Add(OutcomeEntering, 4500);
        var final = reducer.Current;
        final.BattlePhase = "Finalized";
        h.Result = final.Outcome = "Win";
        Add(StateDeltaApplied, 4600, delta: reducer.Diff(final).Delta);
        Add(BattleFinalized, 4700);
        Add(TransactionCompleted, 4800);
        ReplayDocumentFinalizerV17.RebuildCheckpoints(doc);
        h.InitialVisibleStateSha256 = StateHash(doc.InitialState);
        h.FinalVisibleStateSha256 = reducer.CurrentStateHash;
        h.RequiredCapabilities = ReplayCapabilitiesV17.RequiredFor(doc).ToList();
        h.TruthEventCount = doc.TruthEvents.Count;
        h.PresentationEventCount = doc.PresentationEvents.Count;
        h.TruthCheckpointCount = doc.TruthCheckpoints.Count;
        h.PresentationCheckpointCount = doc.PresentationCheckpoints.Count;
        h.AssetCount = doc.Assets.Count;
        h.TruthRoot = TruthRoot(doc);
        h.PresentationRoot = PresentationRoot(doc);
        return new ReplayDocumentEnvelopeV17 { Document = doc, DeclaredDocumentRoot = DocumentRoot(h) };
    }

    // Reproduce the original V17 writer's skeleton, lane chunks and indexed attachments.
    private static void WritePackage(string path, ReplayDocumentEnvelopeV17 envelope)
    {
        var doc = envelope.Document;
        var h = doc.Header;
        var manifest = new ReplayPackageManifestV17 { RecordId = h.RecordId, DocumentRoot = envelope.DeclaredDocumentRoot,
            TruthRoot = h.TruthRoot, PresentationRoot = h.PresentationRoot };
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        void Entry(string name, string kind, byte[] bytes)
        {
            using var entry = zip.CreateEntry(name).Open();
            entry.Write(bytes, 0, bytes.Length);
            if (name != "manifest.json") manifest.Entries.Add(new ReplayPackageEntryV17
                { Path = name, Kind = kind, ByteLength = bytes.Length, Sha256 = Sha256(bytes) });
        }
        static byte[] Compress(object obj)
        {
            byte[] json = SerializeUtf8(obj);
            using var buf = new MemoryStream();
            using (var gzip = new GZipStream(buf, CompressionMode.Compress, true)) gzip.Write(json, 0, json.Length);
            return buf.ToArray();
        }
        void Lane(string name, List<ReplayJournalEventV17> events)
        {
            var chunk = new ReplayJournalChunkV17 { Lane = events[0].Lane, FirstSequence = events[0].Sequence,
                LastSequence = events.Last().Sequence, FirstTimeTicks = events[0].TimeTicks, LastTimeTicks = events.Last().TimeTicks,
                Payload = Compress(events) };
            chunk.Sha256 = Sha256(new { chunk.Lane, chunk.ChunkIndex, chunk.FirstSequence, chunk.LastSequence,
                chunk.FirstTimeTicks, chunk.LastTimeTicks, chunk.PreviousChunkSha256, PayloadSha256 = Sha256(chunk.Payload) });
            Entry("timeline/" + name + "/000000.json.gz", chunk.Lane + "Chunk", Compress(chunk));
        }
        Entry("document.json.gz", "Document", Compress(new ReplayDocumentEnvelopeV17
        {
            DeclaredDocumentRoot = envelope.DeclaredDocumentRoot,
            Document = new ReplayDocumentV17 { Header = h, InitialState = doc.InitialState, Presentation = doc.Presentation, Assets = doc.Assets }
        }));
        Entry("analysis/summary.json.gz", "Analysis", Compress(new { h.RecordId }));
        Lane("truth", doc.TruthEvents);
        Lane("presentation", doc.PresentationEvents);
        Entry("checkpoints/truth/000000.json.gz", "TruthCheckpoint", Compress(doc.TruthCheckpoints.Single()));
        Entry("checkpoints/presentation/000000.json.gz", "PresentationCheckpoint", Compress(doc.PresentationCheckpoints.Single()));
        foreach (var a in doc.Assets) Entry("assets/" + a.Sha256 + a.Extension, "Asset", a.Payload);
        Entry("manifest.json", "Manifest", SerializeUtf8(manifest));
    }
}
