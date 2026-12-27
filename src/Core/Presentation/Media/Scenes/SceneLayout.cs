using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Presentation;
using Newtonsoft.Json;

namespace Aura.Core.Presentation.Media;

// Only the native adapters below can locate objects. The personal setting contains integers in template order.
internal static class SceneLayout
{
    internal static string[] Paths(NativeScene scene,string key)=>(scene,key) switch
    {
        (NativeScene.Shop,"Keeper")=>new[]{"Content/Charactor","live2d"},
        (NativeScene.Shop,"Shelves")=>new[]{"Content/List View Custom"},
        (NativeScene.Shop,"Bag")=>new[]{"Content/Backpack"},
        (NativeScene.Shop,"Refresh")=>new[]{"Content/Refresh"},
        (NativeScene.Rest,"Party")=>new[]{"Content/RoleList"},
        (NativeScene.Rest,"Visitor")=>new[]{"Content/CloseRole"},
        (NativeScene.Rest,"Emoji")=>new[]{"Content/EmojiPanelUI"},
        (NativeScene.Preparation,"Sky")=>new[]{"BackList/Cloud"},
        (NativeScene.Preparation,"Pillars")=>new[]{"BackList/PillarList"},
        (NativeScene.Preparation,"Statue")=>new[]{"ForeBack/Statue"},
        (NativeScene.Preparation,"Mountain")=>new[]{"ForeBack/mountain"},
        (NativeScene.Preparation,"Fish")=>new[]{"ForeBack/fish"},
        (NativeScene.Preparation,"Party")=>new[]{"Content/1P","Content/2P","Content/3P","Content/4P"},
        _=>Array.Empty<string>()
    };
    internal static SceneTemplate Native(NativeScene scene)=>scene switch
    {
        NativeScene.Shop=>new(scene,"",new("Keeper","店主",0,0),new("Shelves","货架",0,0),new("Bag","背包",0,0),new("Refresh","刷新",0,0)),
        NativeScene.Rest=>new(scene,"",new("Party","队伍",0,0),new("Visitor","来客",0,0),new("Emoji","表情",0,0)),
        NativeScene.Preparation=>new(scene,"",new("Sky","云层",0,0),new("Pillars","石柱",0,0),new("Statue","雕像",0,0),new("Mountain","远山",0,0),new("Fish","游鱼",0,0),new("Party","队伍",0,0)),
        _=>throw new ArgumentOutOfRangeException(nameof(scene))
    };
    internal static bool Complete(SceneTemplate t)=>t.Components.Count==Native(t.Scene).Components.Count;

    internal static bool Valid(SceneTemplate t)=>t!=null&&!string.IsNullOrWhiteSpace(t.Title)&&t.Title.Length<=12&&
        t.Components.Count is >=2 and <=6&&t.Components.All(c=>c!=null&&Paths(t.Scene,c.Key).Length>0&&
        !string.IsNullOrWhiteSpace(c.Title)&&c.Title.Length<=12&&InRange(c.Key,c.X,c.Y,c.Scale))&&
        t.Components.Select(c=>c.Key).Distinct().Count()==t.Components.Count;
    internal static (int X,int Y,int Low,int High) Limits(string key)=>key switch
    {
        "Refresh"=>(135,50,85,110),
        "Bag" or "Shelves" or "Emoji" or "Party"=>(135,86,85,110),
        _=>(640,390,70,135)
    };
    private static bool InRange(string key,int x,int y,int scale)
    {
        var b=Limits(key);
        return x>=-b.X&&x<=b.X&&y>=-b.Y&&y<=b.Y&&scale>=b.Low&&scale<=b.High;
    }
    internal static SceneComponent[] Original(SceneTemplate t)=>t.Components.Select(c=>new SceneComponent(c.Key,c.Title,0,0)).ToArray();
    internal static string? Encode(SceneTemplate t,SceneComponent[] parts)
    {
        if(parts.All(c=>c.X==0&&c.Y==0&&c.Scale==100))return null;
        var values=parts.Select(c=>FormattableString.Invariant($"{c.Key},{c.X},{c.Y},{c.Scale}"));
        return JsonConvert.SerializeObject("v1/"+t.Scene+"/"+string.Join("/",values));
    }
    internal static bool Read(SceneTemplate t,string? json,out SceneComponent[] parts)
    {
        parts=Original(t);
        if(string.IsNullOrEmpty(json)||json=="\"\"")return true;
        if(json!.Length>768)return false;
        string[] items;
        try{items=(JsonConvert.DeserializeObject<string>(json)??"").Split('/');}catch(JsonException){return false;}
        if(items.Length!=parts.Length+2||items[0]!="v1"||items[1]!=t.Scene.ToString())return false;
        var seen=new HashSet<string>();
        var next=Original(t);
        static bool Number(string v,out int n)=>int.TryParse(v,NumberStyles.AllowLeadingSign,CultureInfo.InvariantCulture,out n);
        foreach(var item in items.Skip(2))
        {
            var f=item.Split(',');
            int i=Array.FindIndex(next,c=>c.Key==f[0]);
            if(i<0||f.Length!=4||!seen.Add(f[0])||!Number(f[1],out int x)||!Number(f[2],out int y)||
                !Number(f[3],out int scale)||!InRange(f[0],x,y,scale))return false;
            next[i]=new SceneComponent(next[i].Key,next[i].Title,x,y,scale);
        }
        parts=next;return true;
    }
}
