using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        const string Characters=BookFolder+"Characters/";
        const string Familiars=BookFolder+"Familiars/";
        const string CharacterVolume=Characters+"CharacterArchive.prefab";
        const string FamiliarVolume=Familiars+"FamiliarArchive.prefab";
        static readonly string[] CharacterSections={"Profiles","Skills","Story"};
        static readonly string[] FamiliarSections={"Roster","Growth","Blessings","Rebirth"};

        static GameObject MakeRosterCard()
        {
            var card=Root("RosterCard",334,140);
            Mount(card);
            card.GetComponent<Image>().raycastTarget=true;
            ButtonAt(card);
            var clip=Box(card,"Clip",10,12,116,116);
            clip.gameObject.AddComponent<RectMask2D>();
            Artwork(Box(clip,"Portrait",0,0,116,116));
            Fill(Box(card,"Foot",131,12,191,116),Night);
            L(card,"Caption","",139,15,175,110,24,Ivory,true);
            L(card,"Fallback","",13,18,110,104,21,Ivory);
            var selected=Box(card,"Selected",0,0,334,140);
            Pic(Box(selected,"Top",-3,-4,57,57),"SelectedFold");
            var fold=Box(selected,"Bottom",274,80,54,54);
            Pic(fold,"SelectedFold");
            fold.pivot=Vector2.one*.5f;
            fold.anchoredPosition=new Vector2(314,-120);
            fold.localEulerAngles=new Vector3(0,0,180);
            selected.gameObject.SetActive(false);
            return card.gameObject;
        }

        static GameObject MakePortraitCard()
        {
            var card=Root("PortraitCard",346,255);
            Mount(card);
            card.GetComponent<Image>().raycastTarget=true;
            ButtonAt(card);
            var clip=Box(card,"Clip",9,9,328,192);
            clip.gameObject.AddComponent<RectMask2D>();
            Artwork(Box(clip,"Portrait",0,0,328,192));
            L(card,"Fallback","",18,55,310,93,26,Ivory);
            Fill(Box(card,"Foot",11,201,324,43),Night);
            Fill(Box(card,"Rule",11,201,324,2),Gold);
            L(card,"Caption","",16,202,314,42,27,Ivory);
            var selected=Box(card,"Selected",0,0,346,255);
            Pic(Box(selected,"Top",-5,-6,80,80),"SelectedFold");
            var fold=Box(selected,"Bottom",0,0,67,67);
            Pic(fold,"SelectedFold");
            fold.pivot=Vector2.one*.5f;
            fold.anchoredPosition=new Vector2(318,-227);
            fold.localEulerAngles=new Vector3(0,0,180);
            selected.gameObject.SetActive(false);
            return card.gameObject;
        }

        static void ProfileControls(Transform left)
        {
            PaperButton(Box(left,"PreviousEntry",35,748,126,61),"上一位",23);
            PaperButton(Box(left,"NextEntry",597,748,126,61),"下一位",23);
        }

        static void ProfileIndex(Transform root,string title,GameObject search,GameObject grid,bool familiar)
        {
            var left=Box(root,"Left",236,96,790,821);
            L(left,"Title",title,56,10,486,94,49,Night,true);
            Pic(Box(left,"Seal",548,-5,188,119),familiar?"FamiliarSeal":"WitchSeal",true);
            Nested(search,Box(left,"Tools",26,119,736,66),"SearchBar",0,0);
            Nested(grid,left,"Grid",26,-191);
            if(familiar)
            {
                L(left,"Value.Name","",36,659,416,58,35,Night,true);
                L(left,"Value.Level","",490,660,238,58,28,Wine);
                Rule(left,"Rule",32,720,717);
                L(left,"Value.Note","",36,733,500,62,25,Sepia,true);
            }
            else
            {
                Rule(left,"Rule",34,744,712);
                L(left,"Value.Note","",173,751,254,58,27,Wine,true);
                ProfileControls(left);
            }
            L(left,"Value.Count","",familiar?536:431,familiar?733:751,familiar?207:150,58,23,Sepia);
            Menu(left);
        }

        static void ProfileStage(Transform right,bool familiar,int h)
        {
            var stage=Box(right,"Showcase",12,10,736,h);
            stage.gameObject.AddComponent<RectMask2D>();
            Pic(Box(stage,"Scene",0,(h-460)/2,736,460),familiar?"FamiliarGarden":"WitchGallery",true).preserveAspect=false;
            Artwork(Box(stage,"Art.0",48,4,640,h-8));
        }
        static void ProfileName(Transform right,bool familiar,int y)
        {
            L(right,"Value.Name","",39,y,363,75,42,Night,true);
            Fill(Box(right,"Divider",403,y+17,2,40),Sepia);
            L(right,familiar?"Value.Level":"Value.Note","",430,y,283,75,30,Wine);
        }
        static void ProfileHeading(Transform right,bool familiar)
        {
            var frame=Box(right,"Mount",39,26,146,146);
            Mount(frame);
            Artwork(Box(frame,"Art.Avatar",10,10,126,126));
            L(right,"Value.Name","",216,30,490,73,42,Night,true);
            L(right,familiar?"Value.Level":"Value.Note","",218,105,490,53,28,Sepia,true);
        }

        // The scroll owns just the text area. Neither the heading nor the ribbon row moves with it.
        static void Reading(Transform parent,string field,int top,int height,int size=26)
        {
            var area=Box(parent,field+"Scroll",42,top,676,height);
            var scroll=area.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal=false;
            scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=55;
            var viewport=Box(area,"Viewport",0,0,648,height);
            Fill(viewport,Color.clear).raycastTarget=true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var text=L(viewport,"Value."+field,"",0,0,645,height,size,Ink,true);
            text.textWrappingMode=TextWrappingModes.Normal;
            text.overflowMode=TextOverflowModes.Overflow;
            text.enableAutoSizing=false;
            text.richText=false;
            text.lineSpacing=9;
            text.alignment=TextAlignmentOptions.TopLeft;
            scroll.content=text.rectTransform;
            scroll.viewport=viewport;
            var rail=Box(area,"Bar",659,0,15,height);
            Pic(rail,"PaperField",false,true).color=new Color32(159,121,87,202);
            rail.GetComponent<Image>().raycastTarget=true;
            var bar=rail.gameObject.AddComponent<Scrollbar>();
            var handle=Box(rail,"Handle",0,0,15,48);
            handle.anchorMin=Vector2.zero;handle.anchorMax=Vector2.one;
            handle.offsetMin=handle.offsetMax=Vector2.zero;
            var grip=Pic(handle,"PaperField",false,true);
            grip.raycastTarget=true;
            bar.targetGraphic=grip;
            bar.handleRect=handle;
            bar.direction=Scrollbar.Direction.BottomToTop;
            bar.size=.35f;bar.value=1;
            scroll.verticalScrollbar=bar;
        }
        static void CharacterDetail(Transform right,string id)
        {
            if(id=="Profiles")
            {
                ProfileStage(right,false,447);
                ProfileName(right,false,461);
                Section(right,"Overview","人物小传",536);
                Reading(right,"Description",602,106);
                Ribbon(right,"Jump.Skills","查看技能",64,726,284);
                Ribbon(right,"Jump.Story","阅读生平",395,726,300);
                return;
            }
            ProfileHeading(right,false);
            bool skills=id=="Skills";
            Section(right,"Heading",skills?"角色技能":"生平记述",190);
            Reading(right,id,262,436);
            Ribbon(right,"Jump.Profiles","角色",64,726,284);
            Ribbon(right,skills?"Jump.Story":"Jump.Skills",skills?"阅读生平":"查看技能",395,726,300);
        }
        static void FamiliarStats(Transform right,int y)
        {
            Rule(right,"StatLine",38,y,680);
            L(right,"Value.Aptitude","",38,y+4,205,53,25,Wine,true);
            L(right,"Value.Experience","",235,y+4,280,53,25,Night);
            L(right,"Value.Rebirths","",510,y+4,207,53,25,Wine);
            Rule(right,"StatFoot",38,y+60,680);
        }
        static void FamiliarDetail(Transform right,string id)
        {
            if(id=="Roster")
            {
                ProfileStage(right,true,359);
                ProfileName(right,true,370);
                FamiliarStats(right,445);
                Section(right,"Traits","使魔特性",516);
                Reading(right,"Description",580,126,25);
                Ribbon(right,"Jump.Growth","培养",64,726,284);
                Ribbon(right,"Jump.Blessings","查看祝福",395,726,300);
            }
            else if(id=="Growth")
            {
                ProfileStage(right,true,235);
                ProfileName(right,true,246);
                FamiliarStats(right,320);
                Section(right,"Progress","成长历程",395);
                for(int i=0;i<4;i++)
                {
                    var slot=Box(right,"Stage"+i,38+i*172,463,161,107);
                    Pic(slot,"PaperField",false,true);
                    L(slot,"Level","Lv. "+(i+1)*2,5,3,151,51,25,Wine);
                    L(slot,"Value.Stage"+i,"",5,54,151,45,21,Night);
                }
                Reading(right,"Progress",595,111,24);
                Ribbon(right,"Jump.Blessings","查看祝福",64,726,284);
                Ribbon(right,"Jump.Rebirth","重生",395,726,300);
            }
            else if(id=="Blessings")
            {
                ProfileHeading(right,true);
                Section(right,"Granted","已获祝福",185);
                Reading(right,"Blessings",248,184,24);
                Section(right,"Choice","待选祝福",446);
                Reading(right,"Pending",508,194,24);
                Ribbon(right,"Jump.Growth","培养",64,726,284);
                Ribbon(right,"Confirm","确认祝福",395,726,300,false);
            }
            else
            {
                ProfileStage(right,true,238);
                ProfileName(right,true,248);
                FamiliarStats(right,321);
                Section(right,"Requirement","重生条件",395);
                L(right,"Value.Requirement","",42,455,676,63,27,Night,true);
                Section(right,"Changes","重生之后",522);
                Reading(right,"Rebirth",587,121,24);
                Ribbon(right,"Jump.Growth","培养",64,726,284);
                Ribbon(right,"Confirm","确认重生",395,726,300,false);
            }
        }
        static GameObject MakeProfileSpread(string id,string title,bool familiar,GameObject search,GameObject grid)
        {
            var spread=Root(id,1920,1080);
            ProfileIndex(spread,title,search,grid,familiar);
            var right=Box(spread,"Right",1067,82,760,826);
            Pic(right,"PageStock").preserveAspect=false;
            if(familiar)FamiliarDetail(right,id);
            else CharacterDetail(right,id);
            return spread.gameObject;
        }
        static void CreateProfileBooks(GameObject search,GameObject mark)
        {
            Directory.CreateDirectory(Characters);
            Directory.CreateDirectory(Familiars);
            AssetDatabase.Refresh();
            var card=EnsurePrefab(Shared+"PortraitCard.prefab",MakePortraitCard);
            var pairs=EnsurePrefab(Shared+"PortraitGrid.prefab",()=>MakeGrid(card,true));
            var member=EnsurePrefab(Shared+"RosterCard.prefab",MakeRosterCard);
            var roster=EnsurePrefab(Shared+"RosterGrid.prefab",()=>MakeGrid(member,roster:true));
            void Create(bool familiar,string path,string[] ids,string[] captions,string[] titles)
            {
                var name=Path.GetFileNameWithoutExtension(path);
                var pages=new GameObject[ids.Length];
                for(int i=0;i<ids.Length;i++)
                    pages[i]=EnsurePrefab((familiar?Familiars:Characters)+ids[i]+".prefab",
                        ()=>MakeProfileSpread(ids[i],titles[i],familiar,search,familiar?roster:pairs));
                var volume=EnsurePrefab(path,()=>MakeBook(mark,pages,name,ids,captions));
                ValidateBook(volume,ids,familiar?6:4);
                CreateBookScene(volume,"Assets/Preview/"+name+".unity");
            }
            Create(false,CharacterVolume,CharacterSections,new[]{"角色","技能","生平"},
                new[]{"魔女档案","角色技能","角色生平"});
            Create(true,FamiliarVolume,FamiliarSections,new[]{"名录","培养","祝福","重生"},
                new[]{"使魔档案","使魔培养","使魔祝福","使魔重生"});
        }
    }
}
