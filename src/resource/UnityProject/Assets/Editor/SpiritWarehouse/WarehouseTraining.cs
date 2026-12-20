using System;
using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static partial class Warehouse
            {
                static void Actions(RectTransform r,string left,string right)
                {
                    var actions=Box(r,"Actions",0,675,614,65);
                    Fill(Box(actions,"Line",0,0,614,1),C("6C5B77"));
                    if(left!=null)Command(actions,"Left",left,0,12,299,53);
                    Command(actions,"Right",right,left==null?0:315,12,left==null?614:299,53,true);
                }
                static GameObject Growth()
                {
                    var r=Root("Growth",614,740);
                    var head=Tile(r,"Progress",0,77,614,188,false);
                    Label(head,"Title","归元进度",23,8,223,42,25,Honey,true,true);
                    AlignRight(head,"Next","",257,8,332,42,20);
                    Fill(Box(head,"Steps",64,82,486,2),C("A18A66"));
                    for(int i=0;i<5;i++)
                    {
                        var star=Box(head,"Rank"+i,39+120*i,56,56,56);
                        Art(star,"Seal",0,0,56,56);
                        Label(star,"Star","★",4,1,48,53,32,Honey);
                        Label(star,"Threshold",new[]{"1","2","4","8","16"}[i],0,55,56,29,19,Soft);
                    }
                    Label(head,"Value","",23,140,232,40,22,Cream,true);
                    var more=Hit(head,"More",298,139,297,43);
                    AlignRight(more,"Label","",0,0,287,43,21,Honey);
                    var b=Viewport(r,278,614,385);
                    Title(b,"Lessons","能力解锁","3 / 5",0);
                    for(int i=0;i<5;i++)
                    {
                        var row=Tile(b,"Lesson"+i,0,50+i*68,588,60,false);
                        Art(row,"Seal",13,6,48,48);Art(row,"Icon",21,14,32,32);
                        Label(row,"Level","",78,0,93,60,20,Honey,true);
                        Label(row,"Name","",171,0,289,60,22,Cream,true,true);
                        AlignRight(row,"State","",460,0,106,60,19);
                    }
                    Fit(b,0,385);
                    Actions(r,null,"同种归元");
                    return r.gameObject;
                }
                static void Differences(RectTransform b,int y)
                {
                    var list=Box(b,"Changes",0,y,590,200);
                    Title(list,"Heading","出战属性变化","保存后生效",0);
                    for(int i=0;i<10;i++)
                    {
                        var cell=Box(list,"Stat"+i,i%2*300,51+i/2*53,288,45);
                        Fill(cell,Panel);
                        Label(cell,"Name","",12,0,115,45,20,Cream,true);
                        AlignRight(cell,"Values","",116,0,159,45,21,Mint);
                    }
                    Label(list,"None","出战属性保持不变",0,52,580,41,21,Soft,true);
                }
                static GameObject Allocation()
                {
                    var r=Root("Allocation",614,740);
                    var head=Tile(r,"Budget",0,77,614,95,false);
                    Art(head,"Gem",22,16,36,36);
                    Label(head,"Title","剩余本源点",74,11,241,45,24,Honey,true,true);
                    AlignRight(head,"Balance","",324,9,265,49,28,Mint);
                    Fill(Box(head,"Track",24,65,566,10),C("46415F"));
                    Fill(Box(head,"Progress",25,66,564,8),C("81E0E3"));
                    var b=Viewport(r,187,614,472);
                    Title(b,"Origins","四项本源","穿戴后数值　/　分配点数",0);
                    for(int i=0;i<4;i++)
                    {
                        var cell=Tile(b,"Origin"+i,0,49+74*i,588,66,false);
                        Label(cell,"Name",new[]{"魔力","精神","幸运","感知"}[i],16,0,105,66,23,Honey,true,true);
                        Label(cell,"Change","",118,0,198,66,24,Cream);
                        Command(cell,"Minus","−",350,8,52,50);
                        Label(cell,"Amount","",402,0,115,66,22,Cream);
                        Command(cell,"Plus","＋",517,8,52,50);
                    }
                    Differences(b,353);
                    Actions(r,"重置调整","保存分配");
                    return r.gameObject;
                }
                static GameObject Donor()
                {
                    var cell=Root("Material",286,144);Frame(cell);
                    Illustration(cell,"Portrait",16,12,59,76);
                    Label(cell,"Name","",80,11,198,39,22,Cream,false,true);
                    Label(cell,"Level","",80,50,198,35,19,Soft);
                    Fill(Box(cell,"Line",16,95,254,1),C("76617B"));
                    Art(cell,"Icon",19,106,25,25);
                    AlignRight(cell,"State","",60,97,207,42,21,Honey);
                    return cell.gameObject;
                }
                static GameObject Ascension()
                {
                    var r=Root("Ascension",614,740);
                    var head=Tile(r,"Outcome",0,77,614,163,false);
                    Label(head,"Rank","",22,7,257,43,22,Cream,true);
                    AlignRight(head,"Budget","",277,7,312,43,22,Mint);
                    Label(head,"Total","",22,55,220,43,22,Cream,true);
                    Fill(Box(head,"Track",248,72,235,12),C("46415F"));
                    Fill(Box(head,"Progress",249,73,233,10),C("81E0E3"));
                    AlignRight(head,"Max","上限 16",480,56,108,42,19);
                    Fill(Box(head,"Line",23,108,568,1),C("78617A"));
                    for(int i=0;i<3;i++)Label(head,"Gain"+i,"",19+i*197,111,178,46,21,Soft);
                    var b=Viewport(r,255,614,405);
                    Title(b,"Heading","同种材料","已选 0 只",0);
                    var donor=Seed("Material",Donor);
                    for(int i=0;i<4;i++)Place(b,"Item"+i,donor,i%2*301,53+i/2*155);
                    Label(b,"Context","",5,365,575,83,20,Soft,true,false,true);
                    Differences(b,458);
                    Actions(r,"清空选择","查看归元明细");
                    return r.gameObject;
                }
                static GameObject Training()
                {
                    var r=Root("Training",614,740);
                    for(int i=0;i<3;i++)IconCommand(r,"Tab"+i,new[]{"成长","本源分配","归元"}[i],208*i,0,198,63,i==1?21:41);
                    Place(r,"Growth",Seed("Growth",Growth),0,0);
                    Place(r,"Allocation",Seed("Allocation",Allocation),0,0);
                    Place(r,"Ascension",Seed("Ascension",Ascension),0,0);
                    foreach(string id in new[]{"Allocation","Ascension"})
                    {
                        var root=r.Find(id).gameObject;
                        root.SetActive(false);PrefabUtility.RecordPrefabInstancePropertyModifications(root);
                    }
                    return r.gameObject;
                }
                static GameObject Position()
                {
                    var r=Root("Position",194,229);Frame(r);
                    Illustration(r,"Portrait",22,27,150,107);
                    var tag=Box(r,"Badge",2,2,32,34);Fill(tag,C("46334D"));
                    Label(tag,"Number","",0,0,32,34,21,Honey);
                    Label(r,"Empty","＋",25,39,144,92,41,Soft);
                    Label(r,"Name","",7,139,180,37,22,Cream,false,true);
                    Label(r,"Level","",7,179,180,33,19,Soft);
                    return r.gameObject;
                }
                static GameObject Formation()
                {
                    var r=Root("Formation",614,740);
                    Title(r,"Heading","默认携带","0 / 6",0,614);
                    var seat=Seed("Position",Position);
                    for(int i=0;i<6;i++)Place(r,"Seat"+i,seat,i%3*210,65+i/3*244);
                    var hint=Tile(r,"Hint",0,555,614,103,false);
                    Label(hint,"Info","",20,10,574,43,22,Cream,true,true);
                    Label(hint,"Note","",20,55,574,38,20,Soft,true);
                    Actions(r,"移出编队","加入空位");
                    return r.gameObject;
                }
            }
        }
    }
}
