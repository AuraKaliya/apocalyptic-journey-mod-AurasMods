#nullable enable
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Art=Aura.Core.Presentation.TravelPrints;

namespace Aura.Core.Presentation
{
    // Draw the original skill from its atlas in the bezel, without another texture or stencil mask.
    public sealed class TravelMedallion:RawImage
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            const int segments=48;
            var bounds=rectTransform.rect;
            var uv=uvRect;
            mesh.AddVert(bounds.center,color,uv.center);
            for(int i=0;i<segments;i++)
            {
                float angle=i*(2*Mathf.PI/segments);
                var unit=new Vector2(Mathf.Cos(angle),Mathf.Sin(angle));
                mesh.AddVert(bounds.center+Vector2.Scale(unit,bounds.size)*.5f,color,
                    uv.center+Vector2.Scale(unit,uv.size)*.5f);
                mesh.AddTriangle(0,1+(i+1)%segments,i+1);
            }
        }
    }
    public sealed partial class TravelWorldView
    {
        readonly System.Collections.Generic.List<GameObject> shortcuts=new System.Collections.Generic.List<GameObject>(3);
        public void KeyboardShortcuts(bool show)
        {
            foreach(var cap in shortcuts)if(cap.activeSelf!=show)cap.SetActive(show);
        }
        static Rect SpellCrop(int index)=>new Rect(index%3/3f+.002f,index<3?.502f:.002f,1/3f-.004f,.496f);
        static int SpellTone(int card)=>card switch
        {
            0=>0xffb075,1=>0x91e8ff,2=>0xffdd8a,3=>0xd7adff,4=>0x80ebb7,_=>0xff998e
        };
        void Medallion(Transform parent,Texture cards,int index,float x,float y,float size,bool muted=false)
        {
            float side=size*.775f;
            var art=Box(parent,"Arcana",x,y,side,side).gameObject.AddComponent<TravelMedallion>();
            art.texture=cards;art.uvRect=SpellCrop(index);art.raycastTarget=false;
            if(muted)art.color=Tint(0x706a7d);
            Print(parent,Art.Socket,x,y,size,size,muted?0xb6afb3:0xffffff);
        }
        Button SpellButton(Transform parent,Texture cards,int card,float x,float y,string name,string detail,
            Action? action,bool chosen,string key,float width,bool locked)
        {
            int hue=SpellTone(card);
            bool paper=key=="",disabled=action==null;
            var b=Painted(parent,paper?"Spell":"Cast",x,y,width,118,action,paper,out var face);
            float center=width*-.5f+59;
            if(paper)
                Print(face,chosen?Art.ChosenCard:Art.BookCard,0,0,width,118);
            else
            {
                Print(face,Art.Cast,0,0,width+6,122,disabled?0x9996ab:0xffffff);
                if(!disabled)Print(face,Art.Aura,center+26,0,219,124,hue,.4f);
            }
            Medallion(face,cards,card,center,0,paper?98:118,locked||disabled);
            var tint=paper?0x492433:disabled?0xccc6d2:0xfff1d6;
            var note=paper?0x754421:disabled?0xe0bac3:hue;
            float tx=paper?45:47;
            float space=width-(paper?137:143);
            var title=Text(face,name,tx,20,space,42,28,tint);
            title.fontStyle=FontStyles.Bold;
            Print(face,Art.Stroke,tx,-3,space-4,6,note,.88f);
            Text(face,detail,tx,-23,space,35,23,note);
            if(!paper||locked)
            {
                float cx=width*-.5f+20;
                var badge=Print(face,Art.Number,cx,37,45,45);
                if(locked||disabled)Print(face,Art.Taken,cx,37,26,26,0xffe2a8);
                else
                {
                    Text(badge.transform,key,0,0,33,30,21,0xffedcb);
                    shortcuts.Add(badge.gameObject);
                }
            }
            return b;
        }

        // Identity colour always follows the party slot. The skill artwork follows the spell.
        void PartyStrip(Transform row,int slot,string name,string state,int hp,int max,int order)
        {
            int ink=hp>0?Identity(slot):0xbab5c5;
            Print(row,Art.Member,0,0,263,78);
            if(order>=0)OrderSeal(row,-101,1,ink,order);
            else Jewel(row,-101,1,ink,43,hp>0);
            Text(row,name,-31,12,94,36,23,ink,TextAlignmentOptions.MidlineLeft);
            Text(row,state,69,12,88,34,21,hp>0?0xfff6de:0xffc6bc,TextAlignmentOptions.MidlineRight);
            Meter(row,12,-13,179,max>0?(float)hp/max:0,ink);
        }
        void OrderSeal(Transform root,float x,float y,int tone,int order)
        {
            Print(root,Art.Jewel,x,y,48,48);
            var number=Text(root,(order+1).ToString(),x,y,34,30,20,tone);
            number.fontStyle=FontStyles.Bold;
        }
        void QueueItem(Transform slot,Texture atlas,int art,string title,int tone,int order,bool mine)
        {
            Print(slot,Art.Sequence,0,0,204,70);
            Print(slot,Art.Aura,-34,0,149,77,tone,.36f);
            Medallion(slot,atlas,art,-62,0,71);
            OrderSeal(slot,-88,19,tone,order);
            Print(slot,Art.Stroke,19,-20,95,7,tone);
            if(mine)
            {
                Print(slot,Art.Gleam,15,29,40,26,0xffd88a);
                Print(slot,Art.Jewel,15,-30,42,42);
                Print(slot,Art.Mine,15,-30,26,26,0xffdf89);
            }
            Text(slot,title,22,1,91,34,23,tone);
        }

        // Sort once when a trail is attached, separately from authoritative claim indices.
        // Solve left and right constraints symmetrically, including when all four circles coincide.
        readonly System.Collections.Generic.List<EchoTag> orderedTags=new System.Collections.Generic.List<EchoTag>(4);
        Vector2 lastEchoOffset=Vector2.positiveInfinity;
        void PlaceEchoes()
        {
            if(orderedTags.Count==0||lastEchoOffset==names.anchoredPosition)return;
            lastEchoOffset=names.anchoredPosition;
            const float halfSpan=864,spacing=177;
            float left=-halfSpan-names.anchoredPosition.x,right=halfSpan-names.anchoredPosition.x;
            for(int i=0;i<orderedTags.Count;i++)
            {
                var item=orderedTags[i];
                item.Position=item.Origin;
                item.Position.y=Mathf.Max(item.Origin.y-43,-301-names.anchoredPosition.y);
                item.Left=left;item.Right=right;
                for(int j=0;j<i;j++)
                    if(Mathf.Abs(item.Position.y-orderedTags[j].Position.y)<50)
                        item.Left=Mathf.Max(item.Left,orderedTags[j].Left+spacing);
            }
            for(int i=orderedTags.Count-1;i>=0;i--)
            {
                var item=orderedTags[i];
                for(int j=i+1;j<orderedTags.Count;j++)
                    if(Mathf.Abs(item.Position.y-orderedTags[j].Position.y)<50)
                        item.Right=Mathf.Min(item.Right,orderedTags[j].Right-spacing);
                item.Position.x=Mathf.Clamp(item.Position.x,item.Left,item.Right);
            }
            for(int i=0;i<orderedTags.Count;i++)
            {
                var l=orderedTags[i];
                l.Left=l.Position.x;
                for(int j=0;j<i;j++)
                    if(Mathf.Abs(l.Position.y-orderedTags[j].Position.y)<50)
                        l.Left=Mathf.Max(l.Left,orderedTags[j].Left+spacing);
                var r=orderedTags[orderedTags.Count-1-i];
                r.Right=r.Position.x;
                for(int j=orderedTags.Count-i;j<orderedTags.Count;j++)
                    if(Mathf.Abs(r.Position.y-orderedTags[j].Position.y)<50)
                        r.Right=Mathf.Min(r.Right,orderedTags[j].Right-spacing);
            }
            foreach(var item in orderedTags)
            {
                item.Position.x=(item.Left+item.Right)*.5f;
                item.Place();
            }
        }
        sealed class EchoTag
        {
            public readonly RectTransform Root;
            public readonly TMP_Text Label;
            public readonly string Bonus;
            readonly Image leader;
            readonly CanvasGroup tag;
            readonly RawImage circle;
            readonly TravelDecor rim;
            public Vector2 Origin,Position;
            public float Left,Right;
            readonly RawImage? background,mark;
            public int State {get;private set;}
            public string Occupant {get;private set;}="";
            public EchoTag(TravelWorldView view,Transform parent,string name,RawImage ring,TravelDecor edge)
            {
                Bonus=name;
                circle=ring;rim=edge;Origin=ring.rectTransform.anchoredPosition;
                leader=Bar(parent,0,0,1,1.8f,0x99ffff,.9f).GetComponent<Image>();
                leader.transform.SetAsFirstSibling();
                Root=Box(parent,"EchoTag",0,0,172,48);
                tag=Root.gameObject.AddComponent<CanvasGroup>();
                if(view.controls!=null)
                {
                    background=view.Print(Root,Art.Resonance,0,0,172,48,0x99ffff);
                    mark=view.Print(Root,Art.Echo,-53,0,30,30,0x99ffff);
                }
                else Decor(Root,TravelDecor.Style.Ribbon,0,0,172,45,0x8dfaff);
                Label=view.Text(Root,name,mark!=null?13:0,0,mark!=null?113:140,35,22,0xaafcff);
            }
            public void Reveal(float opacity)
            {
                if(Mathf.Approximately(tag.alpha,opacity))return;
                tag.alpha=opacity;leader.canvasRenderer.SetAlpha(opacity);
            }
            public void Place()
            {
                Root.anchoredPosition=Position;
                bool displaced=Mathf.Abs(Origin.x-Position.x)>15;
                leader.enabled=displaced;
                if(displaced)Join(leader.rectTransform,Origin,Position);
            }
            public void Bind(string name,int state,int tone)
            {
                State=state;Occupant=name;
                if(state==1)circle.transform.SetAsLastSibling();
                circle.color=state==1?new Color(1,.98f,.46f,1):state==2?new Color(1,.43f,.39f,.8f):new Color(.46f,1,1,.98f);
                rim.Ink=tone;rim.SetVerticesDirty();
                Label.text=state==2?(mark==null?"◆ ":"")+name:Bonus;
                Label.color=Tint(tone);
                leader.color=Tint(tone,.9f);
                if(background==null||mark==null)return;
                mark.uvRect=state==0?Art.Echo:state==1?Art.Mine:Art.Taken;
                mark.color=background.color=Tint(tone);
            }
        }
    }
}
