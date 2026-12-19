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

public sealed class ViewSequence
{
    public IReadOnlyList<ViewBitmap> Frames {get;}
    public IReadOnlyList<int> Durations {get;}
    public bool Loop {get;}
    public bool Hover {get;}
    public int LimitMs {get;}
    public ViewSequence(ViewBitmap[] frames,int[] durations,bool loop,bool hover=false,int limitMs=0)
    {
        if(frames.Length is 0 or >24||frames.Length!=durations.Length||Array.Exists(durations,t=>t<40||t>5000)||
            Array.Exists(frames,f=>f==null||f.Width!=frames[0].Width||f.Height!=frames[0].Height||f.Width>64||f.Height>64))
            throw new ArgumentException("Invalid preview frames.");
        Frames=Array.AsReadOnly((ViewBitmap[])frames.Clone());Durations=Array.AsReadOnly((int[])durations.Clone());
        Loop=loop;Hover=hover;LimitMs=Math.Max(0,limitMs);
    }
}
