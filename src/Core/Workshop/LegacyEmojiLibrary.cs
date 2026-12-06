using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Workshop;
using Aura.Foundation.Storage;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop
{
    internal sealed partial class WorkshopService
    {
        // Palette version 1 of the 24 x 24 indexed image format. Its first row is the lower edge.
        private static readonly uint[] LegacyPalette =
        {
            0x00000000, 0x171820FF, 0xFFFFFFFF, 0xD9D6CFFF, 0x9B9A94FF, 0x606168FF, 0xB82E35FF, 0xE85A44FF,
            0xF38B3BFF, 0xF2B544FF, 0xF6DD6AFF, 0x9B5A37FF, 0x6A3C2AFF, 0xD6A06FFF, 0xECE0C5FF, 0x66762CFF,
            0x8FAA45FF, 0xBBD273FF, 0x2F6A50FF, 0x47A878FF, 0x78CFB1FF, 0x28506FFF, 0x3579A8FF, 0x62A9D1FF,
            0x9DD7E8FF, 0x313C87FF, 0x4D57B7FF, 0x777DDAFF, 0x59347CFF, 0x8652A1FF, 0xB879B4FF, 0xE7A9C5FF
        };
        internal static uint LegacyPixelColor(int index)=>index>=0&&index<LegacyPalette.Length?LegacyPalette[index]:
            throw new InvalidDataException("旧作品使用了未知的调色板索引。");

        private sealed partial class Api
        {
            public Result<IDisposable> ChooseLegacyEmojis(Action<Result<IReadOnlyList<LegacyEmojiDraft>>> completed) =>
                Pick("选择旧 PixelEmojiLibrary.json", "JSON\0*.json\0\0", "",
                    () => access.HasLocalPlayer ? Result<Unit>.Success(Unit.Value) :
                        Result<Unit>.Failure(CoreErrorCode.NotAuthorized, "请先载入本机作者。"), ReadOldEmojis, completed);

            private Result<IReadOnlyList<LegacyEmojiDraft>> ReadOldEmojis(string filename)
            {
                using var stream = File.OpenRead(filename);
                if (stream.Length > 8 * 1024 * 1024) throw new InvalidDataException("旧表情库超过 8 MB。");
                using var reader = new StreamReader(stream);
                using var json = new Newtonsoft.Json.JsonTextReader(reader) { MaxDepth = 24 };
                var root = JObject.Load(json);
                if (json.Read()) throw new InvalidDataException("表情库末尾还有其他数据。");
                if (root["data"] != null) { CheckVersion(root); root = root["data"] as JObject ?? throw new InvalidDataException("旧存储信封缺少作品表。"); }
                CheckVersion(root);
                if (!(root["items"] is JArray items) || items.Count > 256) throw new InvalidDataException("旧表情清单缺失或超过 256 项。");
                var list = new List<LegacyEmojiDraft>();
                var byId = new Dictionary<string, (long Modified, JObject Row)>(StringComparer.OrdinalIgnoreCase);
                foreach (var item in items)
                {
                    if (!(item is JObject row) || row["id"]?.Type != JTokenType.String || string.IsNullOrWhiteSpace((string?)row["id"]))
                    { list.Add(new LegacyEmojiDraft("未知作品", null, "缺少旧作品身份。")); continue; }
                    string id = ((string)row["id"]!).Trim();
                    long modified = row["modifiedUtcTicks"]?.Type == JTokenType.Integer && long.TryParse(row["modifiedUtcTicks"]!.ToString(), out long t) ? t : 0;
                    if (!byId.TryGetValue(id, out var prior) || modified > prior.Modified) byId[id] = (modified, row);
                }
                foreach (var item in byId.OrderByDescending(p => p.Value.Modified))
                {
                    var row = item.Value.Row;
                    string name = row["name"]?.Type == JTokenType.String ? ((string)row["name"]!).Trim() : "";
                    if (name == "") name = "未命名表情";
                    try
                    {
                        var art = DecodeOldEmoji(row);
                        string id = "legacy." + AtomicFileStore.Key(item.Key.ToUpperInvariant());
                        var draft = owner.OpenDraft(access, WorkKind.PixelEmoji, id, true);
                        if (!draft.IsSuccess) { list.Add(new LegacyEmojiDraft(name, null, draft.Error.Message + "　" + id)); continue; }
                        draft.Value.Content.Name = name.Length <= 32 ? name : name.Substring(0, 32);
                        draft.Value.Content.Art = art; list.Add(new LegacyEmojiDraft(draft.Value.Content.Name, draft.Value, ""));
                    }
                    catch (Exception ex) when (Recoverable(ex)) { list.Add(new LegacyEmojiDraft(name, null, ex.Message)); }
                }
                return Result<IReadOnlyList<LegacyEmojiDraft>>.Success(list.AsReadOnly());
            }
        }

        private static void CheckVersion(JObject row)
        {
            var token = row["schemaVersion"];
            if (token != null && (token.Type != JTokenType.Integer || !int.TryParse(token.ToString(), out int v) || v < 1 || v > 2))
                throw new InvalidDataException("旧表情库结构版本不受支持。");
        }
        private static PixelArt DecodeOldEmoji(JObject item)
        {
            const int side = 24;
            var palette = item["paletteVersion"];
            if (palette != null && (palette.Type != JTokenType.Integer || palette.ToString() != "1"))
                throw new InvalidDataException("不支持该作品的旧调色板。");
            var encoded = item["framesBase64"] as JArray;
            if (item["framesBase64"] != null && encoded == null) throw new InvalidDataException("旧帧表格式损坏。");
            IEnumerable<JToken> frames = encoded != null && encoded.Count > 0 ? encoded : new[] { item["pixelsBase64"] ?? JValue.CreateNull() };
            if (encoded != null && encoded.Count > 8) throw new InvalidDataException("旧作品超过八帧。");
            string? mode = item["playbackMode"]?.ToString();
            bool once = mode == "0" || string.Equals(mode, "Once", StringComparison.OrdinalIgnoreCase);
            var art = new PixelArt { Width = side, Height = side, PlayOnce = once };
            foreach (var frame in frames)
            {
                if (frame.Type != JTokenType.String || ((string)frame!).Length != 768) throw new InvalidDataException("旧帧数据不完整。");
                var source = Convert.FromBase64String((string)frame!);
                if (source.Length != side * side || source.Any(i => i >= LegacyPalette.Length)) throw new InvalidDataException("旧帧含未知颜色或错误的像素数。");
                var rgba = new byte[side * side * 4];
                for (int i = 0; i < source.Length; i++)
                {
                    uint color = LegacyPalette[source[i]];
                    int p = ((side - 1 - i / side) * side + i % side) * 4;
                    rgba[p] = (byte)(color >> 24); rgba[p + 1] = (byte)(color >> 16); rgba[p + 2] = (byte)(color >> 8); rgba[p + 3] = (byte)color;
                }
                art.Frames.Add(new PixelFrame { DurationMs = 200, Rgba = rgba });
            }
            return art;
        }
    }
}
