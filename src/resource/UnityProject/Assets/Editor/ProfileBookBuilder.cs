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
        const string CharacterVolume=Characters+"CharacterArchive.prefab";
        static readonly string[] CharacterSections={"Profiles","Skills","Story"};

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

        static void ProfileIndex(Transform root,string title,GameObject search,GameObject grid)
        {
            var left=Box(root,"Left",236,96,790,821);
            L(left,"Title",title,56,10,486,94,49,Night,true);
            Pic(Box(left,"Seal",548,-5,188,119),"WitchSeal",true);
            Nested(search,Box(left,"Tools",26,119,736,66),"SearchBar",0,0);
            Nested(grid,left,"Grid",26,-191);
            Rule(left,"Rule",34,744,712);
            L(left,"Value.Note","",173,751,254,58,27,Wine,true);
            ProfileControls(left);
            L(left,"Value.Count","",431,751,150,58,23,Sepia);
            Menu(left);
        }

        static void ProfileStage(Transform right,int h)
        {
            var stage=Box(right,"Showcase",12,10,736,h);
            stage.gameObject.AddComponent<RectMask2D>();
            Pic(Box(stage,"Scene",0,(h-460)/2,736,460),"WitchGallery",true).preserveAspect=false;
            Artwork(Box(stage,"Art.0",48,4,640,h-8));
        }
        static void ProfileName(Transform right,int y)
        {
            L(right,"Value.Name","",39,y,363,75,42,Night,true);
            Fill(Box(right,"Divider",403,y+17,2,40),Sepia);
            L(right,"Value.Note","",430,y,283,75,30,Wine);
        }
        static void ProfileHeading(Transform right)
        {
            var frame=Box(right,"Mount",39,26,146,146);
            Mount(frame);
            Artwork(Box(frame,"Art.Avatar",10,10,126,126));
            L(right,"Value.Name","",216,30,490,73,42,Night,true);
            L(right,"Value.Note","",218,105,490,53,28,Sepia,true);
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
                ProfileStage(right,447);
                ProfileName(right,461);
                Section(right,"Overview","人物小传",536);
                Reading(right,"Description",602,106);
                Ribbon(right,"Jump.Skills","查看技能",64,726,284);
                Ribbon(right,"Jump.Story","阅读生平",395,726,300);
                return;
            }
            ProfileHeading(right);
            bool skills=id=="Skills";
            Section(right,"Heading",skills?"角色技能":"生平记述",190);
            Reading(right,id,262,436);
            Ribbon(right,"Jump.Profiles","角色",64,726,284);
            Ribbon(right,skills?"Jump.Story":"Jump.Skills",skills?"阅读生平":"查看技能",395,726,300);
        }
        static GameObject MakeProfileSpread(string id,string title,GameObject search,GameObject grid)
        {
            var spread=Root(id,1920,1080);
            ProfileIndex(spread,title,search,grid);
            var right=Box(spread,"Right",1067,82,760,826);
            Pic(right,"PageStock").preserveAspect=false;
            CharacterDetail(right,id);
            return spread.gameObject;
        }
        static void CreateCharacterBook(GameObject search,GameObject mark)
        {
            Directory.CreateDirectory(Characters);
            AssetDatabase.Refresh();
            var card=EnsurePrefab(Shared+"PortraitCard.prefab",MakePortraitCard);
            var grid=EnsurePrefab(Shared+"PortraitGrid.prefab",()=>MakePortraitGrid(card));
            var titles=new[]{"魔女档案","角色技能","角色生平"};
            var pages=new GameObject[CharacterSections.Length];
            for(int i=0;i<pages.Length;i++)
                pages[i]=EnsurePrefab(Characters+CharacterSections[i]+".prefab",
                    ()=>MakeProfileSpread(CharacterSections[i],titles[i],search,grid));
            var volume=EnsurePrefab(CharacterVolume,()=>MakeBook(mark,pages,"CharacterArchive",CharacterSections,new[]{"角色","技能","生平"}));
            ValidateBook(volume);
            CreateBookScene(volume);
        }
    }
}
