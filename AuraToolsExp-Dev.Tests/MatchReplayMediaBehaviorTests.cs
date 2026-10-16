using AuraToolsExp.Dll.Features.MatchRecords.Media;
using AuraToolsExp.Dll.Features.MatchRecords.Model;
using AuraToolsExp.Dll.Features.MatchRecords.ReplayV17.Core;

internal static partial class AuraToolsTestSuite
{
    public static void TestMatchReplayExportPolicy()
    {
        var arguments = MatchReplayVideoEncodingPolicy.BuildFfmpegArguments(
            1280,
            720,
            30,
            wavePath: null,
            outputPath: "replay.partial.mp4");
        Assert(arguments.Contains("-f rawvideo", StringComparison.Ordinal)
               && arguments.Contains("-pixel_format rgb24", StringComparison.Ordinal)
               && arguments.Contains("-video_size 1280x720", StringComparison.Ordinal)
               && arguments.Contains("-c:v mpeg4", StringComparison.Ordinal)
               && arguments.Contains("format=yuv420p", StringComparison.Ordinal)
               && arguments.Contains("-color_range tv", StringComparison.Ordinal)
               && arguments.Contains("-colorspace bt709", StringComparison.Ordinal)
               && arguments.Contains("-f mp4", StringComparison.Ordinal)
               && !arguments.Contains("image2pipe", StringComparison.Ordinal)
               && !arguments.Contains("mjpeg", StringComparison.OrdinalIgnoreCase)
               && !arguments.Contains("avi", StringComparison.OrdinalIgnoreCase),
            "the only encoder path consumes raw bounded frames and emits the fixed MP4 profile");
        var normalizeArguments = MatchReplayVideoEncodingPolicy.BuildNormalizeArguments(
            "source.webm",
            "normalized.partial.mp4");
        Assert(normalizeArguments.Contains("-map 0:v:0", StringComparison.Ordinal)
               && normalizeArguments.Contains("-map 0:a:0?", StringComparison.Ordinal)
               && normalizeArguments.Contains("-fps_mode cfr", StringComparison.Ordinal)
               && normalizeArguments.Contains("-vf fps=30", StringComparison.Ordinal)
               && normalizeArguments.Contains("-c:v mpeg4", StringComparison.Ordinal)
               && normalizeArguments.Contains("-c:a aac", StringComparison.Ordinal)
               && normalizeArguments.Contains("-ar 48000 -ac 2", StringComparison.Ordinal)
               && normalizeArguments.Contains("-f mp4", StringComparison.Ordinal),
            "every imported or legacy video is normalized into the single persisted MP4 profile");
        ReplayMediaSourcePolicy.ValidateProbe("source.mp4", "mov,mp4,m4a,3gp,3g2,mj2", "h264", "aac");
        ReplayMediaSourcePolicy.ValidateProbe("source.webm", "matroska,webm", "vp9", "opus");
        var rejectedCodec = false;
        try { ReplayMediaSourcePolicy.ValidateProbe("source.mp4", "mov,mp4", "prores", "aac"); }
        catch (InvalidDataException) { rejectedCodec = true; }
        var rejectedContainerMismatch = false;
        try { ReplayMediaSourcePolicy.ValidateProbe("renamed.mp4", "avi", "mjpeg", "pcm_s16le"); }
        catch (InvalidDataException) { rejectedContainerMismatch = true; }
        Assert(rejectedCodec
               && rejectedContainerMismatch
               && ReplayMediaSourcePolicy.SupportedVideoCodecs.Count == 7
               && ReplayMediaSourcePolicy.SupportedAudioCodecs.Count == 10,
            "the bounded source codec matrix rejects codecs absent from the shipped decoder runtime");
        Assert(ReplayExportRecoveryPolicy.Resolve(MatchReplayExportStates.Planned, false, false)
               == ReplayExportRecoveryActions.ResumeRendering
               && ReplayExportRecoveryPolicy.Resolve(MatchReplayExportStates.Rendering, true, false)
               == ReplayExportRecoveryActions.FailAndDeletePartial
               && ReplayExportRecoveryPolicy.Resolve(MatchReplayExportStates.Encoding, true, false)
               == ReplayExportRecoveryActions.FailAndDeletePartial
               && ReplayExportRecoveryPolicy.Resolve(MatchReplayExportStates.Validating, true, false)
               == ReplayExportRecoveryActions.ValidatePartial
               && ReplayExportRecoveryPolicy.Resolve(MatchReplayExportStates.Committing, false, true)
               == ReplayExportRecoveryActions.ResumeCommit
               && ReplayExportRecoveryPolicy.Resolve(MatchReplayExportStates.Ready, false, true)
               == ReplayExportRecoveryActions.VerifyReady
               && ReplayExportRecoveryPolicy.Resolve(MatchReplayExportStates.Cancelled, true, false)
               == ReplayExportRecoveryActions.CleanupTerminal,
            "every persistent export state has one deterministic startup recovery action");

        var root = Path.Combine(Path.GetTempPath(), "AuraTools-ReplayAudio-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            var wave = Path.Combine(root, "audio.partial.wav");
            var missingAudioDocument = new ReplayDocumentV17();
            missingAudioDocument.PresentationEvents.Add(new ReplayJournalEventV17
            {
                Lane = ReplayJournalLanesV17.Presentation,
                Presentation = new ReplayPresentationMessageV17
                {
                    Audio = new ReplayAudioCueV17 { Kind = "Effect", Bus = "Effect" }
                }
            });
            var missingRejected = false;
            try
            {
                ReplayOfflineAudioMixer.MixToWave(
                    missingAudioDocument,
                    videoFrameCount: 60,
                    framesPerSecond: 30,
                    _ => "",
                    wave);
            }
            catch (InvalidDataException)
            {
                missingRejected = true;
            }
            Assert(missingRejected,
                "v17 export rejects an audio cue that was not frozen as PCM instead of manufacturing silence");

            var silentDocument = new ReplayDocumentV17();
            var samples = ReplayOfflineAudioMixer.MixToWave(
                silentDocument,
                videoFrameCount: 60,
                framesPerSecond: 30,
                _ => "",
                wave);
            Assert(samples == 96_000
                   && File.Exists(wave)
                   && new FileInfo(wave).Length == 44 + samples * 2 * 2,
                "offline audio length is derived exactly from the fixed video frame clock");

            var source = Path.Combine(root, "source-44100-mono.wav");
            WritePcmWave(source, 44_100, 1, 4410, 4096);
            var mixed = Path.Combine(root, "mixed.wav");
            var document = new ReplayDocumentV17();
            document.PresentationEvents.Add(new ReplayJournalEventV17
            {
                Lane = ReplayJournalLanesV17.Presentation,
                Presentation = new ReplayPresentationMessageV17
                {
                    Audio = new ReplayAudioCueV17
                    {
                        AssetSha256 = "audio-test",
                        StartSample = 4800,
                        DurationSamples = 4800,
                        GainQ16 = 65_536,
                        PlaybackRateQ16 = 65_536,
                        Bus = "Effect"
                    }
                }
            });
            ReplayOfflineAudioMixer.MixToWave(document, 30, 30, _ => source, mixed);
            Assert(File.ReadAllBytes(mixed).Skip(44).Any(value => value != 0),
                "offline mixer resamples recorded PCM cues into the fixed 48 kHz stereo timeline");

            var cue = document.PresentationEvents[0].Presentation!.Audio!;
            cue.AssetSha256 = ""; cue.ResourcePath = "Effect/Hit"; cue.ProviderId = "Native.Effect";
            Assert(ReplayAudioResourceIdentityV17.ResourcePath(cue) == "Sounds/Effect/Hit",
                "sealed native short effect paths use the verified AudioManager qualification");
            var unresolvedRejected = false;
            try { ReplayOfflineAudioMixer.MixToWave(document, 30, 30, _ => source, mixed); }
            catch (InvalidDataException) { unresolvedRejected = true; }
            Assert(unresolvedRejected, "resource-only sound cannot silently disappear from exported audio");
            var prepared = ReplayAudioDataV17.FromWave(File.ReadAllBytes(source));
            ReplayOfflineAudioMixer.MixToWave(document, 30, 30, _ => source, mixed, _ => prepared);
            var decoded = ReplayAudioDataV17.FromWave(File.ReadAllBytes(mixed));
            Assert(decoded.Samples.Take(4800 * 2).All(value => value == 0)
                && decoded.Samples.Skip(4800 * 2).Take(4800 * 2).Any(value => value != 0),
                "resolved resource audio retains its actual samples and timeline offset in the export");
            cue.GainQ16 = 0;
            ReplayOfflineAudioMixer.MixToWave(document, 30, 30, _ => source, mixed, _ => prepared);
            Assert(ReplayAudioDataV17.FromWave(File.ReadAllBytes(mixed)).Samples.All(value => value == 0),
                "an explicitly muted cue produces legitimate silence");
            cue.GainQ16 = 65_536;
            cue.LoopStartSample = 0; cue.LoopEndSample = prepared.Samples.Length / prepared.Channels;
            cue.DurationSamples = 24_000;
            ReplayOfflineAudioMixer.MixToWave(document, 30, 30, _ => source, mixed, _ => prepared);
            var looped = ReplayAudioDataV17.FromWave(File.ReadAllBytes(mixed)).Samples;
            Assert(looped.Skip(14_400 * 2).Take(4_800 * 2).Any(value => value != 0)
                && looped.Skip(33_600 * 2).All(value => value == 0),
                "looping recorded sound survives the first clip length and stops at its recorded duration");
            cue.ResourcePath = "Sounds/Effect/Hit";
            Assert(ReplayAudioResourceIdentityV17.ResourcePath(cue) == cue.ResourcePath,
                "already qualified native sound paths are not prefixed twice");
            cue.ResourcePath = "Clip/Hit";
            var historicalRejected = false;
            try { ReplayAudioResourceIdentityV17.ResourcePath(cue); }
            catch (InvalidDataException ex) { historicalRejected = ex.Message.Contains("重新录制", StringComparison.Ordinal); }
            Assert(historicalRejected, "ambiguous historical clip names require re-recording rather than guessed sound assets");
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static void WritePcmWave(
        string path,
        int sampleRate,
        int channels,
        int sampleFrames,
        short sample)
    {
        var dataBytes = sampleFrames * channels * 2;
        using var stream = File.Create(path);
        using var writer = new BinaryWriter(stream);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataBytes);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * 2);
        writer.Write((short)(channels * 2));
        writer.Write((short)16);
        writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));
        writer.Write(dataBytes);
        for (var index = 0; index < sampleFrames * channels; index++) writer.Write(sample);
    }
}
