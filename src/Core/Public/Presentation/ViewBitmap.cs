using System;
using System.Collections.Generic;

namespace Aura.Core.Api.Presentation;

/// <summary>A read-only RGBA8 picture, with the first row at the bottom. Width and height must be positive and at most 1920 by 1080.</summary>
public sealed class ViewBitmap
{
    public int Width { get; }
    public int Height { get; }
    public IReadOnlyList<byte> Rgba { get; }
    internal byte[] Bytes { get; }
    public ViewBitmap(int width, int height, byte[] rgba) : this(width, height, rgba, true) { }
    internal ViewBitmap(int width, int height, byte[] rgba, bool copy)
    {
        if (width < 1 || width > 1920 || height < 1 || height > 1080 || rgba == null || rgba.Length != width * height * 4)
            throw new ArgumentException("Invalid read-only RGBA bitmap dimensions.");
        Width = width; Height = height;
        Bytes = copy ? (byte[])rgba.Clone() : rgba;
        Rgba = Array.AsReadOnly(Bytes);
    }
}
