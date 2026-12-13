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
    private int salePage;
    private string selectedSale="";
    internal static bool BlockUnavailableSale(MarketPage page,MarketPage.Lot lot,string? issue,bool canUnequip)
    {
        if(issue==null)return false;
        if(lot.Name.Length==0)lot.Name="物品暂不可用";
        lot.Description=issue;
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
            if(pending||status.Visit==offer.Visit&&status.Intent==receiptIntent)
                page.Status=status.State switch
                {
                    "Authorized"=>"正在核对物品…","Moved" or "Crediting"=>"正在结算金币…",
                    "Completed"=>status.Unequip?"已卸下并放入遗物仓库":"已出售，金币 +"+(status.Primary-status.PriceBefore),
                    "Cancelled"=>"物品或价格已变动，交易取消",_=>"正在核对交易…"
                };
        }
        if(policy==null||RoleTable.Instance is not RoleTable role||role.Id!=visit.Player)return;
        page.HasBackpack=true;
        var items=MarketSale.Collections.SelectMany(location=>MarketSale.Collection(role,location)
            .Where(c=>c!=null)
            .Select(c=>(Location:location,Item:c))).ToArray();
        page.PackTotal=MarketPage.PageCount(items.Length,MarketPage.BackpackSize);
        salePage=Math.Clamp(salePage,0,page.PackTotal-1);page.PackNumber=salePage+1;
        if(salePage>0)page.PrevPack=page.Command("SalePrev"+visit.Lease,"上一页");
        if(salePage+1<page.PackTotal)page.NextPack=page.Command("SaleNext"+visit.Lease,"下一页");
        foreach(var item in items.Skip(salePage*MarketPage.BackpackSize).Take(MarketPage.BackpackSize))
        {
            var definition=MarketCatalog.Read(item.Item.data,"Id");
            var lot=string.IsNullOrWhiteSpace(definition)?new MarketPage.Lot():Lot(item.Item.Type,definition,item.Item);
            lot.Location=item.Location switch{"cardList"=>"主牌组","UnCardList"=>"备用牌","relicList"=>"已装备遗物",_=>"备用遗物"};
            page.Backpack.Add(lot);
            bool canUnequip=policy.AllowUnequip&&item.Location=="relicList";
            if(BlockUnavailableSale(page,lot,MarketSale.SourceIssue(role,item.Item),canUnequip))continue;
            if(role.enchasedDict.TryGetValue(item.Item.InstanceID,out var enchant)&&enchant!=null)
                lot.Name+=" · "+Title(DataType.EnchTag,MarketCatalog.Read(enchant.data,"Id"));
            lot.Price=Quote(item.Item.Type==DataType.Card?"sell-card":"sell-relic");
            if(canUnequip)lot.Unequip=Quote("unequip");
            ViewComponent Quote(string kind)
            {
                try
                {
                    var quote=MarketSale.Quote(role,item.Item,item.Location,kind,policy);
                    var signature=quote.QuoteSignature();
                    string key="SaleI"+MarketSale.Hash(visit.Lease,offer.Visit,offer.Shelf.Revision,kind,quote.Physical,signature,status?.Id??"");
                    var m=new SaleMessage{Action="offer",Intent=MarketSale.Hash(visit.Lease,key),Market=offer.Catalog.Key,Visit=offer.Visit,
                        Shelf=offer.Shelf.Revision,Kind=kind,Item=quote.Physical,PlayerProfile=GameRuntimeData.Instance.PlayerId,Quote=signature};
                    if(!page.Busy)saleButtons[key]=m;
                    if(!page.Busy&&selectedSale==key)
                    {
                        string confirm="SaleYes"+key.Substring(5);saleButtons[confirm]=m;
                        string itemLabel="【"+lot.Name+"】（"+lot.Location+"）";
                        page.Confirmation=quote.Unequip?"将"+itemLabel+"卸下并放回遗物仓库？":
                            "出售"+itemLabel+"，获得 "+quote.QuotedGain+" 金币？";
                        page.Confirm=page.Command(confirm,quote.Unequip?"确认卸下":"确认出售");
                    }
                    if(!quote.Unequip)lot.HasPrice=true;
                    return page.Command(key,quote.Unequip?"卸下":"+"+quote.QuotedGain,!page.Busy,
                        quote.Unequip?"卸下"+lot.Name:"出售"+lot.Name+"，获得 "+quote.QuotedGain+" "+page.Proceeds.Name);
                }
                catch(InvalidDataException e)
                {
                    lot.Description+="\n"+e.Message;
                    return page.Command("SaleNo"+MarketSale.Hash(kind,item.Item.InstanceID,page.Backpack.Count),
                        kind=="unequip"?"不可卸下":"不可出售",false);
                }
            }
        }
    }
    private Result<Unit> ClickSale(Visit visit,string key)
    {
        if(key=="SalePrev"+visit.Lease||key=="SaleNext"+visit.Lease)
        {salePage=Math.Max(0,salePage+(key.StartsWith("SalePrev",StringComparison.Ordinal)?-1:1));selectedSale="";Changed();return Result<Unit>.Success(Unit.Value);}
        if(!saleButtons.TryGetValue(key,out var m)||!CurrentCustomer(visit,m.PlayerProfile)||
            Visible(visit) is not {} offer||m.Visit!=offer.Visit||m.Shelf!=offer.Shelf.Revision)
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人原报价已失效。");
        if(key.StartsWith("SaleI",StringComparison.Ordinal)){selectedSale=key;Changed();return Result<Unit>.Success(Unit.Value);}
        if(key!="SaleYes"+(selectedSale.Length>=5?selectedSale.Substring(5):""))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原确认按钮已失效。");
        selectedSale=detail="";receiptIntent=m.Intent;
        var r=SendSale(m);if(!r.IsSuccess)IssueTrade(visit.Player,r.Error.Message);else Changed();return r;
    }
}
