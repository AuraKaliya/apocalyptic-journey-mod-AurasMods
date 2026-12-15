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
        private enum ArtTool { Brush, Fill, Move, Pick }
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

        private void DrawArt(List<ViewComponent> rows)
        {
            var art = draft!.Content.Art;
            if(draft.Kind==WorkKind.PixelEmoji)rows.Add(Row("History", Button("UndoArt", "撤销", editing?.CanUndo ?? history.CanUndo), Button("RedoArt", "重做", editing?.CanRedo ?? history.CanRedo)));
            if(draft.Kind==WorkKind.PixelEmoji)
                rows.Add(GuiControls.Switch("Advanced","高级制作",advanced,art==null||art.Width==24&&art.Height==24&&art.Frames.Count<=8));
            if(draft.Kind==WorkKind.Card)
            {
                rows.Add(GuiControls.Section("CanvasSize","画布尺寸"));
                rows.Add(GuiControls.Segments("Dimensions",GuiControls.Choice("Size64","64 × 64",art?.Width==64&&art.Height==64),
                    GuiControls.Choice("Size128","128 × 128",art?.Width==128&&art.Height==128)));
                if(workshop is IWorkshopImageFiles)rows.Add(Button("ImportImage","导入图片",choosing==null));
            }
            else if(advanced)rows.Add(Row("Dimensions", Input("Width", width.ToString(), "宽"), Input("Height", height.ToString(), "高"),
                Button("Resize", art == null ? "新建画布" : "调整尺寸")));
            if (art == null) return;
            if (!Editable(art, draft.Kind))
            { rows.Add(Label("InvalidFrames", "草稿像素数据不完整。")); rows.Add(Button("ResetCanvas", "新建空白画布")); return; }
            frame = Math.Max(0, Math.Min(frame, art.Frames.Count - 1));
            if(draft.Kind==WorkKind.PixelEmoji)rows.Add(Label("Size", art.Width + " × " + art.Height + "　帧 " + (frame + 1) + " / " + art.Frames.Count));
            var pixels = art.Frames[frame].Rgba;
            if (reference != null)
            {
                var layer = reference.Sample(art.Width, art.Height, scale, offsetX, offsetY);
                if (layer.IsSuccess) pixels = Composite(pixels, layer.Value, opacity);
                else rows.Add(Label("ReferenceError", layer.Error.Message));
            }
            var gesture = tool == ArtTool.Move ? PixelCanvasGesture.Move : tool is ArtTool.Fill or ArtTool.Pick ? PixelCanvasGesture.Point : PixelCanvasGesture.Brush;
            rows.Add(new ViewComponent("Paint", new PixelCanvas(art.Width, art.Height, pixels, brush, gesture,draft.Kind==WorkKind.Card?artViewport:null), accessibleName: "像素画布"));
            rows.Add(new ViewComponent("Swatches",new PixelCanvas(8,4,PaletteColors(),brush,PixelCanvasGesture.Point),accessibleName:"选择画笔颜色"));
            if(advanced&&draft.Kind==WorkKind.PixelEmoji)rows.Add(Input("Brush", brush.ToString("X8"), "画笔 RGBA"));
            rows.Add(GuiControls.Segments("Palette",GuiControls.Choice("Pencil","铅笔",tool==ArtTool.Brush),
                GuiControls.Choice("Flood","填充",tool==ArtTool.Fill),GuiControls.Choice("Picker","吸色",tool==ArtTool.Pick)));
            if(draft.Kind==WorkKind.Card)
            {
                rows.Add(GuiControls.TableRow("Ink",Button("Erase","橡皮"),Button("ExportPng","导出 PNG",workshop is IWorkshopImageFiles)));
                return;
            }
            rows.Add(GuiControls.TableRow("Ink",Button("White","白色"),Button("Black","黑色"),Button("Erase","橡皮")));
            if (workshop is IWorkshopImageFiles)
            {
                rows.Add(Row("Files", Button("ChooseReference", "选择参考图"), Button("ExportPng", "导出 PNG 序列")));
                if (reference != null)
                {
                    rows.Add(Row("Reference", Button("MoveReference", "拖动参考图", tool != ArtTool.Move), Button("CenterReference", "居中"), Button("RemoveReference", "移除参考图")));
                    rows.Add(Row("Placement", Input("ReferenceScale", scale.ToString(), "缩放 %"), Input("ReferenceOpacity", opacity.ToString(), "不透明度 %")));
                }
            }
            if (draft.Kind == WorkKind.PixelEmoji)
            {
                rows.Add(Row("FrameSelect", Button("PreviousFrame", "上一帧", frame > 0), Button("NextFrame", "下一帧", frame + 1 < art.Frames.Count),
                    Button("EarlierFrame", "向前移动", frame > 0), Button("LaterFrame", "向后移动", frame + 1 < art.Frames.Count)));
                rows.Add(Row("FrameEdit", Button("BlankFrame", "插入空白帧", art.Frames.Count < FrameLimit),
                    Button("CopyFrame", "复制帧", art.Frames.Count < FrameLimit), Button("RemoveFrame", "移除帧", art.Frames.Count > 1)));
                rows.Add(Row("Timing", Input("Duration", art.Frames[frame].DurationMs.ToString(), "帧时长（毫秒）"),
                    Button("Playback", art.PlayOnce ? "播放一次" : "循环播放")));
            }

        }

        // Source-over with straight alpha. Only the returned preview contains the reference image.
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
            {brush=palette[index];tool=ArtTool.Brush;return Refresh();}
            if(key=="Picker"){tool=ArtTool.Pick;return Refresh();}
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
                var next = new PixelArt { Width = width, Height = height, PlayOnce = art?.PlayOnce ?? false };
                if (keep)
                    foreach (var old in art!.Frames)
                    {
                        var copy = new byte[width * height * 4];
                        if(work.Kind==WorkKind.Card)
                        {
                            for(int y=0;y<height;y++)
                            for(int x=0;x<width;x++)
                                Buffer.BlockCopy(old.Rgba,((y*art.Height/height)*art.Width+x*art.Width/width)*4,copy,(y*width+x)*4,4);
                        }
                        else for (int y = 0; y < Math.Min(height, art.Height); y++)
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
                    brush = entered; return Refresh();
                case "Pencil": tool = ArtTool.Brush; return Refresh();
                case "Flood": tool = ArtTool.Fill; return Refresh();
                case "White": brush = 0xFFFFFFFF; return Refresh();
                case "Black": brush = 0x000000FF; return Refresh();
                case "Erase": brush = 0; tool = ArtTool.Brush; return Refresh();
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
                    if (!(workshop is IWorkshopImageFiles exporter)) return Message("图像文件服务尚未就绪。");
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
            if(tool==ArtTool.Pick){brush=ColorAt(positions.First());tool=ArtTool.Brush;return Refresh();}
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
            if (positions.All(n => ColorAt(n) == brush)) return Refresh();
            RememberArt(art);
            foreach (int n in positions)
            {
                int i = n * 4;
                rgba[i] = (byte)(brush >> 24); rgba[i + 1] = (byte)(brush >> 16);
                rgba[i + 2] = (byte)(brush >> 8); rgba[i + 3] = (byte)brush;
            }
            return Edited();
        }
    }
}
