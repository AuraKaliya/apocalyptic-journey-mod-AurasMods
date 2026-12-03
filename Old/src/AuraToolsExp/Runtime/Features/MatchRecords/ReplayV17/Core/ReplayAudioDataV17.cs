using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.IO;

namespace AuraToolsExp.Dll.Features.MatchRecords.ReplayV17.Core;

internal sealed class ReplayAudioDataV17
{
    internal const int MaximumSampleValues = 32 * 1024 * 1024;
    internal ReplayAudioDataV17(float[] samples, int sampleRate, int channels)
    {
        if (samples == null || samples.Length == 0 || samples.Length > MaximumSampleValues
            || channels is < 1 or > 2 || samples.Length % channels != 0 || sampleRate <= 0)
            throw new InvalidDataException(TextCatalog.Text("回放音频样本或采样格式无效。"));
        Samples = samples; SampleRate = sampleRate; Channels = channels;
    }
    internal float[] Samples { get; }
    internal int SampleRate { get; }
    internal int Channels { get; }

    internal static ReplayAudioDataV17 FromWave(byte[] payload)
    {
        if (!ReplayPcm16WaveContractV17.TryRead(payload, out var wave, out var error))
            throw new InvalidDataException(TextCatalog.Text("回放音频 PCM 无效：{0}", error));
        return new ReplayAudioDataV17(ReplayPcm16WaveContractV17.DecodeSamples(
            payload, wave, MaximumSampleValues), wave.SampleRate, wave.Channels);
    }

    internal byte[] ToWave()
    {
        var header = ReplayPcm16WaveContractV17.BuildHeader(Samples.Length / Channels, Channels, SampleRate);
        var payload = new byte[checked(header.Length + Samples.Length * 2)];
        Buffer.BlockCopy(header, 0, payload, 0, header.Length);
        for (var index = 0; index < Samples.Length; index++)
        {
            if (float.IsNaN(Samples[index]) || float.IsInfinity(Samples[index]))
                throw new InvalidDataException(TextCatalog.Text("回放音频包含非有限样本。"));
            var value = (short)Math.Round(Math.Max(-1f, Math.Min(1f, Samples[index])) * short.MaxValue);
            payload[header.Length + index * 2] = (byte)value;
            payload[header.Length + index * 2 + 1] = (byte)(value >> 8);
        }
        return payload;
    }
}

internal static class ReplayAudioResourceIdentityV17
{
    internal static string Key(ReplayAudioCueV17 cue) => !string.IsNullOrWhiteSpace(cue.AssetSha256)
        ? "pcm:" + cue.AssetSha256.ToLowerInvariant()
        : "resource:" + ResourcePath(cue);

    internal static string ResourcePath(ReplayAudioCueV17 cue)
    {
        var path = (cue.ResourcePath ?? "").Trim();
        if (path.StartsWith("Clip/", StringComparison.Ordinal))
            throw new InvalidDataException(TextCatalog.Text("历史回放只保存了声音片段名称，缺少可唯一定位的资源或音频采样。请重新录制：{0}", path));
        // Verified native AudioManager.PlayEffect(string) qualifies short names.
        // This also reads already sealed records without changing their bytes.
        return string.Equals(cue.ProviderId, "Native.Effect", StringComparison.Ordinal)
               && path.Length > 0 && !path.StartsWith("Sounds/", StringComparison.Ordinal)
            ? "Sounds/" + path : path;
    }
}
