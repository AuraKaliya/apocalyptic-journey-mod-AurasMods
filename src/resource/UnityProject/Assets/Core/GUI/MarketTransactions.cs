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
        RectTransform tray=null!,footer=null!,menu=null!,drop=null!,question=null!,dialog=null!;
        Image heldIcon=null!,rune=null!,proof=null!,proofRune=null!;
        TMP_Text menuTitle=null!,held=null!,where=null!,runeName=null!,hints=null!,questionTitle=null!,itemName=null!,
            proofSource=null!,proofEffect=null!,consequence=null!,total=null!;
        ActionCell sell=null!,remove=null!,view=null!,quickSell=null!,quickRemove=null!,cancel=null!,confirm=null!;
        public void SetController(bool pad)
        {
            hints.text=pad?"A  选择     X  操作     B  返回":narrow?"右键操作":"左键选中      右键操作";
        }
        void CreateTray()
        {
            tray=Box(bag,"Transaction",0,647,604,156);
            Rule(tray,0,604);
            heldIcon=ImageAt(tray,"Art",0,19,74,74,Color.clear);
            held=TextAt(tray,"Name",91,14,330,45,26,Ivory);
            where=TextAt(tray,"Location",91,59,115,36,20,Soft);
            rune=ImageAt(tray,"Rune",205,59,32,32,Color.clear);
            runeName=TextAt(tray,"Permanent",239,55,165,38,19,Lilac);
            status=TextAt(tray,"Status",2,101,597,43,20,Soft);
            sell=new ActionCell(this,tray,"Sell",432,27,172,60);
            remove=new ActionCell(this,tray,"Unequip",299,27,124,60);
            reveal=new ActionCell(this,tray,"Locate",462,96,142,49,()=>{
                if(!Cursor.Reveal())return;
                Generation++;RenderList(true);RenderSelection();FocusIdentity(Cursor.Pin);invalidate();
            });
            footer=Box(bag,"Proceeds",0,803,604,57);
            Rule(footer,0,604);
            coin=ImageAt(footer,"Coin",1,16,31,31,Color.clear);
            gold=TextAt(footer,"Gold",42,10,254,45,24,Ivory);
            hints=TextAt(footer,"Hints",292,10,310,45,19,Soft,true);
        }
        void ArrangeTray()
        {
            float w=ListWidth;
            Place(tray,0,narrow?608:647,w,narrow?195:156);
            Place(footer,0,803,w,57);
            Place(tray.Find("Rule"),0,0,w,2);Place(footer.Find("Rule"),0,0,w,2);
            Place(hints.transform,w-266,10,266,45);
            Place(sell.Hit.transform,w-172,27,172,60);
            Place(remove.Hit.transform,w-(narrow?124:305),narrow?98:27,124,60);
            Place(reveal.Hit.transform,w-144,97,142,49);
            SetController(false);
        }
        void RenderSelection()
        {
            foreach(var row in rows)row.Decorate();
            foreach(var row in sockets)row.Decorate();
            var item=Cursor.Locked;
            bool selected=item!=null&&item.Section>=0;
            var lot=selected?item:null;
            bool takeOff=lot?.Unequip!=null,enchanted=lot!=null&&lot.Enchant!="";
            float w=ListWidth;
            skin.Paint(heldIcon,lot?.Icon??"",lot);
            skin.Paint(rune,lot?.EnchantIcon??"");
            Place(held.transform,selected?91:13,selected?13:23,selected?w-(takeOff&&!narrow?405:275):w-24,45);
            held.text=lot?.Label??(!page.HasBackpack?"":item!=null?item.Name+"   "+item.Location:
                new[]{"选中卡牌后可出售","购买的卡牌会放在这里","选择遗物查看详情"}[Cursor.Tab]);
            held.color=selected?Ivory:Gold;
            bool comparing=lot!=null&&Cursor.Showing!=null&&Cursor.Showing!=lot;
            where.text=comparing?"已选":lot?.Location??"";
            runeName.text=lot?.Enchant??"";
            Place(rune.transform,comparing?148:narrow?186:205,59,32,32);
            Place(runeName.transform,comparing?183:narrow?220:239,55,narrow?82:147,38);
            sell.Set(lot?.Price,lot?.HasPrice==true?"出售  "+lot.Price?.Text:null,lot?.HasPrice==true?coin.sprite:null);
            sell.Danger(lot?.Price?.Enabled==true);remove.Set(lot?.Unequip);
            bool locate=page.Find(page.Received)!=null&&!page.Busy&&Cursor.Highlight!=page.Received;
            Place(reveal.Hit.transform,w-(narrow&&takeOff?280:144),97,142,49);
            reveal.Set(null,locate?"去查看":null);
            string message=!page.Busy&&lot!=null&&lot.Issue!=""?lot.Issue:page.Status;
            if(message==""&&lot?.Hint.Length>0)message=lot.Hint;
            if(message==""&&page.HasBackpack)
                message=takeOff?"卸下后放入遗物仓库，保留原物":selected?"出售后将失去这件物品":
                    Cursor.Tab==0?"主牌组至少保留 "+page.Minimum+" 张":Cursor.Tab==1?
                    "还可存入 "+Math.Max(0,page.ReserveLimit-Cursor.List.Length)+" 张卡牌":"已装备的遗物可以卸下并存入这里";
            status.text=message;
            status.color=page.Busy?Gold:lot?.Issue!=""&&lot!=null||enchanted?Warn:page.Status!=""?Mint:Soft;
            Place(status.transform,selected?2:14,narrow&&takeOff?148:selected?101:82,w-(locate?160:23),45);
            bool modal=Cursor.Menu||page.Confirm!=null;
            board.interactable=board.blocksRaycasts=!modal;
            RenderMenu();ReadPreview();
        }
        public void OnPointerClick(PointerEventData e)
        {
            if(Cursor.Menu&&e.pointerCurrentRaycast.gameObject==menu.gameObject)Back();
        }
        void CreateMenu()
        {
            menu=Box(canvas,"Shortcut",0,0,1920,1080);
            var mask=menu.gameObject.AddComponent<Image>();mask.color=Color.clear;
            mask.raycastTarget=true;
            drop=Panel(menu,"Actions",0,0,244,202,Kind.Panel,true);
            menuTitle=TextAt(drop,"Target",13,9,245,42,21,Gold,true);
            view=new ActionCell(this,drop,"Read",17,55,237,49,()=>Back());
            quickRemove=new ActionCell(this,drop,"Unequip",17,113,237,49);
            quickSell=new ActionCell(this,drop,"Sell",17,171,237,49);
        }
        void RenderMenu()
        {
            menu.gameObject.SetActive(Cursor.Menu);
            if(!Cursor.Menu||Cursor.Locked is not {} lot)return;
            bool equipped=lot.Unequip!=null;
            var target=rows.Concat(sockets).FirstOrDefault(r=>r.Item==lot);
            float y=target==null?380:target.Socket?125:(narrow?377:272)+target.Index/Cols*RowPitch-scroll.content.anchoredPosition.y;
            Place(menu,0,0,canvas.sizeDelta.x,canvas.sizeDelta.y);
            Place(drop,(narrow?962:1168)-273,Mathf.Clamp(y,95,741),271,equipped?236:179);
            menuTitle.text=lot.Label+(lot.Enchant==""?"":" · "+lot.Enchant);
            view.Set(null,"查看");
            quickRemove.Set(lot.Unequip);
            Place(quickSell.Hit.transform,17,equipped?171:113,237,49);
            quickSell.Set(lot.Price,lot.HasPrice?"出售  "+lot.Price?.Text:null,lot.HasPrice?coin.sprite:null);
            quickSell.Danger(lot.Price?.Enabled==true);
        }
        void CreateDialog()
        {
            dialog=Box(canvas,"Confirmation",0,0,1920,1080);
            dialog.gameObject.AddComponent<Image>().color=new Color(.01f,.006f,.096f,.72f);
            question=Panel(dialog,"Question",637,335,646,410,Kind.Panel,true);
            questionTitle=TextAt(question,"Title",31,15,580,53,29,Gold);
            Rule(question,80,646);
            Panel(question,"Well",34,105,96,96,Kind.Tile);
            proof=ImageAt(question,"Art",39,110,86,86,Color.clear);
            itemName=TextAt(question,"Name",151,101,462,50,26,Ivory);
            proofSource=TextAt(question,"Source",151,150,239,44,20,Soft);
            proofRune=ImageAt(question,"Rune",390,153,36,36,Color.clear);
            proofEffect=TextAt(question,"Attachment",429,150,189,44,19,Lilac);
            consequence=TextAt(question,"Consequence",34,210,580,57,22,Warn);
            total=TextAt(question,"Total",34,264,575,47,23,Gold);
            Rule(question,315,646);
            cancel=new ActionCell(this,question,"Cancel",85,334,211,56);
            confirm=new ActionCell(this,question,"Confirm",351,334,211,56);
        }
        void RenderDialog()
        {
            bool asking=page.Confirm!=null;
            dialog.gameObject.SetActive(asking);
            var item=page.ConfirmItem;
            skin.Paint(proof,item?.Icon??"",item);
            skin.Paint(proofRune,item?.EnchantIcon??"");
            if(!asking||item==null)return;
            bool unequip=page.Removing,enchanted=item.Enchant!="";
            questionTitle.text="◇  "+(unequip?"卸下遗物":item.Card==""?"出售遗物":"出售卡牌");
            itemName.text=item.Label;proofSource.text=item.Location+" · "+item.Info;
            proofEffect.text=enchanted?"永久附魔 · "+item.Enchant:"";
            consequence.text=unequip?"遗物将放入遗物仓库，保留原物和已有附魔。":
                enchanted?"出售后，物品和永久附魔「"+item.Enchant+"」将一并移除。":
                item.Section==3?"出售后，这件遗物将从装备位移除。":"出售后，这件物品将从"+item.Location+"移除。";
            total.text=unequip?"金币不变":"本次获得  "+item.Price?.Text+"  "+page.Proceeds.Name;
            if(!EventSystem.current)cancel.Hit.FocusRing(true);
            cancel.Set(page.Close);cancel.Hit.GetComponent<SceneFrame>().Bind(Kind.Button);cancel.Label.color=Ivory;
            confirm.Set(page.Confirm);confirm.Danger(!unequip);
        }
    }
}
