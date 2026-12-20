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
                internal const string PathRoot="Assets/Terrias/GUI/SpiritWarehouse";
                internal const string ScenePath="Assets/Preview/SpiritWarehouse.unity";
                static GameObject Seed(string name,Func<GameObject> build)=>EnsurePrefab(PathRoot+"/"+name+".prefab",build);
                static GameObject Source(string path)=>AssetDatabase.LoadAssetAtPath<GameObject>(path+".prefab")??throw new FileNotFoundException(path);
                static void Illustration(Transform p,string id,int x,int y,int w,int h)
                {
                    var r=Box(p,id,x,y,w,h);
                    r.pivot=Vector2.one*.5f;
                    r.anchoredPosition=new Vector2(x+w*.5f,-y-h*.5f);
                    Artwork(r);
                }
                static void Fit(RectTransform r,int w,int h)
                {
                    r.sizeDelta=new Vector2(w,h);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                }
                static RectTransform Hit(Transform p,string key,int x,int y,int w,int h)
                {
                    var r=Box(p,key,x,y,w,h);Fill(r,Color.clear).raycastTarget=true;ButtonAt(r);return r;
                }
                static void AlignRight(Transform p,string id,string text,int x,int y,int w,int h,int size,Color? color=null)
                    =>Label(p,id,text,x,y,w,h,size,color??Soft).alignment=TextAlignmentOptions.MidlineRight;
                static RectTransform IconCommand(Transform p,string id,string text,int x,int y,int width,int h,int inset)
                {
                    var r=Command(p,id,text,x,y,width,h);
                    int icon=h>56?28:23;
                    Art(r,"Icon",inset,(h-icon)/2,icon,icon);
                    var label=(RectTransform)r.Find("Label");
                    label.anchoredPosition=new Vector2(inset+icon+7,-1);
                    label.sizeDelta=new Vector2(width-inset*2-icon-5,h-2);
                    return r;
                }
                static void Lookup(Transform p,int width)
                {
                    var search=Place(p,"Search",Source(Core+"Inputs/Prefabs/SearchBox"),0,0);
                    Fit(search,width-244,54);
                    IconCommand(p,"Filter","筛选",width-234,0,112,54,11);
                    IconCommand(p,"Sort","排序",width-112,0,112,54,11);
                }
                static void Pager(Transform p,int width,int y,string title)
                {
                    var r=Box(p,"Index",0,y,width,44);
                    Skin(Box(r,"Mark",0,10,23,23),"Decorations/SectionLozenge");
                    Label(r,"Title",title,32,0,148,44,25,Honey,true,true);
                    Label(r,"Count","",184,0,160,44,20,Soft,true);
                    Command(r,"Previous","‹",width-179,0,46,44);
                    Label(r,"Page","",width-132,0,85,44,21,Honey);
                    Command(r,"Next","›",width-46,0,46,44);
                }
                static GameObject Mini()
                {
                    var r=Root("CollectionTile",129,151);
                    Frame(r);
                    Illustration(r,"Portrait",12,10,105,84);
                    Art(r,"Element",8,8,25,25);
                    Art(r,"Lock",99,8,22,22);
                    Label(r,"Name","",4,95,121,28,20,Cream,false,true);
                    Label(r,"Level","",4,122,121,23,17,Soft);
                    return r.gameObject;
                }
                static GameObject Collection()
                {
                    var r=Root("Collection",548,740);
                    Lookup(r,548);Pager(r,548,64,"全部精灵");
                    var slot=Seed("CollectionTile",Mini);
                    for(int i=0;i<12;i++)Place(r,"Item"+i,slot,i%4*139,117+i/4*161);
                    var none=Box(r,"None",0,117,548,473);
                    Fill(none,C("181831"));Label(none,"Text","没有匹配的精灵",20,154,508,52,25,Soft);
                    Command(none,"Reset","清空条件",172,234,204,54);
                    var band=Box(r,"Squad",0,601,548,139);
                    Skin(Box(band,"Mark",0,10,23,23),"Decorations/SectionLozenge");
                    Label(band,"Heading","默认编队",32,0,116,44,25,Honey,true,true);
                    Label(band,"Count","",155,0,125,44,20,Soft,true);
                    var edit=Hit(band,"Edit",398,0,150,44);
                    AlignRight(edit,"Label","调整编队  ›",0,0,146,44,21,Honey);
                    for(int i=0;i<6;i++)
                    {
                        var cell=Tile(band,"Slot"+i,93*i,54,83,84);
                        Illustration(cell,"Portrait",14,17,56,60);
                        Label(cell,"Empty","＋",8,10,67,62,29,Soft);
                        Label(cell,"Number",(i+1).ToString(),3,2,23,26,18,Honey);
                    }
                    return r.gameObject;
                }
                static void NightScene(Transform stage,int width,bool dark=false)
                {
                    Fill((RectTransform)stage,C("AB9167"));
                    Fill(Box(stage,"Night",2,2,width-4,736),C("12122D"));
                    var garden=Box(stage,"Garden",2,2,width-4,535);
                    garden.gameObject.AddComponent<RectMask2D>();
                    var bg=Box(garden,"Background",(width-1004)/2,0,1000,535);
                    Skin(bg,"@CourtNight").color=dark?C("6C6296"):C("E6E3FF");
                    Skin(Box(bg,"Dial",303,58,394,394),"Decorations/AstralDial").color=new Color(1,1,1,dark?.85f:.42f);
                    Skin(Box(garden,"Fade",0,306,width-4,229),"Surfaces/PortraitFade").preserveAspect=false;
                    var tag=Box(stage,"Badge",18,17,118,45);
                    Fill(tag,C("8C2F4D"));
                    Label(tag,"Label","",4,0,110,45,21,Honey,false,true);
                    var protect=Tile(stage,"Lock",width-65,17,47,47);
                    Art(protect,"Icon",10,10,27,27);
                    int mid=width/2;
                    Fill(Box(stage,"Left",77,463,mid-185,1),C("B99763"));
                    Fill(Box(stage,"Right",mid+108,463,mid-185,1),C("B99763"));
                    for(int i=0;i<5;i++)Label(stage,"Star"+i,"★",mid-88+36*i,441,32,44,29,Honey);
                }
                static GameObject Stage()
                {
                    var r=Root("Stage",500,740);NightScene(r,500);
                    Art(r,"Portrait",53,85,394,318);
                    var ring=Box(r,"Equipment",0,0,500,423);
                    Box(ring,"PortraitBounds",147,173,206,208);
                    int[] px={198,376,368,28,20},py={16,103,258,258,103};
                    for(int i=0;i<5;i++)
                    {
                        var s=Hit(ring,"Slot"+i,px[i],py[i],104,104);
                        Art(s,"Art",19,19,66,66);
                        Label(s,"Empty","＋",10,10,84,84,36,Soft);
                        Art(s,"Selected",-5,-5,114,114);
                        var tag=Box(s,"Tag",28,113,48,30);Fill(tag,Panel).raycastTarget=true;
                        Label(tag,"Label",Parts[i],0,0,48,30,21,Honey,false,true);
                    }
                    Art(r,"Element",123,498,38,38);
                    Label(r,"Name","",43,485,414,63,35,Cream,false,true);
                    Label(r,"Info","",19,550,462,42,22,Soft);
                    Label(r,"Experience","经验",26,602,148,34,19,Soft,true);
                    AlignRight(r,"Points","",278,602,196,34,19);
                    Fill(Box(r,"Track",26,641,448,12),C("3D3D56"));
                    Fill(Box(r,"Progress",28,643,444,8),C("79E1E6"));
                    Command(r,"First","培养",26,672,218,52,true);
                    Command(r,"Second","调整编队",256,672,218,52);
                    return r.gameObject;
                }
                static GameObject Master()
                {
                    var r=Root("SpiritWarehouse",1832,968);
                    r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;
                    Skin(r,"Surfaces/WindowField").raycastTarget=true;
                    Skin(Box(r,"Frame",0,0,1832,968),"Frames/WindowFrame",1.28f);
                    var top=Box(r,"Title",46,23,1740,84);
                    Art(top,"Icon",4,7,55,55);
                    Label(top,"Name","精灵仓库",78,0,204,72,40,Honey,true,true);
                    Skin(Box(top,"Left",280,21,216,30),"Decorations/TitleFillet").preserveAspect=false;
                    Skin(Box(top,"Right",1415,21,235,30),"Decorations/TitleFillet").preserveAspect=false;
                    string[] tabs={"精灵收藏","个体培养","圣遗物","默认编队"};
                    for(int i=0;i<4;i++)IconCommand(top,"Section"+i,tabs[i],519+220*i,4,208,62,i==2?40:27);
                    var close=Box(top,"Close",1674,4,60,60);
                    Skin(close,"Buttons/CloseFrame").raycastTarget=true;ButtonAt(close);
                    Skin(Box(close,"Cross",14,14,32,32),"Icons/Close");
                    Fill(Box(top,"Line",0,83,1740,1),C("77644C"));
                    Place(r,"Collection",Seed("Collection",Collection),46,125);
                    Place(r,"Stage",Seed("Stage",Stage),620,125);
                    Fill(Box(r,"Separator",1145,125,1,740),C("685E7E"));
                    var pages=Box(r,"Pages",1172,125,614,740);
                    for(int i=0;i<3;i++)IconCommand(pages,"Tab"+i,new[]{"属性","能力","装备"}[i],208*i,0,198,63,41);
                    foreach(string page in new[]{"Attributes","Abilities","Equipment","Comparison"})
                        Place(pages,page,Source(Dir+page),0,88);
                    Place(r,"Training",Seed("Training",Training),1172,125);
                    Place(r,"Formation",Seed("Formation",Formation),1172,125);
                    Place(r,"Inventory",Seed("Inventory",Inventory),46,125);
                    var empty=Box(r,"Empty",620,125,1166,740);
                    var bg=Skin(empty,"@CourtNight");bg.preserveAspect=false;bg.color=C("827399");
                    Fill(Box(empty,"Shade",0,0,1166,740),C("100F2890"));
                    Art(empty,"Icon",526,198,114,114);
                    Label(empty,"Title","精灵仓库还是空的",32,334,1102,63,38,Honey,false,true);
                    Label(empty,"Hint","在冒险中捕获精灵后，可在这里查看和培养。",32,413,1102,49,24,Cream);
                    var foot=Box(r,"Footer",46,885,1740,58);
                    Fill(Box(foot,"Line",0,0,1740,1),C("796649"));
                    Skin(Box(foot,"Mark",0,22,20,20),"Decorations/SectionLozenge");
                    Label(foot,"Hint","",31,8,992,49,20,Soft,true);
                    AlignRight(foot,"Keys","",1025,8,715,49,20);
                    Place(r,"Sheet",Seed("Sheet",Sheet),0,0);
                    foreach(string id in new[]{"Stage/Equipment","Collection/None","Pages/Abilities","Pages/Equipment","Pages/Comparison","Training","Formation","Inventory","Empty","Sheet"})
                    {
                        var target=r.Find(id).gameObject;target.SetActive(false);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(target);
                    }
                    return r.gameObject;
                }
                internal static GameObject EnsureMaster()
                {
                    if(!AssetDatabase.IsValidFolder(PathRoot))AssetDatabase.CreateFolder("Assets/Terrias/GUI","SpiritWarehouse");
                    return Seed("SpiritWarehouse",Master);
                }
            }
        }
    }
}
