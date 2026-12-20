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
                static GameObject InventoryTile()
                {
                    var r=Root("RelicTile",94,105);Frame(r);
                    Art(r,"Icon",5,5,84,79);
                    Fill(Box(r,"LevelBg",55,1,37,25),C("131026ED"));
                    Label(r,"Level","",55,0,37,27,18,Cream,false,true);
                    Fill(Box(r,"GradeBg",3,80,88,22),C("160E26C9"));
                    Label(r,"Grade","",4,79,86,23,17,Honey);
                    Art(r,"Seal",56,46,37,37);
                    Illustration(r,"Owner",58,48,33,33);
                    Art(r,"Lock",4,3,23,23);
                    Skin(Box(r,"Mark",3,2,25,25),"Indicators/SelectedLozenge");
                    return r.gameObject;
                }
                static GameObject Inventory()
                {
                    var r=Root("Inventory",1740,740);
                    var shelf=Box(r,"Shelf",0,0,601,740);
                    Lookup(shelf,601);
                    for(int i=0;i<6;i++)Command(shelf,"Part"+i,i==0?"全部":Parts[i-1],i*101,67,95,49);
                    Pager(shelf,601,125,"圣遗物仓库");
                    var cell=Seed("RelicTile",InventoryTile);
                    for(int i=0;i<24;i++)Place(shelf,"Item"+i,cell,i%6*101,185+i/6*121);
                    Command(shelf,"Reset","清空条件",177,359,241,52);
                    for(int i=0;i<3;i++)Command(shelf,"Action"+i,new[]{"祈愿","装备预设","批量分解"}[i],i*204,681,193,59,i==0);
                    var stage=Box(r,"Relic",625,0,454,740);
                    NightScene(stage,454,true);
                    Art(stage,"Portrait",96,121,262,262);
                    Label(stage,"Name","",13,483,428,61,32,Honey,false,true);
                    Label(stage,"Set","",10,547,434,42,23,Soft);
                    Fill(Box(stage,"Line",26,600,402,1),C("6C5B77"));
                    Label(stage,"Wearer","穿戴者",24,603,123,58,22,Soft,true);
                    var wearer=Hit(stage,"Owner",144,605,285,54);
                    Illustration(wearer,"Avatar",0,2,57,50);
                    AlignRight(wearer,"Label","",54,0,230,54,21,Honey);
                    Command(stage,"Unequip","卸下",24,673,184,53);
                    Command(stage,"Equip","选择穿戴者",221,673,210,53,true);
                    Fill(Box(r,"Line",1102,0,1,740),C("685E7E"));
                    var info=Box(r,"Info",1126,0,614,740);
                    var balances=Tile(info,"Balances",0,0,614,64,false);
                    for(int i=0;i<3;i++)
                    {
                        int x=new[]{15,257,439}[i];
                        Art(balances,"Icon"+i,x,18,27,27);
                        Label(balances,"Counter"+i,"",x+37,1,i==0?197:129,62,20,Honey,true,true);
                    }
                    var b=Viewport(info,78,614,580);
                    Title(b,"Main","主属性","花位",0);
                    var primary=Tile(b,"Primary",0,47,588,73,false);
                    Art(primary,"Icon",17,16,41,41);
                    Label(primary,"Name","",79,0,289,73,25,Cream,true,true);
                    AlignRight(primary,"Amount","",369,0,194,73,34,Mint);
                    Title(b,"Sub","副属性","4 条",137);
                    for(int i=0;i<4;i++)
                    {
                        var row=Box(b,"Stat"+i,301*(i%2),186+i/2*54,287,47);
                        Fill(row,Panel);
                        Label(row,"Name","",14,0,173,47,20,Cream,true);
                        AlignRight(row,"Amount","",185,0,88,47,21,Mint);
                    }
                    var effects=Box(b,"Effects",0,305,588,282);
                    Title(effects,"Heading","套装效果","已穿戴 2 件",0);
                    var set=Tile(effects,"Set",0,52,588,206,false);
                    Label(set,"Name","",19,10,548,38,23,Honey,true,true);
                    for(int i=0;i<2;i++)
                    {
                        Label(set,"Threshold"+i,"",19,52+69*i,61,35,21,Soft,true,true);
                        Label(set,"Bonus"+i,"",88,52+69*i,478,68,21,Soft,true,false,true);
                    }
                    Title(effects,"Presets","装备预设","",273);
                    Label(effects,"Saved","",3,320,577,55,20,Soft,true,false,true);
                    var actions=Box(info,"Actions",0,675,614,65);
                    Fill(Box(actions,"Line",0,0,614,1),C("706044"));
                    Label(actions,"Cost","",2,9,290,56,21,Soft,true);
                    Command(actions,"Enhance","强化",315,10,299,54,true);
                    Label(r,"Empty","没有匹配的圣遗物",664,329,1028,75,32,Honey,false,true);
                    return r.gameObject;
                }
                static GameObject ChoiceCell()
                {
                    var r=Root("SheetChoice",284,74);Frame(r);
                    Illustration(r,"Icon",9,8,58,58);
                    Label(r,"Label","",75,4,200,66,22,Cream,true,true,true);
                    return r.gameObject;
                }
                static GameObject Sheet()
                {
                    var r=Root("Sheet",1832,968);Fill(r,C("06051BCF")).raycastTarget=true;
                    var panel=Box(r,"Pane",413,94,1006,780);
                    Skin(panel,"Surfaces/WindowField").raycastTarget=true;
                    Skin(Box(panel,"Frame",0,0,1006,780),"Frames/WindowFrame",1.4f);
                    var title=Box(panel,"Title",47,37,910,64);
                    Skin(Box(title,"Mark",1,17,32,32),"Decorations/SectionLozenge");
                    Label(title,"Name","",52,0,800,64,34,Honey,true,true);
                    Fill(Box(panel,"Line",48,112,910,1),C("967F64"));
                    var field=Place(panel,"Input",Source(Core+"Inputs/Prefabs/InputField"),50,132);
                    Fit(field,866,54);
                    var area=Box(panel,"Area",49,134,907,493);
                    var content=Viewport(area,0,907,493);
                    Label(content,"Message","",7,0,861,100,23,Cream,true,false,true);
                    var choice=Seed("SheetChoice",ChoiceCell);
                    for(int i=0;i<30;i++)Place(content,"Option"+i,choice,296*(i%3),100+84*(i/3));
                    var targets=Box(content,"Targets",0,146,886,236);
                    for(int i=0;i<4;i++)
                    {
                        var card=Tile(targets,"Set"+i,222*i,0,211,231);
                        Illustration(card,"Art",38,14,135,135);
                        Label(card,"Name","",5,151,201,37,22,Honey,false,true);
                        Label(card,"Status","",5,187,201,34,20,Soft);
                    }
                    var warning=Tile(content,"Summary",4,5,868,124,false);
                    Illustration(warning,"Face",19,12,106,100);
                    Label(warning,"Name","",145,14,693,44,25,Honey,true,true);
                    Label(warning,"Note","",145,64,693,45,22,Cream,true);
                    Label(content,"Result","",6,301,864,127,22,Soft,true,false,true);
                    Fill(Box(panel,"Bottom",48,642,910,1),C("967F64"));
                    for(int i=0;i<4;i++)Command(panel,"Button"+i,"",48+i*231,666,215,61,i==3);
                    return r.gameObject;
                }
            }
        }
    }
}
