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
            internal static partial class Cottage
            {
                static GameObject Profile()=>Identity(false);
                static GameObject Summary()=>Identity(true);
                static GameObject Identity(bool compact)
                {
                    int h=compact?122:248,x=compact?172:301,sw=compact?145:272;
                    var r=Root(compact?"Summary":"Profile",692,h);
                    Fill(r,C("1E1B38"));
                    // The dial and light stay behind the interactive portrait, even on tab changes.
                    var backdrop=Box(r,"Background",0,0,sw+74,h);
                    backdrop.gameObject.AddComponent<RectMask2D>();
                    Skin(Box(backdrop,"Garden",0,0,h*1.6f,h),"@FamiliarGarden").color=C("555179");
                    Art(backdrop,"Fade",0,0,sw+74,h);
                    backdrop.Find("Fade").GetComponent<Image>().preserveAspect=false;
                    Skin(Box(backdrop,"Dial",(sw-h)/2+6,5,h-10,h-10),"Decorations/AstralDial").color=C("FFFFFFAB");
                    Illustration(backdrop,"Glow",0,0,sw,h);
                    var figure=ButtonArea(r,"Portrait",0,0,sw,h);
                    Illustration(figure,"Art",10,8,sw-20,h-16);
                    Label(r,"Name","",x,compact?7:12,compact?318:296,compact?46:58,compact?31:38,Honey,true,true);
                    var edit=ButtonArea(r,"Edit",x+97,compact?12:20,40,40);
                    Skin(Box(edit,"Border",0,0,40,40),"Buttons/ButtonRim");
                    Art(edit,"Icon",9,9,22,22);
                    Label(r,"Species","",x,compact?51:70,674-x,27,19,Soft,true);
                    int y=compact?78:100;
                    Label(r,"Level","",x,y,99,38,26,Cream,true,true);
                    Fill(Box(r,"Separator",x+107,y+9,1,21),C("93858C"));
                    Label(r,"Aptitude","",x+128,y,117,38,23,Cream,true);
                    Right(r,"Round","",527,compact?10:y,140,38,compact?21:23);
                    if(!compact)
                    {
                        Fill(Box(r,"Second",x+241,y+9,1,21),C("93858C"));
                        Label(r,"Experience","经验",x,162,82,36,21,Soft,true);
                        Right(r,"Points","",458,162,210,36,21,Mint);
                        Fill(Box(r,"Track",x,206,367,12),C("444262"));
                        Fill(Box(r,"Progress",x+2,208,363,8),C("79E1E6"));
                    }
                    return r.gameObject;
                }
                static GameObject Medallion()
                {
                    var r=Root("Medallion",168,164);
                    Fill(r,Color.clear).raycastTarget=true;ButtonAt(r);
                    Art(r,"Glow",20,-17,128,128);
                    Art(r,"Base",39,3,90,90);
                    Illustration(r,"Icon",55,19,58,58);
                    Art(r,"Highlight",39,3,90,90);
                    Skin(Box(r,"Final",73,-6,22,22),"Decorations/SectionLozenge");
                    Label(r,"Label","",2,97,164,35,22,Cream,false,true);
                    Label(r,"Note","",1,132,166,30,19,Soft);
                    return r.gameObject;
                }
                static void Route(Transform parent,int y)
                {
                    var r=Box(parent,"Route",0,y,692,168);
                    Fill(Box(r,"Link",88,47,516,2),C("AD926F"));
                    var cell=Seed("Medallion",Medallion);
                    for(int i=0;i<4;i++)Place(r,"Node"+i,cell,2+173*i,0);
                }
                static GameObject Overview()
                {
                    var r=Root("Overview",692,398);
                    var heading=Heading(r,"Trait","天生特性",0,692,129);
                    var inspect=ButtonArea(heading,"More",566,0,126,44);
                    Right(inspect,"Label","使魔档案  ›",0,0,121,44,20,Honey);
                    Art(r,"TraitIcon",8,67,86,86);
                    Label(r,"TraitName","",119,48,560,39,26,Cream,true,true);
                    Label(r,"Description","",119,87,568,82,22,Cream,true,false,true);
                    Heading(r,"Current","本轮祝福",184,692,148);
                    Route(r,239);
                    return r.gameObject;
                }
                static GameObject Growth()
                {
                    var r=Root("Growth",692,411);
                    Heading(r,"Milestone","成长节点",0,692,235);
                    Route(r,51);
                    var info=Tile(r,"Info",1,226,690,122,false);
                    Label(info,"Title","",21,5,421,44,24,Honey,true,true);
                    Right(info,"State","",469,5,196,44,21);
                    Label(info,"Text","",21,46,646,70,21,Cream,true,false,true);
                    Label(r,"Next","",0,362,321,42,20,Soft,true);
                    Right(r,"Hint","满级并集齐四项祝福后可重生",322,362,369,42,20);
                    return r.gameObject;
                }
                static GameObject Choice()
                {
                    var r=Root("Choice",691,104);Frame(r);
                    Art(r,"Icon",15,20,64,64);
                    Label(r,"Name","",99,6,212,35,23,Honey,true,true);
                    Label(r,"Category","",316,6,280,35,19,Soft,true);
                    Label(r,"Text","",99,40,521,59,21,Cream,true,false,true);
                    Art(r,"Ring",635,35,34,34);Art(r,"Tick",642,42,20,20);
                    return r.gameObject;
                }
                static GameObject Blessings()
                {
                    var r=Root("Blessings",692,523);
                    Heading(r,"Current","已获祝福",0,692,90);
                    for(int i=0;i<4;i++)
                    {
                        var owned=Tile(r,"Owned"+i,i*175,53,166,70);
                        Art(owned,"Icon",7,11,48,48);
                        Label(owned,"Name","",60,3,98,64,20,Cream,false,false,true);
                    }
                    Label(r,"None","尚未获得祝福",3,53,640,69,22,Soft,true);
                    Heading(r,"Pending","待选祝福",140,692,106,350);
                    var choice=Seed("Choice",Choice);
                    for(int i=0;i<3;i++)Place(r,"Choice"+i,choice,0,191+i*113);
                    var empty=Box(r,"Empty",0,191,692,321);
                    Art(empty,"Icon",310,47,72,72);
                    Label(empty,"Title","",18,128,656,56,29,Honey,false,true);
                    Label(empty,"Note","",18,198,656,43,21,Soft);
                    return r.gameObject;
                }
                static GameObject Rebirth()
                {
                    var r=Root("Rebirth",692,518);
                    Heading(r,"Requirement","重生条件",0,692,182);
                    for(int i=0;i<3;i++)
                    {
                        var item=Tile(r,"Condition"+i,235*i,52,222,111,false);
                        Art(item,"Icon",31,17,26,26);
                        Label(item,"Title",new[]{"等级","成长祝福","最终祝福"}[i],68,8,136,43,22,Soft,true);
                        Label(item,"Count","",10,51,202,48,27,Cream,false,true);
                    }
                    Heading(r,"Changes","重生变化",182,692,234);
                    for(int i=0;i<4;i++)
                    {
                        var row=Box(r,"Field"+i,0,235+i*59,691,51);
                        Fill(row,C(i%2==0?"211E3C":"1B1934"));
                        Label(row,"Label",new[]{"轮次","等级与经验","资质","本轮祝福"}[i],20,0,140,51,21,Soft,true);
                        Label(row,"Before","",173,0,187,51,22,Cream,true);
                        Label(row,"Arrow","→",373,0,45,51,24,Honey);
                        Label(row,"After","",461,0,219,51,22,i==3?C("FFAB99"):Honey,true);
                    }
                    Label(r,"Hint","已出发的冒险继续使用出发时的使魔资料。",4,476,680,38,20,Soft,true);
                    return r.gameObject;
                }
            }
        }
    }
}
