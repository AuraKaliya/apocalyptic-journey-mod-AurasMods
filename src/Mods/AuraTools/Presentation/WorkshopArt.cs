using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Workshop;

namespace AuraTools.Presentation
{
    internal sealed partial class WorkshopPanel
    {
        private int frame, width = 16, height = 16;
        private uint brush = 0xDDA04EFF;

        private void DrawArt(List<ViewComponent> rows)
        {
            var pixels = draft!.Content.Art;
            rows.Add(Row("Dimensions", Input("Width", width.ToString(), "宽"), Input("Height", height.ToString(), "高"),
                Button("Resize", pixels == null ? "新建画布" : "调整尺寸")));
            if (pixels == null) return;
            if (pixels.Width < 1 || pixels.Width > 128 || pixels.Height < 1 || pixels.Height > 128 || pixels.Frames.Count == 0 ||
                pixels.Frames.Any(f => f.Rgba.Length != pixels.Width * pixels.Height * 4))
            { rows.Add(Label("InvalidFrames", "草稿像素数据不完整。")); rows.Add(Button("ResetCanvas", "新建空白画布")); return; }
            frame = Math.Max(0, Math.Min(frame, pixels.Frames.Count - 1));
            rows.Add(Label("Size", pixels.Width + " × " + pixels.Height + "　帧 " + (frame + 1) + " / " + pixels.Frames.Count));
            rows.Add(new ViewComponent("Paint", new PixelCanvas(pixels.Width, pixels.Height, pixels.Frames[frame].Rgba, brush), accessibleName: "绘制像素"));
            rows.Add(Input("Brush", brush.ToString("X8"), "画笔 RGBA"));
            rows.Add(Row("Palette", Button("White", "白色"), Button("Black", "黑色"), Button("Erase", "透明")));
            if (draft.Kind == WorkKind.PixelEmoji)
            {
                rows.Add(Row("FrameControls", Button("PreviousFrame", "上一帧", frame > 0),
                    Button("NextFrame", "下一帧", frame + 1 < pixels.Frames.Count),
                    Button("CopyFrame", "复制帧", pixels.Frames.Count < 24), Button("RemoveFrame", "移除帧", pixels.Frames.Count > 1)));
                rows.Add(Input("Duration", pixels.Frames[frame].DurationMs.ToString(), "帧时长（毫秒）"));
            }
            else rows.Add(Button("UseGameIcon", "改用游戏卡图"));
        }

        private Result<Unit> EditArt(string key, string value)
        {
            var c = draft!.Content;
            var art = c.Art;
            int limit = draft.Kind == WorkKind.Card ? 128 : 64;
            if (key == "Width" || key == "Height")
            {
                if (!int.TryParse(value, out int n) || n < 1 || n > limit) return Message("尺寸范围为 1–" + limit + "。");
                if (key == "Width") width = n; else height = n;
                return Refresh();
            }
            if (key == "Resize" || key == "ResetCanvas")
            {
                if (width < 1 || height < 1 || width > limit || height > limit) return Message("尺寸范围为 1–" + limit + "。");
                var resized = new PixelArt { Width = width, Height = height };
                if (key == "Resize" && art != null && art.Width > 0 && art.Height > 0 && art.Width <= 128 && art.Height <= 128 &&
                    art.Frames.Count > 0 && art.Frames.All(f => f.Rgba.Length == art.Width * art.Height * 4))
                {
                    foreach (var old in art.Frames)
                    {
                        var copy = new byte[width * height * 4];
                        for (int y = 0; y < Math.Min(height, art.Height); y++)
                            Buffer.BlockCopy(old.Rgba, y * art.Width * 4, copy, y * width * 4, Math.Min(width, art.Width) * 4);
                        resized.Frames.Add(new PixelFrame { Rgba = copy, DurationMs = old.DurationMs });
                    }
                }
                else resized.Frames.Add(new PixelFrame { Rgba = new byte[width * height * 4] });
                c.Art = resized; return Edited();
            }
            if (art == null || frame < 0 || frame >= art.Frames.Count) return Message("请先新建画布。");
            var current = art.Frames[frame];
            switch (key)
            {
                case "Brush":
                    if (value.Length != 8 || !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var entered))
                        return Message("请输入八位十六进制 RGBA，例如 FF8040FF。");
                    brush = entered; return Refresh();
                case "White": brush = 0xFFFFFFFF; return Refresh();
                case "Black": brush = 0x000000FF; return Refresh();
                case "Erase": brush = 0; return Refresh();
                case "PreviousFrame": if (frame > 0) frame--; return Refresh();
                case "NextFrame": if (frame + 1 < art.Frames.Count) frame++; return Refresh();
                case "CopyFrame":
                    if (art.Frames.Count >= 24 || draft.Kind != WorkKind.PixelEmoji) return Message("已达到帧数上限。");
                    art.Frames.Insert(++frame, new PixelFrame { Rgba = (byte[])current.Rgba.Clone(), DurationMs = current.DurationMs }); break;
                case "RemoveFrame":
                    if (art.Frames.Count <= 1) return Message("至少需要保留一帧。");
                    art.Frames.RemoveAt(frame); frame = Math.Min(frame, art.Frames.Count - 1); break;
                case "Duration":
                    if (!int.TryParse(value, out int duration) || duration < 40 || duration > 5000) return Message("帧时长范围为 40–5000 毫秒。");
                    current.DurationMs = duration; break;
                case "UseGameIcon": c.Art = null; frame = 0; break;
                case "Paint":
                    var offsets = new List<int>();
                    foreach (string item in value.Split(','))
                    {
                        if (!int.TryParse(item, out var pos) || pos < 0 || pos >= art.Width * art.Height) return Message("笔画超出画布。");
                        offsets.Add(pos * 4);
                    }
                    foreach (int p in offsets)
                    {
                        current.Rgba[p] = (byte)(brush >> 24); current.Rgba[p+1] = (byte)(brush >> 16);
                        current.Rgba[p+2] = (byte)(brush >> 8); current.Rgba[p+3] = (byte)brush;
                    }
                    break;
                default: return Message("该画布操作已失效。");
            }
            return Edited();
        }
    }
}
