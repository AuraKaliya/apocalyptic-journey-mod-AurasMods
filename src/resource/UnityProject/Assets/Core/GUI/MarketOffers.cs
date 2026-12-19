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
        // The shelf interior spans x=419..1137 and y=105..965 in ShopUI.
        const int StockX=438,StockTop=116,StockPitch=394,OfferWidth=217,ColumnPitch=231,
            StockWidth=(MarketSheet.Columns-1)*ColumnPitch+OfferWidth;

        // A non-interactive card surface. No native inventory item or initialization script is created.
        sealed class Face
        {
            readonly MarketSurface s;
            readonly CardDisplay display;
            readonly Image art;
            readonly int w,h;
            readonly bool inspect;
            internal Face(MarketSurface s,Transform parent,int x,int y,int w,int h,bool inspect)
            {
                this.s=s;this.w=w;this.h=h;this.inspect=inspect;
                var r=Box(parent,"CardDisplay",x,y,w,h);
                var first=Model(null);
                r.gameObject.AddComponent<InventoryPosition>().Data=first;
                display=r.gameObject.AddComponent<CardDisplay>();
                display.Create(first,s.title,s.skin.Theme);
                art=r.Find("InventoryArt").GetComponent<Image>();
            }
            InventoryCell Model(Lot? item)=>new InventoryCell
            {
                Style="Card",Kind="Text",W=w,H=h,Art=item?.Card??"",ArtKind="Card",
                Identity=item?.Identity??"",Text=item?.Name??"",Cost=item?.Cost??"",Rank=item?.Rank??0,
                Note=item?.Summary??"",Tag=item?.Tags??"",Curse=item?.Curse??false,Inspecting=inspect
            };
            internal void Set(Lot? item)
            {
                var cell=Model(item);
                display.gameObject.SetActive(item!=null);
                InventoryLayout.PatchTile((RectTransform)display.transform,cell);
                s.skin.Frame(display,item!=null&&item.Card!=""?cell:null);
                s.skin.Paint(art,item?.Icon??"",item);
            }
        }
        sealed class Offer
        {
            readonly MarketSurface s;
            readonly RectTransform rect;
            readonly MarketButton inspect;
            readonly Face? face;
            readonly Image? icon;
            readonly TMP_Text? name,description;
            readonly Image[] levels=Array.Empty<Image>();
            readonly ActionCell price;
            Lot? item;
            internal bool Owns(MarketButton button)=>button==inspect||button==price.Hit;
            internal void RestorePreview(string identity)
            {
                if(item!=null&&item.Identity==identity)s.Point(item,true);
            }
            internal Offer(MarketSurface s,int index)
            {
                this.s=s;
                bool card=index<3;
                rect=Box(s.booth,"Offer"+index,StockX+ColumnPitch*(index%MarketSheet.Columns),
                    card?StockTop:StockTop+StockPitch,OfferWidth,384);
                inspect=s.ButtonAt(rect,"Inspect",0,0,OfferWidth,334,()=>s.Pin(item,false),Kind.Clear);
                inspect.Point=enter=>s.Point(item,enter);
                if(card)face=new Face(s,inspect.transform,0,3,217,328,false);
                else
                {
                    var p=inspect.transform;
                    ImageAt(p,"Base",0,0,217,334,Ink,s.skin.Native("Base"));
                    ImageAt(p,"Frame",44,38,130,126,Ink,s.skin.Native("Frame"));
                    icon=ImageAt(p,"Art",56,49,106,104,Color.clear);
                    name=s.TextAt(p,"Name",11,197,195,31,22,Gold,true);
                    levels=new Image[4];
                    for(int i=0;i<4;i++)levels[i]=ImageAt(p,"Tier",10+i*50,241,47,16,Gold,s.skin.Native("Rank"));
                    description=s.TextAt(p,"Effect",12,263,193,61,18,Ivory,true);
                    description.richText=true;
                }
                price=new ActionCell(s,rect,"Buy",0,340,OfferWidth,44,()=>s.Send(item?.Price),Kind.Row);
                price.Hit.Point=enter=>s.Point(item,enter);
            }
            internal void Bind(Lot? value)
            {
                item=value;rect.gameObject.SetActive(item!=null);
                inspect.Key=item?.Identity??"";
                face?.Set(item);
                if(icon)
                {
                    s.skin.Paint(icon!,item?.Icon??"",item);
                    name!.text=item?.Name??"";description!.text=item?.Description??"";
                    for(int i=0;i<levels.Length;i++)levels[i].enabled=i<(item?.Rank??0);
                }
                price.Set(item?.Price,null,item?.HasPrice==true?s.crystal.sprite:null,item?.Short==true);
            }
        }

        RectTransform preview=null!,cardPanel=null!,relicPanel=null!;
        Face cardFace=null!;
        Image relicIcon=null!,effectIcon=null!;
        TMP_Text source=null!,pinMark=null!,type=null!,body=null!,relicName=null!,relicText=null!,
            effect=null!,effectBody=null!;
        ScrollRect reading=null!,relicReading=null!;
        ActionCell flip=null!;
        Lot? readingItem;
        RectTransform readingRail=null!,thumb=null!;
        ScrollRect? currentReading;
        ActionCell more=null!;
        bool wasLocked;
        void ScrollMessage()
        {
            if(!currentReading)return;
            var sr=currentReading!;
            float h=sr.viewport.sizeDelta.y,limit=sr.content.sizeDelta.y-h;
            if(limit<=1)return;
            var offset=sr.content.anchoredPosition.y;
            sr.content.anchoredPosition=new Vector2(0,offset>=limit-2?0:Mathf.Min(limit,offset+h-22));
            MarkReading();
        }
        void MarkReading()
        {
            if(!currentReading)return;
            var sr=currentReading!;
            float h=sr.viewport.sizeDelta.y,limit=sr.content.sizeDelta.y-h;
            bool longText=limit>1;
            readingRail.gameObject.SetActive(longText);
            bool interactive=sr.GetComponent<Image>().raycastTarget;
            if(!longText){more.Set(null);return;}
            var size=preview.sizeDelta;
            float offset=Mathf.Clamp(sr.content.anchoredPosition.y,0,limit);
            float height=Mathf.Max(26,h*h/(limit+h));
            Place(readingRail,size.x-19,-sr.viewport.anchoredPosition.y,4,h);
            Place(thumb,-1,(h-height)*offset/limit,6,height);
            Place(more.Hit.transform,size.x-162,12,142,42);
            more.Set(null,interactive?offset>=limit-2?"回到开头":"继续阅读":null);
            if(interactive)pinMark.text="";
        }
        void CreatePreview()
        {
            preview=Panel(board.transform,"Preview",535,198,601,491);
            source=TextAt(preview,"Source",23,10,401,48,22,Gold);
            pinMark=TextAt(preview,"Pinned",433,10,141,48,20,Gold,true);
            Rule(preview,64,571);
            cardPanel=Box(preview,"Card",0,0,601,491);
            cardFace=new Face(this,cardPanel,23,85,242,366,true);
            type=TextAt(cardPanel,"Category",287,77,290,38,22,Gold);
            reading=Scroll(cardPanel,"Keywords",287,125,290,324);
            body=Paragraph(reading,290);
            effectIcon=ImageAt(cardPanel,"Rune",287,397,33,33,Color.clear);
            effect=TextAt(cardPanel,"Enchantment",325,393,252,37,20,Lilac);
            effectBody=TextAt(cardPanel,"EnchantmentText",287,431,290,48,18,Ivory);
            effectBody.richText=true;
            flip=new ActionCell(this,cardPanel,"Flip",77,416,132,49,Flip);
            relicPanel=Box(preview,"Relic",0,0,574,405);
            Panel(relicPanel,"Well",27,88,105,105,Kind.Tile);
            relicIcon=ImageAt(relicPanel,"Art",33,94,93,93,Color.clear);
            relicName=TextAt(relicPanel,"Name",156,81,391,49,26,Ivory);
            relicReading=Scroll(relicPanel,"RelicEffect",156,142,390,214);
            relicText=Paragraph(relicReading,390);
            readingRail=ImageAt(preview,"Track",582,95,4,300,SceneFrame.Tint(0x494365)).rectTransform;
            thumb=ImageAt(readingRail,"Thumb",-1,0,6,105,Gold).rectTransform;
            more=new ActionCell(this,preview,"More",430,10,142,42,ScrollMessage);
            reading.onValueChanged.AddListener(_=>MarkReading());
            relicReading.onValueChanged.AddListener(_=>MarkReading());
            preview.gameObject.SetActive(false);
        }
        TMP_Text Paragraph(ScrollRect sr,float w)
        {
            var t=TextAt(sr.transform,"Paragraph",0,0,w,20,20,Ivory);
            t.richText=true;t.enableAutoSizing=false;t.alignment=TextAlignmentOptions.TopLeft;
            t.overflowMode=TextOverflowModes.Overflow;
            sr.content=t.rectTransform;
            return t;
        }
        void Read(ScrollRect sr,TMP_Text t,string value,bool interactive)
        {
            currentReading=sr;
            sr.StopMovement();sr.GetComponent<Image>().raycastTarget=interactive;
            t.text=value;
            float width=sr.viewport.sizeDelta.x;
            Place(t.transform,0,0,width,Mathf.Max(sr.viewport.sizeDelta.y,skin.Height(t,value,width)+8));
            MarkReading();
        }
        void Flip()
        {
            if(Cursor.Locked?.Other==null)return;
            Cursor.Hover="";Cursor.Flipped=Cursor.Flipped==Cursor.Pin?"":Cursor.Pin;
            ReadPreview();
        }
        void ReadPreview()
        {
            var selected=page.Confirm!=null||Cursor.Menu?null:Cursor.Showing;
            bool locked=selected!=null&&selected==Cursor.Locked;
            var lot=locked&&Cursor.Flipped==Cursor.Pin?selected?.Other??selected:selected;
            if(readingItem==lot&&preview.gameObject.activeSelf==(lot!=null)&&locked==wasLocked)return;
            wasLocked=locked;
            readingItem=lot;preview.gameObject.SetActive(lot!=null);
            if(lot==null||selected==null)
            {
                cardFace.Set(null);skin.Paint(effectIcon,"");skin.Paint(relicIcon,"");return;
            }
            bool card=lot.Card.Length>0;
            float w=card?601:574,h=card?491:Mathf.Clamp(184+skin.Height(relicText,lot.Description,390),254,508);
            float top=-bag.anchoredPosition.y;
            float y=selected.Section==MarketSheet.Equipment?top:198;
            if(selected.Section==Cursor.Tab&&selected.Section>=0)
            {
                int index=Array.IndexOf(Cursor.List,selected);
                y=Mathf.Clamp((narrow?377:272)+index/Cols*RowPitch-scroll.content.anchoredPosition.y-138,top,908-h);
            }
            float left=narrow?940:1136;
            Place(preview,selected.Section<0?left+12:left-w,y,w,h);
            preview.GetComponent<SceneFrame>().raycastTarget=locked;
            source.text="◆  "+selected.Location+(selected.Enchant!=""&&!locked?"    预览 · "+selected.Enchant:"");
            pinMark.text=locked?"已锁定":selected.Enchant==""?"预览":"";
            cardPanel.gameObject.SetActive(card);relicPanel.gameObject.SetActive(!card);
            cardFace.Set(card?lot:null);
            skin.Paint(relicIcon,card?"":lot.Icon,card?null:lot);
            skin.Paint(effectIcon,card?selected.EnchantIcon:"");
            if(card)
            {
                bool enchanted=selected.Enchant!="";
                type.text=lot.Type+"     "+lot.Info;
                string content=lot.Keywords;
                if(content==""||lot.Description!=lot.Summary||lot.Summary.Length>42)
                    content=lot.Description+(content!=""?"\n\n"+content:"");
                if(enchanted&&selected.EnchantText.Length>22)
                    content+="\n\n<color=#dfbaff>永久附魔 · "+selected.Enchant+"</color>\n"+selected.EnchantText;
                Place(reading.transform,287,125,290,enchanted?258:338);
                Read(reading,body,content,locked);
                effect.text=enchanted?"永久附魔 · "+selected.Enchant:"";
                effectBody.text=selected.EnchantText;
                bool flipVisible=locked&&selected.Other!=null;
                flip.Set(null,flipVisible?lot.Back?"看正面":"看背面":null);
                var face=cardPanel.Find("CardDisplay");
                face.localScale=Vector3.one*(flipVisible?.87f:1);
                Place(face,flipVisible?40:23,85,242,366);
            }
            else
            {
                relicName.text=selected.Label+"   "+lot.Info;
                Place(relicReading.transform,156,142,390,h-164);
                string quote=selected.HasPrice&&selected.Section>=0?"\n\n<color=#ffe5a5>出售   "+selected.Price?.Text+" 金币</color>":"";
                Read(relicReading,relicText,lot.Description+quote,locked);
            }
        }
    }
}
