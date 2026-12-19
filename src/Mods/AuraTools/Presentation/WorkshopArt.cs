using Aura.Core.Api.GUI;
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
        private enum ArtTool { Brush, Fill, Move, Pick, Eraser, Pan, Select, Translate }
        private ArtTool previousTool;
        private readonly List<uint> recentColors=new();
        private uint Ink => tool==ArtTool.Eraser?0:brush;
        private void SelectColor(uint rgba,ArtTool next)
        {
            brush=rgba;
            tool=next;
            if(draft==null)return;
            recentColors.Remove(rgba);
            recentColors.Insert(0,rgba);
            if(recentColors.Count>8)recentColors.RemoveAt(8);
        }
        private static readonly uint[] palette=WorkshopPalette.Colors.ToArray();
        private readonly PixelCanvasViewport artViewport=new();
        private bool advanced;
        private int FrameLimit => advanced?24:8;
        private static byte[] PaletteColors()=>palette.SelectMany(color=>new[]{
            (byte)(color>>24),(byte)(color>>16),(byte)(color>>8),(byte)color}).ToArray();
        private readonly WorkshopArtHistory history = new WorkshopArtHistory();
        private int frame, width = 16, height = 16;
        private uint brush = palette[9];
        private ArtTool tool;
        private IWorkshopReferenceImage? reference;
        private IDisposable? choosing;
        private int offsetX, offsetY, scale = 100, opacity = 45;

        private void RememberArt(PixelArt? art)
        {
            if (editing == null) history.Save(art,frame);
        }

        private void ResetArtEditor()
        {
            imageRequest++;
            ResetPaintingPrompt();
            recentColors.Clear();brush=palette[9];previousTool=ArtTool.Brush;
            choosing?.Dispose(); choosing = null;
            reference?.Dispose(); reference = null;
            artViewport.Reset();
            history.Clear(); frame = offsetX = offsetY = 0; scale = 100; opacity = 45; tool = ArtTool.Brush;
        }

        private static bool Editable(PixelArt art, WorkKind kind)
        {
            int max = kind == WorkKind.Card ? 128 : 64;
            return art.Width >= 1 && art.Width <= max && art.Height >= 1 && art.Height <= max &&
                art.Frames != null && art.Frames.Count >= 1 && art.Frames.Count <= (kind == WorkKind.Card ? 1 : 24) &&
                art.Frames.All(f => f?.Rgba?.Length == art.Width * art.Height * 4);
        }

        private static byte[] Composite(byte[] ink, byte[] layer, int percent)
        {
            var rgba = new byte[ink.Length];
            for (int p = 0; p < rgba.Length; p += 4)
            {
                int front = ink[p + 3], behind = layer[p + 3] * percent * (255 - front);
                int alpha = front * 25500 + behind;
                rgba[p + 3] = (byte)((alpha + 12750) / 25500);
                if (alpha == 0) continue;
                for (int channel = 0; channel < 3; channel++)
                    rgba[p + channel] = (byte)(((long)ink[p + channel] * front * 25500 + (long)layer[p + channel] * behind + alpha / 2) / alpha);
            }
            return rgba;
        }

        private Result<Unit> EditArt(string key, string value)
        {
            var work = draft!;
            var art = work.Content.Art;
            int limit = work.Kind == WorkKind.Card ? 128 : 64;
            if(key=="Advanced"){advanced=!advanced;return Refresh();}
            if(key=="Swatches"&&int.TryParse(value,out int index)&&index>=0&&index<palette.Length)
            {SelectColor(palette[index],tool==ArtTool.Fill?ArtTool.Fill:ArtTool.Brush);return Refresh();}
            if(key=="Picker")
            {
                if(tool!=ArtTool.Pick)previousTool=tool;
                tool=ArtTool.Pick;
                return Refresh();
            }
            if (key == "UndoArt" || key == "RedoArt")
            {
                if (editing != null) return MoveWorkHistory(key == "RedoArt");
                if (!history.Restore(work.Content, ref frame, key == "RedoArt")) return Refresh();
                width = work.Content.Art?.Width ?? width; height = work.Content.Art?.Height ?? height; return Edited();
            }
            if (key == "Width" || key == "Height")
            {
                if (!int.TryParse(value, out int n) || n < 1 || n > limit) return Message("尺寸范围为 1–" + limit + "。");
                if (key == "Width") width = n; else height = n; return Refresh();
            }
            if (key == "Resize" || key == "ResetCanvas")
            {
                if (width < 1 || height < 1 || width > limit || height > limit) return Message("尺寸范围为 1–" + limit + "。");
                bool keep = art != null && Editable(art, work.Kind) && key == "Resize";
                if (keep && width == art!.Width && height == art.Height) return Refresh();
                if (art == null || Editable(art, work.Kind)) RememberArt(art); else history.Clear();
                var next = new PixelArt { Width = width, Height = height, PlayOnce = art?.PlayOnce ?? false, Source=keep?art!.Source:"original" };
                if (keep)
                    foreach (var old in art!.Frames)
                    {
                        var copy = new byte[width * height * 4];
                        // Emoji frames retain their top-left origin. Card reduction is handled by ChangeCanvasSize.
                        for (int y = 0; y < Math.Min(height, art.Height); y++)
                            Buffer.BlockCopy(old.Rgba, y * art.Width * 4, copy, y * width * 4, Math.Min(width, art.Width) * 4);
                        next.Frames.Add(new PixelFrame { Rgba = copy, DurationMs = old.DurationMs });
                    }
                else { next.Frames.Add(new PixelFrame { Rgba = new byte[width * height * 4] }); frame = 0; }
                work.Content.Art = next; return Edited();
            }
            if (art == null || !Editable(art, work.Kind) || frame < 0 || frame >= art.Frames.Count) return Message("请先选定有效画布。");
            var current = art.Frames[frame];
            switch (key)
            {
                case "Brush":
                    if (value.Length != 8 || !uint.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var entered))
                        return Message("请输入八位十六进制 RGBA，例如 FF8040FF。");
                    SelectColor(entered,ArtTool.Brush); return Refresh();
                case "Pencil": tool = ArtTool.Brush; return Refresh();
                case "Flood": tool = ArtTool.Fill; return Refresh();
                case "White": SelectColor(0xFFFFFFFF,ArtTool.Brush); return Refresh();
                case "Black": SelectColor(0x000000FF,ArtTool.Brush); return Refresh();
                case "Erase": tool = ArtTool.Eraser; return Refresh();
                case "PreviousFrame": if (frame > 0) frame--; return Refresh();
                case "NextFrame": if (frame + 1 < art.Frames.Count) frame++; return Refresh();
                case "EarlierFrame": case "LaterFrame":
                    int dest = frame + (key == "EarlierFrame" ? -1 : 1);
                    if (dest < 0 || dest >= art.Frames.Count) return Refresh();
                    RememberArt(art); art.Frames.RemoveAt(frame); art.Frames.Insert(dest, current); frame = dest; break;
                case "BlankFrame": case "CopyFrame":
                    if (art.Frames.Count >= FrameLimit || work.Kind != WorkKind.PixelEmoji) return Message("已达到帧数上限。");
                    RememberArt(art);
                    art.Frames.Insert(++frame, new PixelFrame { Rgba = key == "BlankFrame" ? new byte[current.Rgba.Length] :
                        (byte[])current.Rgba.Clone(), DurationMs = current.DurationMs }); break;
                case "RemoveFrame":
                    if (art.Frames.Count <= 1) return Message("至少需要保留一帧。");
                    RememberArt(art); art.Frames.RemoveAt(frame); frame = Math.Min(frame, art.Frames.Count - 1); break;
                case "Duration":
                    if (!int.TryParse(value, out int duration) || duration < 40 || duration > 5000) return Message("帧时长范围为 40–5000 毫秒。");
                    if (current.DurationMs == duration) return Refresh();
                    RememberArt(art); current.DurationMs = duration; break;
                case "Playback": RememberArt(art); art.PlayOnce = !art.PlayOnce; break;

                case "ChooseReference":
                    if (!(workshop is IWorkshopImageFiles images)) return Message("图像文件服务尚未就绪。");
                    var selected = images.ChooseReference(work, result =>
                    {
                        choosing = null;
                        if (!result.IsSuccess) { Fault(result.Error); return; }
                        if (draft == null || !draft.Resource.Equals(work.Resource)) { result.Value.Dispose(); return; }
                        reference?.Dispose(); reference = result.Value; offsetX = offsetY = 0; scale = 100; opacity = 45; tool = ArtTool.Move;
                        Message("参考图已居中，可拖动定位。");
                    });
                    if (!selected.IsSuccess) return Fault(selected.Error);
                    choosing = selected.Value; return Message("请选择 PNG 或 JPEG。");
                case "RemoveReference": reference?.Dispose(); reference = null; tool = ArtTool.Brush; return Refresh();
                case "CenterReference": offsetX = offsetY = 0; return Refresh();
                case "MoveReference": tool = reference == null ? ArtTool.Brush : ArtTool.Move; return Refresh();
                case "ReferenceScale": case "ReferenceOpacity":
                    bool zoom = key == "ReferenceScale";
                    if (!int.TryParse(value, out int setting) || setting < (zoom ? 1 : 10) || setting > (zoom ? 100 : 80))
                        return Message(zoom ? "参考图缩放范围为 1–100%。" : "参考图不透明度范围为 10–80%。");
                    if (zoom) scale = setting; else opacity = setting; return Refresh();
                case "ExportPng":
                    if ((imageFiles??workshop as IWorkshopImageFiles) is not {} exporter) return Message("图像文件服务尚未就绪。");
                    var output = exporter.ExportFrames(work);
                    return output.IsSuccess ? Message("PNG 已导出至 " + output.Value) : Fault(output.Error);
                case "Paint":
                    return Paint(art, current, value);
                default: return Message("该画布操作已失效。");
            }
            return Edited();
        }

        private Result<Unit> Paint(PixelArt art, PixelFrame current, string value)
        {
            string[] parts = value.Split(',');
            if (tool == ArtTool.Move)
            {
                if (reference != null && parts.Length == 2 && int.TryParse(parts[0], out int dx) && int.TryParse(parts[1], out int dy))
                { offsetX = Math.Max(-8192, Math.Min(8192, offsetX + dx)); offsetY = Math.Max(-8192, Math.Min(8192, offsetY + dy)); }
                return Refresh();
            }
            var positions = new HashSet<int>();
            foreach (string item in parts)
            {
                if (!int.TryParse(item, out int n) || n < 0 || n >= art.Width * art.Height) return Message("笔画超出画布。");
                positions.Add(n);
            }
            var rgba = current.Rgba;
            uint ColorAt(int n)
            {
                int i = n * 4;
                return ((uint)rgba[i] << 24) | ((uint)rgba[i + 1] << 16) | ((uint)rgba[i + 2] << 8) | rgba[i + 3];
            }
            if(tool==ArtTool.Pan)return Refresh();
            if(tool==ArtTool.Pick)
            {
                SelectColor(ColorAt(positions.First()),previousTool);
                return Refresh();
            }
            if (tool == ArtTool.Fill)
            {
                if (positions.Count != 1) return Message("请选择一个填充起点。");
                int first = positions.First(); uint match = ColorAt(first);
                if (match == brush) return Refresh();
                var queue = new Queue<int>(); queue.Enqueue(first);
                void Visit(int next) { if (ColorAt(next) == match && positions.Add(next)) queue.Enqueue(next); }
                while (queue.Count > 0)
                {
                    int p = queue.Dequeue();
                    if (p % art.Width > 0) Visit(p - 1);
                    if (p % art.Width + 1 < art.Width) Visit(p + 1);
                    if (p >= art.Width) Visit(p - art.Width);
                    if (p + art.Width < art.Width * art.Height) Visit(p + art.Width);
                }
            }
            uint ink=Ink;
            if (positions.All(n => ColorAt(n) == ink)) return Refresh();
            RememberArt(art);
            foreach (int n in positions)
            {
                int i = n * 4;
                rgba[i] = (byte)(ink >> 24); rgba[i + 1] = (byte)(ink >> 16);
                rgba[i + 2] = (byte)(ink >> 8); rgba[i + 3] = (byte)ink;
            }
            return Edited();
        }
    }
}
