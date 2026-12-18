using System;
using System.Runtime.CompilerServices;
using Aura.Core.Api.Presentation;
using Aura.Core.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private readonly ConditionalWeakTable<Widget,MarketRenderer> marketViews=new();
    private bool DrawMarket(Widget widget)
    {
        if(!MarketPage.TryGet(widget.Data,out var page))return false;
        var market=new MarketRenderer(this,widget);
        marketViews.Add(widget,market);market.Bind(page);
        return true;
    }

    private bool TryPatchMarket(Mounted tree,ViewHost.Instance next)
    {
        if(!MarketPage.TryGet(next.Root,out var page)||tree.Root==null||tree.Instance.Owner!=next.Owner||
            tree.Definition!=next.View.Definition||!tree.Widgets.TryGetValue(next.Root.Key,out var widget)||
            widget.Object==null||widget.Object.transform.parent!=tree.Root.transform||
            !marketViews.TryGetValue(widget,out var market))return false;
        tree.Instance=next;widget.Binding=next;widget.Data=next.Root;
        market.Bind(page);navigationRoot=null;
        return true;
    }

    // Only borrow art and type from the host prefab. Instantiating ShopUI, ShopItem or their
    // listeners would also open the native stock, deduct gold and write the native shop save.
    private sealed partial class MarketRenderer : IDisposable
    {
        private readonly UnityViewHost host;
        private readonly Widget widget;
        private readonly Transform? source,template;
        private readonly TMP_FontAsset? font;
        private readonly GuiResourceSet<(string Path,long Revision),Sprite> artwork=new();
        private long revision;
        private readonly Sprite? nativeGold,buttonSkin,buttonHighlight;
        private readonly Image payment,proceeds;
        private readonly Transform board;
        private readonly CanvasGroup main;
        private readonly GameObject dialog;
        private readonly TMP_Text title,wallet,coins,status,stockText,packText,confirmText;
        private readonly TMP_Text detailName,detailLocation,detailText,inventoryHint,saleHint;
        private readonly Image detailIcon;
        private readonly ScrollRect detailScroll;
        private readonly Control refresh,exit,prevStock,nextStock,prevPack,nextPack,confirm,cancel;
        private readonly Slot[] stock=new Slot[MarketPage.Columns*2],pack=new Slot[MarketPage.BackpackSize];
        private Slot? inspected;
        private MarketPage page=null!;
        private static readonly Color Ink=new(.022f,.014f,.17f),Gold=new(.94f,.85f,.61f),Muted=new(.72f,.71f,.81f);
        private static readonly Color Red=new(1,.46f,.42f),Violet=new(.20f,.19f,.34f);
        private static GameObject Box(Transform parent,string key,float x,float y,float width,float height)
        {
            var node=Node(key,parent);
            var rect=(RectTransform)node.transform;
            rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
            rect.anchoredPosition=new Vector2(x,-y);
            rect.sizeDelta=new Vector2(width,height);
            return node;
        }
        private static Image Tile(Transform parent,string key,float x,float y,float w,float h,Sprite? sprite,Color fallback)
        {
            var image=Box(parent,key,x,y,w,h).AddComponent<Image>();
            image.raycastTarget=false;image.sprite=sprite;image.color=sprite!=null?Color.white:fallback;
            return image;
        }
        private TMP_Text Label(Transform parent,string key,float x,float y,float w,float h,int size,
            bool left=false,bool body=false)
        {
            var text=Box(parent,key,x,y,w,h).AddComponent<TextMeshProUGUI>();
            if(font!=null)text.font=font;
            text.color=Gold;text.raycastTarget=false;
            text.fontSize=size;text.enableAutoSizing=true;text.fontSizeMax=size;text.fontSizeMin=Math.Max(14,size-7);
            text.richText=body;text.overflowMode=TextOverflowModes.Ellipsis;
            text.alignment=left?TextAlignmentOptions.MidlineLeft:TextAlignmentOptions.Center;
            return text;
        }
        private static Sprite? Pic(Transform? root,string path)=>root!=null?root.Find(path)?.GetComponent<Image>()?.sprite:null;
        private Sprite? Art(string path)
        {
            if(string.IsNullOrWhiteSpace(path))return null;
            try{return artwork.Get((path,revision),key=>host.appearances.Resources.TableSprite(key.Path));}
            catch(Exception error){Unavailable(path,error);return null;}
        }
        private void Unavailable(string key,Exception error)=>Diag.For(host.log,"gui.market.art-unavailable")?
            .Write(("asset",key),("reason",error.GetBaseException()));
        private static void Show(Image image,Sprite? sprite)
        {
            image.sprite=sprite;image.color=Color.white;image.enabled=sprite!=null;image.preserveAspect=true;
        }
        private BoundButton Interactive(GameObject root,Image surface)
        {
            surface.raycastTarget=true;
            var button=root.AddComponent<BoundButton>();
            button.Generation=()=>widget.Binding.Context.Generation;
            button.targetGraphic=surface;
            var colors=button.colors;colors.normalColor=Color.white;colors.highlightedColor=new Color(1,.88f,.62f);
            colors.selectedColor=colors.highlightedColor;colors.pressedColor=new Color(.7f,.65f,.55f);
            colors.disabledColor=new Color(.55f,.53f,.62f);colors.fadeDuration=.08f;button.colors=colors;
            return button;
        }

        private sealed class Control
        {
            private readonly BoundButton button;
            private readonly TMP_Text label;
            private readonly Image? currency;
            private readonly bool iconOnly;
            private ViewComponent? command;
            internal GameObject Root=>button.gameObject;
            internal Control(MarketRenderer window,Transform parent,string key,float x,float y,float w,float h,
                bool money=false,bool close=false,bool plain=false)
            {
                Sprite? normal=close?Pic(window.source,"ExitButton/Normal"):plain?null:window.buttonSkin;
                Sprite? highlighted=close?Pic(window.source,"ExitButton/Highlighted"):plain?null:window.buttonHighlight;
                var image=Tile(parent,key,x,y,w,h,normal,Violet);
                button=window.Interactive(image.gameObject,image);
                if(normal!=null&&highlighted!=null)
                {
                    button.transition=Selectable.Transition.SpriteSwap;
                    button.spriteState=new SpriteState{highlightedSprite=highlighted,selectedSprite=highlighted,pressedSprite=highlighted};
                }
                iconOnly=close&&normal!=null;
                label=window.Label(image.transform,"Label",7,3,w-14,h-6,h>50?26:22);
                if(money)currency=Tile(image.transform,"Currency",0,0,30,30,null,Color.white);
                button.onClick.AddListener(()=>
                {
                    if(command?.Enabled==true&&window.host.Live(window.widget)&&button.IsInteractable())
                        window.host.Result(window.host.views.Input(window.widget.Binding,command.Key));
                });
            }
            internal void Set(ViewComponent? value,Image? icon=null,string unit="",bool insufficient=false)
            {
                command=value;Root.SetActive(value!=null);
                if(value==null)return;
                button.interactable=value.Enabled;
                label.text=iconOnly?"":value.Text;
                label.color=insufficient?Red:value.Enabled?Gold:Muted;
                if(currency==null)return;
                bool showPrice=icon!=null&&icon.enabled;
                currency.enabled=showPrice;
                currency.sprite=showPrice?icon!.sprite:null;currency.preserveAspect=true;
                if(!showPrice&&unit.Length!=0)label.text+=" "+unit;
                var size=((RectTransform)Root.transform).sizeDelta;
                float side=Math.Min(30,size.y*.56f);
                float offset=showPrice?(side+8)*.5f:0;
                label.rectTransform.anchoredPosition=new Vector2(7+offset,-3);
                label.rectTransform.sizeDelta=new Vector2(size.x-14-2*offset,size.y-6);
                if(showPrice)
                {
                    float width=Math.Min(label.preferredWidth,label.rectTransform.sizeDelta.x);
                    currency.rectTransform.sizeDelta=Vector2.one*side;
                    currency.rectTransform.anchoredPosition=new Vector2((size.x-width-side-8)*.5f,(side-size.y)*.5f);
                }
            }
        }

        internal MarketRenderer(UnityViewHost host,Widget widget)
        {
            this.host=host;this.widget=widget;
            try
            {
                var prefab=ResourceLoader.Load<GameObject>("UI/ShopUI");
                if(prefab!=null)
                {
                    source=prefab.transform;
                    template=prefab.GetComponent<ShopUI>()?.ItemPrefab?.transform;
                    font=source.Find("Content/List View Custom/Title")?.GetComponent<TMP_Text>()?.font;
                }
            }
            catch(Exception error){Unavailable("UI/ShopUI",error);}
            nativeGold=Pic(source,"Content/Backpack/Money/icon")??Pic(template,"val/Icon");
            buttonSkin=Pic(source,"Content/Refresh/Normal/Background");
            buttonHighlight=Pic(source,"Content/Refresh/Highlighted/Background");
            var shield=widget.Object.AddComponent<Image>();shield.raycastTarget=true;shield.color=Ink;
            var frame=Node("ShopUI",widget.Object.transform);
            var rect=(RectTransform)frame.transform;
            rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.one*.5f;
            rect.sizeDelta=new Vector2(1920,1080);rect.anchoredPosition=Vector2.zero;
            widget.Object.AddComponent<MarketFit>().Bind(rect,this);
            var content=Node("Content",rect);Stretch(content);main=content.AddComponent<CanvasGroup>();board=content.transform;
            Tile(board,"BackGround",0,0,1920,1080,Pic(source,"BackGround"),Ink);
            Tile(board,"Merchant",0,0,1920,1080,Pic(source,"Content/Charactor"),Color.clear);
            Tile(board,"Shelves",334,0,1057,1080,Pic(source,"Content/List View Custom"),Ink);
            Tile(board,"Backpack",1139,68,697,926,Pic(source,"Content/Backpack"),Ink);
            title=Label(board,"Title",412,65,88,40,24);
            Label(board,"Inventory",1140,65,83,40,24).text="背 包";
            for(int i=0;i<stock.Length;i++)stock[i]=new Slot(this,i,false);
            for(int i=0;i<pack.Length;i++)pack[i]=new Slot(this,i,true);
            inventoryHint=Label(board,"InventoryHint",1175,148,573,210,24);
            prevStock=new Control(this,board,"PrevStock",415,977,88,56);
            stockText=Label(board,"StockPage",504,980,75,50,22);
            nextStock=new Control(this,board,"NextStock",580,977,88,56);
            status=Label(board,"Status",675,972,294,64,23);
            refresh=new Control(this,board,"Refresh",971,967,169,81,money:true);
            prevPack=new Control(this,board,"PrevPack",1380,566,103,50);
            packText=Label(board,"PackPage",1486,566,109,50,23);
            nextPack=new Control(this,board,"NextPack",1598,566,103,50);
            saleHint=Label(board,"Sales",1171,566,198,50,21,true);
            Tile(board,"Separator",1167,622,589,2,null,new Color(.69f,.60f,.38f,.72f));
            detailIcon=Tile(board,"DetailIcon",1174,638,60,60,null,Color.white);
            detailName=Label(board,"DetailName",1249,638,500,34,27,true);
            detailLocation=Label(board,"DetailLocation",1249,675,500,29,21,true);detailLocation.color=Muted;
            var details=Tile(board,"DetailViewport",1174,710,572,165,null,Color.clear);
            details.raycastTarget=true;
            details.gameObject.AddComponent<RectMask2D>();
            detailScroll=details.gameObject.AddComponent<ScrollRect>();
            detailScroll.horizontal=false;detailScroll.movementType=ScrollRect.MovementType.Clamped;
            detailScroll.scrollSensitivity=34;detailScroll.viewport=details.rectTransform;
            detailText=Label(details.transform,"Detail",0,0,572,165,22,true,true);
            detailText.enableAutoSizing=false;detailText.overflowMode=TextOverflowModes.Overflow;
            detailText.gameObject.AddComponent<ContentSizeFitter>().verticalFit=ContentSizeFitter.FitMode.PreferredSize;
            detailScroll.content=detailText.rectTransform;
            detailText.alignment=TextAlignmentOptions.TopLeft;detailText.color=new Color(.97f,.95f,.89f);
            payment=Tile(board,"PaymentCurrency",1170,918,34,34,null,Color.white);
            wallet=Label(board,"Truth",1214,912,231,47,23,true);
            proceeds=Tile(board,"ProceedsCurrency",1460,918,34,34,null,Color.white);
            coins=Label(board,"Gold",1504,912,238,47,23,true);
            exit=new Control(this,board,"Exit",1830,56,68,67,close:true);

            dialog=Node("SaleConfirmation",rect);Stretch(dialog);
            var mask=dialog.AddComponent<Image>();mask.color=new Color(0,0,.06f,.79f);mask.raycastTarget=true;
            Tile(dialog.transform,"Edge",610,392,700,296,null,Gold);
            Tile(dialog.transform,"Panel",614,396,692,288,null,Ink);
            confirmText=Label(dialog.transform,"Question",663,423,594,126,30);
            cancel=new Control(this,dialog.transform,"Cancel",757,570,179,80);
            confirm=new Control(this,dialog.transform,"Confirm",984,570,179,80);
        }

        public void Dispose()
        {
            foreach(var slot in stock)slot?.Release();
            artwork.Dispose();
        }
        internal void Bind(MarketPage next)=>artwork.Rebind(()=>BindPage(next));
        private void BindPage(MarketPage next)
        {
            revision=host.resourceRevision();
            page=next;
            bool asking=next.Confirm!=null;
            main.interactable=main.blocksRaycasts=!asking;
            title.text=next.Title;
            Show(payment,Art(next.Payment.Icon)??Art(next.Payment.Alternative));
            Show(proceeds,next.Proceeds.Name.Length==0?null:next.Proceeds.Icon.Length==0?nativeGold:
                Art(next.Proceeds.Icon)??Art(next.Proceeds.Alternative));
            wallet.text=next.Payment.Name.Length==0?"":next.Payment.Name+"  "+next.Payment.Amount;
            coins.text=next.Proceeds.Name.Length==0?"":next.Proceeds.Name+"  "+next.Proceeds.Amount;
            stockText.text=next.StockTotal>1?next.StockNumber+" / "+next.StockTotal:"";
            packText.text=next.PackTotal>1?next.PackNumber+" / "+next.PackTotal:"";
            prevStock.Set(next.PrevStock);nextStock.Set(next.NextStock);
            prevPack.Set(next.PrevPack);nextPack.Set(next.NextPack);
            status.text=next.Status.Length==0?"选择价格购买":next.Status;
            refresh.Set(next.Refresh,payment,next.Payment.Name,next.Short);exit.Set(next.Close);
            saleHint.text=next.HasBackpack?"出售可得"+next.Proceeds.Name:"";
            inventoryHint.text=next.StockTotal==0?next.Status:!next.HasBackpack?"本店不收购物品":next.Backpack.Count==0?"背包为空":"";
            for(int i=0;i<stock.Length;i++)
            {
                int n=i%MarketPage.Columns;
                var lots=i<MarketPage.Columns?next.Cards:next.Relics;
                stock[i].Set(n<lots.Count?lots[n]:null);
            }
            for(int i=0;i<pack.Length;i++)pack[i].Set(i<next.Backpack.Count?next.Backpack[i]:null);
            var initial=inspected?.Lot!=null?inspected:Array.Find(stock,slot=>slot.Lot!=null)??
                Array.Find(pack,slot=>slot.Lot!=null)??stock[0];
            Inspect(initial);
            dialog.SetActive(asking);confirmText.text=next.Confirmation;
            cancel.Set(asking?next.Close:null);confirm.Set(next.Confirm);
            if(asking&&EventSystem.current!=null&&host.Live(widget))
                EventSystem.current.SetSelectedGameObject(cancel.Root);
        }
        private void Inspect(Slot slot)
        {
            var lot=slot.Lot;
            if(inspected!=slot||detailName.text!=(lot?.Name??"")||detailText.text!=(lot?.Description??""))
            {
                detailText.rectTransform.anchoredPosition=Vector2.zero;
                detailScroll.StopMovement();
            }
            inspected=slot;
            Show(detailIcon,slot?.Icon);
            detailName.text=lot?.Name??"";detailLocation.text=lot?.Location??"";
            detailText.text=lot?.Description??"";
        }
    }
}

// The host overlay can be wider or taller than 16:9. Size one canvas on changes only.
internal sealed class MarketFit : MonoBehaviour
{
    private RectTransform? board;
    private IDisposable? artwork;
    internal void Bind(RectTransform target,IDisposable images){board=target;artwork=images;OnRectTransformDimensionsChange();}
    private void OnDestroy(){artwork?.Dispose();artwork=null;}
    private void OnRectTransformDimensionsChange()
    {
        if(board==null)return;
        var rect=((RectTransform)transform).rect;
        if(rect.width<=0||rect.height<=0)return;
        board.localScale=Vector3.one*Mathf.Min(rect.width/1920f,rect.height/1080f);
    }
}

internal sealed class MarketPreview : MonoBehaviour,IPointerEnterHandler,ISelectHandler
{
    internal Action? Preview;
    public void OnPointerEnter(PointerEventData eventData)=>Preview?.Invoke();
    public void OnSelect(BaseEventData eventData)=>Preview?.Invoke();
}
