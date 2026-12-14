using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string SpiritFolder="Assets/Terrias/GUI/LibraryBook";
        const string BookFolder=SpiritFolder+"/Prefabs/";
        const string Shared=LibraryArtwork.Folder+"/Prefabs/";
        const string Volume=BookFolder+"SpiritArchive.prefab";
        const string BookScene="Assets/Preview/SpiritArchive.unity";
        const string BookBundle="spiritarchive.bundle";
        static readonly string[] Sections={"Collection","Training","Inventory","Formation"};
        static readonly string[] Captions={"收藏","培养","圣遗物","编队"};
        static readonly string[] Parts={"花","羽","沙","杯","冠"};
        static readonly Color Sepia=new Color32(132,80,47,255);
        static readonly Color Night=new Color32(27,24,52,255);

        static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)=>Top(name,parent,x,y,w,h);
        static TextMeshProUGUI L(Transform parent,string id,string value,float x,float y,float w,float h,int size,
            Color? color=null,bool left=false)=>Caption(Box(parent,id,x,y,w,h),value,size,color??Ink,left);
        static Image Fill(RectTransform rect,Color color)
        {
            var image=rect.gameObject.AddComponent<Image>();
            image.raycastTarget=false;
            image.color=color;
            return image;
        }
        static Image Pic(RectTransform rect,string file,bool terrias=false,bool sliced=false)
        {
            var img=Fill(rect,Color.white);
            var dir=terrias?SpiritFolder:LibraryArtwork.Folder;
            img.sprite=AssetDatabase.LoadAssetAtPath<Sprite>(dir+"/Sprites/"+file+".png");
            if(!img.sprite)throw new InvalidDataException(file);
            img.type=sliced?Image.Type.Sliced:Image.Type.Simple;
            img.preserveAspect=!sliced;
            return img;
        }
        static void Rule(Transform parent,string name,float x,float y,float width)
        {
            Fill(Box(parent,name,x,y,width,2),new Color32(124,70,42,155));
        }
        static void Section(Transform parent,string name,string caption,float y)
        {
            L(parent,name,caption,40,y,681,46,29,Wine,true);
            Rule(parent,name+"Line",40,y+48,676);
        }
        static void Ribbon(Transform parent,string id,string text,float x,float y,float w,bool enabled=true)
        {
            var rect=Box(parent,id,x,y,w,78);
            var image=Pic(rect,"PaperField",false,true);
            image.color=id=="Confirm" && !enabled?new Color(.49f,.48f,.53f):(Color)new Color32(163,47,51,255);
            image.raycastTarget=true;
            var b=ButtonAt(rect);
            b.interactable=enabled;
            var colors=b.colors;
            colors.disabledColor=new Color(.76f,.72f,.69f,.79f);
            b.colors=colors;
            L(rect,"Label",text,8,1,w-16,74,31,Ivory);
        }
        static RectTransform Root(string name,float w,float h)
        {
            var root=Top(name,null,0,0,w,h);
            root.gameObject.SetActive(false);
            return root;
        }
        static GameObject MakeMark()
        {
            var root=Root("BookMark",180,93);
            var hit=Fill(root,Color.clear);
            hit.raycastTarget=true;
            var paper=Box(root,"Paper",12,5,168,82);
            var p=Pic(paper,"PaperField",false,true);
            p.color=new Color32(230,213,191,255);
            L(paper,"Label","书签",4,0,158,81,36,Sepia);
            var selected=Box(root,"Selected",0,0,180,93);
            Pic(selected,"PaperField",false,true).color=new Color32(154,48,56,255);
            Pic(Box(selected,"Page",7,5,173,83),"PaperField",false,true);
            L(selected,"Label","书签",8,3,165,84,37,Wine);
            selected.gameObject.SetActive(false);
            var button=ButtonAt(root);
            button.targetGraphic=p;
            return root.gameObject;
        }
        static GameObject MakeCard()
        {
            var root=Root("BookCard",216,216);
            Mount(root);
            root.GetComponent<Image>().raycastTarget=true;
            ButtonAt(root);
            var clip=Box(root,"Clip",9,9,198,162);
            clip.gameObject.AddComponent<RectMask2D>();
            Artwork(Box(clip,"Portrait",0,0,198,162));
            Fill(Box(root,"Foot",11,171,194,35),Night);
            Rule(root,"Separator",9,170,198);
            root.Find("Separator").GetComponent<Image>().color=Gold;
            L(root,"Caption","",16,171,184,35,25,Ivory);
            L(root,"Fallback","",16,44,184,88,24,Ivory);
            var selected=Box(root,"Selected",0,0,216,216);
            Pic(Box(selected,"Top",-5,-6,73,73),"SelectedFold");
            var fold=Box(selected,"Bottom",158,158,64,64);
            Pic(fold,"SelectedFold");
            fold.pivot=Vector2.one*.5f;
            fold.anchoredPosition=new Vector2(190,-190);
            fold.localEulerAngles=new Vector3(0,0,180);
            selected.gameObject.SetActive(false);
            return root.gameObject;
        }
        static GameObject MakeGrid(GameObject card,bool paired=false,bool roster=false)
        {
            int height=paired?544:458, width=paired?736:692;
            var grid=Root(roster?"RosterGrid":paired?"PortraitGrid":"BookGrid",736,height);
            var scroll=grid.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal=false;
            scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=56;
            var viewport=Box(grid,"Viewport",0,0,width,height);
            Fill(viewport,Color.clear).raycastTarget=true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var rows=Box(viewport,"Rows",0,0,width,height);
            if(roster)
                for(int i=0;i<6;i++)Nested(card,rows,"Cell"+i,6+i%2*344,-6-i/2*152);
            else if(paired)
                for(int i=0;i<4;i++)Nested(card,rows,"Cell"+i,8+i%2*366,-7-i/2*269);
            else
                for(int i=0;i<6;i++)Nested(card,rows,"Cell"+i,7+i%3*230,-8-i/3*228);
            scroll.content=rows;
            scroll.viewport=viewport;
            var track=Box(grid,"Bar",paired?722:706,36,paired?14:23,height-72);
            var rail=Pic(Box(track,"Track",paired?0:5,0,13,height-72),"PaperField",false,true);
            rail.color=new Color32(165,137,109,255);
            Fill(track,Color.clear).raycastTarget=true;
            var bar=track.gameObject.AddComponent<Scrollbar>();
            var handle=Box(track,"Handle",0,0,23,58);
            handle.anchorMin=Vector2.zero;handle.anchorMax=Vector2.one;
            handle.offsetMin=handle.offsetMax=Vector2.zero;
            var thumb=Pic(handle,"PaperField",false,true);
            thumb.raycastTarget=true;
            bar.targetGraphic=thumb;
            bar.handleRect=handle;
            bar.direction=Scrollbar.Direction.BottomToTop;
            bar.size=.3f;bar.value=1;
            scroll.verticalScrollbar=bar;
            foreach(bool up in new[]{true,false})
            {
                var arrow=L(grid,up?"Up":"Down",up?"▲":"▼",698,up?0:height-36,38,36,22,Sepia);
                arrow.raycastTarget=true;
                ButtonAt(arrow.rectTransform);
            }
            L(grid,"Empty","暂无收藏",20,174,650,94,27,Sepia).gameObject.SetActive(false);
            return grid.gameObject;
        }
        static GameObject MakeBadge()
        {
            var b=Root("EquipmentSlot",132,132);
            Mount(b);
            b.GetComponent<Image>().raycastTarget=true;
            ButtonAt(b);
            L(b,"Symbol","",6,6,120,120,34,Gold);
            Artwork(Box(b,"Icon",11,11,110,110));
            return b.gameObject;
        }
        static RectTransform AddRoster(Transform parent,float x,float y,GameObject slot)
        {
            var strip=Box(parent,"Roster",x,y,736,168);
            L(strip,"Title","默认编队",41,0,171,42,29,Ink,true);
            L(strip,"Star","✧",0,0,35,42,27,Sepia);
            L(strip,"End","✧",183,0,34,42,27,Sepia);
            Rule(strip,"Line",226,22,503);
            for(int i=0;i<6;i++)
            {
                var cell=Nested(slot,strip,"Slot"+i,2+i*125,-48);
                var image=cell.Find("Empty").GetComponent<Image>();
                image.sprite=AssetDatabase.LoadAssetAtPath<Sprite>(SpiritFolder+"/Sprites/SpiritPocket.png");
                image.enabled=true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(image);
            }
            return strip;
        }
        static void Menu(Transform left)
        {
            var overlay=Box(left,"Options",0,192,790,665);
            Fill(overlay,Color.clear).raycastTarget=true;
            var dismiss=ButtonAt(overlay);dismiss.transition=Selectable.Transition.None;
            dismiss.navigation=new Navigation{mode=Navigation.Mode.None};
            foreach(var name in new[]{"Filter","Sort"})
            {
                var list=Box(overlay,name,name=="Filter"?310:490,0,266,628);
                var group=list.gameObject.AddComponent<VerticalLayoutGroup>();
                group.childControlWidth=group.childControlHeight=false;
                group.childForceExpandWidth=group.childForceExpandHeight=false;
                group.spacing=2;
                var row=Box(list,"Choice",0,0,266,53);
                PaperButton(row,"",23);
                row.gameObject.SetActive(false);
            }
            overlay.gameObject.SetActive(false);
        }
        static void MakeLeft(RectTransform root,int index,GameObject search,GameObject grid,GameObject slot)
        {
            var left=Box(root,"Left",236,96,790,821);
            L(left,"Title",new[]{"精灵档案","精灵培养","圣遗物仓库","精灵编队"}[index],56,10,550,94,49,Night,true);
            Pic(Box(left,"Seal",555,-5,176,119),"SpiritSeal",true);
            Nested(search,Box(left,"Tools",26,119,736,66),"SearchBar",0,0);
            Nested(grid,left,"Grid",26,-191);
            if(index==0) AddRoster(left,26,649,slot);
            else if(index==2)
            {
                L(left,"Count","仓库",32,662,715,48,26,Wine,true);
                Rule(left,"Line",29,713,726);
                string[] ops={"祈愿","预设","分解"};
                for(int n=0;n<ops.Length;n++)
                    PaperButton(Box(left,"Command"+n,28+250*n,735,228,70),ops[n],27).interactable=false;
            }
            else
            {
                L(left,"Subhead",index==1?"培养对象":"当前选择",35,664,360,50,29,Wine,true);
                Rule(left,"Line",32,717,722);
                L(left,"Focus","",36,727,500,82,37,Night,true);
                L(left,"Count","",543,729,204,78,23,Sepia);
            }
            Menu(left);
        }
        static void Showcase(Transform right,float y,float h)
        {
            var stage=Box(right,"Showcase",12,y,736,h);
            stage.gameObject.AddComponent<RectMask2D>();
            var background=Pic(Box(stage,"Scene",0,h-460,736,460),"CourtNight",true);
            background.preserveAspect=false;
            Artwork(Box(stage,"Body",62,17,612,h-32));
        }
        static void Stats(Transform right,float y)
        {
            Rule(right,"RuleTop",34,y,695);
            Rule(right,"RuleBottom",34,y+57,695);
            foreach(var (id,title,i) in new[]{("Health","生命",0),("Attack","攻击",1),("Armor","护甲",2)})
            {
                L(right,id+"Title","◆ "+title,36+i*235,y+2,124,52,24,Ink);
                L(right,id,"—",157+i*235,y+2,92,52,27,Night,true);
            }
        }
        static void Identity(Transform right,float y)
        {
            L(right,"Name","",37,y,440,74,42,Night,true);
            Fill(Box(right,"Divider",490,y+17,2,40),Sepia);
            L(right,"Level","",520,y,208,74,32,Ink,true);
        }
        static void Collection(Transform right,GameObject badge)
        {
            Showcase(right,10,416);
            Identity(right,423);
            Stats(right,495);
            var worn=Box(right,"Worn",30,570,700,132);
            for(int n=0;n<5;n++)
            {
                var slot=Nested(badge,worn,"Part"+n,n*142,0);
                var symbol=slot.Find("Symbol").GetComponent<TMP_Text>();
                symbol.text=Parts[n];
                PrefabUtility.RecordPrefabInstancePropertyModifications(symbol);
            }
            Ribbon(right,"Train","培养",65,726,276);
            Ribbon(right,"Change","更换装备",395,726,300);
        }
        static void Training(Transform right)
        {
            Showcase(right,10,219);
            Identity(right,228);
            L(right,"Experience","",40,302,437,44,25,Ink,true);
            L(right,"Aptitude","",478,302,235,44,25,Wine);
            Section(right,"OriginsTitle","本源",358);
            for(int i=0;i<4;i++)L(right,"Origin"+i,"",32+174*i,412,170,58,25,Night);
            Section(right,"SkillsTitle","意图与被动",478);
            for(int i=0;i<3;i++)
            {
                var paper=Box(right,"Skill"+i,37+i*232,546,221,73);
                Pic(paper,"PaperField",false,true);
                L(paper,"Name","",9,3,203,67,23,Ink);
            }
            L(right,"Passive","",42,627,432,68,24,Ink,true);
            L(right,"Element","",465,627,251,68,24,Wine);
            Ribbon(right,"Ascend","归元",68,726,275,false);
            Ribbon(right,"Manage","调整培养",398,726,296,false);
        }
        static void Inventory(Transform right)
        {
            L(right,"Context","全局仓库",41,19,681,68,35,Wine,true);
            Rule(right,"HeadLine",39,93,678);
            var icon=Box(right,"Mount",40,118,207,207);
            Mount(icon);
            Artwork(Box(icon,"Icon",15,15,177,177));
            L(icon,"Fallback","",15,15,177,177,37,Gold);
            L(right,"Name","",273,116,449,73,36,Night,true);
            L(right,"Quality","",274,197,445,51,25,Sepia,true);
            L(right,"Wearer","",274,254,445,53,25,Ink,true);
            Section(right,"StatsTitle","属性词条",340);
            L(right,"Primary","",45,394,668,60,29,Night,true);
            for(int i=0;i<4;i++)
                L(right,"Extra"+i,"",48+i%2*341,461+i/2*46,332,46,24,Ink,true);
            Section(right,"SetTitle","套装与预设",557);
            L(right,"Set","",44,612,679,49,25,Ink,true);
            L(right,"Preset","",44,661,679,43,22,Sepia,true);
            Ribbon(right,"Enhance","强化",64,726,280,false);
            Ribbon(right,"Equip","穿戴",397,726,293,false);
        }
        static void Formation(Transform right,GameObject slot)
        {
            L(right,"Title","默认编队",39,19,475,70,39,Night,true);
            L(right,"Capacity","",525,21,180,67,27,Wine);
            Rule(right,"Top",38,100,682);
            var team=Box(right,"Roster",36,116,685,346);
            for(int n=0;n<6;n++)
            {
                var box=Box(team,"Position"+n,n%3*232,n/3*172,220,160);
                var cell=Nested(slot,box,"Slot",57,0);
                var empty=cell.Find("Empty").GetComponent<Image>();
                empty.sprite=AssetDatabase.LoadAssetAtPath<Sprite>(SpiritFolder+"/Sprites/SpiritPocket.png");
                empty.enabled=true;
                PrefabUtility.RecordPrefabInstancePropertyModifications(empty);
                L(box,"Name","",0,110,220,45,23,Ink);
            }
            Section(right,"Selected","成员详情",456);
            Identity(right,514);
            Stats(right,592);
            L(right,"Position","",41,651,673,53,25,Sepia,true);
            Ribbon(right,"Swap","调整位置",64,726,286,false);
            Ribbon(right,"Leave","移出编队",400,726,286,false);
        }
        static GameObject MakeSpread(int index,GameObject search,GameObject grid,GameObject slot,GameObject badge)
        {
            var spread=Root(Sections[index],1920,1080);
            MakeLeft(spread,index,search,grid,slot);
            var right=Box(spread,"Right",1067,82,760,826);
            Pic(right,"PageStock").preserveAspect=false;
            if(index==0)Collection(right,badge);
            if(index==1)Training(right);
            if(index==2)Inventory(right);
            if(index==3)Formation(right,slot);
            return spread.gameObject;
        }
        static GameObject MakeBook(GameObject mark,GameObject[] spreads,string name="SpiritArchive",
            string[] sections=null,string[] labels=null)
        {
            sections??=Sections;labels??=Captions;
            var root=Root(name,1920,1080);
            root.anchorMin=root.anchorMax=root.pivot=Vector2.one*.5f;
            Fill(root,Color.clear).raycastTarget=true;
            var nav=Box(root,"Bookmarks",39,87,180,420);
            var pages=Box(root,"Pages",0,0,1920,1080);
            for(int n=0;n<sections.Length;n++)
            {
                var tab=Nested(mark,nav,sections[n],0,-n*104);
                foreach(var label in tab.GetComponentsInChildren<TMP_Text>(true))
                {label.text=labels[n];PrefabUtility.RecordPrefabInstancePropertyModifications(label);}
                var selected=tab.Find("Selected").gameObject;
                selected.SetActive(n==0);
                PrefabUtility.RecordPrefabInstancePropertyModifications(selected);
                var sheet=Nested(spreads[n],pages,sections[n],0,0);
                sheet.gameObject.SetActive(n==0);
                PrefabUtility.RecordPrefabInstancePropertyModifications(sheet.gameObject);
            }
            var close=Box(root,"Close",1800,24,66,66);
            Fill(close,Night).raycastTarget=true;
            ButtonAt(close);
            L(close,"Cross","×",0,-4,66,66,56,Ivory);
            return root.gameObject;
        }
    }
}
