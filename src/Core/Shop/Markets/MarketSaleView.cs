using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Data.Save;
using Mirror;

namespace Aura.Core.Shop;

internal sealed partial class PersonalMarketService
{
    private string selectedSale="";
    internal static bool BlockUnavailableSale(MarketPage page,MarketPage.Lot lot,string? issue,bool canUnequip)
    {
        if(issue==null)return false;
        if(lot.Name.Length==0)lot.Name="物品暂不可用";
        lot.Issue=lot.Description=issue;
        lot.Cost=lot.Icon=lot.Rarity=lot.Card=lot.Summary=lot.Tags="";
        lot.Other=null;
        lot.Price=page.Command("SaleBlocked"+page.Backpack.Count,"不可出售",false,issue);
        if(canUnequip)lot.Unequip=page.Command("SaleBlockedUnequip"+page.Backpack.Count,"不可卸下",false,issue);
        return true;
    }
    private void ShowSales(Visit visit,Offer offer,MarketPage page)
    {
        var policy=Buyback(offer.Catalog.Key);
        MarketSale? status=null;
        try
        {
            var view=NetworkServer.active&&WalletNative.CurrentSave() is SaveInfo save?LatestSale(save,visit.Player):receivedSale;
            if(view!=null&&CurrentSale(view))status=view.Sale;
        }
        catch(InvalidDataException error)
        {
            Log(error);
            page.Busy=true;
            page.Status="正在核对交易，已保留原单。";
        }
        if(status!=null)
        {
            bool pending=status.State!="Completed"&&status.State!="Cancelled";
            page.Busy|=pending;
            if(status.Intent==receiptIntent)
            {
                pendingReceipt=null;
                if(status.State=="Completed"&&status.Unequip&&status.Visit==offer.Visit)page.Received="held/"+status.Physical;
            }
            if(pending||status.Visit==offer.Visit&&status.Intent==receiptIntent)
            {
                page.Status=status.State switch
                {
                    "Authorized"=>"正在核对物品…","Moved" or "Crediting"=>"正在结算金币…",
                    "Completed"=>status.Unequip?"已卸下并放入遗物仓库":"已出售，金币 +"+(status.Primary-status.PriceBefore),
                    "Cancelled"=>"物品或价格已变动，交易取消",_=>"正在核对交易…"
                };
                if(pending)page.Status=Title(status.Type,status.Definition)+" · "+page.Status;
            }
        }
        if(pendingReceipt!=null){page.Busy=true;page.Status="正在等待房主确认…";}
        if(policy==null||RoleTable.Instance is not RoleTable role||role.Id!=visit.Player)return;
        page.HasBackpack=true;
        page.ReserveLimit=role.MaxAlCardCount;page.Minimum=role.CardBottomCount;
        var items=MarketSale.Collections.SelectMany(location=>MarketSale.Collection(role,location)
            .Where(c=>c!=null)
            .Select(c=>(Location:location,Item:c,Id:MarketCatalog.Read(c.Vars,"InstanceID")))).ToArray();
        var duplicates=items.GroupBy(x=>x.Id).Where(g=>g.Count()>1).Select(g=>g.Key).ToHashSet(StringComparer.Ordinal);
        foreach(var item in items)
        {
            int section=item.Location switch{"cardList"=>0,"UnCardList"=>1,"relicList"=>MarketPage.Equipment,_=>2};
            string? issue=MarketSale.SourceIssue(role,item.Item);
            if(duplicates.Contains(item.Id))issue="无法区分这件物品，已保留原物。";
            var definition=MarketCatalog.Read(item.Item.data,"Id");
            var lot=issue!=null?new MarketPage.Lot():Lot(item.Item.Type,definition,item.Item);
            lot.Identity=issue==null?"held/"+item.Id:"missing/"+page.Backpack.Count;
            lot.Section=section;lot.Location=MarketPage.SectionName(section);
            page.Backpack.Add(lot);
            bool canUnequip=policy.AllowUnequip&&section==MarketPage.Equipment;
            if(BlockUnavailableSale(page,lot,issue,canUnequip))continue;
            if(role.enchasedDict.TryGetValue(item.Id,out var enchant)&&enchant!=null)
            {
                string id=MarketCatalog.Read(enchant.data,"Id");
                var effect=Lot(DataType.EnchTag,id,enchant);
                lot.Enchant=effect.Name;lot.EnchantIcon=effect.Icon;lot.EnchantText=effect.Description;
            }
            lot.Price=Quote(item.Item.Type==DataType.Card?"sell-card":"sell-relic");
            if(canUnequip)lot.Unequip=Quote("unequip");
            MarketPage.CommandSpec Quote(string kind)
            {
                try
                {
                    var quote=MarketSale.Quote(role,item.Item,item.Location,kind,policy,indexedPreview:true);
                    var signature=quote.QuoteSignature();
                    string key="SaleI"+MarketSale.Hash(visit.Lease,offer.Visit,offer.Shelf.Revision,kind,quote.Physical,signature,status?.Id??"");
                    var m=new SaleMessage{Action="offer",Intent=MarketSale.Hash(visit.Lease,key),Market=offer.Catalog.Key,Visit=offer.Visit,
                        Shelf=offer.Shelf.Revision,Kind=kind,Item=quote.Physical,PlayerProfile=GameRuntimeData.Instance.PlayerId,Quote=signature};
                    if(!page.Busy)saleButtons[key]=m;
                    if(!page.Busy&&selectedSale==key)
                    {
                        string confirm="SaleYes"+key.Substring(5);saleButtons[confirm]=m;
                        page.ConfirmItem=lot;page.Removing=quote.Unequip;
                        page.Confirm=page.Command(confirm,quote.Unequip?"确认卸下":"确认出售");
                    }
                    if(!quote.Unequip)lot.HasPrice=true;
                    return page.Command(key,quote.Unequip?"卸下":"+"+quote.QuotedGain,!page.Busy,
                        quote.Unequip?"卸下"+lot.Name:"出售"+lot.Name+"，获得 "+quote.QuotedGain+" "+page.Proceeds.Name);
                }
                catch(InvalidDataException e)
                {
                    lot.Issue=e.Message;
                    return page.Command("SaleNo"+MarketSale.Hash(kind,item.Item.InstanceID,page.Backpack.Count),
                        kind=="unequip"?"不可卸下":"不可出售",false,e.Message);
                }
            }
        }
    }
    private Result<Unit> ClickSale(Visit visit,string key)
    {
        if(!saleButtons.TryGetValue(key,out var m)||!CurrentCustomer(visit,m.PlayerProfile)||
            Visible(visit) is not {} offer||m.Visit!=offer.Visit||m.Shelf!=offer.Shelf.Revision)
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人原报价已失效。");
        var role=RoleTable.Instance;
        var held=MarketSale.Collections.SelectMany(location=>MarketSale.Collection(role,location))
            .Where(c=>MarketCatalog.Read(c?.Vars,"InstanceID")==m.Item).Take(2).ToArray();
        if(held.Length!=1||MarketSale.SourceIssue(role,held[0])!=null)
        {
            selectedSale="";detail="原物或附魔暂不可用，已取消本次操作。";Changed();
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,detail);
        }
        if(key.StartsWith("SaleI",StringComparison.Ordinal)){selectedSale=key;Changed();return Result<Unit>.Success(Unit.Value);}
        if(key!="SaleYes"+(selectedSale.Length>=5?selectedSale.Substring(5):""))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原确认按钮已失效。");
        selectedSale=detail="";receiptIntent=m.Intent;
        var result=SendSale(m);
        return TrackReceipt(visit,result,saleTicket);
    }
}
