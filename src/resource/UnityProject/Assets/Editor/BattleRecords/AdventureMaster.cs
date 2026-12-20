using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Records
        {
            static GameObject AdventureRow()
            {
                var r=Root("AdventureRow",373,127);Tile(r);
                Avatar(r,21,29,69);
                Label(r,"Role","",107,17,220,37,20,Cream,'L',true);
                Label(r,"Start","",107,53,252,30,16,Muted);
                Label(r,"Results","",107,80,252,30,16,Muted);
                Label(r,"Favorite","★",325,10,45,38,21,Gold,'C');
                return r.gameObject;
            }
            static void EntryMark(Transform row)
            {
                var mark=Box(row,"Icon",97,21,43,43);
                foreach(string name in new[]{"Combat","Card","Relic","Departure"})
                {
                    var image=Emblem(Box(mark,name,0,0,43,43),name+"Mark");
                    image.gameObject.SetActive(name=="Combat");
                }
            }
            static GameObject Entry()
            {
                var r=Root("JournalEntry",1054,85);
                Solid(r,"Row",150,0,904,84,"24203D");
                Label(r,"Time","",13,12,79,40,21,Light,'L',true);
                Label(r,"Floor","",13,47,79,30,16,Muted);
                Solid(r,"Line",118,0,1,85,"8F755B");
                EntryMark(r);
                var art=Clip(r,"Tile",162,5,68,75);
                Art(art,"Image",6,10,55,55);
                Label(r,"Kind","",247,10,250,31,16,Muted);
                Label(r,"Name","",247,37,274,39,20,Cream,'L',true);
                Label(r,"Summary","",534,3,265,79,18,Muted);
                Action(r,"Stats","统计",826,19,83,47,17);
                Action(r,"Open","回放",926,22,106,42,17,true);
                Solid(r,"Separator",0,84,1054,1,Line);
                return r.gameObject;
            }
            static GameObject Archive()
            {
                var r=Root("Adventure",1508,734);
                Heading(r,"Heading","冒险记录",0,7,263);
                Action(r,"Favorites","☆ 只看收藏",268,4,108,46,16);
                var item=Part("AdventureRow",AdventureRow);
                for(int i=0;i<4;i++)Place(r,"Run"+i,item,0,67+140*i);
                Label(r,"NoFavorite","还没有收藏的冒险",0,225,370,70,19,Muted,'C');
                Solid(r,"Rule",399,0,1,734,Line);
                var intro=Clip(r,"Team",440,0,1068,230);
                Fill(intro,Tint("231D3D"));
                Art(intro,"Scenery",0,-180,1068,600,false).color=Tint("FFFFFF38");
                Skin(Box(intro,"Dial",-34,-115,480,480),"Decorations/AstralDial","FFFFFF32");
                Mark(intro,38,30);
                Label(intro,"Start","",69,20,340,42,19,Gold);
                Label(intro,"Title","",36,59,364,54,31,Cream,'L',true);
                Label(intro,"Results","",36,109,360,38,19,Light);
                Action(intro,"Stats","本局 DPT　›",36,161,148,41,18,true);
                for(int i=0;i<4;i++)
                {
                    var slot=Box(intro,"Member"+i,410+i*162,0,188,230);
                    Fill(slot,Tint("302A49"));
                    slot.gameObject.AddComponent<Mask>().showMaskGraphic=true;
                    Art(slot,"Portrait",0,0,325,310);
                    Art(slot,"Fade",0,153,188,77,false).color=Tint("0C0B22");
                    Label(slot,"Name","",2,184,184,40,19,Cream,'C',true);
                    SelfBadge(slot,106,192);
                }
                Skin(Box(intro,"Frame",0,0,1068,230),"Surfaces/Sheet").transform.SetAsFirstSibling();
                Heading(r,"Timeline","冒险历程",440,254,515);
                string[] sections={"全部","战斗","选牌","遗物","成长"};
                for(int i=0;i<sections.Length;i++)Action(r,"Filter"+i,sections[i],980+i*107,252,100,44,18,true);
                var content=Scroll(r,"Events",440,317,1056,417);
                var row=Part("JournalEntry",Entry);
                for(int i=0;i<11;i++)Place(content,"Entry"+i,row,0,i*85);
                Label(r,"NoEntries","",440,406,1056,70,20,Muted,'C');
                var growth=Box(r,"Growth",440,316,1068,418);HideInitially(growth);
                for(int i=0;i<2;i++)
                {
                    var g=Box(growth,"Group"+i,0,i*200,1068,190);
                    Heading(g,"Heading",i==0?"选入卡组":"获得遗物",0,0,768);
                    Label(g,"Count","",774,0,278,40,18,Muted,'R');
                    for(int j=0;j<3;j++)
                    {
                        var pick=Box(g,"Pick"+j,353*j,55,340,114);
                        Fill(pick,Tint("201D3B99"));
                        Art(pick,"Image",19,18,78,78);
                        Label(pick,"Name","",118,15,214,48,21,Cream,'L',true);
                        Label(pick,"Time","",118,62,214,37,17,Muted);
                    }
                }
                return r.gameObject;
            }
        }
    }
}
