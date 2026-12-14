using System;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Presentation.Media;
using UnityEngine;

namespace Aura.Core.Records
{
    internal static class NativeRecordedAudio
    {
        internal const string ClipResolver="GameAudioClip",ListResolver="GameBgmList",PcmDigest="UnityPcmFloat32Sha256";
        private const int MaximumSamples=524288;
        private sealed class Fingerprint {internal string? Hash;}
        private static readonly ConditionalWeakTable<AudioClip,Fingerprint> digests=new ConditionalWeakTable<AudioClip,Fingerprint>();
        private static string? FingerprintOf(AudioClip clip)
        {
            if(digests.TryGetValue(clip,out var existing))return existing.Hash;
            long count=(long)clip.samples*clip.channels;
            if(count<1||count>MaximumSamples||clip.loadState!=AudioDataLoadState.Loaded||clip.loadType!=AudioClipLoadType.DecompressOnLoad)return null;
            var buffer=new float[(int)count];
            if(!clip.GetData(buffer,0))return null;
            var bytes=new byte[checked(buffer.Length*4)];
            Buffer.BlockCopy(buffer,0,bytes,0,bytes.Length);
            if(!BitConverter.IsLittleEndian)for(int i=0;i<bytes.Length;i+=4)Array.Reverse(bytes,i,4);
            using var sha=SHA256.Create();
            string fingerprint=BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-","").ToLowerInvariant();
            digests.Add(clip,new Fingerprint{Hash=fingerprint});return fingerprint;
        }
        private static AudioClip? Find(string resolver,string key,int index)
        {
            if(string.IsNullOrEmpty(key)||key.Length>400)return null;
            return resolver switch
            {
                ClipResolver=>NativeMediaSource.Clip(key),
                ListResolver=>NativeMediaSource.MusicClip(key,index),
                _=>null
            };
        }
        internal static RecordedMediaCue Describe(AudioClip clip,string? resolver,string? path,int index,string build)
        {
            var cue=new RecordedMediaCue{Version=build,ClipIndex=index,Samples=clip.samples,Channels=clip.channels,Frequency=clip.frequency,
                DurationSeconds=clip.frequency>0?(double)clip.samples/clip.frequency:0};
            if(path==null||resolver==null||!ReferenceEquals(Find(resolver,path,index),clip))
            {cue.Reason="当前音频实例没有可按游戏构建复核的原生资源键。";return cue;}
            cue.Resolver=resolver;cue.ResourceKey=path;cue.Sha256=FingerprintOf(clip);cue.DigestKind=cue.Sha256==null?null:PcmDigest;
            cue.Resolvable=build.Length>0&&cue.Samples>0&&cue.Channels>0&&cue.Frequency>0;
            if(!cue.Resolvable)cue.Reason="音频缺少原构建或采样格式。";
            return cue;
        }
        internal static Result<AudioClip> Resolve(RecordedMediaCue cue,string gameBuild)
        {
            try
            {
                if(cue==null||!cue.Resolvable||string.IsNullOrEmpty(gameBuild)||cue.Version!=gameBuild||
                    cue.Version!=NativeRecordHooks.CurrentGameBuild)
                    return Result<AudioClip>.Failure(CoreErrorCode.UnsupportedVersion,"音频缺少匹配当前游戏构建的资源身份。");
                var clip=Find(cue.Resolver,cue.ResourceKey,cue.ClipIndex);
                if(clip==null||clip.channels!=cue.Channels||clip.samples!=cue.Samples||clip.frequency!=cue.Frequency||
                    cue.Sha256!=null&&(cue.DigestKind!=PcmDigest||!string.Equals(FingerprintOf(clip),cue.Sha256,StringComparison.OrdinalIgnoreCase)))
                    return Result<AudioClip>.Failure(CoreErrorCode.SourceUnavailable,"当前资源与记录的音频键、采样格式或摘要不符。");
                return Result<AudioClip>.Success(clip);
            }
            catch(Exception ex){return Result<AudioClip>.Failure(CoreErrorCode.SourceUnavailable,ex.GetBaseException().Message);}
        }
    }
}
