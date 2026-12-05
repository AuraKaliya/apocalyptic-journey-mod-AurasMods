using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Replay.LegacyV17.Contract;

internal static class ReplayAssetContractV17
{
    internal const long MaximumSingleAssetBytes = 256L * 1024L * 1024L;
    internal const int MaximumImageDimension = 8192;

    internal static string Validate(ReplayAssetV17? asset, bool requirePayload)
    {
        if (asset == null || !IsSha256(asset.Sha256)) return "identity-invalid";
        if (!asset.Required) return "required-flag-invalid";
        if (asset.ByteLength <= 0 || asset.ByteLength > MaximumSingleAssetBytes) return "byte-length-invalid";
        if ((asset.Usage?.Length ?? 0) > ReplayLimitsV17.MaximumTextLength) return "usage-invalid";

        switch (asset.MediaType)
        {
            case "image/png":
                if (!string.Equals(asset.Extension, ".png", StringComparison.OrdinalIgnoreCase)
                    || asset.Width <= 0 || asset.Width > MaximumImageDimension
                    || asset.Height <= 0 || asset.Height > MaximumImageDimension
                    || asset.SampleRate != 0 || asset.Channels != 0 || asset.SampleFrames != 0)
                    return "image-metadata-invalid";
                break;
            case "audio/wav":
                if (!string.Equals(asset.Extension, ".wav", StringComparison.OrdinalIgnoreCase)
                    || asset.Width != 0 || asset.Height != 0
                    || asset.SampleRate is < 8_000 or > 384_000
                    || asset.Channels is < 1 or > 2
                    || asset.SampleFrames <= 0)
                    return "audio-metadata-invalid";
                break;
            default:
                return "media-type-unsupported";
        }

        var payload = asset.Payload ?? Array.Empty<byte>();
        if (payload.Length == 0) return requirePayload ? "payload-missing" : "";
        if (payload.LongLength != asset.ByteLength
            || !string.Equals(ReplayCanonicalJsonV17.Sha256(payload), asset.Sha256, StringComparison.OrdinalIgnoreCase))
            return "payload-hash-invalid";
        if (asset.MediaType == "image/png") return ValidatePng(asset, payload);
        return ValidateWave(asset, payload);
    }

    private static string ValidatePng(ReplayAssetV17 asset, byte[] payload)
    {
        var signature = new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 };
        if (payload.Length < 24) return "png-truncated";
        for (var index = 0; index < signature.Length; index++)
            if (payload[index] != signature[index]) return "png-signature-invalid";
        if (payload[12] != (byte)'I' || payload[13] != (byte)'H'
            || payload[14] != (byte)'D' || payload[15] != (byte)'R') return "png-ihdr-missing";
        var width = ReadBigEndianInt32(payload, 16);
        var height = ReadBigEndianInt32(payload, 20);
        return width == asset.Width && height == asset.Height ? "" : "png-dimensions-mismatch";
    }

    private static string ValidateWave(ReplayAssetV17 asset, byte[] payload)
    {
        if (!ReplayPcm16WaveContractV17.TryRead(payload, out var wave, out _)) return "wave-invalid";
        return wave.SampleRate == asset.SampleRate
               && wave.Channels == asset.Channels
               && wave.SampleFrames == asset.SampleFrames
            ? ""
            : "wave-metadata-mismatch";
    }

    private static int ReadBigEndianInt32(byte[] payload, int offset)
    {
        return payload[offset] << 24
               | payload[offset + 1] << 16
               | payload[offset + 2] << 8
               | payload[offset + 3];
    }

    private static bool IsSha256(string value) => value != null
        && value.Length == 64
        && value.All(character => character is >= '0' and <= '9'
                                  || character is >= 'a' and <= 'f'
                                  || character is >= 'A' and <= 'F');
}
