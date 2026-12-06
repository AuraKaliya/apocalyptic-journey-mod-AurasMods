using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Aura.Core.Api.Workshop;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop.LegacyEditor;

internal static class LegacyEditorJson
{
    internal static readonly UTF8Encoding Utf8 = new(false, true);
    internal static readonly JsonLoadSettings LoadSettings = new() { DuplicatePropertyNameHandling=DuplicatePropertyNameHandling.Error };

    // The largest normal v5 graph contains 1024 nodes with three operands each, 4096 edges
    // and 128 groups. The full document can include another 1025 provenance rows and v1 rules.
    internal const int DocumentTokens = 300_000;
    internal const int EditorTokens = 12_288; // 4096 pending key-value pairs, 1024 selections, scroll and layout.
    internal const int ArchiveTokens = 1024; // 492 strings plus 42 six-element index arrays and their containers.

    private sealed class BoundedReader : JsonTextReader
    {
        private int remaining;

        internal BoundedReader(TextReader input, int depth, int tokenLimit) : base(input)
        {
            MaxDepth=depth;
            DateParseHandling=DateParseHandling.None;
            remaining=tokenLimit;
        }

        public override bool Read()
        {
            if (!base.Read()) return false;
            if (--remaining < 0) throw Bad("JSON 项目数量超过旧编辑器结构上限");
            return true;
        }
    }

    internal static JToken Parse(TextReader input, int depth, int tokenLimit)
    {
        using var json = new BoundedReader(input,depth,tokenLimit);
        var value = JToken.ReadFrom(json,LoadSettings);
        if (json.Read()) throw Bad("JSON 末尾还有其他内容");
        return value;
    }

    internal static JToken Parse(string text, int depth, int tokenLimit = DocumentTokens)
    {
        using var input = new StringReader(text);
        return Parse(input,depth,tokenLimit);
    }

    internal static InvalidDataException Bad(string part) => new InvalidDataException("旧编辑记录无效：" + part + "。");

    internal static JObject Object(JToken? value, string name) => value as JObject ?? throw Bad(name);

    internal static IReadOnlyList<string> Strings(JToken? value, int count, int length, string name)
    {
        if (value is not JArray items || items.Count > count) throw Bad(name);
        return Array.AsReadOnly(items.Select(item => String(item,length,name)).ToArray());
    }

    internal static string String(JToken? value, int maximum, string name)
    {
        if (value?.Type != JTokenType.String) throw Bad(name);
        string text = (string)value!;
        return text.Length <= maximum ? text : throw Bad(name);
    }

    internal static string Text(JObject value, string key, int limit, string fallback = "") =>
        value[key] == null ? fallback : String(value[key],limit,key);

    internal static long Integer(JToken? value, string name)
    {
        if (value?.Type != JTokenType.Integer ||
            !long.TryParse(value.ToString(Formatting.None),NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out long n)) throw Bad(name);
        return n;
    }

    internal static int Range(JObject value, string key, int fallback, int min, int max)
    {
        long n = value[key] == null ? fallback : Integer(value[key],key);
        return n >= min && n <= max ? (int)n : throw Bad(key);
    }

    internal static bool Flag(JObject value, string key, bool fallback = false) =>
        value[key] == null ? fallback : value[key]!.Type == JTokenType.Boolean ? (bool)value[key]! : throw Bad(key);

    internal static double Number(JToken? value, string key, double min, double max)
    {
        if (value?.Type is not (JTokenType.Float or JTokenType.Integer)) throw Bad(key);
        double n = (double)value!;
        return double.IsFinite(n) && n >= min && n <= max ? n : throw Bad(key);
    }

    internal static double Coordinate(JObject value, string key, double fallback, double min = -1000000, double max = 1000000) =>
        value[key] == null ? fallback : Number(value[key],key,min,max);

    private static IReadOnlyDictionary<string,double> Scroll(JToken? token, bool inner)
    {
        var result = new Dictionary<string,double>(StringComparer.Ordinal);
        if (token == null) return result;
        var obj = Object(token,inner ? "内部滚动区域" : "页面滚动区域");
        if (obj.Count > (inner ? 32 : 8)) throw Bad("滚动区域数量");
        foreach (var p in obj.Properties())
        {
            if (p.Name.Length>250 || !inner &&
                !int.TryParse(p.Name,NumberStyles.Integer,CultureInfo.InvariantCulture,out _)) throw Bad("滚动区域身份");
            result.Add(p.Name,Number(p.Value,p.Name,-1000000,1000000));
        }
        return result;
    }

    internal static LegacyCardEditorViewport View(JObject state)
    {
        var pixel = state["PixelView"] == null ? new JObject() : Object(state["PixelView"],"像素视口");
        var graph = state["GraphView"] == null || state["GraphView"]!.Type == JTokenType.Null ? new JObject() : Object(state["GraphView"],"节点目录视口");
        var typed = new Dictionary<string,string>(StringComparer.Ordinal);
        if (state["Inputs"] != null)
        {
            var pending = Object(state["Inputs"],"未提交输入");
            if (pending.Count>4096) throw Bad("未提交输入数量");
            foreach (var p in pending.Properties())
            {
                if (p.Name.Length>250) throw Bad("未提交输入标识");
                typed.Add(p.Name,String(p.Value,4096,p.Name));
            }
        }
        var page = Range(state,"Page",0,0,6);
        if (page is not (0 or 1 or 2 or 5 or 6)) throw Bad("页面");
        return new LegacyCardEditorViewport {
            Page=page, EditorPage=Range(state,"EditorPage",0,0,2),
            Selection=state["Selection"]==null ? Array.Empty<string>() : Strings(state["Selection"],1024,100,"节点选区"),
            PendingInputs=typed, ScrollPositions=Scroll(state["ScrollPositions"],false), InnerScrollPositions=Scroll(state["InnerScrollPositions"],true),
            GraphSearch=Text(graph,"Search",500), GraphCategory=Text(graph,"Category",100),
            CollapsedCategories=graph["CollapsedCategories"]==null ? Array.Empty<string>() : Strings(graph["CollapsedCategories"],32,100,"折叠的节点类别"),
            PaletteCollapsed=Flag(graph,"PaletteCollapsed"), InspectorCollapsed=Flag(graph,"InspectorCollapsed"),
            PixelZoom=Coordinate(pixel,"Zoom",1,.5,8), PixelPanX=Coordinate(pixel,"PanX",0), PixelPanY=Coordinate(pixel,"PanY",0),
            PixelTool=Range(pixel,"Tool",0,0,3), PixelColor=Range(pixel,"Color",2,0,31), PixelGrid=Flag(pixel,"Grid",true),
            GameArtwork=Flag(state,"GameArtwork"), ArtworkSelection=Text(state,"ArtworkSelection",500),
            LibrarySearch=Text(state,"LibrarySearch",500), LibraryTemplates=Flag(state,"LibraryTemplates")
        };
    }
}
