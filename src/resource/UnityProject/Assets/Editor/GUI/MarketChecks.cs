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
                try
                {
                    DrawState(0,"");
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
                    root.sizeDelta=new Vector2(1560,1170);canvas.scaleFactor=1280f/1560;
                    marketStep=2;Draw();Render(camera,canvas,"GameShowcase-Market-Narrow",1280,960);
                    Check(market.ToolHost.Find("Backpack/Items/Held0")==null&&
                        ((RectTransform)market.ToolHost.Find("Backpack/Items/Rows/Held0")).rect.width>450,"one column");
                    root.sizeDelta=new Vector2(2520,1080);canvas.scaleFactor=1;
                    marketStep=0;Draw();Render(camera,canvas,"GameShowcase-Market-Wide",2520,1080);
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
                click(content.Find("PreviewTools/次元商店"),null);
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
                Debug.Log("[CoreCommon] Market sale, cancel, unequip, buy, reveal and refresh raycasts passed");
            }
        }
    }
}
