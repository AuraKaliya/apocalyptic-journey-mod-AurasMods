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
using Aura.Core.Networking.Commands;
using Aura.Core.Presentation;
using Aura.Core.State.Transactions;
using Aura.Foundation.Storage;
using Data.Save;
using Mirror;
using Newtonsoft.Json;

namespace Aura.Core.Shop;

internal sealed partial class PersonalMarketService
{
    private sealed class TradeMessage
    {
        public string Action="",Id="",Profile="",Offer="",Market="",Kind="",Expected="",Stamp="",Intent="";
        public long Revision;
        public int Slot=-1;
    }
    private sealed class PaymentView
    {
        public string Room="",Save="";
        public long Generation;
        public MarketOrder Order=null!;
        public bool OwnsAsset,HolderReady;
    }
    private IDisposable settlementView=null!;
    private INetworkActionApi tradeActions=null!;
    private PaymentView? receivedPayment;
    private MarketReceipt? tradeTicket;
    private string pendingKey="",attempt="";
    private TimeSpan pollOrders;
    private readonly MarketArrival arrival=new MarketArrival();
    private readonly Dictionary<string,TradeMessage> displayed=new Dictionary<string,TradeMessage>(StringComparer.Ordinal);
    private void AttachTrades(OperationCoordinator operations)
    {
        tradeActions=network.Bind(host);
        var action=tradeActions.RegisterNetworkAction<TradeMessage>(new NetworkActionSpec("PersonalMarketTrade",1,ScopeKind.Adventure,
            NetworkInitiator.RoomMember,"Market.CheckPersonalOrder.v1","Market.CommitPersonalOrder.v1"),c=>Handle(c.Scope,c.Player.Id,c.Payload,false),(stage,c)=>{
                var result=operations.StageNativeStep(host,stage,"market/"+c.Payload.Intent+"/"+c.Payload.Action,()=>Handle(c.Scope,c.Player.Id,c.Payload,false),()=>{
                    var actual=Handle(c.Scope,c.Player.Id,c.Payload,true);if(!actual.IsSuccess)throw new InvalidOperationException(actual.Error.Message);
                });
                return result.IsSuccess?NetworkCommandWire.TextReceipt(c.Payload.Intent):Result<string>.Failure(result.Error);
            });
        if(!action.IsSuccess)throw new InvalidOperationException(action.Error.Message);
        settlementView=RegisterMarketProjection(network,false,ProjectPayment,ReceivePayment);
        network.Ticked+=TickOrders;scopes.Released+=ClearPayment;
    }
    private void CloseTrades(){network.Ticked-=TickOrders;scopes.Released-=ClearPayment;settlementView.Dispose();}
    private void ClearPayment(ScopeRef scope)
    {
        if(scope.Kind!=ScopeKind.Adventure)return;
        arrival.Reset();
        receivedPayment=null;tradeTicket=null;confirmedOrders.Clear();displayed.Clear();pendingKey=attempt="";pollOrders=TimeSpan.MinValue;
    }
    private readonly Dictionary<string,string> confirmedOrders=new Dictionary<string,string>(StringComparer.Ordinal);
    private MarketOrder? ActiveOrder(SaveInfo save,string player)
    {
        NativeWriteReceipt.Check(save);
        string pointer=MarketOrder.Active(player),cache=WalletNative.SaveId(save)+"/"+pointer;
        save.GameVars.TryGetValue(pointer,out var id);
        string raw=id!=null && save.GameVars.TryGetValue("Aura.Market.Order/1/"+id,out var value)?value:"";
        if(!confirmedOrders.TryGetValue(cache,out var seen) || seen!=raw || id!=null && raw.Length==0)
        {
            var disk=WalletNative.ReadAdventure(save).Data["GameVars"]??throw new InvalidDataException("原冒险交易数据缺失。");
            id=(string?)disk[pointer];
            if(id==null){save.GameVars.Remove(pointer);confirmedOrders[cache]="";return null;}
            string field="Aura.Market.Order/1/"+id;
            raw=(string?)disk[field]??throw new InvalidDataException("原购买记录缺失。");
            save.GameVars[pointer]=id;save.GameVars[field]=raw;confirmedOrders[cache]=raw;
        }
        if(id==null)return null;
        var order=JsonConvert.DeserializeObject<MarketOrder>(raw);
        if(order==null || order.Schema!=1 || order.Player!=player || order.Id!=id || order.Id!=order.Terms() ||
            order.Save!=WalletNative.SaveId(save) || order.Result.Player!=player || order.Result.Key!=order.Market ||
            order.Result.Revision!=order.ShelfRevision+1)throw new InvalidDataException("原购买记录无法核对。");
        return order;
    }
    private PaymentView? Payment(string member)
    {
        var save=WalletNative.CurrentSave();if(save==null)return null;
        var order=ActiveOrder(save,member);if(order==null)return null;
        if(order.State=="Delivered")VerifyDelivered(save,order);
        var room=network.CurrentMembership;var role=WalletNative.HostRole(member);
        return new PaymentView{Order=order,Save=saveIdentity(),Room=room.RoomId,Generation=room.Generation,
            HolderReady=role!=null,
            OwnsAsset=order.HasAsset&&(order.State=="Delivered"||role!=null&&order.Holds(role,ownershipOnly:true))};
    }
    private PaymentView? CurrentPayment(string player)
    {
        var view=NetworkServer.active?Payment(player):receivedPayment;
        return view!=null && view.Order.Player==player && CurrentOrderView(view.Room,view.Generation,view.Save)?view:null;
    }

    private IReadOnlyDictionary<string,string> ProjectPayment(ScopeRef scope,string member)
    {
        var result=new Dictionary<string,string>();
        if(NetworkServer.active && scope.Kind==ScopeKind.Adventure && scope.Equals(Adventure))
        {
            try{var p=Payment(member);if(p!=null)result["active"]=JsonConvert.SerializeObject(p);}
            catch(Exception error){Log(error);}
        }
        return result;
    }
    private void ReceivePayment(ScopeRef scope,IReadOnlyDictionary<string,string?> delta)
    {
        if(NetworkServer.active || !scope.Equals(Adventure) || !delta.TryGetValue("active",out var raw))return;
        var p=raw==null?null:JsonConvert.DeserializeObject<PaymentView>(raw);
        var room=network.CurrentMembership;
        if(p!=null && (p.Order==null || p.Order.Id!=p.Order.Terms() || p.Order.Player!=host.LocalPlayer.Id ||
            p.Room!=room.RoomId || p.Generation!=room.Generation))return;
        receivedPayment=p;pollOrders=TimeSpan.MinValue;Changed();
    }
    private static void PersistOrder(SaveInfo save,MarketOrder order,Action? apply=null,Action? rollback=null,bool includeShelf=false)
    {
        string active=MarketOrder.Active(order.Player),key="Aura.Market.Order/1/"+order.Id;
        string serialized=JsonConvert.SerializeObject(order);
        var fields=includeShelf?new[]{(active,order.Id),(key,serialized),(order.Result.Storage,JsonConvert.SerializeObject(order.Result))}:
            new[]{(active,order.Id),(key,serialized)};
        NativeWriteReceipt.Commit(save,()=>apply?.Invoke(),()=>rollback?.Invoke(),fields);
        var vars=WalletNative.ReadAdventure(save).Data["GameVars"];
        if((string?)vars?[key]!=serialized||(string?)vars?[active]!=order.Id)
            throw new InvalidDataException("原冒险尚未证实该交易状态。");
    }
    private static MarketOrder? FindIntent(SaveInfo save,string player,string intent)
    {
        var orders=save.GameVars.Where(p=>p.Key.StartsWith("Aura.Market.Order/1/",StringComparison.Ordinal))
            .Select(p=>JsonConvert.DeserializeObject<MarketOrder>(p.Value))
            .Where(o=>o!=null && o.Player==player && o.Intent==intent).ToArray();
        if(orders.Length==0)return null;
        var one=orders.Length==1?orders[0]:null;
        if(one==null || one.Id!=one.Terms() || one.Save!=WalletNative.SaveId(save) ||
            (string?)WalletNative.ReadAdventure(save).Data["GameVars"]?["Aura.Market.Order/1/"+one.Id]!=JsonConvert.SerializeObject(one))
            throw new InvalidDataException("同一玩家的原意图与存档凭据不一致。");
        return one;
    }
    private Result<Unit> Handle(ScopeRef scope,string member,TradeMessage input,bool write)
    {
        try
        {
            var save=WalletNative.CurrentSave();var role=WalletNative.HostRole(member);
            if(save==null || role==null || !scope.Equals(Adventure) || save.roleTable?.ContainsKey(member)!=true ||
                input==null || !ValidId(input.Profile) || !ValidId(input.Intent) || !network.CurrentMembership.Members.Contains(member) &&
                member!=host.LocalPlayer.Id)throw new InvalidDataException("原冒险或实际连接的付款人不可用。");
            var old=ActiveOrder(save,member);
            if(input.Action=="quote")
            {
                var previous=FindIntent(save,member,input.Intent);
                if(previous!=null)
                {
                    if(previous.Profile!=input.Profile || previous.Kind!=input.Kind || previous.Slot!=input.Slot ||
                        previous.ShelfRevision!=input.Revision || previous.Market!=input.Market || previous.Node!=input.Offer ||
                        previous.Definition!=input.Expected)
                        throw new InvalidDataException("同一原意图已经用于另一张报价。");
                    return Result<Unit>.Success(Unit.Value);
                }
                if(old!=null && old.State!="Observed" && old.State!="Cancelled"||SalePending(save,member))throw new InvalidDataException("本人上一笔原交易正在核对。");
                if(!Current(authority) || authority!.Key!=input.Market || input.Offer!=authority.Ticket(authority.Save))
                    throw new InvalidDataException("原商店访问已经结束。");
                var c=Catalog(save,authority.Key);var shelf=Shelf(c,role,save);
                if(shelf.Revision!=input.Revision)throw new InvalidDataException("报价对应的货架已经变化。");
                var o=new MarketOrder{Save=c.Save,Market=c.Key,Player=member,Profile=input.Profile,Node=input.Offer,Kind=input.Kind,
                    Slot=input.Slot,ShelfRevision=shelf.Revision,Intent=input.Intent,Result=shelf};
                if(input.Kind=="refresh")
                {
                    if(input.Slot!=-1 || input.Expected!="" || !c.Cards.Any(id=>RowExists(DataType.Card,id)) &&
                        !c.Relics.Any(id=>RowExists(DataType.Relic,id) && !MarketShelf.HasRelic(role,id)))throw new InvalidDataException("没有可刷新的原商品。");
                    o.Price=c.RefreshPrice;if(write)shelf.Draw(c,role,true);
                }
                else
                {
                    if(input.Kind!="card" && input.Kind!="relic" || input.Slot<0 || input.Slot>=c.Slots)throw new InvalidDataException("原商品槽无效。");
                    bool card=input.Kind=="card";o.Price=card?c.CardPrice:c.RelicPrice;
                    o.Definition=card?shelf.Cards[input.Slot]:shelf.Relics[input.Slot];
                    if(o.Definition.Length==0 || o.Definition!=input.Expected || (card?shelf.Sold[input.Slot]:shelf.RelicUsed))
                        throw new InvalidDataException("原商品已售罄或报价已更换。");
                    o.CheckSpace(role);MarketOrder.DefinitionSource(o.Type,o.Definition,marketSource);
                    if(write)o.FreezeItem(marketSource);
                    if(card)shelf.Sold[input.Slot]=true;else shelf.RelicUsed=true;
                }
                if(write){shelf.Revision=checked(shelf.Revision+1);o.Id=o.Terms();PersistOrder(save,o);}
            }
            else
            {
                if(old==null || input.Id!=old.Id || input.Profile!=old.Profile || input.Intent!=old.Intent)throw new InvalidDataException("回执对应另一笔交易。");
                if(input.Action is "insufficient" or "withdrawn" or "no-space")
                {
                    if(old.State!="AwaitingTruth" && old.State!="Cancelled")throw new InvalidDataException("本单已确认扣款。");
                    if(write && old.State!="Cancelled")
                    {
                        old.State="Cancelled";
                        old.Reason=input.Action switch
                        {
                            "withdrawn"=>"商品已下架或变更，未扣真理。",
                            "no-space"=>"无法收下这件商品，未扣真理。",
                            _=>"个人真理不足，原货架保留。"
                        };
                        PersistOrder(save,old);
                    }
                }
                else if(input.Action=="paid")
                {
                    if(!old.ReadStamp(input.Stamp,out int before,out int after) || old.State=="Cancelled")throw new InvalidDataException("真理实扣凭据与原报价不符。");
                    if(old.Proof.Length>0 && old.Proof!=input.Stamp)throw new InvalidDataException("原真理回执已按另一项实值登记。");
                    if(old.State=="AwaitingTruth" && write)
                    {
                        old.Proof=input.Stamp;old.TruthBefore=before;old.TruthAfter=after;old.State="Paid";PersistOrder(save,old);
                    }
                }
                else if(input.Action=="received")
                {
                    if(old.State!="Delivered" && old.State!="Observed")throw new InvalidDataException("等待原商店实物及货架保存。");
                    if(old.State=="Delivered")
                    {
                        if(!old.Acquired(role)||old.DeliverySlot(role)!=input.Expected||
                            !role.SpecialVarMap.TryGetValue(old.Field,out var receipt)||receipt!=old.Id)
                            throw new InvalidDataException("正在同步本人收货位置。");
                        if(write)
                        {
                            if(old.Kind=="relic")
                            {
                                // Keep the order pending until the final equipment slot is on disk.
                                // Failed writes and failed readbacks can repeat this step safely.
                                var previous=save.roleTable[member];
                                PersistOrder(save,old,()=>GameSaveManager.UpdateRoles(role),()=>save.roleTable[member]=previous);
                            }
                            old.Observe(()=>VerifyDelivered(save,old,input.Expected,true));
                            PersistOrder(save,old);
                        }
                    }
                }
                else throw new InvalidDataException("未知商店回执。");
            }
            if(write){network.ProjectionsChanged();Changed();}
            return Result<Unit>.Success(Unit.Value);
        }
        catch(Exception error){return Result<Unit>.Failure(CoreErrorCode.Conflict,error.GetBaseException().Message);}
    }
    internal bool AcceptRole(RoleTable incoming,string? sender)
    {
        if(!NetworkServer.active || incoming?.SpecialVarMap==null)return true;
        var save=WalletNative.CurrentSave();if(save?.GameVars==null)return true;
        if(!AllowSaleUpload(save,incoming,sender))return false;
        string prefix="Aura.Market.Order/1/";
        if(!save.GameVars.Keys.Any(key=>key.StartsWith(prefix,StringComparison.Ordinal)))return true;
        if(sender!=null && sender!=incoming.Id)return false;
        if(!save.roleTable.TryGetValue(incoming.Id,out var saved) || ReferenceEquals(incoming,saved))return true;
        try
        {
            NativeWriteReceipt.Check(save);
            foreach(var entry in save.GameVars.Where(p=>p.Key.StartsWith(prefix,StringComparison.Ordinal)))
            {
                var order=JsonConvert.DeserializeObject<MarketOrder>(entry.Value);
                if(order==null || order.Player!=incoming.Id || order.State!="Delivered" && order.State!="Observed")continue;
                if(order.Id!=order.Terms() || order.Save!=WalletNative.SaveId(save) || entry.Key!=prefix+order.Id)
                    throw new InvalidDataException("房主原交易历史损坏。");
                order.PreserveDelivery(saved,incoming);
            }
            return true;
        }
        catch(Exception error){IssueTrade(incoming.Id,error.GetBaseException().Message);return false;}
    }
    private bool RowExists(DataType type,string id)=>GameConfigManager.Instance.AllowedRow(type,id)!=null;

    private void Deliver(SaveInfo save,RoleTable role,MarketOrder order)
    {
        var shelf=Shelf(Catalog(save,order.Market),role,save);
        if(shelf.Revision!=order.ShelfRevision || order.State!="Paid" && order.State!="Delivering" && order.State!="NeedsReview" || order.Id!=order.Terms())
            throw new InvalidDataException("原货架修订或交易状态无法核对。");
        var original=WalletNative.ReadAdventure(save).Data["roleTable"]?[role.Id]??throw new InvalidDataException("缺少本人原存档。");
        bool retried=order.RetriedEquipment(role,marketSource);
        if(order.State=="Paid")
        {
            if(order.HasAsset)
            {
                if(order.Holds(role) || order.OnDisk(original))throw new InvalidDataException("原商品编号在预留前已存在。");
                order.CheckSpace(role);
                if(MarketOrder.DefinitionSource(order.Type,order.Definition,marketSource)!=order.Source)
                    throw new InvalidDataException("等待已付款商品的原版本。");
            }
            order.State="Delivering";PersistOrder(save,order);
        }
        bool reconcileOnly=order.State=="NeedsReview";
        if(reconcileOnly && (!order.HasAsset || !order.InReserve(role) || !order.OnDisk(original)))return;
        if(order.HasAsset)
        {
            if(order.OnDisk(original,recoveringEquipment:retried) && !retried && !order.InReserve(role))throw new InvalidDataException("原档已有该实物，等待原角色恢复。");
            try
            {
                if(!reconcileOnly && !order.Holds(role))
                {
                    if(order.Kind=="relic"&&ReferenceEquals(role,RoleTable.Instance))role.Listen();
                    order.Grant(role,false,marketSource);
                }
                if(!retried&&!order.InReserve(role))throw new UncertainMarketDelivery();
            }
            catch(UncertainMarketDelivery error)
            {
                order.State="NeedsReview";order.Reason=error.Message;PersistOrder(save,order);
                network.ProjectionsChanged();throw;
            }
        }
        var oldRole=save.roleTable[role.Id];
        if(role.SpecialVarMap.TryGetValue(order.Field,out var stamp) && stamp!=order.Id)
            throw new InvalidDataException("另一项原角色收据使用了该商品身份。");
        order.ReservedForOwner=order.Kind=="relic"&&!ReferenceEquals(role,RoleTable.Instance)&&!order.Acquired(role);
        order.State="Delivered";
        PersistOrder(save,order,()=>{
            role.SpecialVarMap[order.Field]=order.Id;
            GameSaveManager.UpdateRoles(role);
            if(!save.roleTable.TryGetValue(role.Id,out var saved)||!ReferenceEquals(saved,role)||
                !saved.SpecialVarMap.TryGetValue(order.Field,out var proof)||proof!=order.Id)
                throw new InvalidDataException("原生角色尚未确认收货。");
        },()=>{
            if(role.SpecialVarMap.TryGetValue(order.Field,out var held)&&held==order.Id)
            {if(stamp==null)role.SpecialVarMap.Remove(order.Field);else role.SpecialVarMap[order.Field]=stamp;}
            if(save.roleTable.TryGetValue(role.Id,out var saved)&&ReferenceEquals(saved,role))save.roleTable[role.Id]=oldRole;
        },includeShelf:true);
        VerifyDelivered(save,order,retried?"relicList":order.HasAsset?order.Reserve:null);
        network.ProjectionsChanged();Changed();
    }
    private static void VerifyDelivered(SaveInfo save,MarketOrder order,string? slot=null,bool requireAcquisition=false)
    {
        var disk=WalletNative.ReadAdventure(save).Data;
        var role=disk["roleTable"]?[order.Player]??throw new InvalidDataException("原存档缺少收货的玩家。");
        if((string?)disk["GameVars"]?["Aura.Market.Order/1/"+order.Id]!=JsonConvert.SerializeObject(order) ||
            (string?)disk["GameVars"]?[order.Result.Storage]!=JsonConvert.SerializeObject(order.Result) ||
            (string?)role["SpecialVarMap"]?[order.Field]!=order.Id || order.HasAsset && !order.OnDisk(role,slot)||
            requireAcquisition&&!order.AcquiredOnDisk(role))
            throw new InvalidDataException("原存档中的订单、货架、角色收据和实物尚未全部一致。");
    }
    private void TickOrders()
    {
        if(RuntimeClock.Elapsed<pollOrders || Adventure.Kind!=ScopeKind.Adventure || !host.HasLocalPlayer)return;
        pollOrders=RuntimeClock.AfterSeconds(.65);
        try
        {
            if(WalletNative.CurrentSave() is SaveInfo save && save.roleTable!=null)
            {
                foreach(var member in save.roleTable.Keys.ToArray())
                {
                    var pending=ActiveOrder(save,member);
                    if(pending!=null && (pending.State=="Paid" || pending.State=="Delivering" || pending.State=="NeedsReview") && WalletNative.HostRole(member) is RoleTable original)
                    {
                        try{Deliver(save,original,pending);}
                        catch(Exception err){IssueTrade(member,err.GetBaseException().Message);}
                    }
                }
            }
            if(!NetworkServer.active&&tradeTicket is {} submitted)RecoverMarketProjection(submitted);
            string actor=host.LocalPlayer.Id;
            var view=CurrentPayment(actor);
            var role=RoleTable.Instance;var profile=GameRuntimeData.Instance;
            if(view==null || role?.Id!=actor || profile?.PlayerId!=view.Order.Profile)return;
            var o=view.Order;
            if(o.State=="AwaitingTruth")
            {
                var refusal=new MarketDecline(saleRoot,o);
                string declined="insufficient";
                bool CanStart()
                {
                    // ProfileTruthDebit calls this only after proving that neither the profile
                    // nor its saved copy has a debit. Sealed orders keep their original receipt.
                    var prior=refusal.Read();
                    if(prior!=""){declined=prior;return false;}
                    if(!o.HasAsset)return true;
                    var game=GameConfigManager.Instance;
                    if(game==null||game.isLoading||game.GetTable(o.Type)==null)
                        throw new InvalidDataException("商品正在载入，尚未扣款。");
                    if(game.AllowedRow(o.Type,o.Definition)==null||
                        MarketOrder.DefinitionSource(o.Type,o.Definition,marketSource)!=o.Source)
                    {declined="withdrawn";return false;}
                    try{o.CheckSpace(role);}
                    catch(InvalidDataException){declined="no-space";return false;}
                    return true;
                }
                string stamp=o.Debit(profile,CanStart);
                SendTrade(new TradeMessage{Action=stamp.Length==0?refusal.Keep(declined):"paid",Id=o.Id,Profile=o.Profile,Stamp=stamp,Intent=o.Intent});
            }
            else if(o.State=="Delivered" || o.State=="Observed")
            {
                bool stamped=role.SpecialVarMap.TryGetValue(o.Field,out var mark);
                if(stamped&&mark!=o.Id)throw new InvalidDataException("本人实物或收货凭据不一致。");
                bool pending=o.State=="Delivered";
                if(!pending&&stamped){arrival.Reset();return;}
                if(!view.HolderReady)return;
                bool added=false;
                if(o.MayRestore(view.OwnsAsset,stamped)&&!o.Holds(role,ownershipOnly:true))
                {
                    if(o.Kind=="relic")role.Listen();
                    added=o.Grant(role,true,marketSource)!=null;
                    inventoryChanged=true;
                }
                if(pending&&o.Kind=="relic"&&!o.Acquired(role))
                    added|=o.CompleteReservation(role,marketSource);
                // A newly delivered relic can be moved by RoleTable.Listen one frame later.
                // A restored RoleTable starts its own wait even for the same purchase.
                if(o.Kind=="relic"&&(pending||added||arrival.Same(o.Id))&&
                   !arrival.Ready(o.Id,role,UnityEngine.Time.frameCount,added))return;
                string slot=pending?o.DeliverySlot(role):"";
                if(!stamped)role.SpecialVarMap[o.Field]=o.Id;
                if(!pending)
                {
                    if(NetworkClient.active&&!NetworkServer.active)PlayerManager.Instance.CmdSyncRoleTable(role);
                    arrival.Reset();
                }
                else
                {
                    if(NetworkClient.active&&!NetworkServer.active)PlayerManager.Instance.CmdSyncRoleTable(role);
                    var result=SendTrade(new TradeMessage{Action="received",Id=o.Id,Profile=o.Profile,Intent=o.Intent,Expected=slot});
                    if(!result.IsSuccess)IssueTrade(actor,result.Error.Message);
                }
            }
        }
        catch(Exception error){IssueTrade(host.LocalPlayer.Id,error.GetBaseException().Message);}
    }
    private void IssueTrade(string member,string reason)
    {
        Diag.For(log, "market.order-pending")?.Write(("player", member), ("reason", reason));
        if(member!=local?.Player||detail==reason)return;
        detail=reason;Changed();
    }
    private Result<Unit> SendTrade(TradeMessage input)
    {
        if(NetworkServer.active)
        {
            var applied=Handle(Adventure,host.LocalPlayer.Id,input,true);
            if(!applied.IsSuccess)IssueTrade(host.LocalPlayer.Id,applied.Error.Message);
            return applied;
        }
        return SubmitMarket("Core/PersonalMarketTrade","market/",input,input.Profile,input.Intent,input.Action,0,
            AtomicFileStore.Key(JsonConvert.SerializeObject(input)),ref tradeTicket,ref pendingKey,ref attempt);
    }

    // A committed command and its member projection travel separately. An empty
    // replacement must also clear the previous order for this member.
    internal const string PaymentChannel="Shop.PersonalMarketPayment.v1",SaleChannel="Shop.OriginalSale.v1";
    internal static IDisposable RegisterMarketProjection(NetworkActionService service,bool sale,
        Func<ScopeRef,string,IReadOnlyDictionary<string,string>> project,Action<ScopeRef,IReadOnlyDictionary<string,string?>> receive)
    {
        string field=sale?"sale":"active";
        return service.RegisterMemberProjection(sale?SaleChannel:PaymentChannel,project,receive,
            replace:(scope,rows)=>receive(scope,rows.ContainsKey(field)?rows:new Dictionary<string,string?>{{field,null}}));
    }

    internal sealed class MarketReceipt
    {
        private readonly ScopeRef adventure;
        private readonly string save,profile,intent;
        private readonly NetworkReceiptPoll poll;
        private readonly string step;
        private readonly long priceVersion;
        private TimeSpan nextProjection;
        private int delay=1;
        internal bool Sale {get;}
        internal bool Observed {get;private set;}
        internal string Intent=>intent;

        internal MarketReceipt(NetworkTicket ticket,NetworkMembership room,ScopeRef adventure,string save,string profile,string intent,TimeSpan now,
            bool sale,string step,long priceVersion)
        {
            this.adventure=adventure;this.save=save;this.profile=profile;this.intent=intent;
            poll=new NetworkReceiptPoll(ticket,room,now);
            Sale=sale;this.step=step;this.priceVersion=priceVersion;nextProjection=now+TimeSpan.FromSeconds(delay);
        }
        internal bool Matches(NetworkMembership room,ScopeRef scope,string currentSave,string? owner,string currentIntent)=>
            scope.Kind==ScopeKind.Adventure&&adventure.Equals(scope)&&save.Length!=0&&currentSave==save&&
            profile==owner&&intent==currentIntent&&poll.SameParties(room);
        internal Result<NetworkActionReceipt> Read(INetworkActionApi api,NetworkMembership room)=>
            poll.Read(api,room,allowRosterChange:true);
        internal void Observe(string owner,string orderIntent,string state,long version)
        {
            if(profile!=owner||intent!=orderIntent)return;
            Observed|=step switch
            {
                "quote" or "offer"=>true,
                "paid"=>state!="AwaitingTruth",
                "received"=>state=="Observed",
                "moved"=>state!="Authorized",
                "baseline"=>version>priceVersion,
                "start"=>state is "Crediting" or "Completed"||version>priceVersion,
                "credited"=>state=="Completed",
                _=>state=="Cancelled"
            };
        }
        internal void Recover(NetworkActionService service,INetworkActionApi api,TimeSpan now)
        {
            if(Observed||now<nextProjection||!poll.SameParties(service.CurrentMembership))return;
            var result=Read(api,service.CurrentMembership);
            if(!result.IsSuccess||result.Value.Status!=OperationStatus.Committed||Observed||!poll.SameParties(service.CurrentMembership))return;
            delay=Math.Min(8,delay*2);
            nextProjection=now+TimeSpan.FromSeconds(delay);
            service.RequestProjection(Sale?SaleChannel:PaymentChannel,adventure);
        }
    }
    private void RecoverMarketProjection(MarketReceipt ticket)
    {
        if(ticket.Observed||!CurrentReceipt(ticket,ticket.Intent))return;
        if(ticket.Sale)
        {
            if(receivedSale is {} v&&CurrentSale(v)&&v.Sale.Player==host.LocalPlayer.Id)
                ticket.Observe(v.Sale.Profile,v.Sale.Intent,v.Sale.State,v.Sale.PriceVersion);
        }
        else if(CurrentPayment(host.LocalPlayer.Id) is {} view)
            ticket.Observe(view.Order.Profile,view.Order.Intent,view.Order.State,0);
        ticket.Recover(network,tradeActions,RuntimeClock.Elapsed);
    }
    private bool CurrentReceipt(MarketReceipt receipt,string intent)=>host.HasLocalPlayer&&
        host.LocalPlayer.Id==network.CurrentMembership.LocalMember&&RoleTable.Instance?.Id==host.LocalPlayer.Id&&
        receipt.Matches(network.CurrentMembership,Adventure,saveIdentity(),GameRuntimeData.Instance?.PlayerId,intent);

    private Result<Unit> SubmitMarket<T>(string command,string prefix,T input,string profile,string intent,string step,long priceVersion,string key,
        ref MarketReceipt? ticket,ref string lastKey,ref string suffix)
    {
        var room=network.CurrentMembership;var scope=Adventure;string save=saveIdentity();
        if(!room.Connected||!host.HasLocalPlayer||room.LocalMember!=host.LocalPlayer.Id||RoleTable.Instance?.Id!=room.LocalMember||
            scope.Kind!=ScopeKind.Adventure||string.IsNullOrEmpty(save)||string.IsNullOrEmpty(profile)||GameRuntimeData.Instance?.PlayerId!=profile)
            return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"等待本人和原冒险恢复后核对交易。");
        if(key!=lastKey){lastKey=key;ticket=null;suffix="";}
        if(ticket is {} original)
        {
            if(!original.Matches(room,scope,save,profile,intent))
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"交易回执属于另一房间或原冒险。");
            var state=original.Read(tradeActions,room);
            if(state.IsSuccess&&state.Value.Status==OperationStatus.Committed)RecoverMarketProjection(original);
            // An unanswered query is never permission to retry a purchase or sale.
            if(!state.IsSuccess||state.Value.Status is OperationStatus.Accepted or OperationStatus.Committed)
                return Result<Unit>.Success(Unit.Value);
            if(state.Value.Status!=OperationStatus.Rejected)
                return Result<Unit>.Failure(CoreErrorCode.NeedsReconciliation,"交易结果待核对，已保留原单。");
            IssueTrade(room.LocalMember,state.Value.Error?.Message??"房主未接受原交易。");
            if(!ReferenceEquals(ticket,original)||!CurrentReceipt(original,intent)||room.Generation!=network.CurrentMembership.Generation)
                return Result<Unit>.Failure(CoreErrorCode.ScopeClosed,"等待原冒险的最新交易状态。");
            ticket=null;suffix=Guid.NewGuid().ToString("N");
        }
        var sent=tradeActions.SubmitNetworkAction(new NetworkActionRequest<T>(command,1,scope,prefix+key+suffix,input));
        if(!sent.IsSuccess)return Result<Unit>.Failure(sent.Error);
        ticket=new MarketReceipt(sent.Value,room,scope,save,profile,intent,RuntimeClock.Elapsed,input is SaleMessage,step,priceVersion);
        return Result<Unit>.Success(Unit.Value);
    }
    private int stockPage;
    private void ShowTrades(Visit visit,Offer offer,PaymentView? pay,MarketPage page)
    {
        var shelf=offer.Shelf;var c=offer.Catalog;
        if(pay!=null&&(pay.Order.State!="Observed"&&pay.Order.State!="Cancelled"||
            pay.Order.Node==offer.Visit&&pay.Order.Intent==receiptIntent&&page.Status.Length==0))
        {
            if(pay.Order.State=="Observed"&&pay.Order.HasAsset)
            {
                page.Received="held/"+pay.Order.Instance;
                var delivered=page.Backpack.Find(x=>x.Identity==page.Received);
                page.Status=delivered==null?"已购买，正在核对收货位置":
                    delivered.Name+(delivered.Section==MarketPage.Equipment?" 已装备":" 已放入"+delivered.Location);
                if(delivered==null)page.Received="";
            }
            else page.Status=pay.Order.State switch
            {
                "AwaitingTruth"=>"正在支付真理…","Paid" or "Delivering" or "Delivered"=>"正在更新货架…",
                "Observed"=>pay.Order.Kind=="refresh"?"货架已刷新":"购买成功",
                "Cancelled"=>pay.Order.Reason,_=>"正在核对交易…"
            };
        }
        page.StockTotal=MarketPage.PageCount(c.Slots,MarketPage.Columns);
        stockPage=Math.Clamp(stockPage,0,page.StockTotal-1);page.StockNumber=stockPage+1;
        if(stockPage>0)page.PrevStock=page.Command("PrevStock","上一页");
        if(page.StockNumber<page.StockTotal)page.NextStock=page.Command("NextStock","下一页");
        page.RelicUsed=shelf.RelicUsed;
        MarketPage.CommandSpec Add(string kind,int slot,string def,string name,bool enabled,string accessibleName)
        {
            string key="Buy"+AtomicFileStore.Key(visit.Lease+"/"+shelf.Revision+"/"+kind+"/"+slot+"/"+def);
            enabled&=!page.Busy&&page.Confirm==null;
            if(enabled)
                displayed[key]=new TradeMessage{Action="quote",Kind=kind,Slot=slot,Expected=def,Market=c.Key,Revision=shelf.Revision,
                    Offer=offer.Visit,Profile=GameRuntimeData.Instance.PlayerId,Intent=MarketSale.Hash(key,pay?.Order.Id??"")};
            return page.Command(key,name,enabled,accessibleName);
        }
        for(int i=stockPage*MarketPage.Columns;i<Math.Min(c.Slots,page.StockNumber*MarketPage.Columns);i++)
        {
            void Product(DataType type,string id,int price,bool bought)
            {
                bool card=type==DataType.Card;
                var lot=Lot(type,id);
                lot.Identity="offer/"+shelf.Revision+"/"+type+"/"+i;
                bool present=id.Length>0&&RowExists(type,id);
                string state=!present?"已下架":bought?(card?"已购":"本局已购"):
                    !card&&MarketShelf.HasRelic(RoleTable.Instance,id)?"已拥有":
                    card&&RoleTable.Instance.UnCardList.Count>=RoleTable.Instance.MaxAlCardCount?"备用牌已满":"";
                lot.Issue=state;
                lot.HasPrice=state.Length==0;
                lot.Short=lot.HasPrice&&page.Payment.Amount<price;
                if(lot.Short)lot.Issue="真理不足";
                lot.Price=Add(card?"card":"relic",i,id,state.Length>0?state:price.ToString(),
                    lot.HasPrice&&!lot.Short,lot.Name+"　"+(lot.HasPrice?price+" "+page.Payment.Name:state));
                lot.Location=(card?"卡牌":"遗物")+" · "+(state.Length>0?state:price+" "+page.Payment.Name)+(lot.Short?"（余额不足）":"");
                (card?page.Cards:page.Relics).Add(lot);
            }
            Product(DataType.Card,shelf.Cards[i],c.CardPrice,shelf.Sold[i]);
            Product(DataType.Relic,shelf.Relics[i],c.RelicPrice,shelf.RelicUsed);
        }
        page.Short=page.Payment.Amount<c.RefreshPrice;
        page.Refresh=Add("refresh",-1,"","刷新  "+c.RefreshPrice,!page.Short,"刷新货架　"+c.RefreshPrice+" "+page.Payment.Name);
    }
    private Result<Unit> ClickTrade(Visit visit,string key)
    {
        if(!displayed.TryGetValue(key,out var message) || !CurrentCustomer(visit,message.Profile) ||
            Visible(visit) is not Offer offer || message.Offer!=offer.Visit ||
            message.Revision!=offer.Shelf.Revision)return Result<Unit>.Failure(CoreErrorCode.StaleRevision,"该货架报价已过期。");
        detail="";receiptIntent=message.Intent;
        var result=SendTrade(message);
        return TrackReceipt(visit,result,tradeTicket);
    }
}
