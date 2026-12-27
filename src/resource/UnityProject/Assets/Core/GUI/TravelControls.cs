#nullable enable
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Art=Aura.Core.Presentation.TravelPrints;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        // Supplied by the journey's page lease. Artwork contains no labels or input state.
        Texture? controls;
        public bool BindControls(Texture atlas)
        {
            controls=atlas!=null&&atlas.width==Art.Width&&atlas.height==Art.Height?atlas:null;
            return controls!=null;
        }
        RawImage Print(Transform parent,Rect cell,float x,float y,float w,float h,int ink=0xffffff,float alpha=1)
        {
            var image=ImageAt(parent,controls!,x,y,w,h);
            image.uvRect=cell;image.color=Tint(ink,alpha);
            return image;
        }
        // One button owns hit testing and navigation, even for actions with a second thumbnail target.
        TravelButton Painted(Transform parent,string role,float x,float y,float w,float h,Action? run,
            bool onPaper,out RectTransform face)
        {
            var root=Box(parent,role,x,y,w,h);
            var hit=root.gameObject.AddComponent<Image>();hit.color=Color.clear;
            var b=Control(root);
            b.targetGraphic=hit;b.transition=Selectable.Transition.None;
            b.interactable=run!=null;
            b.navigation=new Navigation{mode=Navigation.Mode.Automatic};
            if(run!=null){Buttons.Add(b);b.onClick.AddListener(()=>run());}
            face=Box(root,"Face",0,0,w,h);
            var glow=Print(root,Art.Aura,0,0,w*1.45f,h*1.68f,onPaper?0xffae35:0xffd189,.65f);
            glow.transform.SetAsFirstSibling();
            var corners=Decor(root,Style.Focus,0,0,w,h,onPaper?0x803612:0xffedb7);
            b.Dress(face,glow,corners.gameObject);
            return b;
        }
        public Button? RestoreFocus(string name,out bool changed)
        {
            bool Usable(Button button)=>button.isActiveAndEnabled&&button.IsInteractable();
            changed=false;
            if(name!="")
            {
                var previous=Buttons.Find(b=>b.name==name&&Usable(b));
                if(previous!=null)return previous;
                // A last-moment change to another player's order can remove an action.
                // Never let the same submit event withdraw a spell or start the turn instead.
                if(name=="WorldAction.Release"||name=="WorldAction.Earlier"||name=="WorldAction.Later")
                {
                    changed=true;
                    var safe=Buttons.Find(b=>b.name=="WorldAction.Book"&&Usable(b));
                    if(safe!=null)return safe;
                }
            }
            return Preferred!=null&&Usable(Preferred)?Preferred:null;
        }
        static readonly Rect[] Chapters={Art.Journey,Art.Spells,Art.Pages,Art.Party,Art.Bag};
        public Button Chapter(Transform sheet,int index,string caption,bool active,Action run)
        {
            float x=-498+196*index;
            if(controls==null)return Choice(sheet,caption,x,446,178,72,run,active,28,Style.Tab);
            var b=Painted(sheet,"Chapter"+index,x,450,186,76,run,false,out var face);
            int ink=active?0x55301d:0xffedce;
            Print(face,active?Art.ChosenTab:Art.Tab,0,active?2:-3,194,active?109:96);
            Print(face,Chapters[index],-44,active?3:-2,39,39,active?0x884820:0xffd78c);
            var t=Text(face,caption,23,active?3:-2,101,45,28,ink);
            if(active)t.fontStyle=FontStyles.Bold;
            return b;
        }
        public Button CloseTome(Transform sheet,string caption,Action run)
        {
            if(controls==null)return Choice(sheet,caption,556,446,168,72,run,false,28,Style.Tab);
            var b=Painted(sheet,"CloseTome",558,449,164,70,run,false,out var face);
            Print(face,Art.Return,-42,1,33,33,0xffd998);
            Text(face,caption,21,1,93,42,27,0xffedcd);
            Print(face,Art.Stroke,0,-25,165,6,0xffcc81);
            return b;
        }
        public void FolioHeading(Transform sheet,string title,float x)
        {
            if(controls!=null)Print(sheet,Art.Folio,x,222,383,33);
            var t=Text(sheet,title,x,272,484,61,39,0x733c21);
            t.characterSpacing=4;
        }
        public enum BookAction { Ordinary, ListEntry, Invite, Withdraw, Leave }
        public Button PageAction(Transform sheet,string caption,float x,float y,float width,Action? run,
            bool selected=false,BookAction kind=BookAction.Ordinary)
        {
            if(controls==null)return Choice(sheet,caption,x,y,width,72,run,selected,28,Style.Ink);
            bool entry=kind==BookAction.ListEntry;
            bool prominent=!entry&&selected||kind==BookAction.Invite;
            bool danger=kind==BookAction.Leave;
            bool marked=!entry&&kind!=BookAction.Ordinary;
            bool shortButton=width<225;
            float h=marked?84:72;
            var b=Painted(sheet,kind.ToString(),x,y,width,h,run,true,out var face);
            var bg=entry?(selected?Art.ChosenCard:Art.BookCard):prominent?Art.Indigo:danger?Art.Rose:shortButton?Art.Small:Art.Paper;
            Print(face,bg,0,0,width,marked?102:shortButton?70:entry?85:89,0xffffff,run==null?.39f:1);
            if(entry&&selected)Print(face,Art.Gleam,-width*.42f,0,32,32,0x88491a);
            int ink=run==null?0x786a5a:prominent?0xffefcb:danger?0x882f26:0x693619;
            if(marked)Print(face,danger?Art.Leave:kind==BookAction.Invite?Art.Invite:Art.Retreat,
                -81,0,38,38,prominent?0xffd890:ink);
            var t=Text(face,caption,marked?22:0,0,width*(marked?.48f:shortButton?.71f:.64f),h-16,shortButton?25:29,ink);
            if(marked||selected)t.fontStyle=FontStyles.Bold;
            return b;
        }
        public void PartyActions(Transform sheet,string explanation,string invite,Action? send,
            string retreat,Action? withdraw,string leave,Action exit)
        {
            // Place the consequence next to the action to which it applies, including on a guest's page.
            if(send!=null)PageAction(sheet,invite,351,withdraw==null?114:145,374,send,false,BookAction.Invite).name="WorldAction.Invite";
            if(withdraw!=null)PageAction(sheet,retreat,351,43,374,withdraw,false,BookAction.Withdraw).name="WorldAction.Withdraw";
            if(controls!=null&&send!=null)Print(sheet,Art.Stroke,351,withdraw==null?13:-37,414,7,0xa3662e,.7f);
            float y=send==null?48:withdraw==null?-61:-107;
            Text(sheet,explanation,351,y,476,114,27,0x513135);
            PageAction(sheet,leave,351,y-121,374,exit,false,BookAction.Leave).name="WorldAction.Leave";
        }
        Button NightAction(Transform parent,string text,float x,float y,float width,float h,Action? run,
            bool active,float size)
        {
            var b=Painted(parent,"Command",x,y,width,h,run,false,out var face);
            bool small=!active&&width<=249;
            Print(face,active?Art.Paper:small?Art.Short:Art.Indigo,0,0,width,small?76:h*1.24f,
                run==null?0x918ba0:0xffffff,run==null?.65f:1);
            Text(face,text,0,0,width*.68f,h-14,size,run==null?0xd7d4dd:active?0x522e1b:0xffefd6);
            return b;
        }
        public void WaitingForParty(string message,int planned,int available)
        {
            var root=Box(Root,"Waiting",794,-447,248,82);
            Glow(root,"Shade",0,0,343,120,new Color(.03f,.025f,.11f,.92f));
            if(controls!=null)Print(root,Art.Hourglass,-95,0,34,34,0xe4d6bd);
            Text(root,message+(available>0?"  "+planned+"/"+available:""),16,0,201,51,24,0xffebcf);
        }
        public Button Shift(string title,bool earlier,Action? action)
        {
            float x=earlier?-284:244;
            if(controls==null)return Choice(Root,title,x,-449,197,72,action);
            var b=Painted(Root,"Shift",x,-449,197,72,action,false,out var face);
            int side=earlier?-1:1;
            int ink=action==null?0xb1a9a9:0xffdf98;
            Glow(face,"Shade",0,0,291,132,new Color(.023f,.022f,.08f,.91f));
            var arrow=Print(face,Art.Retreat,side*57,0,37,37,ink,action==null?.45f:1);
            arrow.rectTransform.localScale=new Vector3(-side,1,1);
            Text(face,title,-side*11,0,104,47,26,action==null?0xc2bcbf:0xffedd4);
            if(action!=null)Print(face,Art.Stroke,0,-27,188,7,ink);
            return b;
        }
        void Jewel(Transform root,float x,float y,int tone,float size,bool filled=true)
        {
            Print(root,Art.Jewel,x,y,size,size,filled?0xffffff:0xa89da9);
            if(filled)Print(root,Art.Gleam,x,y,size*.82f,size*.82f,tone);
        }
    }
}
