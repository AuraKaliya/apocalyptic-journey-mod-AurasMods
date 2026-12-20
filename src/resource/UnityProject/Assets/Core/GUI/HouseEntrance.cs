#nullable enable
using System;

namespace Aura.Core.Api.Presentation
{
    /// <summary>Each anchor is relative to a native parallax layer, in scene units.</summary>
    public enum HouseAnchor { Shore, Gate }

    public sealed class HouseEntrance : IEquatable<HouseEntrance>
    {
        public HouseAnchor Anchor {get;}
        public string Atlas {get;}
        public int Columns {get;}
        public int Frames {get;}
        public int FrameMilliseconds {get;}
        public int Left {get;}
        public int Right {get;}
        public int Bottom {get;}
        public int Width {get;}
        public HouseEntrance(HouseAnchor anchor,string atlas,int columns,int frames,int frameMilliseconds,
            int left,int right,int bottom,int width)
        {
            Anchor=anchor;Atlas=atlas;Columns=columns;Frames=frames;FrameMilliseconds=frameMilliseconds;
            Left=left;Right=right;Bottom=bottom;Width=width;
        }

        public bool Equals(HouseEntrance? other)=>other!=null&&Anchor==other.Anchor&&Atlas==other.Atlas&&
            Columns==other.Columns&&Frames==other.Frames&&FrameMilliseconds==other.FrameMilliseconds&&
            Left==other.Left&&Right==other.Right&&Bottom==other.Bottom&&Width==other.Width;
        public override bool Equals(object? other)=>Equals(other as HouseEntrance);
        public override int GetHashCode()=>HashCode.Combine(Anchor,Atlas,Columns,Frames,Left,Right,Bottom,Width);
    }
}
