using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Modes;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Api.Shop;
using Aura.Core.Networking.Commands;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Data.Save;
using Mirror;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Aura.Core.Shop;

internal sealed partial class PersonalMarketService
{
    private sealed class SaleMessage
    {
        public string Action="",Order="",PlayerProfile="",Intent="",Visit="",Market="",Kind="",Item="",Quote="",Proof="";
        public long Shelf,PriceVersion;public int Primary=-1,Final=-1,Actual=-1,Rate;
    }
    private sealed class SaleView
    {
        // The room and the durable wallet have different save-identity contracts.
        // Only the room projection uses the mode's current adventure key.
        public string AdventureKey="",Room="",Shape="";
        public long Generation;
        public int CurrentGold;
        public MarketSale Sale=null!;
    }
    private readonly Dictionary<string,SaleMessage> saleButtons=new(StringComparer.Ordinal);
    private IDisposable saleProjection=null!;
    private string saleRoot="",lastSaleKey="",saleAttempt="";
    private NetworkTicket? saleTicket;
    private SaleView? receivedSale;
    private DateTime nextSale;
    private void AttachSales(string dataRoot,OperationCoordinator operations)
    {
        saleRoot=Path.Combine(dataRoot,"MarketSales");
        var registered=tradeActions.RegisterNetworkAction<SaleMessage>(new NetworkActionSpec("PersonalMarketSale",1,ScopeKind.Adventure,NetworkInitiator.RoomMember,
            "Market.CheckOriginalSale.v1","Market.CommitOriginalSale.v1"),c=>SaleAction(c.Scope,c.Player.Id,c.Payload,false),(tx,c)=>
        {
            var staged=operations.StageNativeStep(host,tx,"sale/"+c.Payload.Intent+"/"+c.Payload.Action,()=>SaleAction(c.Scope,c.Player.Id,c.Payload,false),()=>{
                var done=SaleAction(c.Scope,c.Player.Id,c.Payload,true);if(!done.IsSuccess)throw new InvalidOperationException(done.Error.Message);
            });
            return staged.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Intent):Result<string>.Failure(staged.Error);
        });
        if(!registered.IsSuccess)throw new InvalidOperationException(registered.Error.Message);
        saleProjection=network.RegisterMemberProjection("Shop.OriginalSale.v1",ProjectSale,ReceiveSale);
        network.Ticked+=PollSales;scopes.Released+=ReleaseSales;
    }
    private void CloseSales(){network.Ticked-=PollSales;scopes.Released-=ReleaseSales;saleProjection.Dispose();}
    private void ReleaseSales(ScopeRef scope)
    {
        if(scope.Kind!=ScopeKind.Adventure)return;
        saleButtons.Clear();receivedSale=null;settledSale=null;saleTicket=null;lastSaleKey=saleAttempt="";nextSale=DateTime.MinValue;
    }
    private MarketBuyback? Buyback(string market)=>markets.TryGetValue(market,out var d)?d.Spec.Buyback:null;
    private static MarketSale? StoredSale(SaveInfo save,string player,string? requested=null)
    {
        string? id=requested;
        if(id==null&&!save.GameVars.TryGetValue(MarketSale.Pointer(player),out id))return null;
        if(id==null||id.Length!=64||!id.All(Uri.IsHexDigit))throw new InvalidDataException("出售记录索引损坏。");
        if(!save.GameVars.TryGetValue(MarketSale.OrderPrefix+id,out var raw))
        {if(requested==null)throw new InvalidDataException("原出售记录缺失。");return null;}
        var o=JsonConvert.DeserializeObject<MarketSale>(raw);
        if(o==null||o.Schema!=1||o.Player!=player||o.Save!=WalletNative.SaveId(save)||o.Id!=id||o.Id!=o.Terms()||
            o.State!="Authorized"&&o.State!="Moved"&&o.State!="Crediting"&&o.State!="Completed"&&o.State!="Cancelled")throw new InvalidDataException("原出售记录身份或结构不一致。");
        return o;
    }
    private static bool SalePending(SaveInfo save,string member)=>StoredSale(save,member) is {} s&&s.State!="Completed"&&s.State!="Cancelled";
    private static JToken NativeSaleRole(JObject disk,string player)=>disk["roleTable"]?[player] is JObject row&&(string?)row["Id"]==player?
        row:throw new InvalidDataException("原冒险缺少该角色。");
    private static void SaveSale(SaveInfo save,MarketSale o,RoleTable? role=null)
    {
        string key=MarketSale.OrderPrefix+o.Id,active=MarketSale.Pointer(o.Player);
        bool existed=save.GameVars.TryGetValue(key,out var old),hadPointer=save.GameVars.TryGetValue(active,out var prior);
        var previousRole=role==null?null:save.roleTable[o.Player];
        string raw=JsonConvert.SerializeObject(o);
        try
        {
            if(role!=null)
            {
                GameSaveManager.UpdateRoles(role);
                if(!ReferenceEquals(save.roleTable[o.Player],role))throw new InvalidDataException("等待当前角色的原交易凭据同步。");
            }
            save.GameVars[key]=raw;save.GameVars[active]=o.Id;NativeAdventureSave.Write(save);
        }
        catch
        {
            if(previousRole!=null)save.roleTable[o.Player]=previousRole;
            if(existed)save.GameVars[key]=old;else save.GameVars.Remove(key);
            if(hadPointer)save.GameVars[active]=prior;else save.GameVars.Remove(active);
            throw;
        }
        var disk=WalletNative.ReadAdventure(save).Data;
        if((string?)disk["GameVars"]?[key]!=raw||(string?)disk["GameVars"]?[active]!=o.Id)throw new InvalidDataException("出售原单尚未写入原档。");
        if(role!=null)
        {
            var saved=NativeSaleRole(disk,o.Player);
            if(o.State=="Authorized")o.DiskShape(saved,false);
            else VerifySaleDisk(o,saved,o.State=="Completed");
            if(MarketSale.Money(saved)!=(int)role.Money)throw new InvalidDataException("等待原角色的当前金币写入原档。");
        }
    }
    private static void VerifySaleDisk(MarketSale o,JToken row,bool paid)
    {
        o.DiskShape(row,true);
        if((string?)row["SpecialVarMap"]?[o.MovedField]!=o.Id||paid&&!o.Unequip&&((string?)row["SpecialVarMap"]?[o.PaidField]!=o.GoldProof||
            o.GoldProof!=o.Credit(o.Primary,o.Final)))throw new InvalidDataException("本人原存档尚未证实本单实物或金币。");
    }
    private SaleView? LatestSale(SaveInfo save,string member)
    {
        var o=StoredSale(save,member);if(o==null)return null;var d=WalletNative.ReadAdventure(save).Data;
        if((string?)d["GameVars"]?[MarketSale.Pointer(member)]!=o.Id||
            (string?)d["GameVars"]?[MarketSale.OrderPrefix+o.Id]!=JsonConvert.SerializeObject(o))throw new InvalidDataException("等待房主原出售单恢复。");
        var role=NativeSaleRole(d,member);
        if(o.State=="Authorized")o.DiskShape(role,(string?)role["SpecialVarMap"]?[o.MovedField]==o.Id);
        if(o.State=="Moved"||o.State=="Crediting")VerifySaleDisk(o,role,false);
        if(o.State=="Completed")
        {
            if((string?)role["SpecialVarMap"]?[o.MovedField]!=o.Id||!o.Unequip&&(string?)role["SpecialVarMap"]?[o.PaidField]!=o.GoldProof)
                throw new InvalidDataException("完成交易的原角色收据已回退。");
            if(!o.Unequip)o.DiskShape(role,true);
        }
        var room=network.CurrentMembership;return new SaleView{AdventureKey=saveIdentity(),Room=room.RoomId,Generation=room.Generation,Sale=o,Shape=o.CurrentShape(role),CurrentGold=MarketSale.Money(role)};
    }
    private IReadOnlyDictionary<string,string> ProjectSale(ScopeRef scope,string member)
    {
        var result=new Dictionary<string,string>();if(!NetworkServer.active||!scope.Equals(Adventure)||scope.Kind!=ScopeKind.Adventure)return result;
        try{var save=WalletNative.CurrentSave();if(save!=null&&LatestSale(save,member) is {} v)result["sale"]=JsonConvert.SerializeObject(v);}
        catch(Exception e){IssueTrade(member,e.GetBaseException().Message);}return result;
    }
    private bool CurrentSale(SaleView view)=>CurrentOrderView(view.Room,view.Generation,view.AdventureKey);

    private void ReceiveSale(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(NetworkServer.active||!scope.Equals(Adventure)||!delta.TryGetValue("sale",out var raw))return;
        var v=raw==null?null:JsonConvert.DeserializeObject<SaleView>(raw);var room=network.CurrentMembership;
        if(v!=null && (v.Sale==null || v.Sale.Id!=v.Sale.Terms() || v.Sale.Player!=host.LocalPlayer.Id ||
            string.IsNullOrEmpty(v.AdventureKey) || v.Room!=room.RoomId || v.Generation!=room.Generation)) return;
        receivedSale=v;nextSale=DateTime.MinValue;Changed();
    }
    private Result<Unit> SaleAction(ScopeRef scope,string member,SaleMessage m,bool commit)
    {
        try
        {
            var save=WalletNative.CurrentSave();var role=WalletNative.HostRole(member);
            if(save==null||role==null||FightManager.Instance?.IsFake==true||!scope.Equals(Adventure)||m==null||!ValidId(m.PlayerProfile)||!ValidId(m.Intent)||m.Intent.Length>80||
                !network.CurrentMembership.Members.Contains(member)&&member!=host.LocalPlayer.Id)throw new InvalidDataException("原冒险、成员或本人资料无效。");
            var o=StoredSale(save,member);
            if(m.Action=="offer")
            {
                string intentKey="Aura.Market.SaleIntent/1/"+MarketSale.Hash(member,m.Intent);
                if(save.GameVars.TryGetValue(intentKey,out var prior))
                {
                    var old=StoredSale(save,member,prior);
                    if(old==null||old.Visit!=m.Visit||old.QuoteSignature()!=m.Quote||old.Market!=m.Market||old.Shelf!=m.Shelf||old.Profile!=m.PlayerProfile||
                        old.Physical!=m.Item||old.Action!=m.Kind)throw new InvalidDataException("同一出售意图与旧条款不同。");
                    var original=WalletNative.ReadAdventure(save).Data;
                    if(old.Player!=member||old.Save!=WalletNative.SaveId(save)||old.Intent!=m.Intent||old.Id!=prior||
                        (string?)original["GameVars"]?[intentKey]!=prior||
                        (string?)original["GameVars"]?[MarketSale.OrderPrefix+prior]!=JsonConvert.SerializeObject(old))
                        return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"原冒险尚未核到本人这笔出售的完整条款与意图索引。");
                    return Result<Unit>.Success(Unit.Value);
                }
                if(o!=null&&o.State!="Completed"&&o.State!="Cancelled"||
                    ActiveOrder(save,member) is {} buy&&buy.State!="Observed"&&buy.State!="Cancelled")throw new InvalidDataException("先等待本人上一笔交易完成。");
                if(!Current(authority)||authority!.Key!=m.Market||authority.Ticket(authority.Save)!=m.Visit||Buyback(m.Market) is not {} policy)
                    throw new InvalidDataException("原商店离场或已停止收购。");
                var shelf=Shelf(Catalog(save,m.Market),role,save);
                if(shelf.Revision!=m.Shelf)throw new InvalidDataException("货架已换版，请重新查看。");
                var found=MarketSale.Collections.SelectMany(loc=>MarketSale.Collection(role,loc).Where(c=>c?.Vars!=null&&c.InstanceID==m.Item).Select(c=>(loc,c))).Single();
                var previous=o?.Id??"";o=MarketSale.Quote(role,found.c,found.loc,m.Kind,policy);o.Previous=previous;
                if(o.QuoteSignature()!=m.Quote)throw new InvalidDataException("原物、附魔、倍率或报价已改变。");
                o.Save=WalletNative.SaveId(save);o.Market=m.Market;o.Profile=m.PlayerProfile;o.Visit=m.Visit;o.Shelf=m.Shelf;o.Intent=m.Intent;o.Id=o.Terms();
                var disk=WalletNative.ReadAdventure(save).Data;
                bool syncLevel=o.NeedsHostLevelSync(NativeSaleRole(disk,member),
                    member==host.LocalPlayer.Id&&ReferenceEquals(role,RoleTable.Instance));
                if(commit)
                {
                    save.GameVars[intentKey]=o.Id;
                    try{SaveSale(save,o,syncLevel?role:null);}catch{if((string?)WalletNative.ReadAdventure(save).Data["GameVars"]?[intentKey]!=o.Id)save.GameVars.Remove(intentKey);throw;}
                }
            }
            else
            {
                if(o==null||o.Id!=m.Order||o.Profile!=m.PlayerProfile||o.Intent!=m.Intent)throw new InvalidDataException("原出售单已经改变。");
                if(m.Action=="cancel")
                {
                    if(o.State!="Authorized"&&o.State!="Cancelled"||role.SpecialVarMap.ContainsKey(o.MovedField))throw new InvalidDataException("原物已进入结算。");
                    if(commit&&o.State!="Cancelled"){o.State="Cancelled";SaveSale(save,o);}
                }
                else if(m.Action=="moved")
                {
                    if(o.State=="Cancelled"||!role.SpecialVarMap.TryGetValue(o.MovedField,out var seal)||seal!=o.Id||
                        !o.After(role))throw new InvalidDataException("尚未收到原玩家此次出库的真实角色。");
                    if(commit&&o.State=="Authorized")
                    {
                        o.PriceBefore=role.Money;o.Multiplier=role.MoneyMultiplier;o.PriceVersion=1;
                        o.State=o.Unequip?"Completed":"Moved";SaveSale(save,o,role);
                    }
                }
                else if(m.Action=="baseline")
                {
                    if(o.State!="Moved"&&o.State!="Crediting"||m.PriceVersion!=o.PriceVersion||o.Unequip||role.SpecialVarMap.ContainsKey(o.PaidField)||!o.After(role)||role.MoneyMultiplier!=m.Rate||
                        (int)role.Money!=m.Actual||m.Actual<0)throw new InvalidDataException("正在等待原持有人的最新金币基准。");
                    if(commit&&(o.PriceBefore!=m.Actual||o.Multiplier!=m.Rate))
                    {o.PriceBefore=m.Actual;o.Multiplier=m.Rate;o.PriceVersion=checked(o.PriceVersion+1);o.State="Moved";SaveSale(save,o,role);}
                }
                else if(m.Action=="start")
                {
                    if(o.Unequip||o.State!="Moved"&&o.State!="Crediting"||m.PriceVersion!=o.PriceVersion||
                        o.PriceBefore!=m.Actual||o.Multiplier!=m.Rate||(int)role.Money!=m.Actual||role.MoneyMultiplier!=m.Rate||!o.After(role))
                        throw new InvalidDataException("原角色金币或本次报价已改变。");
                    if(commit&&o.State=="Moved"){o.State="Crediting";SaveSale(save,o,role);}
                }
                else if(m.Action=="credited")
                {
                    if(o.Unequip||o.State!="Crediting"&&o.State!="Completed"||m.PriceVersion!=o.PriceVersion||m.Primary!=o.ExpectedCredit(o.PriceBefore)||
                        m.Final<0||m.Proof!=o.Credit(m.Primary,m.Final)||!role.SpecialVarMap.TryGetValue(o.PaidField,out var paid)||paid!=m.Proof||
                        !role.SpecialVarMap.TryGetValue(o.MovedField,out var move)||move!=o.Id||!o.After(role)||(int)role.Money!=m.Actual)
                        throw new InvalidDataException("尚未收到本人的原金币及出售回执。");
                    if(commit&&o.State=="Crediting"){o.Primary=m.Primary;o.Final=m.Final;o.GoldProof=m.Proof;o.State="Completed";SaveSale(save,o,role);}
                }
                else throw new InvalidDataException("未知原实物步骤。");
            }
            if(commit){network.ProjectionsChanged();Changed();}return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception e)when(e is IOException||e is UnauthorizedAccessException)
        {Diag.For(log, "market.sale-disk")?.Write(("player", member), ("reason", e.GetBaseException()));return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"原冒险存档暂不可核对。");}
        catch(Exception e){return Result<Unit>.Failure(CoreErrorCode.Conflict,e.GetBaseException().Message);}
    }
}
