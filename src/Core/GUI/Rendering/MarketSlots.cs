using System;
using Aura.Core.Api.GUI;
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
            private readonly CardDisplay? display;
            private CardLayers? layers;
            internal Sprite? Icon=>Lot==null?null:icon.sprite;
            private readonly Image[] rank=Array.Empty<Image>();
            private readonly TMP_Text? name,description;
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
                        face.color=Color.clear;
                        var surface=Box(view,"CardDisplay",0,3,217,328);
                        var model=new InventoryCell{Style="Card",W=217,H=328,Kind="Text"};
                        surface.AddComponent<InventoryPosition>().Data=model;
                        var sample=owner.Label(view,"Font",0,0,1,1,18);
                        sample.enabled=false;
                        display=surface.AddComponent<CardDisplay>();
                        display.Create(model,sample,owner.host.common.Theme);
                        icon=surface.transform.Find("InventoryArt").GetComponent<Image>();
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
                    if(description!=null)description.color=new Color(.96f,.93f,.85f);
                    price=new Control(owner,slot,"Buy",0,343,217,54,money:true,plain:true);
                }
                price.Root.AddComponent<MarketPreview>().Preview=Preview;
            }
            internal void Release(){layers?.Dispose();layers=null;}
            internal void Set(MarketPage.Lot? lot)
            {
                Lot=lot;root.SetActive(lot!=null);
                if(lot==null){Release();Show(icon,null);return;}
                var scope=owner.widget.Binding.Context.Scope;
                Sprite? sprite=null;
                bool liveCard=lot.Card!=""&&GameConfigManager.Instance.AllowedRow(DataType.Card,lot.Card)!=null;
                if(liveCard)
                {
                    try
                    {
                        sprite=owner.artwork.Replace(("card/"+lot.Card+"/"+lot.Icon,owner.revision),
                            owner.host.CardArt(scope,lot.Card,lot.Icon));
                    }
                    catch(Exception ex){owner.Unavailable(lot.Card,ex);}
                }
                else if(lot.Card=="")sprite=owner.Art(lot.Icon);
                if(card)
                {
                    int.TryParse(lot.Rarity,out int stars);
                    var cell=new InventoryCell{Style="Card",Kind="Text",W=217,H=328,Art=lot.Card,ArtKind="Card",
                        Text=lot.Name,Cost=lot.Cost,Rank=stars,Note=lot.Summary,Tag=lot.Tags,Curse=lot.Curse};
                    var old=layers;
                    layers=null;
                    InventoryLayout.PatchTile((RectTransform)display!.transform,cell);
                    try
                    {
                        if(liveCard)
                        {
                            layers=new CardLayers(display);
                            layers.Bind(owner.host.appearances,scope,lot.Card,cell,ex=>owner.Unavailable(lot.Card,ex));
                        }
                        if(liveCard&&sprite==null&&lot.Icon.Length>0)sprite=owner.Art("Icon/Card/卡面占位");
                    }
                    finally{old?.Dispose(layers==null);}
                }
                else
                {
                    name!.text=lot.Name;
                    description!.text=inventory?lot.Location:lot.Description;
                    if(!inventory)
                    {
                        int.TryParse(lot.Rarity,out int level);
                        for(int i=0;i<rank.Length;i++)rank[i].enabled=i<level;
                    }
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
