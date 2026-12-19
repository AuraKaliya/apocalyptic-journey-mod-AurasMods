#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using Lot=Aura.Core.Presentation.MarketSheet.Lot;
using Command=Aura.Core.Presentation.MarketSheet.CommandSpec;
using Kind=Aura.Core.Presentation.SceneFrame.Kind;

namespace Aura.Core.Presentation
{
    public sealed partial class MarketSurface
    {
        readonly List<Entry> rows=new List<Entry>();
        readonly List<Entry> sockets=new List<Entry>();
        readonly List<ActionCell> tabs=new List<ActionCell>();
        TMP_Text equipped=null!,empty=null!;
        ScrollRect scroll=null!;
        RectTransform handle=null!,track=null!,sectionRule=null!,slotLine=null!;
        const int RowHeight=70,RowGap=9,RowPitch=RowHeight+RowGap;
        int Cols=>narrow?1:2;
        float ListWidth=>narrow?480:604;
        float RowWidth=>narrow?461:285;
        float Height=>narrow?386:465;
        float Overflow=>Mathf.Max(0,scroll.content.sizeDelta.y-Height);
        int first=-1,end=-1,visibleFirst=-1,visibleEnd=-1;
        void CreateList()
        {
            equipped=TextAt(bag,"Capacity",4,0,108,70,22,Gold);
            slotLine=Box(bag,"Equipment",116,0,488,68);
            for(int i=0;i<6;i++)sockets.Add(new Entry(this,slotLine,i,true));
            sectionRule=Panel(bag,"Separator",0,82,604,2,Kind.Rule);
            for(int i=0;i<3;i++)
            {
                int tab=i;
                tabs.Add(new ActionCell(this,bag,"Tab"+i,0,98,194,49,()=>ChangeTab(tab),Kind.Tile));
            }
            scroll=Scroll(bag,"Items",0,162,588,465);
            scroll.content=Box(scroll.transform,"Rows",0,0,588,465);
            scroll.scrollSensitivity=65;
            scroll.onValueChanged.AddListener(_=>{
                if(!built||binding||page.Sections.Length==0)return;
                Cursor.Offsets[Cursor.Tab]=Mathf.Clamp(scroll.content.anchoredPosition.y,0,Overflow);
                PaintRange(false);
            });
            empty=TextAt(bag,"Empty",0,210,590,200,24,Soft,true);
            track=ImageAt(bag,"Track",599,162,4,465,SceneFrame.Tint(0x443b57)).rectTransform;
            handle=ImageAt(track,"Thumb",-1,0,6,70,Gold).rectTransform;
            // Six rows plus one partial row and one warm row on either side.
            for(int i=0;i<18;i++)rows.Add(new Entry(this,scroll.content,i,false));
        }
        static ScrollRect Scroll(Transform p,string name,float x,float y,float w,float h)
        {
            var mask=ImageAt(p,name,x,y,w,h,Color.clear);
            mask.raycastTarget=true;mask.gameObject.AddComponent<RectMask2D>();
            var sr=mask.gameObject.AddComponent<ScrollRect>();
            sr.horizontal=false;sr.inertia=false;sr.movementType=ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity=34;sr.viewport=mask.rectTransform;
            return sr;
        }
        void ArrangeBag()
        {
            float w=ListWidth,top=narrow?129:98,y=top+64;
            Place(equipped.transform,4,0,narrow?w:109,narrow?39:70);
            Place(slotLine,narrow?0:116,narrow?43:0,w,68);
            for(int i=0;i<6;i++)Place(sockets[i].Hit.transform,i*(narrow?82:84),0,68,68);
            Place(sectionRule,0,narrow?top-10:top-16,w,2);
            for(int i=0;i<3;i++)
            {
                float width=i==0?(narrow?139:184):i==1?(narrow?150:194):(narrow?175:210);
                float x=i==0?0:i==1?(narrow?147:192):w-width;
                Place(tabs[i].Hit.transform,x,top,width,49);
                Place(tabs[i].Label.transform,4,1,width-8,47);
            }
            Place(scroll.transform,0,y,w-15,Height);
            Place(track,w-6,y,4,Height);
            Place(empty.transform,0,y+70,w,200);
            ArrangeTray();
        }
        void ChangeTab(int tab)
        {
            if(Cursor.Tab==tab)return;
            Cursor.Switch(tab);Generation++;
            RenderList(true);RenderSelection();Focus(tabs[tab].Hit);invalidate();
        }
        void RenderList(bool force)
        {
            var worn=page.Sections[3];
            equipped.text="装备遗物"+(narrow?"   ":"\n")+worn.Length+" / 6";
            for(int i=0;i<6;i++)sockets[i].Set(worn.ElementAtOrDefault(i),i);
            for(int i=0;i<3;i++)
            {
                var t=tabs[i];
                t.Label.text=MarketSheet.SectionName(i)+"  "+page.Sections[i].Length+(i==1?"/"+page.ReserveLimit:"");
                t.Label.color=Cursor.Tab==i?Gold:Soft;
                t.Hit.GetComponent<SceneFrame>().Bind(Kind.Button,Cursor.Tab==i);
                t.Hit.interactable=page.HasBackpack;
            }
            empty.text=!page.HasBackpack?page.StockTotal==0?page.Status:"本店不收购物品":
                Cursor.List.Length!=0?"":new[]{"主牌组为空","暂无备用牌","仓库中暂无遗物"}[Cursor.Tab];
            scroll.StopMovement();
            float h=Mathf.Max(Height,((Cursor.List.Length+Cols-1)/Cols)*RowPitch-RowGap);
            Place(scroll.content,0,-Mathf.Clamp(Cursor.Offsets[Cursor.Tab],0,h-Height),ListWidth-15,h);
            PaintRange(force);
        }
        void PaintRange(bool force)
        {
            float offset=Mathf.Clamp(scroll.content.anchoredPosition.y,0,Overflow);
            var range=CollectionRange.Rows(Cursor.List.Length,Cols,RowPitch,offset,Height);
            track.gameObject.SetActive(Overflow>0);
            if(Overflow>0)
            {
                float h=Mathf.Max(22,Height*Height/(Height+Overflow));
                Place(handle,-1,(Height-h)*offset/Overflow,6,h);
            }
            // The gap after a clipped row is still inside its pitch, but cannot receive input.
            var visible=CollectionRange.Rows(Cursor.List.Length,Cols,RowPitch,offset+RowGap,Height-RowGap,0);
            if(!force&&range.First==first&&range.End==end&&visible.First==visibleFirst&&visible.End==visibleEnd)return;
            visibleFirst=visible.First;visibleEnd=visible.End;
            var focus=SceneSurface.SelectedObject?.GetComponent<MarketButton>();
            string before=focus?focus.Key:"";
            first=range.First;end=range.End;
            for(int slot=0;slot<rows.Count;slot++)
            {
                int i=first+(slot-first%rows.Count+rows.Count)%rows.Count;
                var row=rows[slot];
                row.Hit.InViewport=i>=visibleFirst&&i<visibleEnd;
                if(i>=end){row.Set(null,-1);continue;}
                if(force||row.Index!=i||row.Item!=Cursor.List[i])row.Set(Cursor.List[i],i);
            }
            if(!binding)
            {
                if(focus&&(!focus.InViewport||focus.Key!=before))Focus(tabs[Cursor.Tab].Hit);
                if(Cursor.Hover!=""&&!rows.Concat(sockets).Any(r=>r.Hit.InViewport&&r.Item?.Identity==Cursor.Hover)&&page.Find(Cursor.Hover)?.Section>=0)
                    Cursor.Hover="";
                RenderSelection();invalidate();
            }
        }
        void FocusIdentity(string key)
        {
            var row=rows.Concat(sockets).FirstOrDefault(x=>x.Item?.Identity==key);
            if(row!=null&&row.Socket)Focus(row.Hit);
            else if(key!=""&&page.Find(key) is {} lot&&lot.Section==Cursor.Tab)FocusIndex(Array.IndexOf(Cursor.List,lot));
            else Focus(tabs[Cursor.Tab].Hit);
        }
        void FocusIndex(int index)
        {
            if(index<0||index>=Cursor.List.Length)return;
            float top=index/Cols*RowPitch;
            float offset=Mathf.Clamp(scroll.content.anchoredPosition.y,top+RowHeight-Height,top);
            Cursor.Offsets[Cursor.Tab]=Mathf.Clamp(offset,0,Overflow);
            scroll.content.anchoredPosition=new Vector2(0,Cursor.Offsets[Cursor.Tab]);
            PaintRange(false);
            Focus(rows[index%rows.Count].Hit);
        }
        bool Move(int index,MoveDirection direction)
        {
            int target=direction switch
            {
                MoveDirection.Up=>index-Cols,MoveDirection.Down=>index+Cols,
                MoveDirection.Left when index%Cols>0=>index-1,
                MoveDirection.Right when index%Cols+1<Cols=>index+1,_=>-1
            };
            if(target>=0&&target<Cursor.List.Length){FocusIndex(target);return true;}
            if(direction==MoveDirection.Up){Focus(tabs[Cursor.Tab].Hit);return true;}
            if(direction==MoveDirection.Down&&sell.Hit.IsInteractable()&&sell.Hit.isActiveAndEnabled){Focus(sell.Hit);return true;}
            return false;
        }
        void Point(Lot? lot,bool enter)
        {
            if(lot==null||Cursor.Menu||page.Confirm!=null||binding)return;
            if(!enter&&Cursor.Hover!=lot.Identity)return;
            Cursor.Hover=enter?lot.Identity:"";
            RenderSelection();
        }
        void Pin(Lot? item,bool quick)
        {
            if(item==null||page.Confirm!=null||Cursor.Menu||quick&&page.Busy)return;
            Cursor.Select(!quick&&item.Identity==Cursor.Pin?"":item.Identity,quick);
            Generation++;RenderSelection();invalidate();
            if(Cursor.Menu)Focus(view.Hit);
        }
        sealed class Entry
        {
            readonly MarketSurface s;
            internal readonly MarketButton Hit;
            readonly MarketTrim trim;
            readonly Image icon;
            readonly Image? enchant,feeWell,currency;
            readonly TMP_Text? fee,name,mark,gain,placeholder;
            internal Lot? Item;
            internal int Index=-1;
            internal readonly bool Socket;
            internal Entry(MarketSurface s,Transform parent,int id,bool socket)
            {
                this.s=s;Socket=socket;
                Hit=s.ButtonAt(parent,(socket?"Socket":"Held")+id,0,0,socket?68:285,socket?68:RowHeight,()=>s.Pin(Item,false),socket?Kind.Tile:Kind.Row);
                Hit.HasEntryTrim=true;
                Hit.Alternate=()=>s.Pin(Item,true);
                Hit.Point=entered=>s.Point(Item,entered);
                if(!socket)Hit.Move=direction=>s.Move(Index,direction);
                var r=Hit.transform;
                icon=ImageAt(r,"Icon",socket?6:47,6,socket?56:58,socket?56:58,Color.clear);
                if(socket)placeholder=s.TextAt(r,"Empty",2,2,64,64,22,SceneFrame.Tint(0x4b4264),true);
                else
                {
                    feeWell=ImageAt(r,"Well",4,3,39,64,Ink);
                    fee=s.TextAt(r,"Cost",4,3,39,64,26,Gold,true);
                    name=s.TextAt(r,"Name",115,2,164,36,21,Ivory);
                    mark=s.TextAt(r,"Mark",180,38,43,28,16,Lilac);
                    enchant=ImageAt(r,"Enchant",155,40,23,23,Color.clear);
                    currency=ImageAt(r,"Currency",227,42,18,18,Color.clear);
                    gain=s.TextAt(r,"Quote",248,36,33,30,19,Gold,true);
                }
                trim=Box(r,"Trim",0,0,68,68).gameObject.AddComponent<MarketTrim>();trim.raycastTarget=false;
                trim.rectTransform.anchorMax=Vector2.one;trim.rectTransform.anchorMin=Vector2.zero;
                trim.rectTransform.offsetMin=trim.rectTransform.offsetMax=Vector2.zero;
            }
            internal void Set(Lot? lot,int index)
            {
                Item=lot;Index=index;Hit.Key=lot?.Identity??"";
                Hit.gameObject.SetActive(Socket||lot!=null);
                Hit.interactable=lot!=null;
                s.skin.Paint(icon,lot?.Icon??"",lot);
                if(Socket)placeholder!.text=lot==null?"◇":"";
                else
                {
                    s.skin.Paint(enchant!,lot?.EnchantIcon??"");
                    if(lot==null)return;
                    float w=s.RowWidth;
                    Place(Hit.transform,index%s.Cols*(w+15),index/s.Cols*RowPitch,w,RowHeight);
                    bool card=lot.Section!=2;
                    feeWell!.enabled=card;fee!.text=card?lot.Cost:"";
                    Place(icon.transform,card?47:27,6,58,58);
                    Place(name!.transform,card?115:100,1,w-(card?119:104),36);
                    name.text=lot.Label;
                    mark!.text=lot.Enchant;
                    float x=119+Math.Min(lot.Rank,4)*12+10;
                    Place(enchant!.transform,x,39,24,24);
                    Place(mark.transform,x+25,37,Mathf.Max(25,w-62-x-25),29);
                    bool quote=lot.HasPrice;
                    currency!.color=Color.white;currency.enabled=quote&&s.coin.sprite;currency.sprite=quote?s.coin.sprite:null;
                    Place(currency.transform,w-58,42,18,18);
                    gain!.text=quote?lot.Price!.Text.TrimStart('+'):"—";
                    Place(gain.transform,w-39,35,37,32);
                }
                Decorate();
            }
            string flashed="";
            internal void Decorate()
            {
                if(!Hit.gameObject.activeSelf)return;
                bool selected=Item!=null&&s.Cursor.Pin==Item.Identity;
                string recent=Item!=null&&s.Cursor.Highlight==Item.Identity?Item.Identity:"";
                if(flashed!=recent)
                {
                    flashed=recent;
                    icon.CrossFadeColor(recent!=""?new Color(.4f,1,1):Color.white,0,true,false);
                    if(recent!="")icon.CrossFadeColor(Color.white,.5f,true,false);
                }
                trim.Paint(Socket,selected,Item!=null&&s.Cursor.Hover==Item.Identity,
                    Item!=null&&s.Cursor.Highlight==Item.Identity,Item?.Rank??-1);
                Hit.GetComponent<SceneFrame>().Bind(Socket?Kind.Tile:Kind.Row,selected);
                if(name)name!.color=selected?Gold:Ivory;
            }
        }
    }
}
