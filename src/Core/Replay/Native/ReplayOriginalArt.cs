using System;
using System.Linq;
using Aura.Core.Replay.Contract;
using UnityEngine;

namespace Aura.Core.Replay.Native;

internal sealed class ReplayOriginalArt:IDisposable
{
    [ThreadStatic] private static ReplayAssetCache? active;
    private readonly ReplayAssetCache? previous;
    private readonly IDisposable native;
    internal ReplayOriginalArt(ReplayAssetCache assets){previous=active;active=assets;native=assets.Native.Enter();}
    internal static Sprite Embedded(string sha)=>active?.FullSprite(sha,100)??throw new InvalidOperationException("录制时未能解码 PNG "+sha);
    internal static Sprite Sprite(string hash,string path,string role)=>string.IsNullOrEmpty(hash)?ReplayResourceResolver.RequiredSprite(path,role):Embedded(hash);
    internal static Sprite[] Animation(ReplayAnimationDescriptor animation)
    {
        if(animation.Frames.Count!=0)return animation.Frames.Select(frame=>active?.Sprite(frame)??throw new InvalidOperationException("原演员逐帧附件缺失 "+frame.AssetSha256)).ToArray();
        return ReplayResourceResolver.Sprites(animation.ResourcePath,animation.FrameNames);
    }
    public void Dispose(){native.Dispose();active=previous;}
}
