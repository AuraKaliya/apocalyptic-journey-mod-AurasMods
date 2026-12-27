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
        const string TerriasBookFolder="Assets/Terrias/GUI/LibraryBook";
        const string BookFolder=TerriasBookFolder+"/Prefabs/";
        const string Shared=LibraryArtwork.Folder+"/Prefabs/";
        const string BookBundle="spiritarchive.bundle";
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
            var dir=terrias?TerriasBookFolder:LibraryArtwork.Folder;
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
        static GameObject MakePortraitGrid(GameObject card)
        {
            const int height=544,width=736;
            var grid=Root("PortraitGrid",width,height);
            var scroll=grid.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal=false;
            scroll.movementType=ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity=56;
            var viewport=Box(grid,"Viewport",0,0,width,height);
            Fill(viewport,Color.clear).raycastTarget=true;
            viewport.gameObject.AddComponent<RectMask2D>();
            var rows=Box(viewport,"Rows",0,0,width,height);
            for(int i=0;i<4;i++)Nested(card,rows,"Cell"+i,8+i%2*366,-7-i/2*269);
            scroll.content=rows;
            scroll.viewport=viewport;
            var track=Box(grid,"Bar",722,36,14,height-72);
            var rail=Pic(Box(track,"Track",0,0,13,height-72),"PaperField",false,true);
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
        static GameObject MakeBook(GameObject mark,GameObject[] spreads,string name,string[] sections,string[] labels)
        {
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
