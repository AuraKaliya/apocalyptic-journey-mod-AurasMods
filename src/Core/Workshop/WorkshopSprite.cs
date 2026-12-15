using System;
using System.Linq;
using UnityEngine;

namespace Aura.Core.Workshop;

/// <summary>Read an already leased sprite on the host thread. Its atlas can be rotated, tight or GPU-only.</summary>
internal static class WorkshopSprite
{
    internal static WorkshopRaster Read(Sprite sprite)
    {
        if (sprite == null || sprite.texture == null) throw new InvalidOperationException("卡图已释放。");
        int width = Mathf.CeilToInt(sprite.rect.width), height = Mathf.CeilToInt(sprite.rect.height);
        if (width is < 1 or > WorkshopRaster.SourceLimit || height is < 1 or > WorkshopRaster.SourceLimit)
            throw new ArgumentException("卡面尺寸无效或超过 4096 × 4096。");
        var uv = sprite.uv;
        var vertices = sprite.vertices;
        var indices = sprite.triangles;
        if (uv.Length < 3 || vertices.Length != uv.Length || indices.Length < 3 || indices.Length % 3 != 0 ||
            indices.Any(i => i >= uv.Length)) throw new ArgumentException("卡面图集坐标无效。");
        float minU = uv.Min(p => p.x), maxU = uv.Max(p => p.x), minV = uv.Min(p => p.y), maxV = uv.Max(p => p.y);
        if (maxU <= minU || maxV <= minV) throw new ArgumentException("卡面图集范围无效。");
        var region = ReadAtlas(sprite.texture, new Rect(minU, minV, maxU - minU, maxV - minV));
        float scale = sprite.pixelsPerUnit;
        var pivot = sprite.pivot;
        var positions = vertices.Select(v => v * scale + pivot).ToArray();
        var pixels = new uint[width * height];
        static float Cross(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

        // Restore logical sprite positions, including the transparent border outside a tight mesh.
        for (int triangle = 0; triangle < indices.Length; triangle += 3)
        {
            int ia = indices[triangle], ib = indices[triangle + 1], ic = indices[triangle + 2];
            var a = positions[ia];
            var b = positions[ib];
            var c = positions[ic];
            float area = Cross(b - a, c - a);
            if (Math.Abs(area) < .000001f) continue;
            int left = Math.Max(0, Mathf.FloorToInt(Math.Min(a.x, Math.Min(b.x, c.x))));
            int right = Math.Min(width, Mathf.CeilToInt(Math.Max(a.x, Math.Max(b.x, c.x))));
            int bottom = Math.Max(0, Mathf.FloorToInt(Math.Min(a.y, Math.Min(b.y, c.y))));
            int top = Math.Min(height, Mathf.CeilToInt(Math.Max(a.y, Math.Max(b.y, c.y))));
            for (int y = bottom; y < top; y++)
            for (int x = left; x < right; x++)
            {
                var offset = new Vector2(x + .5f, y + .5f) - a;
                float wb = Cross(offset, c - a) / area, wc = Cross(b - a, offset) / area, wa = 1 - wb - wc;
                if (wa < -.00001f || wb < -.00001f || wc < -.00001f) continue;
                var coord = uv[ia] * wa + uv[ib] * wb + uv[ic] * wc;
                pixels[y * width + x] = region.Sample((coord.x - minU) / (maxU - minU), (coord.y - minV) / (maxV - minV));
            }
        }
        return new WorkshopRaster(width, height, (x, y) => pixels[y * width + x]);
    }

    private static WorkshopRaster ReadAtlas(Texture source, Rect uv)
    {
        int width = Math.Clamp(Mathf.RoundToInt(source.width * uv.width), 1, WorkshopRaster.SourceLimit);
        int height = Math.Clamp(Mathf.RoundToInt(source.height * uv.height), 1, WorkshopRaster.SourceLimit);
        var previous = RenderTexture.active;
        bool previousSrgb = GL.sRGBWrite;
        RenderTexture? target = null;
        Texture2D? readable = null;
        try
        {
            target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear;
            Graphics.Blit(source, target, new Vector2(uv.width, uv.height), new Vector2(uv.x, uv.y));
            RenderTexture.active = target;
            readable = new Texture2D(width, height, TextureFormat.RGBA32, false);
            readable.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
            return ReadableCopy(readable);
        }
        finally
        {
            RenderTexture.active = previous;
            GL.sRGBWrite = previousSrgb;
            if (readable != null) UnityEngine.Object.Destroy(readable);
            if (target != null) RenderTexture.ReleaseTemporary(target);
        }
    }

    internal static WorkshopRaster ReadableCopy(Texture2D source)
    {
        int width = source.width, height = source.height;
        var pixels = source.GetPixels32();
        if (pixels.Length != width * height) throw new InvalidOperationException("无法读取卡面像素。");
        return new WorkshopRaster(width, height, (x, y) =>
        {
            var color = pixels[y * width + x];
            return ((uint)color.r << 24) | ((uint)color.g << 16) | ((uint)color.b << 8) | color.a;
        });
    }
}
