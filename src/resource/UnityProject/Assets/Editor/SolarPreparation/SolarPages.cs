using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Bag
        {
            internal static partial class Solar
            {
                static GameObject Attribute()
                {
                    var r=Root("Attribute",1104,116);
                    var details=Hit(r,"Details",0,0,773,112);
                    Icon(details,"Icon",0,11,82,82);
                    Left(details,"Title","",104,0,125,48,26,Light,true);
                    Right(details,"Base","",390,2,154,42,22,Dim);
                    Label(details,"Bonus","",544,0,85,44,22,Mint,false,true);
                    Right(details,"Value","",640,0,127,46,26,Light,true);
                    var bar=Box(details,"Track",105,61,660,11);
                    Fill(bar,C("423853"));
                    Fill(Box(bar,"Added",0,0,600,11),Amber);
                    Fill(Box(bar,"Current",0,0,93,11),C("FFF4D8"));
                    for(int i=0;i<4;i++)
                    {
                        var mark=Box(bar,"Threshold"+i,156+i*165,-3,18,18);
                        Add(mark,"Gem",0,0,18,18,"Decorations/SectionLozenge");
                        Label(mark,"Point",((i+1)*10).ToString(),-14,22,46,27,17,Dim);
                    }
                    Command(r,"Minus","−1",817,22,82,56);
                    Command(r,"Plus","＋1",913,22,82,56);
                    Command(r,"More","＋5",1009,22,92,56);
                    return r.gameObject;
                }
                static GameObject Origins()
                {
                    var r=Root("Origins",1780,790);
                    var figure=Panel(r,"Figure",0,0,583,790);
                    var mask=Box(figure,"Visual",3,3,577,650);
                    mask.gameObject.AddComponent<RectMask2D>();
                    Add(mask,"Stars",-42,15,673,673,"Decorations/AstralDial").GetComponent<Image>().color=C("FFDC9A6D");
                    Icon(mask,"Portrait",-114,12,802,724);
                    Add(mask,"Fade",0,460,577,190,"Surfaces/PortraitFade");
                    Label(figure,"Name","乌娜",31,655,521,67,42,Honey,false,true);
                    Label(figure,"Caption","",45,723,493,44,23,Dim);
                    Add(figure,"WingLeft",63,675,139,22,"Decorations/TitleFillet");
                    Add(figure,"WingRight",381,675,139,22,"Decorations/TitleFillet");
                    var stats=Box(r,"Distribution",637,0,1143,790);
                    Heading(stats,"分配本源",0,0,910,228);
                    Command(stats,"Reset","重置分配",955,0,188,53);
                    RuleAt(stats,"Rule",0,73,1143);
                    var attr=Piece("Attribute",Attribute);
                    for(int i=0;i<4;i++)Place(stats,"Row"+i,attr,14,99+i*122);
                    var rewards=Panel(stats,"Rewards",0,592,1143,198);
                    Left(rewards,"Title","超凡祝福",30,12,158,50,25,Amber,true);
                    Left(rewards,"Note","",194,14,902,46,21,Dim);
                    for(int i=0;i<4;i++)
                    {
                        var bonus=Box(rewards,"Bonus"+i,31+276*i,82,264,91);
                        Icon(bonus,"Icon",0,2,82,82);
                        Left(bonus,"Name","",95,0,167,43,22,Light,true);
                        Left(bonus,"Condition","",95,44,167,34,19,Dim);
                    }
                    return r.gameObject;
                }
                static GameObject Review()
                {
                    var r=Root("Review",1780,790);
                    var info=Panel(r,"Origins",0,0,502,790);
                    Heading(info,"本源分配",25,18,452,125);
                    var portrait=Box(info,"Visual",3,82,496,273);
                    portrait.gameObject.AddComponent<RectMask2D>();
                    Add(portrait,"Orbit",1,-70,494,494,"Decorations/AstralDial").GetComponent<Image>().color=C("FCE0A65C");
                    Icon(portrait,"Portrait",2,-24,492,346);
                    Add(portrait,"Fade",0,206,496,67,"Surfaces/PortraitFade");
                    for(int i=0;i<4;i++)
                    {
                        var row=Box(info,"Row"+i,25,372+79*i,452,74);
                        Icon(row,"Icon",6,8,54,54);
                        Left(row,"Name","",80,4,102,63,24,Light,true);
                        Right(row,"Delta","",187,4,101,63,22,Mint);
                        Right(row,"Value","",296,4,141,63,25,Light,true);
                        RuleAt(row,"Rule",5,73,442,"4F4764");
                    }
                    var deck=Panel(r,"Deck",528,0,544,790);
                    Heading(deck,"开局牌组",25,18,494,125);
                    for(int i=0;i<11;i++)
                    {
                        var row=Box(deck,"Row"+i,26,83+55*i,492,54);
                        Icon(row,"Icon",5,4,46,46);
                        Label(row,"Cost","",58,0,74,54,20,Amber);
                        Left(row,"Name","",148,0,234,54,22,Light);
                        Right(row,"Copies","",385,0,95,54,22,Mint,true);
                    }
                    var gifts=Panel(r,"Blessings",1098,0,682,790);
                    Heading(gifts,"开局祝福",25,18,632,154);
                    for(int i=0;i<4;i++)
                    {
                        var section=Box(gifts,"Tier"+i,26,82+i*154,630,146);
                        Left(section,"Label",new[]{"四阶","三阶","二阶","一阶"}[i],6,0,97,38,22,Amber,true);
                        RuleAt(section,"Border",74,20,552);
                        for(int j=0;j<new[]{2,3,5,5}[i];j++)
                        {
                            var slot=Box(section,"Slot"+j,126*j,42,126,104);
                            Icon(slot,"Icon",32,0,62,62);
                            Label(slot,"Name","",0,65,126,35,19,Light);
                        }
                    }
                    Command(info,"Edit","调整本源",25,710,452,55);
                    Command(deck,"Edit","调整牌组",25,710,494,55);
                    Command(gifts,"Edit","调整祝福",25,710,632,55);
                    return r.gameObject;
                }
                static GameObject Detail()
                {
                    var r=Root("Detail",1896,1056);
                    Fill(r,C("030318CF")).raycastTarget=true;
                    var panel=Box(r,"Dialog",455,205,986,646);
                    Skin(panel,"Surfaces/WindowField").raycastTarget=true;
                    Add(panel,"Frame",0,0,986,646,"Frames/WindowFrame");
                    var card=Place(panel,"Card",Piece("Card",Card),63,58);
                    card.localScale=Vector3.one*1.78f;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(card);
                    Add(panel,"Orbit",42,139,386,386,"Decorations/AstralDial");
                    Icon(panel,"Art",124,216,220,220);
                    Heading(panel,"查看详情",453,87,453);
                    Left(panel,"Title","",455,167,470,79,37,Light,true);
                    Left(panel,"Kind","",457,252,464,44,22,Amber);
                    Label(panel,"Text","",457,313,457,157,25,Cream,true,false,true);
                    Command(panel,"Close","返回",454,501,455,63,true);
                    return r.gameObject;
                }
                static GameObject Master()
                {
                    var r=Root("SolarPreparation",1896,1056);
                    r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;
                    Skin(r,"Surfaces/WindowField").raycastTarget=true;
                    var fabric=Box(r,"Backdrop",7,7,1882,1042);
                    fabric.gameObject.AddComponent<RectMask2D>();
                    Add(fabric,"Dial",1324,-352,935,935,"Decorations/AstralDial").GetComponent<Image>().color=C("FFDF9921");
                    Add(fabric,"Trail",-200,494,1136,598,"Decorations/StarTrail").GetComponent<Image>().color=C("FFF4E06C");
                    Skin(Box(r,"Frame",0,0,1896,1056),"Frames/WindowFrame",1.22f);
                    Place(r,"Header",Piece("Header",Header),58,17);
                    Place(r,"Deck",Piece("Deck",Deck),58,137);
                    Hide(Place(r,"Origins",Piece("Origins",Origins),58,137));
                    Hide(Place(r,"Blessings",Piece("Blessings",Blessings),58,137));
                    Hide(Place(r,"Review",Piece("Review",Review),58,137));
                    Place(r,"Footer",Piece("Footer",Footer),58,944);
                    Hide(Place(r,"Detail",Piece("Detail",Detail),0,0));
                    AddPicker(r);
                    return r.gameObject;
                }
                internal static GameObject Make()=>Piece("SolarPreparation",Master);
            }
        }
    }
}
