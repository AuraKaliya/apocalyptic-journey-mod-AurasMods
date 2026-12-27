using System;
using System.IO;
using System.Linq;
using Aura.Core.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Gui.Editor
{
    public static partial class CoreCommonBuilder
    {
        sealed partial class Showcase
        {
            void MarketPaging(bool paged)
            {
                sampleShop.StockNumber=paged?2:1;sampleShop.StockTotal=paged?8:1;
                sampleShop.PrevStock=paged?new MarketSheet.CommandSpec("PrevStock","上一页"):null;
                sampleShop.NextStock=paged?new MarketSheet.CommandSpec("NextStock","下一页"):null;
                market.Bind(sampleShop);
            }

            void CaptureMarket(Canvas canvas,Camera camera)
            {
                void Check(bool pass,string name)
                {
                    if(!pass)throw new InvalidDataException("Market / "+name);
                }
                void DrawState(int state,string name)
                {
                    marketStep=state;fullView=true;Draw();
                    Render(camera,canvas,"GameShowcase-Market"+name);
                }
                void CheckLayout()
                {
                    var host=market.ToolHost;
                    var portrait=host.Find("Merchant").GetComponent<Image>();
                    var frame=host.Find("Shelf/Shelves").GetComponent<Image>();
                    Check(portrait.sprite&&portrait.sprite.rect==new Rect(0,0,1920,1080)&&
                          frame.sprite&&frame.sprite.rect==new Rect(335,0,1057,1080),"native ShopUI sprite padding");
                    Rect Bounds(Transform item)
                    {
                        var corners=new Vector3[4];
                        ((RectTransform)item).GetWorldCorners(corners);
                        var a=host.InverseTransformPoint(corners[1]);
                        var b=host.InverseTransformPoint(corners[3]);
                        return UnityEngine.Rect.MinMaxRect(a.x,-a.y,b.x,-b.y);
                    }
                    var merchant=Bounds(portrait.transform);
                    var hostImage=portrait.transform.Find("Travel.Olimya");
                    var hostBounds=Bounds(hostImage);
                    float leftEdge=host.rect.width<1800?0:Mathf.Min(0,merchant.xMin);
                    Check(hostImage.gameObject.activeInHierarchy&&!portrait.enabled&&
                        !hostImage.GetComponent<Image>().raycastTarget&&hostBounds.xMin+hostBounds.width*.11f>=leftEdge,
                        "merchant coin clipped or interactive");
                    Check(portrait.preserveAspect&&Mathf.Abs(merchant.width/merchant.height-16f/9)<.001f,"distorted merchant");
                    var shelf=Bounds(frame.transform);
                    float scale=shelf.width/frame.sprite.rect.width;
                    Check(Mathf.Abs(shelf.height-frame.sprite.rect.height*scale)<.1f,"distorted shelf");
                    // Inside the gold frame in the original 1057 x 1080 artwork.
                    var inside=new Rect(shelf.x+84*scale,shelf.y+105*scale,718*scale,860*scale);
                    var bar=host.Find("Shelf/Wallet");
                    var wallet=Bounds(bar);
                    var backpack=Bounds(host.Find("Backpack/Border"));
                    var preview=host.Find("Preview");
                    if(preview.gameObject.activeSelf)
                        Check(!Bounds(preview).Overlaps(Bounds(host.Find("Shelf/Title"))),"preview obscures the store title");
                    void Fits(Rect box,string name)=>Check(inside.Contains(box.min)&&inside.Contains(box.max)&&
                        box.xMax<backpack.xMin,name+" outside the shelf");
                    Fits(wallet,"wallet");
                    float end=wallet.xMin;
                    foreach(string name in new[]{"Crystal","Truth","Prev","Quota","Next","Refresh"})
                    {
                        var control=bar.Find(name);
                        if((name=="Prev"||name=="Next"||name=="Refresh")&&!control.gameObject.activeSelf)continue;
                        var area=Bounds(control);
                        Check(area.xMin>=end-.1f&&wallet.Contains(area.min)&&wallet.Contains(area.max),
                            name+" overlaps another control or leaves the wallet");
                        end=area.xMax;
                    }
                    for(int i=0;i<6;i++)
                    {
                        var offer=host.Find("Shelf/Offer"+i);
                        var face=Bounds(offer.Find("Inspect"));
                        var price=Bounds(offer.Find("Buy"));
                        Fits(face,offer.name);Fits(price,offer.name+" price");
                        Check(face.yMax<price.yMin&&price.yMax<(i<3?
                            Bounds(host.Find("Shelf/Offer"+(i+3)+"/Inspect")):wallet).yMin,"overlapping stock");
                    }
                }
                try
                {
                    DrawState(0,"");
                    canvas.scaleFactor=1600f/1920;Render(camera,canvas,"GameShowcase-Market-1600",1600,900);
                    CheckLayout();
                    MarketPaging(true);
                    Render(camera,canvas,"GameShowcase-Market-Paged",1600,900);
                    CheckLayout();
                    MarketPaging(false);canvas.scaleFactor=1;
                    var preview=market.ToolHost.Find("Preview");
                    Check(!preview.gameObject.activeSelf,"empty preview obscures stock");
                    var area=market.ToolHost.Find("Backpack/Items").GetComponent<ScrollRect>();
                    int count=area.content.childCount;
                    Check(count<=18&&sampleShop.Sections[0].Length>count,"row pool");
                    area.content.anchoredPosition=new Vector2(0,480);
                    area.onValueChanged.Invoke(Vector2.zero);
                    Check(area.content.childCount==count&&market.Cursor.Offsets[0]==480,"scroll reuses slots");
                    foreach(int tab in new[]{1,2,0})market.ToolHost.Find("Backpack/Tab"+tab).GetComponent<Button>().onClick.Invoke();
                    Check(area.content.anchoredPosition.y==480,"tab scroll restoration");
                    DrawState(1,"Card");
                    var copy=sampleShop.Backpack.First(x=>x.Enchant=="相片");
                    var other=market.GetComponentsInChildren<MarketButton>().Single(x=>x.Key==copy.Identity);
                    other.Point(true);
                    Check(market.Cursor.Locked.Enchant=="双生"&&market.Cursor.Showing==copy,"hover retargeted a transaction");
                    Render(camera,canvas,"GameShowcase-MarketCompare");
                    other.Point(false);
                    Check(market.Cursor.Showing==market.Cursor.Locked,"hover did not restore pin");
                    DrawState(2,"Gear");DrawState(3,"Sell");
                    Check(!market.ToolHost.GetComponent<CanvasGroup>().interactable,"dialog input isolation");
                    DrawState(4,"Front");
                    market.ToolHost.Find("Preview/Card/Flip").GetComponent<Button>().onClick.Invoke();
                    Check(market.Cursor.Flipped!=""&&market.Cursor.Locked.Name=="维瑞之印","preview mutated source");
                    Render(camera,canvas,"GameShowcase-MarketBack");
                    DrawState(5,"Long");
                    var more=market.ToolHost.Find("Preview/More");
                    Check(more.gameObject.activeInHierarchy,"long description navigation");
                    for(int n=0;n<6;n++)
                    {
                        var reader=market.ToolHost.Find("Preview/Card/Keywords").GetComponent<ScrollRect>();
                        if(reader.content.anchoredPosition.y>=reader.content.sizeDelta.y-reader.viewport.sizeDelta.y-1)break;
                        more.GetComponent<Button>().onClick.Invoke();
                    }
                    Render(camera,canvas,"GameShowcase-MarketTail");
                    DrawState(6,"Menu");
                    DrawState(0,"Overview");
                    market.ToolHost.Find("RecordTools/toolbox").GetComponent<Button>().onClick.Invoke();
                    Check(!market.ToolHost.Find("RecordTools/Cat"),"map interaction in store");
                    market.ToolHost.Find("RecordTools/Book").GetComponent<Button>().onClick.Invoke();
                    Render(camera,canvas,"GameShowcase-MarketJourney");
                    market.ToolHost.Find("RecordTools/Dpt").GetComponent<Button>().onClick.Invoke();
                    Render(camera,canvas,"GameShowcase-MarketDpt");
                    market.ToolHost.Find("RecordTools/toolbox").GetComponent<Button>().onClick.Invoke();
                    canvas.scaleFactor=2f/3;Render(camera,canvas,"GameShowcase-Market-Small",1280,720);
                    CheckLayout();
                    root.sizeDelta=new Vector2(1560,1170);canvas.scaleFactor=1280f/1560;
                    marketStep=0;Draw();Render(camera,canvas,"GameShowcase-Market-NarrowStock",1280,960);
                    CheckLayout();
                    marketStep=2;Draw();Render(camera,canvas,"GameShowcase-Market-Narrow",1280,960);
                    CheckLayout();
                    Check(market.ToolHost.Find("Backpack/Items/Held0")==null&&
                        ((RectTransform)market.ToolHost.Find("Backpack/Items/Rows/Held0")).rect.width>450,"one column");
                    root.sizeDelta=new Vector2(2520,1080);canvas.scaleFactor=1;
                    marketStep=0;Draw();Render(camera,canvas,"GameShowcase-Market-Wide",2520,1080);
                    CheckLayout();
                    Debug.Log("[CoreCommon] Market layout, item comparison, modal isolation and virtual rows passed");
                }
                finally{canvas.scaleFactor=1;root.sizeDelta=new Vector2(1920,1080);}
            }

            void ProbeMarket(Action<Transform,Transform> click,EventSystem system)
            {
                void Check(bool pass,string reason)
                {
                    if(!pass)throw new InvalidDataException("Market action / "+reason);
                }
                void Hit(string path)=>click(market.transform.Find("ShopUI/"+path),null);
                const string bag="Content/Backpack/",tray=bag+"Transaction/",dialog="Confirmation/Question/";
                void RetireSelection()
                {
                    var old=new GameObject("DepartedMapSelection");
                    system.SetSelectedGameObject(old);
                    UnityEngine.Object.DestroyImmediate(old);
                    Check(ReferenceEquals(system.currentSelectedGameObject,old)&&!old,"expected a destroyed selection");
                }
                RetireSelection();
                click(content.Find("PreviewTools/次元商店"),null);
                Check(system.currentSelectedGameObject==market.ToolHost.Find("Backpack/Tab0").gameObject,
                    "entering from a destroyed map selection did not focus the backpack");
                MarketPaging(true);
                foreach(var path in new[]{"Wallet/Prev","Wallet/Next","Wallet/Refresh","Offer3/Buy","Offer5/Buy"})
                {
                    var target=market.ToolHost.Find("Shelf/"+path);
                    click(target,target); // Probe the actual raycast owner without submitting the command.
                }
                MarketPaging(false);
                Debug.Log("[CoreCommon] Market paging, refresh and bottom price targets passed");
                var list=market.ToolHost.Find("Backpack/Items").GetComponent<ScrollRect>();
                void ScrollTo(int y)
                {
                    list.content.anchoredPosition=new Vector2(0,y);
                    list.onValueChanged.Invoke(Vector2.zero);
                }
                RetireSelection();
                ScrollTo(480);
                Check(market.Cursor.Offsets[0]==480&&market.Cursor.Pin=="","scrolling with a destroyed selection");
                ScrollTo(0);
                var first=list.content.Find("Held0").GetComponent<MarketButton>();
                system.SetSelectedGameObject(first.gameObject);
                ScrollTo(69);
                Check(first.InViewport&&system.currentSelectedGameObject==first.gameObject,"partly visible row lost focus");
                ScrollTo(70);
                Check(!first.InViewport&&system.currentSelectedGameObject==market.ToolHost.Find("Backpack/Tab0").gameObject,
                    "fully clipped row still accepts shortcuts");
                ScrollTo(74);
                Check(!first.InViewport&&market.Cursor.Hover=="","row gap retained a hidden preview");
                ScrollTo(0);
                Debug.Log("[CoreCommon] Market entry and scrolling with a destroyed selection passed");
                var offer=market.ToolHost.Find("Shelf/Offer0");
                var inspect=offer.Find("Inspect");
                var buy=offer.Find("Buy");
                system.SetSelectedGameObject(inspect.gameObject);
                Check(inspect.Find("Focus").GetComponent<MarketTrim>().isActiveAndEnabled,"inspect focus");
                system.SetSelectedGameObject(buy.gameObject);
                Check(!inspect.Find("Focus").GetComponent<MarketTrim>().isActiveAndEnabled&&
                    buy.Find("Focus").GetComponent<MarketTrim>().isActiveAndEnabled&&sampleShop.Payment.Amount==16557,
                    "buy focus must be distinct from inspection and cost nothing");
                market.Bind(sampleShop);
                Check(market.Cursor.Showing==sampleShop.Cards[0],"the focused offer lost its preview on rebind");
                var id=sampleShop.Backpack[2].Identity;
                var button=market.GetComponentsInChildren<MarketButton>().Single(x=>x.Key==id);
                system.SetSelectedGameObject(button.gameObject);
                Check(market.Cursor.Hover==id,"focus did not show price preview");
                var stale=new PointerEventData(system){button=PointerEventData.InputButton.Left};
                button.OnPointerDown(stale);
                sampleShop.Backpack[0].Cost="3";sampleShop.Organize();market.Bind(sampleShop);
                Check(system.currentSelectedGameObject.GetComponent<MarketButton>().Key==id&&market.Cursor.Hover==id,
                    "reordered list left focus on another physical item");
                button.OnPointerClick(stale);
                Check(market.Cursor.Pin=="","old press selected a newly bound slot");
                button=market.GetComponentsInChildren<MarketButton>().Single(x=>x.Key==id);
                click(button.transform,null);
                Check(market.Cursor.Pin==id,"pin physical card");
                Hit(tray+"Sell");
                Check(sampleShop.ConfirmItem.Identity==id&&system.currentSelectedGameObject?.name=="Cancel","safe cancellation");
                Hit(dialog+"Cancel");
                Check(sampleShop.Proceeds.Amount==150&&market.Cursor.Pin==id,"cancel sale");
                Hit(tray+"Sell");Hit(dialog+"Confirm");
                Check(sampleShop.Find(id)==null&&market.Cursor.Pin==""&&sampleShop.Proceeds.Amount==190,"sale and unlock");
                Hit(bag+"Equipment/Socket0");Hit(tray+"Unequip");Hit(dialog+"Confirm");
                Check(sampleShop.Sections[3].Length==3&&sampleShop.Sections[2].Length==8&&sampleShop.Proceeds.Amount==190,"unequip");
                Hit("Content/Shelf/Offer0/Buy");
                Check(sampleShop.Payment.Amount==16549&&market.Cursor.Tab==0,"purchase retains tab");
                Hit(tray+"Locate");
                Check(market.Cursor.Tab==1&&market.Cursor.Pin==sampleShop.Received,"locate physical delivery");
                Hit("Content/Shelf/Wallet/Refresh");
                Check(sampleShop.Payment.Amount==16548,"refresh");
                var blocked=sampleShop.Sections[1][0];
                blocked.Issue="永恒牌不能出售。";blocked.HasPrice=false;
                blocked.Price=new MarketSheet.CommandSpec("blocked","不可出售",false);
                market.Cursor.Select(blocked.Identity);
                market.Bind(sampleShop);
                var status=market.ToolHost.Find("Backpack/Transaction/Status").GetComponent<TMPro.TMP_Text>();
                Check(status.text==blocked.Issue,"a prior receipt hid the selected item's sale restriction");
                sampleShop.Busy=true;sampleShop.Status="正在核对交易…";market.Bind(sampleShop);
                Check(status.text==sampleShop.Status,"a restriction hid a pending transaction");
                Debug.Log("[CoreCommon] Market sale, cancel, unequip, buy, reveal and refresh raycasts passed");
            }
        }
    }
}
