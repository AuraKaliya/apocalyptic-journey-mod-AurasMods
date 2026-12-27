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
    public interface IMarketSkin : IDisposable
    {
        TMP_FontAsset? Font {get;}
        CommonTheme Theme {get;}
        Sprite? Native(string name);
        void Paint(Image target,string path,Lot? item=null);
        void Frame(CardDisplay display,InventoryCell? cell);
        float Height(TMP_Text label,string text,float width);
    }

    public sealed partial class MarketSurface : MonoBehaviour,IPointerClickHandler
    {
        static readonly Color Gold=SceneFrame.Tint(0xffdf98),Ivory=SceneFrame.Tint(0xfff7e5),
            Soft=SceneFrame.Tint(0xbabbd8),Lilac=SceneFrame.Tint(0xe0baff),Warn=SceneFrame.Tint(0xffae8b),
            Mint=SceneFrame.Tint(0x98e8d6),Ink=SceneFrame.Tint(0x06052b);
        static RectTransform Box(Transform parent,string name,float x,float y,float w,float h)
        {
            var r=SceneSurface.Child(parent,name);
            Place(r,x,y,w,h);return r;
        }
        static void Place(Transform r,float x,float y,float w,float h)=>SceneSurface.Place((RectTransform)r,x,y,w,h);
        static Image ImageAt(Transform parent,string name,float x,float y,float w,float h,Color color,Sprite? sprite=null)
        {
            var img=Box(parent,name,x,y,w,h).gameObject.AddComponent<Image>();
            img.color=sprite?Color.white:color;img.sprite=sprite;img.raycastTarget=false;
            return img;
        }
        static RectTransform Panel(Transform parent,string name,float x,float y,float w,float h,Kind kind=Kind.Panel,bool block=false)
        {
            var r=Box(parent,name,x,y,w,h);
            SceneSurface.Frame(r,kind,block);return r;
        }
        static void Rule(Transform p,float y,float w)=>Panel(p,"Rule",0,y,w,2,Kind.Rule);
        TMP_Text TextAt(Transform p,string key,float x,float y,float w,float h,float size,Color color,bool center=false)
        {
            var t=Box(p,key,x,y,w,h).gameObject.AddComponent<TextMeshProUGUI>();
            if(skin.Font)t.font=skin.Font;
            t.raycastTarget=false;t.color=color;t.richText=false;
            if(size>=21)t.fontStyle=FontStyles.Bold;
            t.fontSize=t.fontSizeMax=size;t.fontSizeMin=Mathf.Min(size,Mathf.Max(14,size-6));
            t.enableAutoSizing=true;t.overflowMode=TextOverflowModes.Ellipsis;
            t.alignment=center?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
            return t;
        }
        MarketButton ButtonAt(Transform p,string name,float x,float y,float w,float h,Action click,Kind kind=Kind.Button)
        {
            var r=Panel(p,name,x,y,w,h,kind,true);
            var frame=r.GetComponent<SceneFrame>();
            var b=r.gameObject.AddComponent<MarketButton>();
            b.Surface=this;b.targetGraphic=frame;b.Key=name;frame.Track(b);
            b.onClick.AddListener(()=>{if(b.Ready)click();});
            b.transition=Selectable.Transition.None;
            return b;
        }
        sealed class ActionCell
        {
            internal readonly MarketButton Hit;
            internal readonly TMP_Text Label;
            internal readonly Image Money;
            internal readonly MarketSurface Owner;
            internal readonly float W,H;
            internal Command? Action;
            internal ActionCell(MarketSurface s,Transform p,string name,float x,float y,float w,float h,
                Action? click=null,Kind kind=Kind.Button)
            {
                Owner=s;W=w;H=h;
                Hit=s.ButtonAt(p,name,x,y,w,h,click??(()=>s.Send(Action)),kind);
                Money=ImageAt(Hit.transform,"Currency",8,10,28,28,Color.clear);
                Label=s.TextAt(Hit.transform,"Label",7,2,w-14,h-4,h>=50?25:22,Gold,true);
                Money.preserveAspect=true;Money.color=Color.white;Money.enabled=false;
            }
            internal void Set(Command? cmd,string? text=null,Sprite? currency=null,bool shortfall=false,bool selected=false)
            {
                Action=cmd;
                bool visible=cmd!=null||text!=null;
                Hit.gameObject.SetActive(visible);
                Hit.Key=cmd?.Key??Hit.name;
                Hit.interactable=visible&&cmd?.Enabled!=false;
                Label.text=text??cmd?.Text??"";
                Label.color=shortfall?Warn:Hit.interactable?selected?Ivory:Gold:Soft;
                Money.enabled=currency;Money.sprite=currency;
                float shift=currency?32:0;
                if(cmd!=null&&!cmd.Enabled)Label.color=shortfall?Warn:Soft;
                Place(Label.rectTransform,6+shift,2,W-12-shift,H-4);
                if(currency)Place(Money.transform,Mathf.Max(7,(W-Mathf.Min(Owner.skin.Font?Label.preferredWidth:Label.text.Length*16,W-44)-34)/2),(H-27)/2,27,27);
            }
            internal void Danger(bool enabled)
            {
                var face=Hit.GetComponent<SceneFrame>();
                face.Bind(Kind.Button,tone:enabled?SceneInk.Coral:SceneInk.Gold);
                if(enabled)Label.color=Ivory;
            }
        }
        IMarketSkin skin=null!;
        Func<bool> live=null!;
        Action<string> send=null!;
        Action invalidate=null!;
        public MarketCursor Cursor {get;}=new MarketCursor();
        MarketSheet page=>Cursor.Page;
        public bool Ready=>!binding&&live!=null&&live();
        public RectTransform ToolHost=>(RectTransform)board.transform;
        public bool Browsing=>page.HasBackpack&&!page.Busy&&page.Confirm==null&&!Cursor.Menu;
        public bool CanBrowse=>Ready&&Browsing;
        public Func<Transform,bool>? OwnsToolFocus {get;set;}
        public long Generation {get;private set;}
        bool binding,narrow,built;
        RectTransform canvas=null!,booth=null!,bag=null!,merchant=null!;
        CanvasGroup board=null!;
        TMP_Text title=null!,status=null!,truth=null!,gold=null!,quota=null!;
        Image crystal=null!,coin=null!;
        ActionCell exit=null!,refresh=null!,prev=null!,next=null!,reveal=null!;
        readonly List<Offer> offers=new List<Offer>();
        public static MarketSurface Create(Transform parent,IMarketSkin skin,Func<bool> live,Action<string> send,Action invalidate)
        {
            var root=SceneSurface.Child(parent,"PersonalShop");
            root.anchorMin=Vector2.zero;root.anchorMax=Vector2.one;root.offsetMin=root.offsetMax=Vector2.zero;
            var shield=root.gameObject.AddComponent<Image>();shield.color=Ink;
            var s=root.gameObject.AddComponent<MarketSurface>();
            s.skin=skin;s.live=live;s.send=send;s.invalidate=invalidate;
            s.CreateBoard();
            return s;
        }
        void CreateBoard()
        {
            canvas=SceneSurface.Child(transform,"ShopUI");
            canvas.anchorMin=canvas.anchorMax=canvas.pivot=Vector2.one*.5f;
            board=Box(canvas,"Content",0,0,1920,1080).gameObject.AddComponent<CanvasGroup>();
            var root=board.transform;
            ImageAt(root,"BackGround",0,0,1920,1080,Ink,skin.Native("BackGround"));
            // ShopUI uses the full sprite rectangles, including their transparent margins.
            var portrait=ImageAt(root,"Merchant",0,0,1920,1080,Color.clear,skin.Native("Merchant"));
            portrait.preserveAspect=true;
            merchant=portrait.rectTransform;
            booth=Box(root,"Shelf",0,0,1920,1080);
            ImageAt(booth,"Shelves",335,0,1057,1080,Ink,skin.Native("Shelves"));
            title=TextAt(booth,"Title",421,74,74,30,21,Gold,true);
            for(int i=0;i<6;i++)offers.Add(new Offer(this,i));
            var balance=Panel(booth,"Wallet",StockX,StockTop+2*StockPitch,StockWidth,54,Kind.Tile);
            crystal=ImageAt(balance,"Crystal",10,11,32,32,Color.clear);
            truth=TextAt(balance,"Truth",48,3,182,48,24,Ivory);
            quota=TextAt(balance,"Quota",230,5,260,44,21,Soft,true);
            prev=new ActionCell(this,balance,"Prev",230,5,80,44);
            next=new ActionCell(this,balance,"Next",410,5,80,44);
            refresh=new ActionCell(this,balance,"Refresh",500,5,171,44);
            bag=Box(root,"Backpack",1172,110,604,852);
            ImageAt(bag,"Border",-33,-42,697,926,Ink,skin.Native("Backpack"));
            ImageAt(bag,"Liner",-20,-1,646,851,Ink);
            TextAt(bag,"Title",-31,-45,83,40,24,Gold,true).text="背 包";
            exit=new ActionCell(this,root,"Exit",1830,56,68,67,Exit);
            var close=skin.Native("Exit");
            if(close)ImageAt(exit.Hit.transform,"Cross",1,1,66,65,Color.white,close);
            exit.Set(null,close?"":"×");
            CreateList();CreateTray();CreatePreview();CreateMenu();CreateDialog();
            built=true;Resize();
        }
        void OnDestroy(){built=false;skin?.Dispose();}
        void OnRectTransformDimensionsChange(){if(built)Resize();}
        void Resize()
        {
            var size=((RectTransform)transform).rect.size;
            if(size.x<=0||size.y<=0)return;
            bool compact=size.x/size.y<1.55f;
            float w=compact?1560:1920,h=compact?1170:1080;
            float scale=Mathf.Min(size.x/w,size.y/h);
            canvas.sizeDelta=new Vector2(w,h);canvas.localScale=Vector3.one*scale;
            Place(board.transform,0,0,w,h);
            Place(board.transform.Find("BackGround"),0,0,w,h);
            Place(merchant,compact?-55:Mathf.Min(0,(w-size.x/scale)/2),0,h*16/9,h);
            Place(booth,compact?-39:0,compact?82:0,1920,1080);booth.localScale=Vector3.one*(compact?.86f:1);
            Place(bag,compact?966:1172,compact?184:110,compact?480:604,852);
            Place(bag.Find("Border"),compact?-25:-33,-42,compact?558:697,926);
            Place(bag.Find("Liner"),compact?-16:-20,-1,compact?516:646,851);
            Place(exit.Hit.transform,compact?1490:1830,compact?123:56,68,67);
            Place(dialog.transform,0,0,w,h);Place(question,(w-646)/2,(h-410)/2,646,410);
            if(narrow==compact&&layoutReady)return;
            narrow=compact;layoutReady=true;readingItem=null;ArrangeBag();
            if(page.Sections.Length!=0){RenderList(true);RenderSelection();invalidate();}
        }
        bool layoutReady;
        void Send(Command? command)
        {
            if(!Ready||command==null||!command.Enabled)return;
            if(page.Confirm!=null&&command!=page.Confirm&&command!=page.Close)return;
            if(Cursor.Menu)Cursor.Back();
            send(command.Key);
        }
        void Exit(){if(!Back())Send(page.Close);}
        public bool Back()
        {
            if(!Ready||!Cursor.Back())return false;
            RenderSelection();FocusIdentity(Cursor.Pin);invalidate();return true;
        }
        public void Bind(MarketSheet data)
        {
            var selected=SceneSurface.SelectedObject;
            var selectedButton=selected?.GetComponent<MarketButton>();
            var focused=selectedButton?rows.Concat(sockets).FirstOrDefault(entry=>entry.Hit==selectedButton):null;
            string hover=Cursor.Hover;
            var offer=selectedButton!=null&&hover!=""?offers.FirstOrDefault(x=>x.Owns(selectedButton)):null;
            string focusKey=focused?.Item?.Identity??"";
            int focusIndex=focused?.Index??-1;
            bool previewed=focusKey!=""&&Cursor.Hover==focusKey;
            bool outside=selected!=null&&!selectedButton&&(selected.transform.IsChildOf(ToolHost)||OwnsToolFocus?.Invoke(selected.transform)==true);
            var previous=Cursor.Locked;
            int index=previous!=null&&previous.Section==Cursor.Tab?Array.IndexOf(Cursor.List,previous):-1;
            bool wasAsking=page.Confirm!=null;
            bool same=page.Visit==data.Visit;
            binding=true;
            try
            {
                Generation++;Cursor.Bind(data);
                title.text=data.Title;
                skin.Paint(crystal,data.Payment.Icon);
                if(!crystal.enabled&&data.Payment.Alternative!="")skin.Paint(crystal,data.Payment.Alternative);
                skin.Paint(coin,data.Proceeds.Icon==""?"@coin":data.Proceeds.Icon);
                truth.text=data.Payment.Name==""?"":data.Payment.Name+"   "+data.Payment.Amount;
                gold.text=data.Proceeds.Name==""?"":data.Proceeds.Name+"   "+data.Proceeds.Amount;
                bool paged=data.StockTotal>1;
                Place(quota.transform,paged?310:230,5,paged?100:260,44);
                quota.text=paged?"货架 "+data.StockNumber+"/"+data.StockTotal:
                    data.Short?"真理不足":data.StockTotal==0?"":"本局遗物 "+(data.RelicUsed?"1":"0")+" / 1";
                quota.color=data.Short?Warn:Soft;
                refresh.Set(data.Refresh,null,crystal.sprite,data.Short);
                prev.Set(data.PrevStock);next.Set(data.NextStock);
                for(int i=0;i<6;i++)offers[i].Bind((i<3?data.Cards:data.Relics).ElementAtOrDefault(i%3));
                RenderList(true);RenderSelection();RenderDialog();
            }
            finally{binding=false;}
            if(page.Confirm!=null)Focus(cancel.Hit);
            else if(same&&outside){invalidate();return;}
            else if(same&&offer!=null&&selectedButton!=null&&selectedButton.Ready&&SceneSurface.SelectedObject==selected)
                offer.RestorePreview(hover);
            else if(same&&focused!=null&&!Cursor.Menu)
            {
                var current=data.Find(focusKey);
                if(current!=null&&(current.Section==Cursor.Tab||current.Section==3))
                {
                    FocusIdentity(focusKey);
                    if(previewed)Point(current,true);
                }
                else if(focusIndex>=0&&Cursor.List.Length>0&&!focused.Socket)
                {
                    int nearest=Math.Min(focusIndex,Cursor.List.Length-1);
                    FocusIndex(nearest);
                    if(previewed)Point(Cursor.List[nearest],true);
                }
                else Focus(tabs[Cursor.Tab].Hit);
            }
            else if(same&&previous!=null&&Cursor.Locked==null)
            {
                if(index>=0&&Cursor.List.Length>0)FocusIndex(Math.Min(index,Cursor.List.Length-1));
                else Focus(tabs[Cursor.Tab].Hit);
            }
            else if(wasAsking||!same)FocusIdentity(Cursor.Pin);
            invalidate();
        }
        static void Focus(MarketButton? b)
        {
            if(b&&b!.isActiveAndEnabled&&b.IsInteractable()&&EventSystem.current&&!EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(b.gameObject);
        }
    }
}
