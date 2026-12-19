using System;
using Aura.Core.Api.Workshop;

namespace Aura.Core.Workshop;

/// <summary>Bottom-left RGBA source. The returned frame is detached and uses the editor's top-left coordinates.</summary>
internal sealed class WorkshopRaster
{
    internal const int SourceLimit = 4096;
    private readonly int width, height;
    private readonly Func<int, int, uint> read;

    internal WorkshopRaster(int width, int height, Func<int, int, uint> read)
    {
        if (width is < 1 or > SourceLimit || height is < 1 or > SourceLimit)
            throw new ArgumentException("卡面尺寸无效或超过 4096 × 4096。");
        this.width = width;
        this.height = height;
        this.read = read;
    }

    // Weight RGB by visible coverage so hidden colors in transparent pixels cannot tint a contour.
    internal uint Sample(double u, double v)
    {
        double x = Math.Clamp(u * width - .5, 0, width - 1), y = Math.Clamp(v * height - .5, 0, height - 1);
        int x0 = (int)x, y0 = (int)y, x1 = Math.Min(width - 1, x0 + 1), y1 = Math.Min(height - 1, y0 + 1);
        double fx = x - x0, fy = y - y0, r = 0, g = 0, b = 0, a = 0;
        void Add(uint pixel, double weight)
        {
            double alpha = (pixel & 255) * weight;
            a += alpha;
            r += (pixel >> 24) * alpha;
            g += ((pixel >> 16) & 255) * alpha;
            b += ((pixel >> 8) & 255) * alpha;
        }
        Add(read(x0, y0), (1 - fx) * (1 - fy));
        Add(read(x1, y0), fx * (1 - fy));
        Add(read(x0, y1), (1 - fx) * fy);
        Add(read(x1, y1), fx * fy);
        return a <= 0 ? 0 : ((uint)Math.Round(r / a) << 24) | ((uint)Math.Round(g / a) << 16) |
            ((uint)Math.Round(b / a) << 8) | (uint)Math.Round(a);
    }

    internal byte[] Preview(int width,int height)
    {
        if (width is <1 or >256 || height is <1 or >256) throw new ArgumentOutOfRangeException();
        var pixels=new byte[width*height*4];
        for(int y=0;y<height;y++)
        for(int x=0;x<width;x++)
        {
            var c=Sample((x+.5)/width,1-(y+.5)/height);
            int i=(y*width+x)*4;
            pixels[i]=(byte)(c>>24);pixels[i+1]=(byte)(c>>16);pixels[i+2]=(byte)(c>>8);pixels[i+3]=(byte)c;
        }
        return pixels;
    }

    private static uint PaletteColor(uint rgba)
    {
        if ((rgba & 255) <= 76) return 0;
        int closest = int.MaxValue;
        uint selected = 0;
        var palette = WorkshopPalette.Colors;
        for (int i = 1; i < palette.Count; i++)
        {
            uint candidate = palette[i];
            int r = (int)(candidate >> 24) - (int)(rgba >> 24);
            int g = (int)((candidate >> 16) & 255) - (int)((rgba >> 16) & 255);
            int b = (int)((candidate >> 8) & 255) - (int)((rgba >> 8) & 255);
            int distance = r * r + g * g + b * b;
            if (distance >= closest) continue;
            selected = candidate;
            if (distance == 0) break;
            closest = distance;
        }
        return selected;
    }

    internal PixelArt Convert(int canvasWidth, int canvasHeight, ArtworkFit fit = ArtworkFit.Contain,
        int zoomPercent = 100, int offsetX = 0, int offsetY = 0)
    {
        if (canvasWidth is < 1 or > 128 || canvasHeight is < 1 or > 128 ||
            !Enum.IsDefined(typeof(ArtworkFit), fit) || zoomPercent is < 100 or > 800)
            throw new ArgumentException("画布尺寸、卡面布局或缩放超出范围。");

        double scaleX = (double)canvasWidth / width, scaleY = (double)canvasHeight / height;
        double scale = fit == ArtworkFit.Cover
            ? Math.Max(scaleX, scaleY) * zoomPercent / 100 : Math.Min(scaleX, scaleY);
        double w = fit == ArtworkFit.Stretch ? canvasWidth : scale * width;
        double h = fit == ArtworkFit.Stretch ? canvasHeight : scale * height;
        double dx = (canvasWidth - w) / 2, dy = (canvasHeight - h) / 2;
        double left = dx + Math.Clamp((double)offsetX, -Math.Abs(dx), Math.Abs(dx));
        double top = dy + Math.Clamp((double)offsetY, -Math.Abs(dy), Math.Abs(dy));
        var frame = new PixelFrame { Rgba = new byte[canvasWidth * canvasHeight * 4] };
        for (int y = 0; y < canvasHeight; y++)
        for (int x = 0; x < canvasWidth; x++)
        {
            double u = (x + .5 - left) / w, v = 1 - (y + .5 - top) / h;
            if (u < 0 || u >= 1 || v < 0 || v >= 1) continue;
            uint pixel = PaletteColor(Sample(u, v));
            int index = (y * canvasWidth + x) * 4;
            frame.Rgba[index] = (byte)(pixel >> 24);
            frame.Rgba[index + 1] = (byte)(pixel >> 16);
            frame.Rgba[index + 2] = (byte)(pixel >> 8);
            frame.Rgba[index + 3] = (byte)pixel;
        }
        return new PixelArt { Width = canvasWidth, Height = canvasHeight, Frames = { frame } };
    }
}
