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
            // Only create missing assets. The nested prefabs, including hand edits, own the layout.
            internal static partial class Solar
            {
                internal const string Folder="Assets/Terrias/GUI/SolarPreparation/";
                internal const string Scene="Assets/Preview/SolarPreparation.unity";
                internal const string Data="Assets/Preview/SolarPreparation/Samples.json";
                static readonly Color Light=C("FFF1CA"),Dim=C("BBB6D3"),Amber=C("FADB8F");
                static GameObject Piece(string name,Func<GameObject> create)=>EnsurePrefab(Folder+name+".prefab",create);
                static RectTransform Add(Transform p,string id,int x,int y,int w,int h,string skin)
                {
                    var r=Box(p,id,x,y,w,h);
                    Skin(r,skin).preserveAspect=false;
                    return r;
                }
                static RectTransform Panel(Transform p,string name,int x,int y,int w,int h)
                    =>Add(p,name,x,y,w,h,"Surfaces/SubtleSheet");
                static void RuleAt(Transform p,string id,int x,int y,int w,string color="645570")
                    =>Fill(Box(p,id,x,y,w,1),C(color));
                static void Left(Transform p,string name,string value,int x,int y,int w,int h,int size,Color? tone=null,bool bold=false)
                    =>Label(p,name,value,x,y,w,h,size,tone??Cream,true,bold);
                static void Right(Transform p,string name,string value,int x,int y,int w,int h,int size,Color? tone=null,bool bold=false)
                    =>Label(p,name,value,x,y,w,h,size,tone??Dim,false,bold).alignment=TextAlignmentOptions.MidlineRight;
                static RectTransform Hit(Transform p,string id,int x,int y,int w,int h)
                {
                    var r=Box(p,id,x,y,w,h);
                    Fill(r,Color.clear).raycastTarget=true;
                    ButtonAt(r);return r;
                }
                static void Icon(Transform p,string id,int x,int y,int w,int h)
                {
                    var r=Box(p,id,x,y,w,h);
                    r.pivot=Vector2.one*.5f;r.anchoredPosition=new Vector2(x+w*.5f,-y-h*.5f);
                    Artwork(r);
                }
                static RectTransform Heading(Transform p,string title,int x,int y,int width,int end=0)
                {
                    var r=Box(p,"Heading",x,y,width,50);
                    Add(r,"Mark",0,12,26,26,"Decorations/SectionLozenge");
                    int start=40+title.Length*30;
                    Left(r,"Label",title,37,0,start-33,50,28,Amber,true);
                    Add(r,"Fillet",start+14,19,width-end-start-27,12,"Decorations/SectionLine");
                    if(end>0)Right(r,"Count","",width-end,0,end,50,25,Light,true);
                    return r;
                }
                static void Hide(RectTransform r)
                {
                    r.gameObject.SetActive(false);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r.gameObject);
                }
                static void Pager(Transform p,int y,int width)
                {
                    var r=Box(p,"Pages",0,y,width,50);
                    Left(r,"Total","",0,0,250,50,21,Dim);
                    var mid=width/2;
                    Command(r,"Prev","‹",mid-129,0,66,48);
                    Label(r,"Number","",mid-62,0,124,49,22,Light);
                    Command(r,"Next","›",mid+63,0,66,48);
                    Right(r,"Hint","",width-398,0,398,50,20,Dim);
                }
                static void Segments(Transform p,string id,string[] names,int x,int y,int width,int h)
                {
                    var area=Box(p,id,x,y,width,h);
                    int stride=(width+8)/names.Length;
                    for(int i=0;i<names.Length;i++)Command(area,"Item"+i,names[i],i*stride,0,stride-8,h);
                }
                static void Search(Transform p,int x,int y,int width)
                {
                    var r=Place(p,"Search",AssetDatabase.LoadAssetAtPath<GameObject>(Core+"Inputs/Prefabs/SearchBox.prefab"),x,y);
                    r.sizeDelta=new Vector2(width,58);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                }
                static GameObject Header()
                {
                    var r=Root("Header",1780,98);
                    Add(r,"Orbit",-6,3,84,84,"Decorations/AstralDial");
                    Icon(r,"Seal",9,18,54,54);
                    Left(r,"Mode","日耀回忆",94,3,204,81,40,Amber,true);
                    Fill(Box(r,"Separator",286,27,1,34),C("A68C63"));
                    Left(r,"Title","开局整备",310,12,148,66,26,Light);
                    string[] names={"开局牌组","分配本源","选择祝福","确认整备"};
                    for(int i=0;i<4;i++)
                    {
                        int x=509+i*230;
                        var step=Hit(r,"Step"+i,x,10,192,70);
                        Add(step,"Orbit",0,3,64,64,"Decorations/AstralDial");
                        Label(step,"Index",(i+1).ToString(),0,2,64,65,24,Amber,false,true);
                        Left(step,"Name",names[i],74,3,116,64,25,Light,true);
                        if(i<3)RuleAt(r,"Trail"+i,x+193,45,32,"AE8A53");
                    }
                    Icon(r,"Avatar",1496,14,60,60);
                    Left(r,"Player","乌娜",1566,13,87,62,23,Light);
                    Command(r,"Close","收起",1658,16,122,56);
                    RuleAt(r,"Border",0,97,1780,"8E744D");
                    return r.gameObject;
                }
                static GameObject Footer()
                {
                    var r=Root("Footer",1780,87);
                    RuleAt(r,"Border",0,0,1780,"8E744D");
                    Command(r,"Back","上一步",0,21,172,62);
                    Left(r,"Tip","",202,18,796,66,22,Dim);
                    Right(r,"Progress","",992,19,449,64,24,Light);
                    Command(r,"Next","下一步",1470,18,310,68,true);
                    Add(r.Find("Next"),"Left",12,22,24,24,"Decorations/SectionLozenge");
                    Add(r.Find("Next"),"Right",274,22,24,24,"Decorations/SectionLozenge");
                    return r.gameObject;
                }
                // Same 196 x 296 coordinate space and separate face, art and text slots as Core CardDisplay.
                static GameObject Card()
                {
                    var r=Root("Card",196,296);
                    Fill(r,Color.clear).raycastTarget=true;ButtonAt(r);
                    Add(r,"Paper",0,0,196,296,"Deck/DeckPaper");
                    Icon(r,"Illustration",17,40,162,164);
                    Add(r,"Frame",0,0,196,296,"Deck/DeckGold");
                    Label(r,"Name","",41,4,114,31,20,Light,false,true);
                    Label(r,"Cost","",8,4,29,31,24,C("FFF197"),false,true);
                    Icon(r,"Rank",12,43,36,18);
                    Label(r,"Description","",14,214,168,55,17,Cream,false,false,true);
                    Label(r,"Tag","",11,267,174,23,16,Amber);
                    var check=Add(r,"Quantity",137,43,46,28,"Deck/DeckCount");
                    Label(check,"Count","",0,0,46,28,18,Mint,false,true);
                    Add(r,"Focus",-6,-6,208,308,"Indicators/FocusCorners");
                    return r.gameObject;
                }
                static GameObject Entry()
                {
                    var r=Root("Entry",548,50);
                    Add(r,"Selected",0,0,548,50,"Surfaces/CandidateSelected");
                    var info=Hit(r,"Info",0,0,363,50);
                    Icon(info,"Icon",9,4,42,42);
                    Label(info,"Cost","",54,0,63,50,19,Amber);
                    Left(info,"Name","",129,0,230,50,21,Light);
                    Command(r,"Minus","−",378,2,53,46);
                    Label(r,"Number","",431,0,61,50,23,Light,false,true);
                    Command(r,"Plus","＋",492,2,53,46);
                    return r.gameObject;
                }
                static GameObject Deck()
                {
                    var r=Root("Deck",1780,790);
                    Search(r,0,0,SearchWidth);
                    PackFilter(r);
                    Segments(r,"Costs",new[]{"全部","0 费","1 费","2 费","3 费以上"},CostX,0,CostsWidth,58);
                    var card=Piece("Card",Card);
                    for(int i=0;i<10;i++)
                    {
                        var item=Place(r,"Card"+i,card,6+i%5*232,82+i/5*330);
                        item.localScale=Vector3.one*1.065f;
                        PrefabUtility.RecordPrefabInstancePropertyModifications(item);
                    }
                    Label(r,"Empty","没有找到匹配的卡牌",0,310,1148,80,26,Dim);
                    Pager(r,738,1148);
                    var side=Panel(r,"Selection",1176,0,604,790);
                    Heading(side,"已选牌组",27,17,550,151);
                    var totals=Box(side,"Costs",29,79,546,89);
                    Left(totals,"Title","费用分布",0,3,117,78,22,Dim);
                    for(int i=0;i<4;i++)
                    {
                        var fee=Box(totals,"Fee"+i,122+106*i,0,104,88);
                        Label(fee,"Name",i==3?"3 费以上":i+" 费",0,57,104,31,18,Dim);
                        Fill(Box(fee,"Bar",19,38,66,16),C("C1AAE9"));
                        Label(fee,"Count","",0,0,104,30,21,Light,false,true);
                    }
                    RuleAt(side,"Base",154,133,416,"71648C");
                    RuleAt(side,"Border",27,181,550);
                    var row=Piece("Entry",Entry);
                    for(int i=0;i<11;i++)Place(side,"Row"+i,row,28,194+52*i);
                    Icon(side,"EmptyArt",205,302,194,194);
                    Label(side,"Empty","点击左侧卡牌，加入开局牌组",33,525,538,42,22,Dim);
                    return r.gameObject;
                }
                static GameObject Gift()
                {
                    var r=Root("Gift",560,147);
                    Frame(r);
                    Icon(r,"Art",18,26,94,94);
                    Left(r,"Name","",134,13,299,42,25,Honey,true);
                    Label(r,"Count","",443,13,101,40,21,Mint,false,true);
                    Label(r,"Description","",134,56,404,76,21,Cream,true,false,true);
                    return r.gameObject;
                }
                static GameObject Blessings()
                {
                    var r=Root("Blessings",1780,790);
                    Segments(r,"Tiers",new[]{"四阶","三阶","二阶","一阶"},0,0,1148,58);
                    var gift=Piece("Gift",Gift);
                    for(int i=0;i<8;i++)Place(r,"Gift"+i,gift,i%2*586,81+i/2*163);
                    Pager(r,738,1148);
                    var side=Panel(r,"Selection",1176,0,604,790);
                    Heading(side,"已选祝福",27,17,550,151);
                    int y=82;
                    for(int j=0;j<4;j++)
                    {
                        var tier=Box(side,"Tier"+j,26,y,551,163);
                        Left(tier,"Title",new[]{"四阶","三阶","二阶","一阶"}[j],2,0,98,38,22,Amber,true);
                        RuleAt(tier,"Line",73,20,397);
                        Right(tier,"Count","",474,0,76,38,21);
                        for(int i=0;i<new[]{2,3,5,5}[j];i++)
                        {
                            var slot=Tile(tier,"Slot"+i,i*112,47,102,104);
                            Icon(slot,"Art",21,6,60,60);
                            Label(slot,"Name","",2,67,98,31,18,Light);
                        }
                        y+=171;
                    }
                    return r.gameObject;
                }
            }
        }
    }
}
