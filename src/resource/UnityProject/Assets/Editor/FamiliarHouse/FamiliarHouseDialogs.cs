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
                static RectTransform Dialog(string id,string title,int w,int h)
                {
                    var r=Root(id,w,h);
                    Backdrop(r);
                    Skin(Box(r,"Mark",46,54,22,22),"Decorations/SectionLozenge");
                    Label(r,"Title",title,83,31,355,63,31,Honey,true,true);
                    Skin(Box(r,"Line",441,50,w-580,30),"Decorations/TitleFillet").preserveAspect=false;
                    Close(r,w-98,36,51);
                    Fill(Box(r,"Rule",46,107,w-92,1),C("796649"));
                    return r;
                }
                static GameObject Portrait()
                {
                    var r=Dialog("Portrait","使魔档案",1210,694);
                    var plate=Box(r,"Stage",49,143,462,500);Fill(plate,C("C4A36D"));
                    var bg=Box(plate,"Interior",2,2,458,496);
                    bg.gameObject.AddComponent<RectMask2D>();
                    Skin(Box(bg,"Garden",-168,0,793,496),"@FamiliarGarden").color=C("B1A9C4");
                    Skin(Box(bg,"Dial",7,26,444,444),"Decorations/AstralDial").color=C("FFFFFF9A");
                    Art(bg,"Glow",0,19,458,458);
                    Illustration(plate,"Art",28,25,406,450);
                    Label(r,"Name","",548,150,612,76,36,Honey,true,true,true);
                    Label(r,"Info","",548,227,612,43,22,Soft,true);
                    Label(r,"Story","",548,273,612,120,22,Cream,true,false,true);
                    var detail=Box(r,"Trait",548,403,612,228);
                    Heading(detail,"Heading","天生特性",0,612);
                    Art(detail,"Icon",0,58,78,78);
                    Label(detail,"Name","",99,57,490,77,27,Honey,true,true);
                    Label(detail,"Description","",0,143,612,86,22,Cream,true,false,true);
                    return r.gameObject;
                }
                static GameObject BlessingCard()
                {
                    var r=Root("BlessingCard",146,145);
                    Frame(r);
                    Art(r,"Icon",38,14,70,70);
                    Label(r,"Name","",4,86,138,51,20,Cream,false,false,true);
                    Art(r,"Tick",115,9,21,21);
                    return r.gameObject;
                }
                static GameObject Guide()
                {
                    var r=Dialog("Guide","祝福图鉴",1460,887);
                    Input(r,"Search",49,131,715);
                    for(int i=0;i<3;i++)Command(r,"Kind"+i,new[]{"全部","成长","最终"}[i],780+136*i,131,124,54);
                    ActionButton(r,"Species","仅看本种族",1189,131,221,54);
                    var entries=Box(r,"List",50,206,831,637);
                    var body=Viewport(entries,0,831,637);
                    var tile=Seed("BlessingCard",BlessingCard);
                    for(int i=0;i<47;i++)Place(body,"Item"+i,tile,2+162*(i%5),2+158*(i/5));
                    Label(entries,"Empty","没有符合条件的祝福",10,220,793,88,26,Soft);
                    Fill(Box(r,"Divider",900,206,1,637),C("625675"));
                    var info=Box(r,"Info",926,206,484,637);
                    Heading(info,"Heading","祝福详情",0,484,151);
                    var content=Box(info,"Details",0,56,484,570);
                    Art(content,"Icon",6,24,91,91);
                    Label(content,"Kind","",124,24,357,37,21,Soft,true);
                    Label(content,"Name","",124,62,357,53,29,Honey,true,true);
                    Label(content,"Text","",6,128,470,158,23,Cream,true,false,true);
                    Skin(Box(content,"Rule",0,301,480,14),"Decorations/SectionLine").preserveAspect=false;
                    Illustration(content,"Portrait",4,342,83,76);
                    Label(content,"Owner","",107,342,362,76,24,Cream,true,true,true);
                    Label(content,"State","",6,441,474,43,22,Mint,true,true);
                    Label(content,"Note","实际可选项以本轮候选为准。",6,489,470,58,20,Soft,true);
                    return r.gameObject;
                }
                static GameObject History()
                {
                    var r=Dialog("History","往轮历程",1172,734);
                    Illustration(r,"Portrait",78,151,190,182);
                    Label(r,"Name","",47,344,248,73,25,Honey,false,true,true);
                    var list=Box(r,"Rounds",57,438,244,244);
                    var body=Viewport(list,0,244,244);
                    for(int i=0;i<2;i++)Command(body,"Round"+i,"",0,i*67,219,56);
                    var info=Box(r,"Record",340,135,777,553);
                    Fill(Box(r,"Split",308,134,1,550),C("625675"));
                    Heading(info,"Heading","往轮祝福",0,776,333);
                    for(int i=0;i<4;i++)
                    {
                        var row=Box(info,"Entry"+i,0,57+120*i,777,118);
                        Art(row,"Icon",0,23,70,70);
                        Label(row,"Name","",91,6,342,41,25,Honey,true,true);
                        Right(row,"Kind","",452,6,310,41,20);
                        Label(row,"Effect","",91,45,672,65,21,Cream,true,false,true);
                        Fill(Box(row,"Line",0,117,772,1),C("4F4968"));
                    }
                    Label(r,"Empty","首次重生后，可在这里查阅上一轮的祝福与资质。",345,283,772,133,24,Soft);
                    return r.gameObject;
                }
                static GameObject Prompt()
                {
                    var r=Dialog("Prompt","修改名字",856,502);
                    Illustration(r,"Icon",57,135,114,107);
                    Label(r,"Heading","",198,128,599,73,27,Honey,true,true,true);
                    Label(r,"Sub","",198,201,599,40,21,Soft,true);
                    Input(r,"Input",56,271,740,false);
                    Label(r,"Help","",59,335,726,41,20,Soft,true);
                    Label(r,"Body","",58,241,737,91,23,Cream,true,false,true);
                    var note=Box(r,"Warning",56,337,742,51);
                    Fill(note,C("442338"));
                    Label(note,"Text","本轮选定后无法更换，已出发的冒险不受影响。",14,0,713,51,21,C("FFD09C"),true);
                    Command(r,"Cancel","取消",57,405,357,56);
                    Command(r,"Apply","确认",436,405,361,56,true);
                    return r.gameObject;
                }
                static GameObject Restart()
                {
                    var r=Dialog("Restart","确认重生",905,657);
                    Illustration(r,"Portrait",54,127,139,129);
                    Label(r,"Name","",214,125,637,76,27,Honey,true,true,true);
                    Label(r,"Info","",214,202,637,44,21,Soft,true);
                    for(int i=0;i<4;i++)
                    {
                        var owned=Tile(r,"Owned"+i,50+204*i,283,190,112,false);
                        Art(owned,"Icon",67,10,56,56);
                        Label(owned,"Name","",3,71,184,33,20,Cream,false,true);
                    }
                    var notice=Box(r,"Warning",50,418,803,73);Fill(notice,C("462435"));
                    Label(notice,"Text","重生会清除以上祝福和本轮经验，重新确定资质，从 1 级开始。",17,0,766,73,22,C("FFD09C"),true,false,true);
                    Label(r,"Hint","名字和本轮记录会保留，已出发的冒险不受影响。",53,497,790,50,21,Soft,true);
                    Command(r,"Cancel","取消",51,560,391,56);
                    var confirm=Command(r,"Apply","确认重生",461,560,391,56);
                    confirm.GetComponent<Image>().sprite=SpriteOf("Buttons/DangerFace");
                    confirm.Find("Rim").GetComponent<Image>().sprite=SpriteOf("Buttons/DangerRim");
                    return r.gameObject;
                }
                static GameObject Options()
                {
                    var r=Dialog("Options","筛选使魔",623,461);
                    for(int i=0;i<4;i++)Command(r,"Option"+i,"",50,134+i*74,523,59);
                    return r.gameObject;
                }
                static GameObject Overlay()
                {
                    var r=Root("Overlay",1816,966);
                    Fill(Box(r,"Shade",-4096,-2048,10008,5062),C("03031DCA")).raycastTarget=true;
                    void AddDialog(string id,Func<GameObject> build)
                    {
                        var asset=Seed(id,build);
                        var size=((RectTransform)asset.transform).sizeDelta;
                        Place(r,id,asset,(1816-size.x)/2,(966-size.y)/2);
                        Hide(r,id);
                    }
                    AddDialog("Portrait",Portrait);AddDialog("Guide",Guide);AddDialog("History",History);
                    AddDialog("Prompt",Prompt);AddDialog("Restart",Restart);AddDialog("Options",Options);
                    return r.gameObject;
                }
            }
        }
    }
}
