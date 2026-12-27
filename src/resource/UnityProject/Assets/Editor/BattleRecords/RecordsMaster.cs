using System;
using System.IO;
using System.Linq;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class LibrarySearchBuilder
    {
        static partial class Records
        {
            // First import seeds editable uGUI assets. Subsequent previews use the serialized layouts.
            internal const string Dir="Assets/AuraTools/GUI/BattleRecords/";
            internal const string Scene="Assets/Preview/BattleRecords.unity";
            const string Common="Assets/Core/GUI/Common/";
            const string Gold="F8D990",Cream="FFF3D9",Light="F4EFEB",Muted="B9BAD4",Line="47405F";
            static Color Tint(string hex)=>ColorUtility.TryParseHtmlString("#"+hex,out var c)?c:throw new ArgumentException(hex);
            static GameObject Part(string key,Func<GameObject> factory)=>EnsurePrefab(Dir+key+".prefab",factory);
            static RectTransform Place(Transform group,string name,GameObject source,int x,int y)
            {
                var r=Nested(source,group,name,x,-y);
                r.anchorMin=r.anchorMax=r.pivot=Vector2.up;
                r.anchoredPosition=new Vector2(x,-y);
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
                return r;
            }
            static Image Skin(RectTransform r,string key,string hex="FFFFFF")
            {
                var im=Fill(r,Tint(hex));
                string file=Common+key.Replace("/","/Sprites/")+".png";
                im.sprite=AssetDatabase.LoadAssetAtPath<Sprite>(file);
                if(!im.sprite)throw new FileNotFoundException(file);
                if(im.sprite.border.sqrMagnitude>0)im.type=Image.Type.Sliced;
                else im.preserveAspect=true;
                return im;
            }
            static Image Art(Transform p,string name,int x,int y,int w,int h,bool fit=true)
            {
                var image=Artwork(Box(p,name,x,y,w,h));image.preserveAspect=fit;
                return image;
            }
            static Image Solid(Transform p,string name,int x,int y,int w,int h,string color)=>Fill(Box(p,name,x,y,w,h),Tint(color));
            static TextMeshProUGUI Label(Transform p,string name,string value,int x,int y,int w,int h,int size,
                string color=Light,char align='L',bool bold=false)
            {
                var t=L(p,name,value,x,y,w,h,size,Tint(color),align=='L');
                if(align=='R')t.alignment=TextAlignmentOptions.MidlineRight;
                if(bold)t.fontStyle=FontStyles.Bold;
                t.fontSizeMin=Math.Max(11,size-4);
                return t;
            }
            static void Hit(RectTransform r)
            {
                var im=r.GetComponent<Image>();
                if(!im)im=Fill(r,Color.clear);
                im.raycastTarget=true;
                ButtonAt(r);
            }
            static RectTransform Action(Transform p,string name,string text,int x,int y,int w,int h,int size=18,bool frame=false)
            {
                var r=Box(p,name,x,y,w,h);
                if(frame)Skin(r,"Buttons/ButtonFace");
                Hit(r);
                if(frame)Skin(Box(r,"Rim",0,0,w,h),"Buttons/ButtonRim");
                Label(r,"Label",text,3,0,w-6,h,size,frame?Cream:Gold,'C',true);
                return r;
            }
            static void Mark(Transform p,int x,int y,int size=17)=>Skin(Box(p,"Mark",x,y,size,size+3),"Decorations/SectionLozenge");
            static void Heading(Transform p,string name,string text,int x,int y,int w)
            {
                var r=Box(p,name,x,y,w,40);
                Mark(r,0,9); int len=text.Length*22+35;
                Label(r,"Label",text,28,0,len-25,40,21,Gold,'L',true);
                Solid(r,"Rule",len,20,w-len,1,Line);
            }
            static void Tile(RectTransform r)
            {
                Skin(r,"Surfaces/Candidate");
                Hit(r);
                Skin(Box(r,"Focus",0,0,r.sizeDelta.x,r.sizeDelta.y),"Indicators/FocusCorners");
            }
            static Image Emblem(RectTransform slot,string key)
            {
                var path=Dir+"Sprites/"+key+".png";
                var image=Fill(slot,Color.white);
                image.sprite=AssetDatabase.LoadAssetAtPath<Sprite>(path);
                if(!image.sprite)throw new FileNotFoundException(path);
                image.preserveAspect=true;
                return image;
            }
            static void SelfBadge(Transform p,int x,int y)
            {
                var badge=Box(p,"Self",x,y,32,24);
                Emblem(badge,"SelfTag");
                Label(badge,"Label","我",0,-1,32,24,16,"291D30",'C',true);
            }
            static void HideInitially(RectTransform rect)
            {
                rect.gameObject.SetActive(false);
                if(PrefabUtility.IsPartOfPrefabInstance(rect))PrefabUtility.RecordPrefabInstancePropertyModifications(rect.gameObject);
            }
            static void Avatar(Transform p,int x,int y,int d)
            {
                var slot=Box(p,"Avatar",x,y,d,d);
                Fill(slot,Tint(Gold));
                var crop=Box(slot,"Mask",3,3,d-6,d-6);
                Fill(crop,Color.white);crop.gameObject.AddComponent<Mask>().showMaskGraphic=false;
                Art(crop,"Face",0,0,d-6,d-6,false);
            }
            static RectTransform Clip(Transform p,string name,int x,int y,int w,int h)
            {
                var rect=Box(p,name,x,y,w,h);
                rect.gameObject.AddComponent<RectMask2D>();
                return rect;
            }
            static RectTransform Scroll(Transform p,string name,int x,int y,int w,int h)
            {
                var r=Place(p,name,AssetDatabase.LoadAssetAtPath<GameObject>(Common+"Layout/Prefabs/Scroll.prefab"),x,y);
                r.sizeDelta=new Vector2(w,h);
                var v=r.GetComponent<ScrollRect>();
                foreach(var b in new Behaviour[]{v.content.GetComponent<ContentSizeFitter>(),v.content.GetComponent<VerticalLayoutGroup>()})
                {
                    b.enabled=false;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(b);
                }
                v.content.pivot=Vector2.up;v.content.sizeDelta=new Vector2(0,h);
                v.scrollSensitivity=60;v.movementType=ScrollRect.MovementType.Clamped;
                var track=Solid(p,name+"Track",x+w+3,y,6,h,"262243").rectTransform;
                var thumb=Solid(track,"Handle",0,0,0,0,"C2A76F");
                thumb.raycastTarget=true;
                thumb.rectTransform.pivot=Vector2.one*.5f;
                var bar=track.gameObject.AddComponent<Scrollbar>();
                bar.handleRect=thumb.rectTransform;bar.targetGraphic=thumb;
                bar.direction=Scrollbar.Direction.BottomToTop;
                v.verticalScrollbar=bar;v.verticalScrollbarVisibility=ScrollRect.ScrollbarVisibility.AutoHide;
                foreach(var c in new Component[]{r,v,v.content})PrefabUtility.RecordPrefabInstancePropertyModifications(c);
                return v.content;
            }
            static void Panel(RectTransform r)
            {
                Fill(r,Tint("1B1836"));
                Skin(Box(r,"Rim",0,0,r.sizeDelta.x,r.sizeDelta.y),"Surfaces/Sheet");
            }
            static GameObject Shell()
            {
                var root=Root("BattleRecords",1600,900);
                root.anchorMin=root.anchorMax=root.pivot=Vector2.one*.5f;
                root.gameObject.AddComponent<RectMask2D>();
                var book=Box(root,"Journal",0,0,1600,900);
                Fill(book,Tint("100E2A"));
                Skin(Box(book,"StarTrail",-300,478,652,652),"Decorations/StarTrail","FFFFFF2B");
                Skin(Box(book,"Dial",1186,-260,740,740),"Decorations/AstralDial","FFFFFF22");
                Skin(Box(book,"Frame",10,10,1580,880),"Frames/WindowFrame");
                var top=Box(book,"Header",46,30,1508,72);
                Skin(Box(top,"Crest",0,12,46,46),"Decorations/TitleCrest");
                HideInitially(Action(top,"Back","←",0,10,48,50,24,true));
                Label(top,"Title","对局记录",56,0,148,70,28,Gold,'L',true);
                Skin(Box(top,"Fillet",206,27,270,16),"Decorations/TitleFillet").preserveAspect=false;
                string[] names={"DPT 统计","场次信息","战斗回放"};
                for(int i=0;i<3;i++)Action(top,"Tab"+i,names[i],498+172*i,10,164,50,21,true);
                Action(top,"Adventure","",1044,9,400,52,18);
                var close=Box(top,"Close",1459,11,49,49);
                Skin(close,"Buttons/CloseFrame");Hit(close);
                Skin(Box(close,"Icon",12,12,25,25),"Icons/Close");
                Solid(top,"Rule",0,71,1508,1,"62516B");
                Place(book,"Dpt",Part("Dpt",Dpt),46,122);
                HideInitially(Place(book,"Adventure",Part("Adventure",Archive),46,122));
                var empty=Box(book,"Empty",420,348,760,204);
                Label(empty,"Headline","",0,0,760,60,30,Cream,'C',true);
                Label(empty,"Message","",0,60,760,48,20,Muted,'C');
                Action(empty,"Choose","切换冒险",268,136,224,52,20,true);
                HideInitially(empty);
                HideInitially(Place(root,"Replay",Part("Replay",Replay),0,0));
                HideInitially(Place(root,"Dialog",Part("RecordDialog",Dialog),0,0));
                return root.gameObject;
            }
            static GameObject Dialog()
            {
                var root=Root("RecordDialog",1600,900);
                Fill(root,Tint("04031BBF")).raycastTarget=true;
                var panel=Box(root,"Panel",470,138,660,624);
                Panel(panel);
                var rim=(RectTransform)panel.Find("Rim");
                rim.anchorMin=Vector2.zero;rim.anchorMax=Vector2.one;
                rim.offsetMin=rim.offsetMax=Vector2.zero;
                Heading(panel,"Heading","切换冒险",32,24,530);
                Action(panel,"Close","×",580,21,50,46,28,true);
                var body=Scroll(panel,"Choices",30,87,588,510);
                for(int i=0;i<10;i++)Action(body,"Row"+i,"",4,i*72,578,64,19,true);
                return root.gameObject;
            }
        }
    }
}
