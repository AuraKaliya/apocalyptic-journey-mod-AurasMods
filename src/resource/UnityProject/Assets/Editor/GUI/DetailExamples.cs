using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        // Tests deliberately register inert bytes. Only editor samples replace them with
        // project illustrations. Never register these addresses in the player's catalog.
        static readonly (string title,string file)[] ExampleIllustrations={
            ("乌娜 · 白曜圣祷","WuNawhitesunprayer"),("洛奈尔 · 晨星祈愿","Loneermorningstarprayer"),
            ("哥伦比娅 · 她的乡愁","Columbinahomesickness"),("奥莉米娅 · 美餐","OlimyaFeast"),
            ("哥伦比娅 · 美餐","ColumbinaFeast"),("洛奈尔 · 美餐","LoneerFeast"),("乌娜 · 美餐","WuNaFeast"),
            ("阿米莉娅 · 美餐","1"),("奈奈 · 美餐","2"),("阿黛拉 · 美餐","3"),("卡洛琳 · 美餐","5"),("厄米娅 · 美餐","6"),
            ("可可 · 美餐","7"),("薇薇安 · 美餐","8"),("失心躯壳 · 美餐","9"),("权天使 可可 · 美餐","10"),
            ("启明天使 卡洛琳 · 美餐","11"),("混沌天使 厄米娅 · 美餐","12"),("赛琳妮 · 美餐","14"),("境界旅人 露 · 美餐","15"),
            ("墨丝汀 · 美餐","16"),("闪耀偶像 阿米莉娅 · 美餐","17"),("极限突破 厄米娅 · 美餐","18"),("炽冕崩落 · 卡图","blazing_crown_collapse")
        };
        static string Illustration(int index,out string source)
        {
            string path=ExampleIllustrations[index].file;
            bool feast=int.TryParse(path,out _);
            source="Terrias";
            if(path=="blazing_crown_collapse")return "Terrias/ModResource/Images/Card/Terrias/"+path+".png";
            return feast?"Terrias/Resources/Media/Scenes/Feast/Roles/career_"+path+"/feast_cg.png":
                "Terrias/Resources/Media/Scenes/"+path+".png";
        }
        static string PortraitPath(string address)=>address switch
        {
            "game:sprite/CareerImage/HeroBeta"=>"Terrias/Resources/Characters/Wuna/CareerPortrait.png",
            "PaletteLab/Alternate"=>"Terrias/Resources/Media/Skins/Terrias_wuna_wuna/summer_cool/Character.png",
            "TestArt/SkinOne"=>"Terrias/Resources/Media/Skins/career_1/summer_cool/Character.png",
            "TestArt/SkinTwo"=>"Terrias/Resources/Media/Skins/Terrias_columbina_columbina/DoByHand/Columbina.png",
            _=>null
        };

        static void PrepareExamples(string file,Dictionary<string,StudioPart> map,int preview=2)
        {
            if(file is "MaterialOverview" or "MaterialSecond")
            {
                int n=file=="MaterialSecond"?12:0;
                foreach(var tile in map["ResourceGrid"].Children)
                {
                    string image=Illustration(n,out string source);
                    tile.Children[0].Text=ExampleIllustrations[n++].title;
                    tile.Children[1].Example=image;
                    tile.Children[2].Text=source;
                }
            }
            if(file=="MaterialPreview")
            {
                map["Media"].Example=Illustration(preview,out string source);
                map["ResourceName"].Text=ExampleIllustrations[preview].title;
                map["ResourceSource"].Text=source;
            }
            if(file=="MediaSkill"&&map.TryGetValue("PreviewImage",out var still)&&still.Resource=="TestArt/SkillStill")
                still.Example=Illustration(0,out _);
            if(!file.StartsWith("Role",StringComparison.Ordinal))return;
            foreach(var part in map.Values)
            {
                if(part.Kind=="Image")part.Example=PortraitPath(part.Resource);
                if(part.Key=="SkinSource/Original")part.Text="Terrias";
                if(part.Text=="TestArt")part.Text="Terrias";
            }
        }

        static Sprite ExampleSprite(string relative,string file,List<Object> assets)
        {
            var sprite=assets.OfType<Sprite>().FirstOrDefault(s=>s.name==relative);
            if(!sprite)
            {
                var t=new Texture2D(2,2,TextureFormat.RGBA32,true){hideFlags=HideFlags.HideAndDontSave,
                    wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear};
                assets.Add(t);
                if(!t.LoadImage(File.ReadAllBytes(file),true))throw new InvalidDataException(file);
                sprite=Sprite.Create(t,new Rect(0,0,t.width,t.height),Vector2.one*.5f,100,0,SpriteMeshType.FullRect);
                sprite.name=relative;
                assets.Add(sprite);
            }
            return sprite;
        }
        static void ExamplePicture(Transform parent,string relative,List<Object> assets)
        {
            var file=Path.GetFullPath(Path.Combine(Application.dataPath,"../../",relative));
            var sprite=ExampleSprite(relative,file,assets);
            var layer=Rect("BoundPicture",parent);
            Anchor(layer,0,0,1,1);
            var image=layer.gameObject.AddComponent<Image>();
            image.sprite=sprite;image.preserveAspect=true;image.raycastTarget=false;
            parent.GetComponent<DetailPicture>()?.Fit(image);
        }
    }
}
