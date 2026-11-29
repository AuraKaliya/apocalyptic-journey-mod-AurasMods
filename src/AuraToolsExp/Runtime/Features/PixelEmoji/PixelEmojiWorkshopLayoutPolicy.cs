using System;

namespace AuraToolsExp.Dll.Features.PixelEmoji;

internal readonly struct PixelEmojiWorkshopLayoutMetrics
{
    internal PixelEmojiWorkshopLayoutMetrics(bool drawer, float inspector, float region, float stageHeight, float canvas, float filmstrip)
    { Drawer=drawer; InspectorWidth=inspector; CanvasRegionWidth=region; StageHeight=stageHeight; CanvasSize=canvas; FilmstripHeight=filmstrip; }
    internal bool Drawer { get; }
    internal float InspectorWidth { get; }
    internal float CanvasRegionWidth { get; }
    internal float StageHeight { get; }
    internal float CanvasSize { get; }
    internal float FilmstripHeight { get; }
}

internal static class PixelEmojiWorkshopLayoutPolicy
{
    internal const float ColumnGap=16;
    internal static PixelEmojiWorkshopLayoutMetrics Resolve(float width, float height, float physicalScale=1)
    {
        width=Math.Max(1,width);height=Math.Max(1,height);physicalScale=Math.Max(.1f,physicalScale);
        bool drawer=width<960;
        float inspector=Math.Min(width,Math.Max(280,Math.Min(336,width*.23f)));
        float region=drawer?width:Math.Max(1,width-inspector-ColumnGap);
        float filmstrip=height<560?104:112;
        float stage=Math.Max(1,height-filmstrip-12);
        float budget=Math.Max(1,Math.Min(region-24,stage-24));
        float canvas=Math.Max(1,24*(float)Math.Floor(budget*physicalScale/24))/physicalScale;
        return new PixelEmojiWorkshopLayoutMetrics(drawer,inspector,region,stage,canvas,filmstrip);
    }
}
