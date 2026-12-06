using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Data.Save;
using Mirror;

namespace Aura.Core.Shop;

internal sealed partial class PersonalMarketService
{
    private bool inventoryOpen;
    private int salePage;
    private string selectedSale="";
    private void ShowSales(Visit visit,Offer offer,List<ViewComponent> rows)
    {
        var policy=Buyback(offer.Catalog.Key);saleButtons.Clear();
        var view=NetworkServer.active&&WalletNative.CurrentSave() is SaveInfo save?LatestSale(save,visit.Player):receivedSale;
        var status=view!=null && CurrentSale(view)?view.Sale:null;
        if(status!=null)
        {
            string message=status.State switch{"Authorized"=>"等待本人核对原实物","Moved"=>"原实物已保存，等待本人的金币报价","Crediting"=>"金币报价已核准，等待本人的到账凭据",
                "Completed"=>status.Unequip?"已卸下并收入遗物仓库":"已出售，原单金币 +"+(status.Primary-status.PriceBefore)+"，结算余额 "+status.Final,
                "Cancelled"=>"报价或原物已经变化，本单取消",_=>"等待对账"};
            rows.Add(new ViewComponent("SaleStatus",ComponentKind.Text,message));
        }
        if(policy==null)return;
        rows.Add(new ViewComponent("SaleOpen"+visit.Lease,ComponentKind.Button,inventoryOpen?"收起本人库存":"出售或卸下本人物品"));
        if(!inventoryOpen||RoleTable.Instance is not RoleTable role||role.Id!=visit.Player)return;
        var items=MarketSale.Collections.SelectMany(location=>MarketSale.Collection(role,location).Where(c=>c!=null).Select(c=>(Location:location,Item:c))).ToArray();
        const int perPage=6;
        int pages=Math.Max(1,(items.Length+perPage-1)/perPage);salePage=Math.Clamp(salePage,0,pages-1);
        if(salePage>0)rows.Add(new ViewComponent("SalePrev"+visit.Lease,ComponentKind.Button,"上一页"));
        if(salePage+1<pages)rows.Add(new ViewComponent("SaleNext"+visit.Lease,ComponentKind.Button,"下一页"));
        var pay=CurrentPayment(visit.Player);
        bool available=(status==null||status.State=="Completed"||status.State=="Cancelled")&&(pay==null||pay.Order.State=="Observed"||pay.Order.State=="Cancelled");
        foreach(var item in items.Skip(salePage*perPage).Take(perPage))
        {
            string zone=item.Location switch{"cardList"=>"主牌组","UnCardList"=>"备用牌","relicList"=>"已装备遗物",_=>"备用遗物"};
            string name=Title(item.Item.Type,MarketCatalog.Read(item.Item.data,"Id"));
            string en=role.enchasedDict.TryGetValue(item.Item.InstanceID,out var enchant)?" · "+Title(DataType.EnchTag,MarketCatalog.Read(enchant.data,"Id")):"";
            var stub=item.Item.InstanceID;string brief=stub.Substring(0,Math.Min(stub.Length,8));
            Add(item.Item.Type==DataType.Card?"sell-card":"sell-relic","出售");
            if(policy.AllowUnequip&&item.Location=="relicList")Add("unequip","卸下");
            void Add(string kind,string action)
            {
                string title=action+"　"+zone+"　"+name+en+"　"+brief;
                try
                {
                    var quote=MarketSale.Quote(role,item.Item,item.Location,kind,policy);
                    var signature=quote.QuoteSignature();
                    string key="SaleI"+MarketSale.Hash(visit.Lease,offer.Visit,offer.Shelf.Revision,kind,quote.Physical,signature,status?.Id??"");
                    var m=new SaleMessage{Action="offer",Intent=MarketSale.Hash(visit.Lease,key),Market=offer.Catalog.Key,Visit=offer.Visit,
                        Shelf=offer.Shelf.Revision,Kind=kind,Item=quote.Physical,PlayerProfile=GameRuntimeData.Instance.PlayerId,Quote=signature};
                    if(available)saleButtons[key]=m;
                    if(!quote.Unequip)title+="　+"+quote.QuotedGain+" 金币";
                    rows.Add(new ViewComponent(key,available?ComponentKind.Button:ComponentKind.Text,title));
                    if(available&&selectedSale==key)
                    {
                        string confirm="SaleYes"+key.Substring(5);saleButtons[confirm]=m;
                        rows.Add(new ViewComponent(confirm,ComponentKind.Button,"确认"+title));
                    }
                }
                catch(InvalidDataException e){rows.Add(new ViewComponent("SaleNo"+MarketSale.Hash(kind,stub),ComponentKind.Text,title+"　"+e.Message));}
            }
        }
        if(items.Length==0)rows.Add(new ViewComponent("SaleEmpty",ComponentKind.Text,"本人永久库存为空。"));
    }
    private Result<Unit> ClickSale(Visit visit,string key)
    {
        if(key=="SaleOpen"+visit.Lease){inventoryOpen=!inventoryOpen;selectedSale="";Changed();return Result<Unit>.Success(Unit.Value);}
        if(key=="SalePrev"+visit.Lease||key=="SaleNext"+visit.Lease)
        {salePage=Math.Max(0,salePage+(key.StartsWith("SalePrev",StringComparison.Ordinal)?-1:1));selectedSale="";Changed();return Result<Unit>.Success(Unit.Value);}
        if(!saleButtons.TryGetValue(key,out var m)||!CurrentCustomer(visit,m.PlayerProfile)||
            Visible(visit) is not {} offer||m.Visit!=offer.Visit||m.Shelf!=offer.Shelf.Revision)
            return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"本人原报价已失效。");
        if(key.StartsWith("SaleI",StringComparison.Ordinal)){selectedSale=key;Changed();return Result<Unit>.Success(Unit.Value);}
        if(key!="SaleYes"+(selectedSale.Length>=5?selectedSale.Substring(5):""))return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"原确认按钮已失效。");
        selectedSale="";var r=SendSale(m);if(!r.IsSuccess)IssueTrade(visit.Player,r.Error.Message);return r;
    }
}
