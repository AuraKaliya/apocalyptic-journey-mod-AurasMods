#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Adventure.Worlds;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        public readonly RectTransform Root;
        public readonly TMP_FontAsset? Font;
        public RectTransform? Landscape,Near;
        public readonly List<Button> Buttons=new List<Button>();
        public Button? Preferred;
        public Func<bool>? MotionOwnsAxis,SuppressSubmit;
        public Action<WorldCue,float,float,float>? Sound;
        public void Play(WorldCue cue,float gain,float pitch=1,float pan=0)=>Sound?.Invoke(cue,gain,pitch,pan);
        public Button? CycleAction(GameObject? selected,bool reverse)
        {
            int count=Buttons.Count;
            int start=selected==null?-1:Buttons.FindIndex(b=>b.gameObject==selected);
            if(start<0&&reverse)start=0;
            for(int i=1;i<=count;i++)
            {
                var candidate=Buttons[(start+count+(reverse?-i:i))%count];
                if(candidate.isActiveAndEnabled&&candidate.IsInteractable())return candidate;
            }
            return null;
        }
        TravelButton Control(Transform parent)
        {
            var control=parent.gameObject.AddComponent<TravelButton>();
            control.Surface=this;
            return control;
        }
        public TravelWorldView(RectTransform root,TMP_FontAsset? font)
        {
            Root=root;Font=font;
            root.gameObject.AddComponent<RectMask2D>();
        }
        public static int Identity(int slot)=>slot switch{0=>0xffd586,1=>0x83e3d8,2=>0xdbb7ff,_=>0xffb59d};
        public static RawImage ImageAt(Transform parent,Texture texture,float x,float y,float w,float h,bool fit=false)
        {
            if(fit)
            {
                float k=Mathf.Min(w/texture.width,h/texture.height);
                w=texture.width*k;h=texture.height*k;
            }
            var image=Box(parent,"Picture",x,y,w,h).gameObject.AddComponent<RawImage>();
            image.raycastTarget=false;image.texture=texture;return image;
        }
        public static TravelDecor Decor(Transform parent,Style style,float x,float y,float w,float h,int ink=0xffd997,bool block=false)
        {
            var rect=Box(parent,style.ToString(),x,y,w,h);
            var visual=rect.gameObject.AddComponent<TravelDecor>();
            visual.Form=style;visual.Ink=ink;visual.raycastTarget=block;
            return visual;
        }
        public RectTransform Plate(Transform parent,float x,float y,float w,float h,bool block=false)=>
            Decor(parent,Style.Glass,x,y,w,h,0xe7bc77,block).rectTransform;
        public TMP_Text Text(Transform parent,string text,float x,float y,float w,float h,float size,int color=0xffe6ac,
            TextAlignmentOptions alignment=TextAlignmentOptions.Center)
        {
            var label=Label(Box(parent,"Line",x,y,w,h),Font,text,size,color);
            label.alignment=alignment;
            label.overflowMode=TextOverflowModes.Ellipsis;
            if(h<=size*1.65f)label.textWrappingMode=TextWrappingModes.NoWrap;
            return label;
        }
        public Button Choice(Transform parent,string text,float x,float y,float width,float height,Action? act,
            bool active=false,float size=28,Style style=Style.Word)
        {
            if(controls!=null&&style==Style.Word&&width>=180)
                return NightAction(parent,text,x,y,width,height,act,active,size);
            var panel=Decor(parent,style,x,y,width,height,0xeabf81,true);
            if(style==Style.Word)Glow(panel.transform,"Ink",0,0,width*1.4f,height*1.9f,new Color(.02f,.01f,.07f,.77f));
            panel.Primary=active;panel.Disabled=act==null;
            var b=Control(panel.transform);
            b.transition=Selectable.Transition.None;b.targetGraphic=panel;
            b.navigation=new Navigation{mode=Navigation.Mode.Automatic};
            b.interactable=act!=null;
            if(style==Style.Guide||style==Style.Prompt||style==Style.Book)
            {
                float left=46-width*.5f;
                if(style==Style.Book&&controls!=null)Print(panel.transform,TravelPrints.Pages,left,0,45,45,0xffdc90);
                else if(style==Style.Book)Decor(panel.transform,Style.PageMark,left,0,43,43,0xffdc90);
                else if(act!=null)
                {
                    var ring=Decor(panel.transform,Style.Ring,left,0,42,42,0xffdf96);
                    Text(ring.transform,style==Style.Guide?"G":"E",0,0,37,37,23,0xffe8ae);
                }
                float shift=act==null?0:26;
                Text(panel.transform,text,shift,0,width-36-shift*2,height-10,size,act==null?0xd3c8bd:0xffefd3);
            }
            else Text(panel.transform,text,0,0,width-(active?48:18),height-10,size,style==Style.Ink?0x492a28:act==null?0xb7b7c6:active?0xffdc91:0xfff1d2);
            if(act!=null){Buttons.Add(b);b.onClick.AddListener(()=>act());}
            return b;
        }
        public Button BookShortcut(string label,float x,float y,Action act)=>
            Choice(Root,label,x,y,240,72,act,false,26,Style.Book);
        public Button GuideShortcut(string label,Action act)=>
            Choice(Root,label,-810,-458,192,72,act,false,27,Style.Guide);
        public RectTransform Backdrop(Texture picture,float darkness=0)
        {
            Landscape=Box(Root,"Landscape",0,0,1920,1080);
            float scale=Mathf.Max(1920f/picture.width,1080f/picture.height);
            ImageAt(Landscape,picture,0,0,picture.width*scale,picture.height*scale);
            if(darkness>0)Shade(Landscape,darkness);
            return Landscape;
        }
        public static void Shade(Transform parent,float darkness)
        {
            var shade=Cover(parent,"Twilight",false).gameObject.AddComponent<Image>();
            shade.color=new Color(.028f,.026f,.105f,darkness);shade.raycastTarget=false;
        }
        public void Location(string title,string detail,string action,Action? depart,Texture scene)
        {
            Veil(false);
            var p=Box(Root,"Destination",-62,-438,1044,176);
            Glow(p,"Midnight",-65,4,1458,349,new Color(.018f,.026f,.093f,.89f));
            var painting=Box(p,"Journey", -452,5,281,170).gameObject.AddComponent<TravelVista>();
            painting.raycastTarget=false;painting.texture=scene;
            var name=Text(p,title,-41,36,506,54,34,0xffebbb,TextAlignmentOptions.MidlineLeft);
            name.characterSpacing=2;
            Decor(p,Style.Spark,-287,4,12,13);
            Bar(p,-49,4,454,1,0xf7c57d,.59f);
            Text(p,detail,-41,-38,507,69,25,0xfff6e7,TextAlignmentOptions.MidlineLeft);
            if(depart!=null)Preferred=Gold(p,action,398,-4,265,depart,29);
            else Choice(p,action,398,-4,260,76,null,false,27);
        }
        public RectTransform Modal(string title,string destination,string detail)
        {
            foreach(var button in Buttons)button.interactable=false;
            Buttons.Clear();Preferred=null;
            var cover=Cover(Root,"Confirm",true);
            Shade(cover,.59f);
            var pane=Plate(cover,0,0,900,500,true);
            Decor(pane,Style.Sun,0,178,77,77);
            Heading(pane,title,0,102,816,42);
            Text(pane,destination,0,23,817,72,34,0xfff7e7);
            Text(pane,detail,0,-54,792,82,28,0xe4e2fb);
            return pane;
        }
        public RectTransform Rally(string title,string destination,string readiness)
        {
            foreach(var button in Buttons)button.interactable=false;
            Buttons.Clear();Preferred=null;
            var cover=Cover(Root,"Rally",true);
            Shade(cover,.6f);
            var pane=Plate(cover,0,0,948,553,true);
            Heading(pane,title,0,205,814,36);
            Glow(pane,"Destination light",0,85,680,212,new Color(1,.57f,.32f,.16f));
            Text(pane,destination,0,116,800,89,54,0xfff4df).characterSpacing=5;
            Filigree(pane,0,61,462);
            Text(pane,readiness,0,9,821,50,28,0xf3ebda);
            return pane;
        }
        public void ReadySlot(Transform pane,int index,int count,string name,bool ready)
        {
            var p=Decor(pane,Style.Ribbon,(index-(count-1)*.5f)*205-10,-81,196,77,ready?0x85e5c9:0xfbb88a).rectTransform;
            Mark(p,ready?"Ready":"Wait",ready?0x85e5c9:0xfbb88a,31).rectTransform.anchoredPosition=Vector2.left*66;
            Text(p,name,22,0,134,38,26,ready?0xe2fff3:0xffbf9b);
        }
    }
}
