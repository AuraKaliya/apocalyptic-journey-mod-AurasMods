using System;
using System.Linq;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;

namespace Aura.Core.Replay.LegacyV17.Native;

internal sealed class V17OriginalArt:IDisposable
{
    [ThreadStatic] private static ReplayAssetCacheV17? active;
    private readonly ReplayAssetCacheV17? previous;
    private readonly IDisposable native;
    internal V17OriginalArt(ReplayAssetCacheV17 assets){previous=active;active=assets;native=assets.Native.Enter();}
    internal static Sprite Embedded(string sha)=>active?.FullSprite(sha,100)??throw new InvalidOperationException("原回放未能解码 PNG "+sha);
    internal static Sprite Sprite(string hash,string path,string role)=>string.IsNullOrEmpty(hash)?ReplayResourceResolverV17.RequiredSprite(path,role):Embedded(hash);
    internal static Sprite[] Animation(ReplayAnimationDescriptorV17 animation)
    {
        if(animation.Frames.Count!=0)return animation.Frames.Select(frame=>active?.Sprite(frame)??throw new InvalidOperationException("原演员逐帧附件缺失 "+frame.AssetSha256)).ToArray();
        return ReplayResourceResolverV17.Sprites(animation.ResourcePath,animation.FrameNames);
    }
    public void Dispose(){native.Dispose();active=previous;}
}
