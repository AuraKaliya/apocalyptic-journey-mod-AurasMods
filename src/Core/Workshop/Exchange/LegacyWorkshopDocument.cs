using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Aura.Core.Api.Workshop;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Workshop.Graph;

internal static partial class LegacyWorkshopBlueprint
{
    internal static WorkContent ReadDocument(JObject originalDocument)
    {
        var raw=originalDocument;
        if(Text(raw,"Format","")!="AuraTools.CustomCard")throw new InvalidDataException("不是原 AuraTools 自制卡作品。");
        int version=WorkFormat.Integer(raw,"SchemaVersion");
        if(version is <1 or >5)throw new InvalidDataException("未支持的旧作品版本 "+version);
        if(!BlueprintPalette.Identifier(Text(raw,"Id","")))throw new InvalidDataException("缺少原作品身份。");
        var regular=(JObject)raw.DeepClone();
        foreach(string key in new[]{"LegacyBackup","BlueprintV2Backup"})
        {
            if(Encoding.UTF8.GetByteCount(Text(raw,key,""))>2*1024*1024)throw new InvalidDataException("内嵌旧原稿超过 2 MiB。");
            regular.Remove(key);
        }
        if(Encoding.UTF8.GetByteCount(regular.ToString(Formatting.None))>4*1024*1024)throw new InvalidDataException("旧作品正文超过 4 MiB。");
        var content=new WorkContent{Name=Text(raw,"Name","未命名魔法"),Note=Text(raw,"Note",""),Cost=Number(raw,"Cost",1),
            Rarity=Number(raw,"Rarity",1),Burnout=Flag(raw,"Burnout",false),Retain=Flag(raw,"Retain",false)};
        ReadReferences(raw["References"],content);
        if(raw["MigrationReview"] is JToken review)
        {
            if(review is not JArray list||list.Count>2048||list.Any(x=>x.Type!=JTokenType.String||x.Value<string>()!.Length>4096))
                throw new InvalidDataException("旧作品的修订说明损坏。");
            content.ImportReview.AddRange(list.Select(x=>x.Value<string>()!));
        }
        if(version==1)
        {
            if(raw["Rules"] is not JArray rules||rules.Count>12)throw new InvalidDataException("版本 1 作品的原规则清单无效。");
            var keys=new HashSet<string>(StringComparer.Ordinal);
            foreach(var rule in rules.Children<JObject>())
            {
                KnownIds(rule,keys);
                if(rule["Blocks"] is not JArray)throw new InvalidDataException("原规则缺少步骤清单。");
            }
            if(rules.OfType<JObject>().Count()!=rules.Count)throw new InvalidDataException("原规则不是有效对象。");
            var program=rules.ToObject<List<CustomCardRule>>(Reader())??throw new InvalidDataException("无法还原原规则。");
            var graph=LegacyGraphUpgrade.FromProgram(program,content.ImportReview);
            LegacyGraphUpgrade.UpgradeGraph(graph,content.ImportReview);
            content.Blueprint=ConvertGraph(graph,regular,keys);
        }
        else
        {
            if(raw["Rules"] is not (null or {Type:JTokenType.Null})||raw["Graph"] is not JObject graph)
                throw new InvalidDataException("旧作品有多个逻辑来源或没有原蓝图。");
            content.Blueprint=ReadGraph(graph,version,content.ImportReview);
        }
        content.Blueprint.Targeted=Flag(raw,"Targeted",true);
        ReadArt(raw,version,content);
        var description=BlueprintPalette.Compile(content.Blueprint,id=>id);
        content.Description=description.Success?LegacyCardDescription.DescribeRules(description.Program):"效果尚未完成";
        var names=content.OriginalReferences.Where(r=>r.Kind=="State"&&!string.IsNullOrWhiteSpace(r.Name))
            .ToDictionary(r=>r.Id,r=>r.Name,StringComparer.Ordinal);
        if(names.Count>0)content.Description=Regex.Replace(content.Description,"「([^「」]{1,500})」",
            m=>names.TryGetValue(m.Groups[1].Value,out var name)?"「"+name+"」":m.Value);
        return content;
    }
    private static void KnownIds(JObject row,ISet<string> ids)
    {
        string id=Text(row,"Id","");
        if(!BlueprintPalette.Identifier(id)||!ids.Add(id))throw new InvalidDataException("旧规则或步骤身份缺失或重复。");
        foreach(string key in new[]{"Blocks","Then","Else"})
            if(row[key] is JToken branch)
            {
                if(branch is not JArray list||list.Count>1024||list.OfType<JObject>().Count()!=list.Count)throw new InvalidDataException("旧规则的子步骤损坏。");
                foreach(var child in list.Cast<JObject>())KnownIds(child,ids);
            }
    }
    private static string Text(JObject row,string key,string fallback)=>row[key]==null?fallback:WorkFormat.RequiredText(row,key);
    private static int Number(JObject row,string key,int fallback)=>row[key]==null?fallback:WorkFormat.Integer(row,key);
    private static bool Flag(JObject row,string key,bool fallback)=>row[key]==null?fallback:row[key]!.Type==JTokenType.Boolean?(bool)row[key]!:throw new InvalidDataException("旧布尔字段损坏 "+key);
    private static void ReadReferences(JToken? token,WorkContent content)
    {
        if(token==null||token.Type==JTokenType.Null)return;
        if(token is not JArray items||items.Count>1025)throw new InvalidDataException("旧资源参考清单损坏。");
        var seen=new HashSet<(string,string)>();
        foreach(var value in items)
        {
            if(value is not JObject row)throw new InvalidDataException("旧资源参考条目损坏。");
            var kind=Text(row,"Kind","State");string id=Text(row,"Id","");
            if(kind is not ("State" or "Artwork")||string.IsNullOrWhiteSpace(id)||id.Length>500||!seen.Add((kind,id))||
                Text(row,"Name","").Length>500||Text(row,"OwnerId","").Length>200||Text(row,"OwnerName","").Length>500||Text(row,"ObservedVersion","").Length>100)
                throw new InvalidDataException("旧资源参考身份、名称或版本损坏。");
            content.OriginalReferences.Add(new OriginalWorkReference{Kind=kind,Id=id,Name=Text(row,"Name",""),
                OwnerId=Text(row,"OwnerId",""),OwnerName=Text(row,"OwnerName",""),ObservedVersion=Text(row,"ObservedVersion","")});
        }
    }
    private static void ReadArt(JObject raw,int schema,WorkContent content)
    {
        if(raw["Artwork"]==null&&schema<5){content.GameIcon="Icon/Card/元素升华";return;}
        var art=raw["Artwork"]==null?new JObject():raw["Artwork"] as JObject??throw new InvalidDataException("旧作品的卡面损坏。");
        int side=Number(art,"Size",64);
        if(side is not (64 or 128)&&!(schema<5&&side==32))throw new InvalidDataException("旧卡面尺寸不受支持。");
        byte[] pixels=art["Pixels"]==null?new byte[64*64]:Convert.FromBase64String(Text(art,"Pixels",""));
        if(pixels.Length!=side*side||pixels.Any(c=>c>31))throw new InvalidDataException("旧像素卡面的尺寸或颜色编号损坏。");
        string icon=Text(art,"TemplateIcon",schema<5?"Icon/Card/元素升华":"");
        if(icon.Length>500)throw new InvalidDataException("旧卡图模板地址过长。");
        bool usePixels=Flag(art,"UsePixels",schema>=5);
        if(!usePixels)content.GameIcon=icon.Length>0?icon:"Icon/Card/元素升华";
        int output=side==32?64:side;
        var rgba=new byte[output*output*4];
        for(int y=0;y<output;y++)for(int x=0;x<output;x++)
        {
            uint color=WorkshopService.LegacyPixelColor(pixels[((output-1-y)*side/output)*side+x*side/output]);int i=4*(y*output+x);
            rgba[i]=(byte)(color>>24);rgba[i+1]=(byte)(color>>16);rgba[i+2]=(byte)(color>>8);rgba[i+3]=(byte)color;
        }
        var canvas=new PixelArt{Width=output,Height=output,Frames=new List<PixelFrame>{new PixelFrame{Rgba=rgba}}};
        if(usePixels)content.Art=canvas;
        else content.InactiveCanvas=canvas;
    }
}
