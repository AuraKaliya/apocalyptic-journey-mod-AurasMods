using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        internal static partial class Abyss
        {
            static GameObject Spell()
            {
                var p=Root("Spell",196,296);
                Shared(p,"Paper","Deck/Sprites/DeckPaper",0,0,196,296);
                Artwork(Box(p,"Art",17,40,162,164));
                Shared(p,"Frame","Deck/Sprites/DeckCopper",0,0,196,296);
                Type(p,"Caption","",40,3,120,32,19,"FFF4D8",true);
                Type(p,"Cost","",8,4,29,31,23,"FFF197",true);
                Artwork(Box(p,"Rank",12,43,36,18));
                Type(p,"Text","",13,213,170,54,17);
                Type(p,"Tag","",11,266,174,23,16,"FFD497");
                return p.gameObject;
            }
            static GameObject Theme()
            {
                var p=Root("Theme",202,163);
                var face=Panel(p,"Background",0,0,202,163);
                InkLayer(p,"Axis","Separator",12,64,178,16);
                Artwork(Box(p,"Cover",57,10,88,110));
                Type(p,"Label","",8,119,186,35,19,"FFE4AC",true);
                Mark(p,202,163);
                Target(p,face);
                return p.gameObject;
            }
            static void Pages(Transform p,string key,int x,int y,int w)
            {
                var row=Box(p,key,x,y,w,44);
                ActionKey(row,"Prev","上一页",0,0,98,44);
                Type(row,"Index","",101,0,w-202,44,19,"F9DFAD");
                ActionKey(row,"Next","下一页",w-98,0,98,44);
            }
            static GameObject Opening(GameObject theme,GameObject spell)
            {
                var p=Root("Opening",1600,900);
                var guide=Box(p,"Guide",54,158,492,682);
                Panel(guide,"Page",0,0,492,682);
                var picture=Box(guide,"Picture",16,16,460,184);
                picture.gameObject.AddComponent<RectMask2D>();
                InkLayer(picture,"Castle","Pilgrimage",0,-4,460,259);
                InkLayer(picture,"Shade","ReadingShade",0,0,460,184);
                Type(guide,"Name","深渊行记",74,148,344,46,29,"FFF1BD",true);
                InkLayer(guide,"Rule","Separator",113,189,266,24);
                for(int i=0;i<3;i++)
                {
                    var item=Box(guide,"Section"+i,25,214+i*129,442,128);
                    InkLayer(item,"Star","Seal",0,0,36,36);
                    Type(item,"Heading","",42,0,392,35,22,"FFE2A2",true).alignment=TextAlignmentOptions.MidlineLeft;
                    Type(item,"Text","",12,33,421,81,19,"F3EBDD").alignment=TextAlignmentOptions.MidlineLeft;
                }
                Pages(guide,"Pages",83,610,326);
                var book=Box(p,"Book",567,158,979,594);
                Panel(book,"Page",0,0,979,594);
                Type(book,"Heading","选择主题",42,12,310,46,25,"FFE1A3",true).alignment=TextAlignmentOptions.MidlineLeft;
                Pages(book,"Pages",635,16,304);
                for(int i=0;i<4;i++)
                {
                    Part(book,"Theme"+i,theme,40+i*232,74);
                    var slot=Box(book,"Slot"+i,43+i*232,278,196,296);
                    var card=Part(slot,"Card",spell,0,0);
                    Target(slot,card.Find("Frame").GetComponent<Image>());
                }
                Type(book,"Caption","",40,238,899,39,19,"A2EDDF",true);
                Type(p,"Selection","",601,763,911,39,20,"FFE3B0");
                Primary(p,1057,838);
                return p.gameObject;
            }
            static GameObject Artifact()
            {
                var p=Root("Artifact",228,354);
                var face=Panel(p,"Background",0,0,228,354);
                InkLayer(p,"Orbit","Orbit",8,10,212,156);
                Artwork(Box(p,"Art",57,32,114,114));
                Type(p,"Name","",12,166,204,41,23,"FFE0A3",true);
                InkLayer(p,"Rule","Separator",13,206,202,18);
                Type(p,"Effect","",20,228,188,99,18);
                return p.gameObject;
            }
            static GameObject Picker(GameObject spell,GameObject artifact)
            {
                var p=Root("TargetPicker",1600,900);
                var page=Box(p,"Page",112,162,1376,566);
                Panel(page,"Plate",0,0,1376,566);
                var tabs=Box(page,"Tiers",38,22,500,48);
                for(int i=1;i<=3;i++)
                {
                    var tab=ActionKey(tabs,"Tier"+i,i+" 阶",(i-1)*154,0,140,48);
                    Panel(tab,"Chosen",0,0,140,48,true);
                }
                Type(page,"Deck","主牌组",47,24,460,44,24,"FFE6AB",true).alignment=TextAlignmentOptions.MidlineLeft;
                Pages(page,"Pages",1024,24,306);
                Type(page,"Available","",512,24,352,44,20,"A3E6DE");
                for(int i=0;i<5;i++)
                {
                    var slot=Box(page,"Slot"+i,57+i*258,97,230,444);
                    var choose=Box(slot,"Choose",0,0,230,364);
                    var face=Panel(choose,"Base",0,0,230,364);
                    Part(choose,"Card",spell,17,14);
                    Part(choose,"Relic",artifact,1,5);
                    Type(choose,"Etching","",6,317,218,35,17,"EBCDA1");
                    Mark(choose,230,364);
                    Target(choose,face);
                    ActionKey(slot,"Inspect","查看详情",42,386,146,45);
                }
                Type(p,"Selection","",200,732,1200,42,21,"FFE2AB");
                Primary(p);
                Type(p,"Hint","",90,851,1420,40,18,"E8DAD7");
                return p.gameObject;
            }
            static GameObject Detail(GameObject spell)
            {
                var p=Root("Detail",1600,900);
                Fill(p,new Color32(3,5,17,194)).raycastTarget=true;
                var box=Box(p,"Dialog",372,219,856,462);
                Panel(box,"Plate",0,0,856,462);
                Part(box,"Card",spell,65,83);
                InkLayer(box,"Orbit","Orbit",34,121,262,190);
                Artwork(Box(box,"Art",83,150,160,160));
                Type(box,"Name","",314,38,485,62,34,"FFE09F",true);
                InkLayer(box,"Rule","Separator",423,100,266,24);
                Type(box,"Property","",299,129,512,43,20,"9CE6DF");
                Type(box,"Effect","",312,176,485,115,21);
                Type(box,"Note","",299,302,512,60,18,"FFCD9D");
                ActionKey(box,"Back","返回",470,381,172,51);
                return p.gameObject;
            }
            static GameObject Departure()
            {
                var p=Root("Departure",1600,900);
                var box=Box(p,"Dialog",372,199,856,502);
                Panel(box,"Plate",0,0,856,502);
                InkLayer(box,"Star","Seal",385,4,86,86);
                Type(box,"Name","主动撤离",198,79,460,60,39,"FFE5A2",true);
                InkLayer(box,"Rule","Separator",295,136,266,24);
                for(int i=0;i<3;i++)
                {
                    var stat=Box(box,"Stat"+i,56+i*248,171,248,91);
                    if(i>0)Fill(Box(stat,"Divider",0,10,1,68),new Color32(230,184,119,126));
                    Type(stat,"Label",new[]{"当前楼层","本层已完成","累计深度"}[i],2,0,244,33,20,"DED5C6");
                    Type(stat,"Value","",2,36,244,51,31,"FFE2A0",true);
                }
                Type(box,"Reason","",52,275,752,42,22);
                Type(box,"Warning","确认后全队进入成功结算，本局无法继续。",52,317,752,42,22,"FFAB99",true);
                ActionKey(box,"Back","取消",154,395,207,58);
                Primary(box,574,424,true);
                return p.gameObject;
            }
            static GameObject Progress()
            {
                var p=Root("Progress",1600,900);
                var box=Box(p,"Dialog",422,229,756,442);
                Panel(box,"Plate",0,0,756,442);
                Artwork(Box(box,"Icon",325,18,106,94));
                Type(box,"Name","",56,119,644,56,32,"FFE6B3",true);
                InkLayer(box,"Rule","Separator",245,180,266,24);
                Type(box,"Result","",35,210,686,68,22,"9EEBDC");
                Type(box,"Next","",37,281,682,49,20);
                ActionKey(box,"Back","查看地图",279,355,198,54);
                return p.gameObject;
            }
        }
    }
}
