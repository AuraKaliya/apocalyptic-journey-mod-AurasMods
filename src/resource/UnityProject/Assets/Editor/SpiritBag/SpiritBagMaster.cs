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
        // Seed only missing source assets. Edits made in Prefab Mode remain authoritative.
        static partial class Bag
        {
            static readonly string[] Parts={"花","羽","沙","杯","冠"};
            internal const string Dir="Assets/Terrias/GUI/SpiritBag/";
            internal const string SceneFile="Assets/Preview/SpiritBag.unity";
            const string Core="Assets/Core/GUI/Common/";
            static readonly Color Cream=C("FFF2DE"),Honey=C("FFE29C"),Soft=C("C1BED9"),Mint=C("92EDD2"),Panel=C("24213E");
            static Color C(string value)=>ColorUtility.TryParseHtmlString("#"+value,out var c)?c:throw new ArgumentException(value);
            static GameObject Part(string name,Func<GameObject> create)=>EnsurePrefab(Dir+name+".prefab",create);
            static RectTransform Place(Transform p,string id,GameObject asset,float x,float y)
            {
                var r=Nested(asset,p,id,x,-y);
                r.anchorMin=r.anchorMax=r.pivot=Vector2.up;
                r.anchoredPosition=new Vector2(x,-y);
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                return r;
            }
            static Sprite SpriteOf(string path)
            {
                var file=path.StartsWith("@")?"Assets/Terrias/GUI/LibraryBook/Sprites/"+path.Substring(1):Core+path.Replace("/","/Sprites/");
                return AssetDatabase.LoadAssetAtPath<Sprite>(file+".png")??throw new FileNotFoundException(file);
            }
            static Image Skin(RectTransform r,string path,float density=1)
            {
                var im=Fill(r,Color.white);
                im.sprite=SpriteOf(path);
                if(im.sprite.border.sqrMagnitude>0){im.type=Image.Type.Sliced;im.pixelsPerUnitMultiplier=density;}
                else im.preserveAspect=true;
                return im;
            }
            static RectTransform Tile(Transform p,string id,int x,int y,int w,int h,bool hit=true)
            {
                var r=Box(p,id,x,y,w,h);
                Frame(r,hit);
                return r;
            }
            static void Frame(RectTransform r,bool hit=true)
            {
                var im=Skin(r,"Surfaces/Candidate",.92f);
                if(!hit)return;
                im.raycastTarget=true;
                ButtonAt(r);
            }
            static void Art(Transform p,string id,int x,int y,int w,int h)=>Artwork(Box(p,id,x,y,w,h));
            static TextMeshProUGUI Label(Transform p,string id,string value,int x,int y,int w,int h,int size,
                Color? color=null,bool left=false,bool bold=false,bool wrap=false)
            {
                var t=L(p,id,value,x,y,w,h,size,color??Cream,left);
                if(bold)t.fontStyle=FontStyles.Bold;
                if(wrap)t.textWrappingMode=TextWrappingModes.Normal;
                return t;
            }
            static void Title(Transform p,string id,string title,string note,int y,int w=588)
            {
                var r=Box(p,id,0,y,w,44);
                Skin(Box(r,"Mark",0,10,23,23),"Decorations/SectionLozenge");
                int a=title.Length*26+20,b=note.Length==0?0:Math.Max(82,note.Length*20+10);
                Label(r,"Title",title,29,0,a,44,25,Honey,true,true);
                Fill(Box(r,"Rule",a+34,22,w-a-b-40,1),C("947953"));
                Label(r,"Note",note,w-Math.Max(b,70),0,Math.Max(b,70),44,19,Soft).alignment=TextAlignmentOptions.MidlineRight;
            }
            static RectTransform Command(Transform p,string id,string title,int x,int y,int w,int h,bool primary=false)
            {
                var r=Box(p,id,x,y,w,h);
                var im=Skin(r,primary?"Inputs/SegmentSelected":"Buttons/ButtonFace");
                im.raycastTarget=true;ButtonAt(r);
                Skin(Box(r,"Rim",0,0,w,h),primary?"Buttons/PrimaryRim":"Buttons/ButtonRim");
                Label(r,"Label",title,7,1,w-14,h-2,h>55?25:21,Honey,false,true);
                return r;
            }
            static RectTransform Viewport(RectTransform pane,int y,int width,int height)
            {
                var scroll=Place(pane,"Scroll",AssetDatabase.LoadAssetAtPath<GameObject>(Core+"Layout/Prefabs/Scroll.prefab"),0,y);
                scroll.sizeDelta=new Vector2(width-21,height);
                PrefabUtility.RecordPrefabInstancePropertyModifications(scroll);
                var view=scroll.GetComponent<ScrollRect>();
                var body=view.content;
                foreach(var component in new Behaviour[]{body.GetComponent<ContentSizeFitter>(),body.GetComponent<VerticalLayoutGroup>()})
                {
                    component.enabled=false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(component);
                }
                body.pivot=Vector2.up;
                body.sizeDelta=new Vector2(0,height+4);
                PrefabUtility.RecordPrefabInstancePropertyModifications(body);
                var track=Box(pane,"ScrollBar",width-12,y,11,height);
                Fill(track,Panel).raycastTarget=true;
                var handle=Box(track,"Handle",0,0,0,0);
                handle.pivot=Vector2.one*.5f;
                var thumb=Fill(handle,C("D4B274"));
                thumb.raycastTarget=true;
                var bar=track.gameObject.AddComponent<Scrollbar>();
                bar.handleRect=handle;bar.targetGraphic=thumb;
                bar.direction=Scrollbar.Direction.BottomToTop;
                view.verticalScrollbar=bar;
                view.verticalScrollbarVisibility=ScrollRect.ScrollbarVisibility.AutoHide;
                view.scrollSensitivity=58;
                PrefabUtility.RecordPrefabInstancePropertyModifications(view);
                return body;
            }
            static RectTransform Pane(string id,out RectTransform head,out RectTransform actions)
            {
                var pane=Root(id,614,629);
                head=Box(pane,"Header",0,0,614,117);
                Viewport(pane,127,614,436);
                actions=Box(pane,"Actions",0,573,614,56);
                Fill(Box(actions,"Rule",0,0,614,1),C("6C5B77"));
                var jump=Box(actions,"Jump",0,4,200,52);
                Fill(jump,Color.clear).raycastTarget=true;ButtonAt(jump);
                Label(jump,"Text","",0,0,200,52,20,Honey,true);
                Label(actions,"Note","",0,4,200,52,19,Soft,true);
                Label(actions,"Count","",320,6,290,50,20,Soft).alignment=TextAlignmentOptions.MidlineRight;
                Command(actions,"Back","取消",204,5,199,51);
                Command(actions,"Apply","确认更换",413,5,201,51,true);
                return pane;
            }
            static RectTransform Body(Transform pane)=>(RectTransform)pane.Find("Scroll/Viewport/Content");
            static GameObject Member()
            {
                var r=Root("SpiritSlot",206,205);
                Frame(r);
                var portrait=Box(r,"Portrait",103,128,186,88);
                portrait.pivot=new Vector2(.5f,0);
                Artwork(portrait);
                Art(r,"Element",12,9,30,30);
                var badge=Box(r,"Badge",136,8,60,28);
                Fill(badge,C("9B2946"));
                Label(badge,"Text","出战",0,0,60,28,19,Honey);
                Label(r,"Name","",5,128,196,41,24,Cream,false,true);
                Label(r,"Level","",8,166,190,32,19,Soft,false,true);
                Skin(Box(r,"Selected",10,168,19,19),"Decorations/SectionLozenge");
                return r.gameObject;
            }
            static GameObject Master(GameObject[] tabs)
            {
                var slot=Part("SpiritSlot",Member);
                var r=Root("SpiritBag",1760,940);
                r.anchorMin=r.anchorMax=r.pivot=Vector2.one*.5f;
                var field=Skin(r,"Surfaces/WindowField",1);
                field.raycastTarget=true;
                Skin(Box(r,"Frame",0,0,1760,940),"Frames/WindowFrame",1.28f);
                var title=Box(r,"Title",48,28,1664,79);
                Art(title,"Icon",4,7,55,55);
                Label(title,"Name","精灵背包",82,0,232,71,41,Honey,true,true);
                Skin(Box(title,"Fillet",296,20,991,30),"Decorations/TitleFillet").preserveAspect=false;
                var jump=Box(title,"Next",1308,4,281,60);
                Fill(jump,Color.clear).raycastTarget=true;ButtonAt(jump);
                Label(jump,"Caption","下次出战",0,0,112,60,20,Honey);
                Label(jump,"Name","",114,0,166,60,23,Honey,false,true);
                var close=Box(title,"Close",1600,3,60,60);
                Skin(close,"Buttons/CloseFrame").raycastTarget=true;ButtonAt(close);
                Skin(Box(close,"Cross",14,14,32,32),"Icons/Close");
                Fill(Box(title,"Divider",0,78,1664,1),C("796383"));
                var team=Box(r,"Team",48,125,428,707);
                Title(team,"Heading","本局携带","0 / 6",0,428);
                for(int i=0;i<6;i++)Place(team,"Slot"+i,slot,(i%2)*221,59+i/2*220);
                var stage=Box(r,"Stage",506,125,532,707);
                Fill(stage,C("AB9167"));
                Fill(Box(stage,"Night",2,2,528,703),C("12152D"));
                var garden=Box(stage,"Garden",2,2,528,505);
                garden.gameObject.AddComponent<RectMask2D>();
                var background=Box(garden,"Background",-210,0,948,505);
                Skin(background,"@FamiliarGarden");
                Skin(Box(background,"Dial",304,54,340,340),"Decorations/AstralDial").color=new Color(1,1,1,.36f);
                Skin(Box(garden,"Fade",0,283,528,222),"Surfaces/PortraitFade").preserveAspect=false;
                Art(stage,"Portrait",22,12,488,370);
                var ring=Box(stage,"Equipment",0,0,532,420);
                Box(ring,"PortraitBounds",153,162,226,220);
                int[] px={214,401,392,36,27},py={16,109,269,269,109};
                for(int i=0;i<5;i++)
                {
                    var s=Box(ring,"Slot"+i,px[i],py[i],104,104);
                    Fill(s,Color.clear).raycastTarget=true;ButtonAt(s);
                    Art(s,"Art",19,19,66,66);
                    Label(s,"Empty","＋",10,10,84,84,36,Soft);
                    Art(s,"Selected",-5,-5,114,114);
                    var tag=Box(s,"Tag",28,113,48,30);Fill(tag,Panel).raycastTarget=true;
                    Label(tag,"Label",Parts[i],0,0,48,30,21,Honey,false,true);
                }
                Art(stage,"Element",149,450,38,38);
                Label(stage,"Name","",26,437,480,68,36,Cream,false,true);
                Label(stage,"Info","",24,508,484,42,22,Soft);
                Label(stage,"Experience","经验",30,550,156,40,19,Soft,true);
                Label(stage,"Points","",310,550,190,40,19,Soft).alignment=TextAlignmentOptions.MidlineRight;
                Fill(Box(stage,"Track",30,590,472,12),C("3D3D56"));
                Fill(Box(stage,"Progress",32,592,468,8),C("79E1E6"));
                Command(stage,"Deploy","设为出战",30,623,472,61,true);
                Fill(Box(r,"Separator",1068,125,1,707),C("5F5473"));
                var pages=Box(r,"Pages",1098,125,614,707);
                string[] names={"属性","能力","装备"};
                for(int j=0;j<3;j++)
                {
                    var button=Command(pages,"Tab"+j,names[j],j*208,0,198,63,j==0);
                    Art(button,"Icon",41,18,27,27);
                    var label=button.Find("Label") as RectTransform;
                    label.anchoredPosition=new Vector2(76,-1);label.sizeDelta=new Vector2(74,61);
                }
                foreach(var page in tabs)
                {
                    var tab=Place(pages,page.name,page,0,77);
                    tab.gameObject.SetActive(page.name=="Attributes");
                    PrefabUtility.RecordPrefabInstancePropertyModifications(tab.gameObject);
                }
                ring.gameObject.SetActive(false);
                var empty=Box(r,"Empty",506,125,1206,706);
                empty.gameObject.SetActive(false);
                Skin(empty,"@FamiliarGarden").preserveAspect=false;
                Fill(Box(empty,"Shade",0,0,1206,706),C("0F0F28B5"));
                Label(empty,"Title","本局尚未携带精灵",45,268,1116,76,40,Honey,false,true);
                Label(empty,"Hint","冒险中捕获的精灵会自动加入空位。",45,358,1116,48,24,Cream);
                var foot=Box(r,"Footer",48,852,1664,63);
                Fill(Box(foot,"Line",0,0,1664,1),C("706044"));
                Label(foot,"Hint","",0,12,967,48,20,Soft,true);
                Label(foot,"Keys","←  →　切换精灵　　 Q  E　切换分页　　 Esc　返回",963,12,701,48,20,Soft).alignment=TextAlignmentOptions.MidlineRight;
                return r.gameObject;
            }
        }
    }
}
