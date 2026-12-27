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
                internal const string Folder="Assets/Terrias/GUI/FamiliarHouse/";
                internal const string SceneFile="Assets/Preview/FamiliarHouse.unity";
                static GameObject Seed(string name,Func<GameObject> create)=>EnsurePrefab(Folder+name+".prefab",create);
                static RectTransform Add(Transform p,string id,Func<GameObject> build,int x,int y)=>
                    Place(p,id,Seed(id,build),x,y);
                static void Hide(Transform p,params string[] keys)
                {
                    foreach(string key in keys)
                    {
                        var child=p.Find(key).gameObject;
                        child.SetActive(false);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(child);
                    }
                }
                static RectTransform ButtonArea(Transform p,string id,int x,int y,int w,int h)
                {
                    var r=Box(p,id,x,y,w,h);
                    Fill(r,Color.clear).raycastTarget=true;ButtonAt(r);return r;
                }
                // uGUI uses the pivot when fitting a preserved-aspect sprite. A room occupant
                // stands on its platform, while cards and close-ups centre the same illustration.
                static void Illustration(Transform p,string id,int x,int y,int w,int h,bool grounded=false)
                {
                    var r=Box(p,id,x,y,w,h);
                    r.pivot=new Vector2(.5f,grounded?0:.5f);
                    r.anchoredPosition=new Vector2(x+w*.5f,-y-h*(1-r.pivot.y));
                    Artwork(r);
                }
                static void Right(Transform p,string id,string value,int x,int y,int w,int h,int size,Color? tone=null)
                    =>Label(p,id,value,x,y,w,h,size,tone??Soft).alignment=TextAlignmentOptions.MidlineRight;
                static RectTransform ActionButton(Transform p,string id,string title,int x,int y,int w,int h,bool main=false)
                {
                    var r=Command(p,id,title,x,y,w,h,main);
                    Art(r,"Icon",16,(h-27)/2,27,27);
                    var label=(RectTransform)r.Find("Label");
                    label.anchoredPosition=new Vector2(48,-1);label.sizeDelta=new Vector2(w-59,h-2);
                    return r;
                }
                static void Input(Transform p,string id,int x,int y,int w,bool search=true)
                {
                    string path=Core+"Inputs/Prefabs/"+(search?"SearchBox":"InputField")+".prefab";
                    var r=Place(p,id,AssetDatabase.LoadAssetAtPath<GameObject>(path),x,y);
                    r.sizeDelta=new Vector2(w,54);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                }
                static void Close(Transform p,int x,int y,int size)
                {
                    var close=Box(p,"Close",x,y,size,size);
                    Skin(close,"Buttons/CloseFrame").raycastTarget=true;ButtonAt(close);
                    Skin(Box(close,"Cross",size/4,size/4,size/2,size/2),"Icons/Close");
                }
                static void Backdrop(RectTransform r)
                {
                    Skin(r,"Surfaces/WindowField").raycastTarget=true;
                    Skin(Box(r,"Frame",0,0,r.sizeDelta.x,r.sizeDelta.y),"Frames/WindowFrame",1.28f);
                }
                static RectTransform Heading(Transform p,string id,string text,int y,int w=692,int end=0,int space=0)
                {
                    var r=Box(p,id,0,y,w,44);
                    Skin(Box(r,"Mark",0,11,23,23),"Decorations/SectionLozenge");
                    int tw=space>0?space:text.Length*27+9;
                    Label(r,"Title",text,31,0,tw,44,25,Honey,true,true);
                    Skin(Box(r,"Line",tw+42,16,w-tw-48-end,12),"Decorations/SectionLine").preserveAspect=false;
                    if(end>0)Right(r,"Note","",w-end,0,end,44,20);
                    return r;
                }
                static GameObject Resident()
                {
                    var r=Root("Resident",224,304);
                    Fill(r,Color.clear).raycastTarget=true;ButtonAt(r);
                    Art(r,"Glow",0,23,224,219);
                    Art(r,"Base",16,198,192,43);
                    r.Find("Base").GetComponent<Image>().preserveAspect=false;
                    Illustration(r,"Portrait",11,30,202,190,true);
                    Art(r,"Pointer",95,-7,34,33);
                    Art(r,"Plate",8,226,208,71);
                    r.Find("Plate").GetComponent<Image>().preserveAspect=false;
                    Label(r,"Name","",29,229,166,33,23,Cream,false,true);
                    Label(r,"Level","",18,262,188,31,19,Soft);
                    return r.gameObject;
                }
                static GameObject Room()
                {
                    var r=Root("Room",977,674);
                    Fill(r,C("C9A369"));
                    var stage=Box(r,"Interior",2,2,973,670);
                    stage.gameObject.AddComponent<RectMask2D>();
                    Skin(Box(stage,"Gallery",-49,0,1071,670),"@WitchGallery").color=C("B3ABCB");
                    Fill(Box(stage,"Shade",0,0,973,670),C("21103B32"));
                    var source=Seed("Resident",Resident);
                    for(int i=0;i<8;i++)
                    {
                        bool outer=i%4==0||i%4==3;
                        int y=i<4?(outer?38:29):(outer?342:350);
                        Place(r,"Resident"+i,source,24+i%4*235,y);
                    }
                    return r.gameObject;
                }
                static GameObject Card()
                {
                    var r=Root("Member",317,194);
                    Frame(r);
                    Art(r,"Glow",66,-2,185,181);
                    Illustration(r,"Portrait",84,21,149,105);
                    Label(r,"Level","",12,5,104,32,20,Soft,true);
                    Right(r,"Status","",167,5,136,32,20,Honey);
                    Label(r,"Name","",7,124,303,33,23,Cream,false,true);
                    Label(r,"Info","",7,156,303,30,19,Soft);
                    return r.gameObject;
                }
                static GameObject Roster()
                {
                    var r=Root("Roster",977,674);
                    Heading(r,"Heading","全部使魔",0,977,100,159);
                    var source=Seed("Member",Card);
                    for(int i=0;i<9;i++)Place(r,"Member"+i,source,329*(i%3),56+211*(i/3));
                    return r.gameObject;
                }
                static GameObject Master()
                {
                    var r=Root("FamiliarHouse",1816,966);
                    r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;
                    Backdrop(r);
                    var top=Box(r,"Title",46,23,1724,84);
                    var emblem=Box(top,"Icon",1,4,72,62);
                    emblem.pivot=Vector2.one*.5f;emblem.anchoredPosition=new Vector2(37,-35);
                    Skin(emblem,"@FamiliarSeal");
                    Label(top,"Label","使魔小屋",86,0,201,72,40,Honey,true,true);
                    Skin(Box(top,"Left",273,21,226,30),"Decorations/TitleFillet").preserveAspect=false;
                    Skin(Box(top,"Right",1401,21,231,30),"Decorations/TitleFillet").preserveAspect=false;
                    string[] tabs={"使魔名录","成长路线","本轮祝福","使魔重生"};
                    for(int i=0;i<4;i++)ActionButton(top,"Tab"+i,tabs[i],519+219*i,4,206,62);
                    Close(top,1663,5,60);
                    Fill(Box(top,"Rule",0,83,1724,1),C("77644C"));
                    var left=Box(r,"Selection",46,125,977,743);
                    Input(left,"Search",0,0,503);
                    ActionButton(left,"Filter","筛选",516,0,132,54);
                    ActionButton(left,"Sort","排序",661,0,132,54);
                    ActionButton(left,"Switch","名册视图",806,0,171,54);
                    Add(left,"Room",Room,0,69);
                    Add(left,"Roster",Roster,0,69);
                    var empty=Box(left,"Empty",0,69,977,674);
                    Fill(empty,C("100B2BB5"));
                    Label(empty,"Text","没有符合条件的使魔",100,246,777,58,31,Honey,false,true);
                    Command(empty,"Clear","清空条件",372,345,233,60);
                    Fill(Box(r,"Split",1050,125,1,743),C("685E7E"));
                    var right=Box(r,"Detail",1077,125,693,743);
                    var body=Viewport(right,0,713,666);
                    body.sizeDelta=new Vector2(0,665);PrefabUtility.RecordPrefabInstancePropertyModifications(body);
                    Add(body,"Profile",Profile,0,0);
                    Add(body,"Summary",Summary,0,0);
                    Add(body,"Overview",Overview,0,264);
                    Add(body,"Growth",Growth,0,253);
                    Add(body,"Blessings",Blessings,0,141);
                    Add(body,"Rebirth",Rebirth,0,145);
                    var actions=Box(right,"Actions",0,685,693,58);
                    ActionButton(actions,"History","往轮历程",0,0,199,58);
                    ActionButton(actions,"Guide","祝福图鉴",211,0,199,58);
                    ActionButton(actions,"Primary","选择最终祝福",422,0,271,58,true);
                    Label(r,"Hint","选中使魔后查看资料",1077,390,693,164,28,Soft);
                    var foot=Box(r,"Footer",46,886,1724,56);
                    Fill(Box(foot,"Line",0,0,1724,1),C("796649"));
                    Skin(Box(foot,"Mark",0,21,21,21),"Decorations/SectionLozenge");
                    Label(foot,"Hint","",32,7,994,49,20,Soft,true);
                    Right(foot,"Keys","← →   切换使魔　　 Q  E   切换分页　　 Esc   关闭",1018,7,707,49,20);
                    Add(r,"Overlay",Overlay,0,0);
                    Hide(r,"Overlay","Hint","Selection/Empty","Selection/Roster");
                    Hide(body,"Summary","Growth","Blessings","Rebirth");
                    return r.gameObject;
                }
                internal static GameObject EnsureMaster()
                {
                    if(!AssetDatabase.IsValidFolder(Folder.TrimEnd('/')))AssetDatabase.CreateFolder("Assets/Terrias/GUI","FamiliarHouse");
                    return Seed("FamiliarHouse",Master);
                }
            }
        }
    }
}
