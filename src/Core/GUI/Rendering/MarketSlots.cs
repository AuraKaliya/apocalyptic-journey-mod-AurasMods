using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class UnityViewHost
{
    private sealed partial class MarketRenderer
    {
        private sealed class Slot
        {
            private readonly MarketRenderer owner;
            private readonly bool inventory,card;
            private readonly GameObject root;
            private readonly Image icon;
            private readonly Image? frame;
            private readonly Image[] rank=Array.Empty<Image>();
            private readonly TMP_Text name,description;
            private readonly TMP_Text? cost;
            private readonly Control price;
            private readonly Control? unequip;
            internal MarketPage.Lot? Lot {get;private set;}

            internal Slot(MarketRenderer owner,int index,bool inventory)
            {
                this.owner=owner;this.inventory=inventory;
                card=!inventory&&index<MarketPage.Columns;
                float x=inventory?1166:432+231*(index%MarketPage.Columns);
                float y=inventory?121+73*index:card?118:539;
                root=Box(owner.board,inventory?"Held":card?"Card":"Relic",x,y,inventory?588:217,inventory?67:398);
                var slot=root.transform;
                var face=Tile(slot,"Preview",0,0,inventory?358:217,inventory?66:334,null,
                    inventory?new Color(.10f,.09f,.23f):Ink);
                var view=face.transform;
                var inspect=owner.Interactive(face.gameObject,face);
                void Preview()
                {
                    if(owner.host.Live(owner.widget)&&owner.page.Confirm==null&&Lot!=null)owner.Inspect(this);
                }
                inspect.onClick.AddListener(()=>Preview());
                face.gameObject.AddComponent<MarketPreview>().Preview=Preview;
                if(inventory)
                {
                    Tile(view,"Edge",0,0,4,66,null,Gold);
                    icon=Tile(view,"Icon",12,6,54,54,null,Color.clear);
                    name=owner.Label(view,"Name",78,4,273,32,24,true);
                    description=owner.Label(view,"Location",78,36,273,25,19,true);
                    description.color=Muted;
                    unequip=new Control(owner,slot,"Unequip",362,5,98,55);
                    unequip.Root.AddComponent<MarketPreview>().Preview=Preview;
                    price=new Control(owner,slot,"Sell",462,5,126,55,money:true);
                }
                else
                {
                    if(card)
                    {
                        face.gameObject.AddComponent<RectMask2D>();
                        // Native card sprites have a 384-square canvas with the 212-wide
                        // painted frame offset from the left by 83 pixels.
                        Tile(view,"Base",-81,-21,384,384,Pic(owner.template,"CardItem/Front/background"),Ink);
                        icon=Tile(view,"Art",6,39,204,193,null,Color.clear);
                        frame=Tile(view,"Frame",-81,-21,384,384,null,Color.clear);
                        cost=owner.Label(view,"Cost",7,3,31,33,23);
                        name=owner.Label(view,"Name",43,3,137,32,22);
                        description=owner.Label(view,"Effect",13,241,191,78,18,false,true);
                    }
                    else
                    {
                        Tile(view,"Base",0,0,217,334,Pic(owner.template,"Item/background"),Ink);
                        Tile(view,"Frame",44,38,130,126,Pic(owner.template,"Item/Normal/frame"),Violet);
                        icon=Tile(view,"Art",56,49,106,104,null,Color.clear);
                        name=owner.Label(view,"Name",11,197,195,31,21);
                        var bar=Pic(owner.template,"Item/RarityList/1");
                        rank=new Image[3];
                        for(int i=0;i<rank.Length;i++)rank[i]=Tile(view,"Rank",10+i*66,241,64,16,bar,Gold);
                        description=owner.Label(view,"Effect",12,263,193,61,18,false,true);
                    }
                    description.color=new Color(.96f,.93f,.85f);
                    price=new Control(owner,slot,"Buy",0,343,217,54,money:true,plain:true);
                }
                price.Root.AddComponent<MarketPreview>().Preview=Preview;
            }
            internal void Set(MarketPage.Lot? lot)
            {
                Lot=lot;root.SetActive(lot!=null);
                if(lot==null)return;
                name.text=lot.Name;
                description.text=inventory?lot.Location:lot.Description;
                var sprite=owner.Art(lot.Icon);
                if(card)
                {
                    cost!.text=lot.Cost;
                    string style=lot.Rarity switch{"3"=>"彩卡","2"=>"金卡",_=>"铜卡"};
                    Show(frame!,owner.Art("Icon/CardTemplate/NewTemplate/"+style)??Pic(owner.template,"CardItem/Front/FrontBack"));
                    if(sprite==null&&lot.Icon.Length>0)sprite=owner.Art("Icon/Card/卡面占位");
                }
                else if(!inventory)
                {
                    int.TryParse(lot.Rarity,out int level);
                    for(int i=0;i<rank.Length;i++)rank[i].enabled=i<level;
                }
                Show(icon,sprite);
                if(lot.HasPrice)
                    price.Set(lot.Price,inventory?owner.proceeds:owner.payment,
                        inventory?owner.page.Proceeds.Name:owner.page.Payment.Name,lot.Short);
                else price.Set(lot.Price);
                unequip?.Set(lot.Unequip);
            }
        }
    }
}
