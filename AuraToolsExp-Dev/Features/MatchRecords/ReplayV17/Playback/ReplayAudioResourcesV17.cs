using TextCatalog = AuraToolsExp.Dll.Infrastructure.AuraToolsText;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using AuraToolsExp.Dll.Features.MatchRecords.ReplayV17.Core;
using AuraToolsExp.Dll.Infrastructure;
using UnityEngine;

namespace AuraToolsExp.Dll.Features.MatchRecords.ReplayV17.Playback;

internal static class ReplayAudioResourcesV17
{
    private static readonly MethodInfo? GetSamples = typeof(AudioClip)
        .GetMethod("GetData", new[] { typeof(float[]), typeof(int) });

    internal static AudioClip LoadResource(ReplayAudioCueV17 cue)
    {
        var path = ReplayAudioResourceIdentityV17.ResourcePath(cue);
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException(TextCatalog.Text("回放声音没有资源路径。"));
        return AuraToolsResourceCache.Load<AudioClip>(path, true)
               ?? AuraToolsResourceCache.Load<AudioClip>(path, false)
               ?? throw new InvalidDataException(TextCatalog.Text("找不到记录中的声音资源：{0}", path));
    }

    // Called on the Unity thread; the resulting owned samples can then be mixed
    // by the I/O worker without accessing Unity objects or mutating the record.
    internal static ReplayAudioDataV17 ReadClip(AudioClip clip)
    {
        if (clip == null || clip.samples <= 0 || clip.channels is < 1 or > 2)
            throw new InvalidDataException(TextCatalog.Text("记录中的声音没有有效采样数据。"));
        var count = checked((long)clip.samples * clip.channels);
        if (count > ReplayAudioDataV17.MaximumSampleValues)
            throw new InvalidDataException(TextCatalog.Text("声音采样数据超出回放预算：{0}", clip.name));
        if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
        var samples = new float[(int)count];
        if (GetSamples?.Invoke(clip, new object[] { samples, 0 }) is not true)
            throw new InvalidDataException(TextCatalog.Text("无法读取记录中的声音采样数据：{0}", clip.name));
        return new ReplayAudioDataV17(samples, clip.frequency, clip.channels);
    }

    internal static IReadOnlyDictionary<string, ReplayAudioDataV17> Prepare(
        ReplayDocumentV17 document, Func<string, string> resolveAsset)
    {
        var result = new Dictionary<string, ReplayAudioDataV17>(StringComparer.Ordinal);
        long sampleValues = 0;
        foreach (var cue in document.PresentationEvents.Select(item => item.Presentation?.Audio)
                     .Where(item => item != null).Select(item => item!))
        {
            var key = ReplayAudioResourceIdentityV17.Key(cue);
            if (result.ContainsKey(key)) continue;
            var audio = !string.IsNullOrWhiteSpace(cue.AssetSha256)
                ? ReplayAudioDataV17.FromWave(File.ReadAllBytes(resolveAsset(cue.AssetSha256)))
                : ReadClip(LoadResource(cue));
            sampleValues += audio.Samples.LongLength;
            if (sampleValues > 64L * 1024L * 1024L)
                throw new InvalidDataException(TextCatalog.Text("回放声音解码总量超出内存预算。"));
            result.Add(key, audio);
        }
        return result;
    }

    internal static void ValidateResources(ReplayDocumentV17 document, Func<string, byte[]> readAsset)
    {
        var checkedKeys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var cue in document.PresentationEvents.Select(item => item.Presentation?.Audio)
                     .Where(item => item != null).Select(item => item!))
        {
            if (!checkedKeys.Add(ReplayAudioResourceIdentityV17.Key(cue))) continue;
            if (!string.IsNullOrWhiteSpace(cue.AssetSha256)) ReplayAudioDataV17.FromWave(readAsset(cue.AssetSha256));
            else LoadResource(cue);
        }
    }
}
