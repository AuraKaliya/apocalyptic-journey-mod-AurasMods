using System.IO;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        internal static partial class Abyss
        {
            static void AttachJourney(GameObject master,GameObject refresh)
            {
                var head=Piece("PilgrimHeader",PilgrimHeader);
                var boon=Piece("Boon",()=>Boon(refresh));
                var theme=Piece("Theme",Theme);
                var spell=Piece("Spell",Spell);
                var artifact=Piece("Artifact",Artifact);
                var opening=Piece("Opening",()=>Opening(theme,spell));
                var reward=Piece("Milestone",()=>Milestone(boon));
                var picker=Piece("TargetPicker",()=>Picker(spell,artifact));
                var detail=Piece("Detail",()=>Detail(spell));
                var departure=Piece("Departure",Departure);
                var progress=Piece("Progress",Progress);
                var journey=Piece("Journey",()=>{
                    var p=Root("Journey",1600,900);
                    Stretch(p);
                    Fill(p,new Color32(3,5,16,165)).raycastTarget=true;
                    var stage=Box(p,"Stage",0,0,1600,900);
                    Center(stage);
                    var backdrop=Box(stage,"Landscape",0,0,1600,900);
                    InkLayer(backdrop,"Bridge","Pilgrimage",0,0,1600,900).preserveAspect=false;
                    InkLayer(backdrop,"Dusk","Sunset",0,0,1600,900);
                    InkLayer(backdrop,"Wash","Wash",0,0,1600,900);
                    Part(stage,"Header",head,0,0);
                    Part(stage,"Opening",opening,0,0);
                    foreach(var asset in new[]{reward,picker,departure,progress,detail})
                    {
                        var child=Part(stage,asset.name,asset,0,0);
                        child.gameObject.SetActive(false);
                        PrefabUtility.RecordPrefabInstancePropertyModifications(child.gameObject);
                    }
                    return p.gameObject;
                });
                // Preserve the authored map, shock and all earlier overrides when adding the second set of pages.
                if(master.transform.Find("Journey"))return;
                string path=AssetDatabase.GetAssetPath(master);
                var root=PrefabUtility.LoadPrefabContents(path);
                try
                {
                    var child=Part(root.transform,"Journey",journey,0,0);
                    Stretch(child);
                    child.gameObject.SetActive(false);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(child.gameObject);
                    PrefabUtility.SaveAsPrefabAsset(root,path,out bool saved);
                    if(!saved)throw new IOException(path);
                }
                finally{PrefabUtility.UnloadPrefabContents(root);}
            }

            static Image Panel(Transform p,string key,int x,int y,int w,int h,bool rim=false)
            {
                var im=InkLayer(p,key,rim?"Gilt":"Tablet",x,y,w,h);
                im.preserveAspect=false;
                im.type=Image.Type.Sliced;
                im.pixelsPerUnitMultiplier=1.6f;
                return im;
            }
            static Image Shared(Transform p,string name,string sprite,int x,int y,int w,int h)
            {
                var im=Fill(Box(p,name,x,y,w,h),Color.white);
                im.sprite=SharedSprite(sprite);
                return im;
            }
            static RectTransform ActionKey(Transform p,string key,string label,int x,int y,int w,int h=46)
            {
                var button=Box(p,key,x,y,w,h);
                var face=Shared(button,"Face","Buttons/Sprites/ButtonFace",0,0,w,h);
                Shared(button,"Rim","Buttons/Sprites/ButtonRim",0,0,w,h);
                Type(button,"Label",label,8,1,w-16,h-2,20,"FDE9BE");
                Target(button,face);
                return button;
            }
            static void Primary(Transform p,int cx=800,int cy=809,bool danger=false)
            {
                var button=Box(p,"Confirm",cx-137,cy-35,274,70);
                var face=InkLayer(button,"Plate",danger?"Confirm":"Accord",-63,-13,400,96);
                Type(button,"Label","确认选择",46,9,182,52,25,"FFF4CC",true);
                Target(button,face);
            }
            static void Mark(Transform p,int w,int h)
            {
                var selected=Box(p,"Selected",0,0,w,h);
                Panel(selected,"Rim",-4,-4,w+8,h+8,true);
                if(w==230)InkLayer(selected,"Ribbon","Ribbon",207,-7,32,40);
                else InkLayer(selected,"Ribbon","Ribbon",w-49,-6,40,50);
                selected.gameObject.SetActive(false);
            }
            static GameObject PilgrimHeader()
            {
                var p=Root("PilgrimHeader",1600,148);
                InkLayer(p,"Wings","North",280,0,1040,104);
                Type(p,"Title","无尽深渊",566,49,468,56,44,"FFE8AA",true);
                Type(p,"Source","",300,106,1000,38,20,"F5E5CE");
                var fold=ActionKey(p,"Fold","收 起",1407,38,144,45);
                var label=(RectTransform)fold.Find("Label");
                label.anchoredPosition=new Vector2(46,-2);label.sizeDelta=new Vector2(83,41);
                InkLayer(fold,"Mark","FoldMark",21,11,28,24);
                ActionKey(p,"Back","返回奖励",49,38,144,45).gameObject.SetActive(false);
                return p.gameObject;
            }
            static GameObject Boon(GameObject refresh)
            {
                var p=Root("Boon",390,585);
                InkLayer(p,"Halo","Halo",-43,-102,476,800).gameObject.SetActive(false);
                var frame=InkLayer(p,"Frame","MilestoneFrame",0,0,390,585);
                InkLayer(p,"Orbit","Orbit",51,56,288,208);
                Artwork(Box(p,"Art",98,65,194,182));
                Type(p,"Name","",62,267,266,47,32,"FFE8AD",true);
                InkLayer(p,"Fillet","Separator",62,311,266,24);
                Type(p,"Effect","",62,335,266,65,21,"FFF4DD");
                Type(p,"Scope","",62,405,266,34,18,"93E5D8",true);
                Type(p,"Hint","",58,441,274,33,17,"D4D3DE");
                var selected=Box(p,"Selected",0,0,390,585);
                InkLayer(selected,"Outline","Selected",15,20,360,564);
                selected.gameObject.SetActive(false);
                var choose=Box(p,"Choose",31,41,328,433);
                Target(choose,frame);
                var button=choose.GetComponent<Button>();
                var colors=button.colors;colors.disabledColor=new Color(.48f,.48f,.48f,.8f);button.colors=colors;
                Part(p,"Refresh",refresh,95,485);
                return p.gameObject;
            }
            static GameObject Milestone(GameObject boon)
            {
                var p=Root("Milestone",1600,900);
                for(int i=0;i<3;i++)Part(p,"Slot"+i,boon,205+i*400,150);
                Type(p,"Selection","",380,734,840,37,21,"FDE2A6");
                Primary(p);
                Type(p,"Explanation","",180,851,1240,39,18,"E6DCD4");
                return p.gameObject;
            }
        }
    }
}
