using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Aura.Core.Replay.LegacyV17.Contract;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Aura.Core.Replay.LegacyV17.Native;

internal sealed class ReplayAssetCacheV17 : IDisposable
{
    internal readonly V17NativeAssets Native=new();
    private readonly Dictionary<string, ReplayAssetV17> assets;
    private readonly Dictionary<string, Texture2D> textures = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Sprite> sprites = new(StringComparer.Ordinal);
    private Texture2D? whiteTexture;
    private Sprite? whiteSprite;

    internal ReplayAssetCacheV17(IEnumerable<ReplayAssetV17> values)
    {
        assets = (values ?? Array.Empty<ReplayAssetV17>())
            .Where(item => item != null && !string.IsNullOrWhiteSpace(item.Sha256))
            .GroupBy(item => item.Sha256, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Last(), StringComparer.OrdinalIgnoreCase);
    }

    internal Sprite? FullSprite(string sha256, float pixelsPerUnit)
    {
        var texture = Texture(sha256);
        if (texture == null) return null;
        var key = "full|" + sha256 + "|" + pixelsPerUnit;
        if (sprites.TryGetValue(key, out var cached)) return cached;
        var sprite = UnityEngine.Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height), new Vector2(0.5f, 0.5f), Math.Max(1f, pixelsPerUnit));
        sprites[key] = sprite;
        return sprite;
    }

    internal Sprite? Sprite(ReplaySpriteFrameV17 frame)
    {
        var texture = Texture(frame.AssetSha256);
        if (texture == null) return null;
        var key = "frame|" + frame.AssetSha256 + "|" + frame.RectX + "|" + frame.RectY
                  + "|" + frame.RectWidth + "|" + frame.RectHeight + "|"
                  + frame.PivotXQ16 + "|" + frame.PivotYQ16 + "|" + frame.PixelsPerUnitQ16 + "|"
                  + frame.Border.X + "|" + frame.Border.Y + "|" + frame.Border.Z + "|" + frame.Border.W;
        if (sprites.TryGetValue(key, out var cached)) return cached;
        var x = Mathf.Clamp(frame.RectX, 0, Math.Max(0, texture.width - 1));
        var y = Mathf.Clamp(frame.RectY, 0, Math.Max(0, texture.height - 1));
        var width = Mathf.Clamp(frame.RectWidth <= 0 ? texture.width : frame.RectWidth, 1, texture.width - x);
        var height = Mathf.Clamp(frame.RectHeight <= 0 ? texture.height : frame.RectHeight, 1, texture.height - y);
        var sprite = UnityEngine.Sprite.Create(
            texture,
            new Rect(x, y, width, height),
            new Vector2(ReplayPresentationPrimitivesV17.FromQ16(frame.PivotXQ16), ReplayPresentationPrimitivesV17.FromQ16(frame.PivotYQ16)),
            Math.Max(1f, ReplayPresentationPrimitivesV17.FromQ16(frame.PixelsPerUnitQ16)),
            0,
            SpriteMeshType.FullRect,
            new Vector4(
                ReplayPresentationPrimitivesV17.FromQ16(frame.Border.X),
                ReplayPresentationPrimitivesV17.FromQ16(frame.Border.Y),
                ReplayPresentationPrimitivesV17.FromQ16(frame.Border.Z),
                ReplayPresentationPrimitivesV17.FromQ16(frame.Border.W)));
        sprites[key] = sprite;
        return sprite;
    }

    internal Sprite WhiteSprite()
    {
        if (whiteSprite != null) return whiteSprite;
        whiteTexture = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        whiteTexture.SetPixel(0, 0, Color.white);
        whiteTexture.Apply(false, true);
        whiteSprite = UnityEngine.Sprite.Create(whiteTexture, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0.5f), 1f);
        sprites["white"] = whiteSprite;
        return whiteSprite;
    }

    internal byte[] Bytes(string sha256)
    {
        return assets.TryGetValue(sha256 ?? "", out var value) ? value.Payload ?? Array.Empty<byte>() : Array.Empty<byte>();
    }

    public void Dispose()
    {
        foreach (var sprite in sprites.Values.Where(item => item != null)) V17NativeResources.Retire(sprite);
        sprites.Clear();
        foreach (var texture in textures.Values.Where(item => item != null)) V17NativeResources.Retire(texture);
        textures.Clear();
        if (whiteTexture != null) V17NativeResources.Retire(whiteTexture);
        whiteTexture = null;
        whiteSprite = null;
        Native.Dispose();
    }

    internal Texture2D? Texture(string sha256)
    {
        if (string.IsNullOrWhiteSpace(sha256)) return null;
        if (textures.TryGetValue(sha256, out var cached)) return cached;
        var bytes = Bytes(sha256);
        if (bytes.Length == 0) return null;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        var method = typeof(ImageConversion).GetMethod(
            "LoadImage",
            new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });
        if (method?.Invoke(null, new object[] { texture, bytes, false }) is not true)
        {
            V17NativeResources.Retire(texture);
            return null;
        }
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;
        textures[sha256] = texture;
        return texture;
    }
}


internal sealed class ReplayEffectRuntimeV17 : IDisposable
{
    private readonly Transform parent;
    private readonly ReplayAssetCacheV17 assets;
    private readonly IReadOnlyDictionary<string, ReplayEffectDescriptorV17> descriptors;
    private readonly List<ActiveEffect> active = new();

    internal ReplayEffectRuntimeV17(
        Transform parent,
        ReplayAssetCacheV17 assets,
        IReadOnlyDictionary<string, ReplayEffectDescriptorV17> descriptors)
    {
        this.parent = parent;
        this.assets = assets;
        this.descriptors = descriptors;
    }

    internal void Play(
        ReplayPresentationMessageV17 message,
        Vector3 position,
        long logicalTicks)
    {
        if (!descriptors.TryGetValue(message.EffectDescriptorId ?? "", out var descriptor)) return;
        var nativeSpecs = ReplayNativeEffectCompatibilityApi.Resolve(descriptor.ResourcePath);
        var frames = descriptor.Frames.Select(assets.Sprite).Where(item => item != null).Select(item => item!).ToArray();
        if (frames.Length == 0 && !string.IsNullOrWhiteSpace(descriptor.ResourcePath))
            frames = ReplayResourceResolverV17.Sprites(descriptor.ResourcePath);
        GameObject root;
        SpriteRenderer? renderer = null;
        long nativeDuration = 0L;
        if (nativeSpecs.Count > 0)
        {
            root = new GameObject("ReplayNativeEffect:" + descriptor.DescriptorId);
            root.transform.SetParent(parent, false);
            root.layer = 30;
            foreach (var spec in nativeSpecs)
            {
                _ = ReplayNativePrefabInstanceV17.Clone(
                    spec.Prefab,
                    root.transform,
                    "ReplayNativeEffectPart:" + spec.EffectId);
                nativeDuration = Math.Max(nativeDuration, spec.DurationMicroseconds);
            }
        }
        else
        {
            if (frames.Length == 0)
                throw new InvalidOperationException("Replay native effect resource disappeared: " + descriptor.DescriptorId);
            root = new GameObject("ReplayEffect:" + descriptor.DescriptorId, typeof(SpriteRenderer));
            root.transform.SetParent(parent, false);
            root.layer = 30;
            renderer = root.GetComponent<SpriteRenderer>();
            renderer.sprite = frames[0];
            renderer.color = ReplayPresentationPrimitivesV17.Color(descriptor.Color);
            renderer.sortingOrder = 400;
        }
        root.transform.localPosition = new Vector3(position.x, position.y, -0.5f);
        active.Add(new ActiveEffect(
            root,
            renderer,
            frames,
            Math.Max(0.1f, ReplayPresentationPrimitivesV17.FromQ16(descriptor.FramesPerSecondQ16)),
            logicalTicks,
            logicalTicks + Math.Max(120_000, Math.Max(nativeDuration, Math.Max(descriptor.DurationTicks, message.DurationTicks)))));
    }

    internal void Tick(long logicalTicks)
    {
        foreach (var value in active.ToList())
        {
            if (logicalTicks >= value.End)
            {
                V17NativeResources.Retire(value.Root);
                active.Remove(value);
                continue;
            }
            var progress = (logicalTicks - value.Start) / (float)Math.Max(1, value.End - value.Start);
            if (value.Renderer != null && value.Frames.Length > 0)
            {
                var frame = (int)Math.Floor(
                    Math.Max(0L, logicalTicks - value.Start)
                    / (double)ReplayProtocolV17.TimebaseTicksPerSecond * value.FramesPerSecond);
                value.Renderer.sprite = value.Frames[Math.Min(value.Frames.Length - 1, Math.Max(0, frame))];
            }
            if (value.Renderer != null)
            {
                var color = value.Renderer.color;
                color.a = 1f - Mathf.Clamp01(progress);
                value.Renderer.color = color;
            }
        }
    }

    internal void Clear()
    {
        foreach (var value in active) if (value.Root != null) V17NativeResources.Retire(value.Root);
        active.Clear();
    }

    public void Dispose() => Clear();

    private sealed class ActiveEffect
    {
        internal ActiveEffect(
            GameObject root,
            SpriteRenderer? renderer,
            Sprite[] frames,
            float framesPerSecond,
            long start,
            long end)
        {
            Root = root;
            Renderer = renderer;
            Frames = frames;
            FramesPerSecond = framesPerSecond;
            Start = start;
            End = end;
        }
        internal GameObject Root { get; }
        internal SpriteRenderer? Renderer { get; }
        internal Sprite[] Frames { get; }
        internal float FramesPerSecond { get; }
        internal long Start { get; }
        internal long End { get; }
    }
}
