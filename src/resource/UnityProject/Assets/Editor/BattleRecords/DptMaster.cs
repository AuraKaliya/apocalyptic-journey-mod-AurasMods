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
            static GameObject Ranking()
            {
                var r=Root("Standing",944,75);Tile(r);
                Emblem(Box(r,"Medal",21,12,44,50),"RankShield");
                Label(r,"Rank","",23,11,40,46,23,Gold,'C',true);
                Avatar(r,92,7,60);SelfBadge(r,220,12);
                Label(r,"Name","",168,6,138,35,21,Cream,'L',true);
                Label(r,"Role","",168,40,138,25,16,Muted);
                Solid(r,"Track",315,31,265,14,"0C0A25");
                Solid(r,"Fill",315,31,265,14,Gold);
                Label(r,"Share","",582,10,74,55,18,Gold,'R',true);
                Label(r,"Total","",667,10,111,55,22,Light,'R',true);
                Label(r,"Metric","",788,8,136,58,28,"FFE6A9",'R',true);
                return r.gameObject;
            }
            static GameObject Encounter()
            {
                var r=Root("Encounter",186,99);Tile(r);
                Clip(r,"Crop",3,5,64,89);
                Art(r.Find("Crop"),"Enemy",1,1,62,87);
                Label(r,"Name","",69,15,115,39,18,Light,'L',true);
                Label(r,"Info","",69,47,115,36,15,Muted);
                return r.gameObject;
            }
            static GameObject DamageSource()
            {
                var r=Root("DamageSource",488,44);
                Solid(r,"Tile",0,2,40,40,"090623");
                Art(r,"Icon",2,4,36,36);
                Label(r,"Name","",53,0,117,44,17,Light,'L',true);
                Solid(r,"Track",171,19,141,7,"0A0822");Solid(r,"Fill",171,19,141,7,Gold);
                Label(r,"Share","",314,1,68,42,16,Muted,'R');
                Label(r,"Amount","",386,1,96,42,18,Cream,'R',true);
                return r.gameObject;
            }
            static GameObject Dpt()
            {
                var root=Root("Dpt",1508,734);
                var summary=Box(root,"Summary",0,0,944,120);Panel(summary);
                for(int i=0;i<2;i++)
                {
                    int x=20+224*i;
                    Emblem(Box(summary,"Icon"+i,x,32,56,56),i==0?"DptBlades":"DamageTarget");
                    Label(summary,"Title"+i,i==0?"队伍 DPT":"总伤害",x+70,18,127,36,18,Muted,'L',true);
                    Label(summary,"Value"+i,"",x+70,50,127,52,35,i==0?"FFE6A9":Cream,'L',true);
                    Solid(summary,"Rule"+i,x+204,26,1,68,Line);
                }
                var peak=Box(summary,"Peak",448,0,491,120);
                Emblem(Box(peak,"Mount",20,32,56,56),"PeakMount");
                Art(peak,"Card",27,39,42,42);
                Label(peak,"Title","队伍最强一击",90,18,120,36,18,Cream,'L',true);
                Label(peak,"Value","",90,50,110,52,35,"FFE6A9",'L',true);
                Label(peak,"Name","",220,22,255,39,18,Cream,'L',true);
                Label(peak,"Position","",220,60,255,35,16,Muted);
                var list=Box(root,"Standings",0,144,944,423);
                Action(list,"Players","玩家排名",0,0,135,44,18,true);
                Action(list,"Roles","角色排名",142,0,128,44,18,true);
                Label(list,"Scope","",303,0,641,44,18,Muted,'R');
                Label(list,"Rank","排名",24,52,61,42,17,Muted);
                Label(list,"Identity","玩家 / 角色",90,52,180,42,17,Muted);
                Label(list,"Share","伤害占比",315,52,180,42,17,Muted);
                Label(list,"Amount","总伤害",660,52,118,42,17,Muted,'R');
                Action(list,"Sort","平均 DPT ﹀",789,52,155,42,17);
                var row=Part("Standing",Ranking);
                for(int i=0;i<4;i++)Place(list,"Row"+i,row,0,100+i*82);
                var scope=Box(root,"Scope",0,585,944,149);
                Heading(scope,"Heading","战斗范围",0,0,801);
                Action(scope,"Archive","查看场次信息  ›",802,0,142,42,17);
                var all=Box(scope,"All",0,50,164,99);Tile(all);
                Skin(Box(all,"Icon",16,32,36,36),"Decorations/TitleCrest");
                Label(all,"Title","本局累计",64,18,96,38,18,Gold,'L',true);
                Label(all,"Count","",64,51,96,30,15,Muted);
                var battle=Part("Encounter",Encounter);
                for(int i=0;i<4;i++)Place(scope,"Battle"+i,battle,173+i*195,50);
                var solo=Box(root,"Solo",0,158,944,576);HideInitially(solo);
                Heading(solo,"Heading","各场表现",0,0,751);
                Label(solo,"Count","",752,0,192,40,17,Muted,'R');
                var fights=Scroll(solo,"Battles",0,54,932,446);
                var clip=fights.parent.GetComponent<RectMask2D>();
                clip.padding=new Vector4(0,-2,0,-2);
                PrefabUtility.RecordPrefabInstancePropertyModifications(clip);
                for(int i=0;i<3;i++)
                {
                    var tile=Box(fights,i==2?"Template":"Battle"+i,0,154*i,932,138);
                    if(i==2)HideInitially(tile);
                    Tile(tile);
                    Clip(tile,"Crop",13,17,104,104);
                    Art(tile.Find("Crop"),"Enemy",2,2,100,100);
                    Label(tile,"Name","",130,32,270,45,22,Cream,'L',true);
                    Label(tile,"Info","",130,73,270,36,17,Muted);
                    for(int j=0;j<3;j++)
                    {
                        Label(tile,"Title"+j,new[]{"总伤害","最强一击","平均 DPT"}[j],430+155*j,32,142,38,17,Muted);
                        Label(tile,"Value"+j,"",430+155*j,66,142,40,22,j==2?Gold:Light,'L',true);
                    }
                }
                Solid(solo,"Rule",0,518,944,1,Line);
                Action(solo,"All","本局累计",0,532,114,44,17,true);
                Action(solo,"Fights","选择战斗  ﹀",374,532,196,44,17);
                Action(solo,"Archive","查看场次信息  ›",802,532,142,44,17);
                var detail=Box(root,"Detail",974,0,534,734);Panel(detail);
                var hero=Clip(detail,"Hero",2,2,530,254);
                Skin(Box(hero,"Ring",64,-78,458,458),"Decorations/AstralDial","FFFFFF45");
                Art(hero,"Portrait",12,-5,670,650);
                Art(hero,"Fade",0,182,530,72,false).color=Tint("1B1836");
                Mark(hero,30,61,15);
                SelfBadge(hero,115,111);
                Label(hero,"Class","",52,50,195,44,18,Gold,'L',true);
                Label(hero,"Name","",32,94,234,58,36,Cream,'L',true);
                Label(hero,"Role","",32,151,225,43,21,Light);
                for(int i=0;i<3;i++)
                {
                    var m=Box(detail,"Metric"+i,21+i*165,257,164,70);
                    Label(m,"Title",new[]{"生命伤害","破盾伤害","个人最强一击"}[i],0,0,164,31,17,Muted,'C');
                    Label(m,"Value","",0,29,164,38,24,i==2?Gold:Cream,'C',true);
                    if(i!=2)Solid(m,"Separator",163,5,1,56,Line);
                }
                Solid(detail,"Rule",20,336,494,1,Line);
                Heading(detail,"Sources","伤害来源",25,346,416);
                Label(detail,"Count","",437,346,71,40,16,Muted,'R');
                var source=Part("DamageSource",DamageSource);
                for(int i=0;i<4;i++)Place(detail,"Card"+i,source,26,389+i*44);
                Heading(detail,"ByTurn","回合伤害",25,571,350);
                Label(detail,"Maximum","",373,571,135,40,16,Gold,'R');
                var chart=Box(detail,"Chart",26,613,482,112);
                Solid(chart,"Baseline",0,76,482,1,Line);
                Solid(chart,"Grid",0,39,482,1,"34304A");
                for(int i=0;i<14;i++)
                {
                    var bar=Box(chart,"Turn"+i,i*34,0,34,79);
                    Solid(bar,"Value",6,12,21,64,"9C8BCE");
                    Mark(bar,10,0,13);
                }
                for(int i=0;i<5;i++)Label(chart,"Caption"+i,"",i*95,78,95,26,15,Muted,'C');
                return root.gameObject;
            }
        }
    }
}
