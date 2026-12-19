using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Aura.Core.Adventure.Wallets;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Networking;
using Aura.Core.Api.Operations;
using Aura.Foundation.Storage;
using Data.Save;
using Mirror;
using Newtonsoft.Json;

namespace Aura.Core.Shop;

internal sealed partial class PersonalMarketService
{
    private sealed class OwnerSale
    {
        public int Format=1,Before=-1,Multiplier,Primary=-1,Final=-1;
        public string Id="",Save="",Player="",Profile="";
        public bool MoveStarted,Removed,PlacementStarted,Moved,CreditStarted,Cancelled;
        public SortedDictionary<string,string> Vars=new(StringComparer.Ordinal),Data=new(StringComparer.Ordinal);
        public string Proof="",ListenerError="";
    }
    private string SaleFile(MarketSale o)=>Path.Combine(saleRoot,MarketSale.Hash(o.Save,o.Player,o.Profile).Substring(0,18),o.Id.Substring(0,24)+".json");
    private OwnerSale ReadLocal(MarketSale o)
    {
        OwnerSale? state;
        try{state=JsonConvert.DeserializeObject<OwnerSale>(AtomicFileStore.ReadUtf8(File.ReadAllBytes(SaleFile(o))));}
        catch(FileNotFoundException){return New();}
        catch(DirectoryNotFoundException){return New();}
        if(state==null||state.Format!=1||state.Id!=o.Id||state.Save!=o.Save||state.Profile!=o.Profile||state.Player!=o.Player||
            state.Moved&&!state.MoveStarted||state.CreditStarted&&!state.Moved||state.Primary>=0&&!state.CreditStarted||
            state.Final>=0&&(state.Primary<0||state.Proof!=o.Credit(state.Primary,state.Final)))throw new InvalidDataException("本机出售原件无法解析。");
        return state;
        OwnerSale New()=>new OwnerSale{Id=o.Id,Save=o.Save,Player=o.Player,Profile=o.Profile};
    }
    private void StoreLocal(MarketSale o,OwnerSale s)=>AtomicFileStore.Write(SaleFile(o),AtomicFileStore.Utf8(JsonConvert.SerializeObject(s)));
    private static void UploadSaleRole(RoleTable role)
    {
        if(NetworkServer.active)GameSaveManager.UpdateRoles(role);
        else if(NetworkClient.active&&PlayerManager.Instance!=null)PlayerManager.Instance.CmdSyncRoleTable(role);
    }
    // Only skip idle recovery polling. New quotes and projections always verify the native save.
    private (SaveInfo Save,RoleTable Owner,MarketSale Order,string Raw)? settledSale;
    private void PollSales()
    {
        if(DateTime.UtcNow<nextSale||!host.HasLocalPlayer||Adventure.Kind!=ScopeKind.Adventure)return;
        nextSale=DateTime.UtcNow.AddSeconds(.65);
        try
        {
            string member=host.LocalPlayer.Id;
            if(RoleTable.Instance is not RoleTable role||role.Id!=member||FightManager.Instance?.IsFake==true)return;
            var save=WalletNative.CurrentSave();
            if(save!=null&&settledSale is {} cached&&ReferenceEquals(cached.Save,save)&&ReferenceEquals(cached.Owner,role)&&
                cached.Order.Player==member&&cached.Order.Profile==GameRuntimeData.Instance?.PlayerId&&
                save.GameVars.TryGetValue(MarketSale.Pointer(member),out var id)&&id==cached.Order.Id&&
                save.GameVars.TryGetValue(MarketSale.OrderPrefix+id,out var raw)&&raw==cached.Raw&&
                cached.Order.OwnerSettled(role.SpecialVarMap))return;
            settledSale=null;
            var view=save!=null?LatestSale(save,member):receivedSale;
            if(view==null||!CurrentSale(view)||view.Sale.Player!=member||view.Sale.Profile!=GameRuntimeData.Instance?.PlayerId)return;
            var o=view.Sale;
            if(o.OwnerSettled(role.SpecialVarMap))
            {
                if(save!=null)settledSale=(save,role,o,JsonConvert.SerializeObject(o));
                return;
            }
            string path=SaleFile(o);Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            using var writable=new FileStream(Path.ChangeExtension(path,".lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
            var journal=ReadLocal(o);
            if(o.State=="Authorized")
            {
                if(journal.Cancelled){Report("cancel");return;}
                if(!journal.MoveStarted)
                {
                    // A restored role can be published before its original inventory arrives.
                    // Only judge the quote against the same item and slot the host still holds.
                    if(o.CurrentShape(role)!=view.Shape)
                    {
                        IssueTrade(member,"等待本人库存与房主保存的原物、栏位及附魔一致。");
                        return;
                    }
                    DataConfig item;
                    try
                    {
                        item=o.Before(role);
                        if(role.MoneyMultiplier!=o.QuotedMultiplier ||
                            WalletNative.MoneyAfter(role.Money,o.BaseGold,role.MoneyMultiplier)-(int)role.Money!=o.QuotedGain)
                            throw new InvalidDataException("本人的倍率或余额改变，原报价已失效。");
                    }
                    catch(InvalidDataException error)
                    {
                        Diag.For(log, "market.sale-cancelled")?.Write(("player", member), ("operation", o.Id), ("reason", error));
                        journal.Cancelled=true;StoreLocal(o,journal);Report("cancel");return;
                    }
                    journal.Vars=new SortedDictionary<string,string>(item.Vars,StringComparer.Ordinal);
                    journal.Data=new SortedDictionary<string,string>(item.data,StringComparer.Ordinal);journal.MoveStarted=true;StoreLocal(o,journal);
                    bool AlreadyPlaced()=>o.Unequip&&role.WithoutArmedRelicList.Contains(item)&&o.After(role);
                    try{MarketSale.Collection(role,o.Location).Remove(item);}
                    catch(Exception error)when(o.RemovedFromOwner(role)||AlreadyPlaced()){Diag.For(log, "market.removed-listener")?.Write(("operation", o.Id), ("reason", error.GetBaseException()));}
                    if(!o.RemovedFromOwner(role)&&!AlreadyPlaced())throw new InvalidDataException("原移出回调后物件并未处于预期位置。");
                    journal.Removed=true;StoreLocal(o,journal);
                    if(AlreadyPlaced()){journal.PlacementStarted=true;journal.Moved=true;StoreLocal(o,journal);}
                    else FinishMove(o,journal,role,item);
                }
                else if(!journal.Moved)
                {
                    if(role.SpecialVarMap.TryGetValue(o.MovedField,out var seal)&&seal==o.Id&&o.After(role))
                    {journal.Removed=true;journal.PlacementStarted=true;journal.Moved=true;StoreLocal(o,journal);}
                    else if(journal.Removed)
                    {
                        if(journal.PlacementStarted&&o.After(role)){journal.Moved=true;StoreLocal(o,journal);}
                        else
                        {
                            if(journal.PlacementStarted)throw new InvalidDataException("已进入原入仓或附魔移出步骤，等待原目的栏实值。");
                            var item=o.DetachMirroredOriginal(role)??o.RebuildOriginal(journal.Vars,journal.Data);
                            FinishMove(o,journal,role,item);
                        }
                    }
                    else throw new InvalidDataException("原出库调用已进入，保留原单等待实际移出凭据。");
                }
                if(!o.After(role))o.RestoreMoved(role);
                role.SpecialVarMap[o.MovedField]=o.Id;UploadSaleRole(role);Report("moved");return;
            }
            bool moved=role.SpecialVarMap.TryGetValue(o.MovedField,out var actual)&&actual==o.Id;
            if(!moved)
            {
                if(o.CurrentShape(role)!=view.Shape)
                {
                    if(o.State=="Completed"&&o.Unequip)throw new InvalidDataException("本人原遗物在交易完成后的位置不同，等待房主当前原件。");
                    o.RestoreMoved(role);
                    if(o.CurrentShape(role)!=view.Shape)throw new InvalidDataException("等待本人当前物品与原档一致。");
                }
                role.SpecialVarMap[o.MovedField]=o.Id;
            }
            if(o.State=="Completed")
            {
                bool restoredGold=false;
                if(!o.Unequip&&!role.SpecialVarMap.ContainsKey(o.PaidField))
                {
                    if(journal.Final!=o.Final||journal.Proof!=o.GoldProof)throw new InvalidDataException("请恢复本人已完成出售的原金币证据。");
                    if((int)role.Money==view.CurrentGold)role.SpecialVarMap[o.PaidField]=o.GoldProof;
                    else if(view.CurrentGold==o.Final)RestoreCredit(o,journal,role);
                    else throw new InvalidDataException("原角色金币在出售后有新变化，等待当前存档。");
                    restoredGold=true;
                }
                if(!moved||restoredGold)UploadSaleRole(role);
                return;
            }
            if(!o.After(role)||o.Unequip)throw new InvalidDataException("原实物移出凭据与当前位置不一致。");
            if(!journal.Moved){journal.MoveStarted=true;journal.Moved=true;StoreLocal(o,journal);}
            if(!journal.CreditStarted)
            {
                if((int)role.Money!=o.PriceBefore||role.MoneyMultiplier!=o.Multiplier)
                {UploadSaleRole(role);Report("baseline");return;}
                o.ExpectedCredit(role.Money);
                if(o.State=="Moved"){Report("start");return;}
                journal.Before=o.PriceBefore;journal.Multiplier=o.Multiplier;journal.CreditStarted=true;StoreLocal(o,journal);
                bool observed=false;
                try
                {
                    o.AddCredit(role,primary=>{
                        if(primary!=o.ExpectedCredit(o.PriceBefore))throw new InvalidDataException("原金币通知与批准额不同。");
                        journal.Primary=primary;StoreLocal(o,journal);observed=true;
                    });
                }
                catch(Exception error)when(observed)
                {
                    journal.ListenerError=error.GetBaseException().GetType().Name;
                    Diag.For(log, "market.credited-listener")?.Write(("operation", o.Id), ("reason", error.GetBaseException()));
                }
                if(!observed||!ReferenceEquals(role,RoleTable.Instance)||host.LocalPlayer.Id!=o.Player||!CurrentSale(view))
                    throw new InvalidDataException("原币值通知或随后的原角色实值尚未取得。");
                journal.Final=role.Money;journal.Proof=o.Credit(journal.Primary,journal.Final);StoreLocal(o,journal);
            }
            if(journal.Final<0)throw new InvalidDataException("本单原金币通知已进入，等待本人完整实值。");
            RestoreCredit(o,journal,role);UploadSaleRole(role);Report("credited");
            void Report(string step)
            {
                var sent=SendSale(new SaleMessage{Action=step,Order=o.Id,PlayerProfile=o.Profile,Intent=o.Intent,Primary=journal.Primary,Final=journal.Final,
                    Actual=role.Money,Rate=role.MoneyMultiplier,PriceVersion=o.PriceVersion,Proof=journal.Proof});
                if(!sent.IsSuccess)IssueTrade(member,sent.Error.Message);
            }
        }
        catch(Exception e){IssueTrade(host.LocalPlayer.Id,e.GetBaseException().Message);}
    }
    private static void RestoreCredit(MarketSale o,OwnerSale j,RoleTable role)
    {
        if(j.Before!=o.PriceBefore||j.Multiplier!=o.Multiplier||j.Primary!=o.ExpectedCredit(j.Before)||j.Final<0||
            j.Proof!=o.Credit(j.Primary,j.Final))throw new InvalidDataException("原金币程序、支付人与批准额不一致。");
        if(role.SpecialVarMap.TryGetValue(o.PaidField,out var tag))
        {if(tag!=j.Proof)throw new InvalidDataException("当前角色上的金币收据不同。");return;}
        if((int)role.Money==j.Before)role.money=j.Final;
        else if((int)role.Money!=j.Final)throw new InvalidDataException("另有未归属的金币变化，保留当前角色。");
        role.SpecialVarMap[o.PaidField]=j.Proof;
    }
    private void FinishMove(MarketSale o,OwnerSale state,RoleTable role,DataConfig item)
    {
        if(!o.RemovedFromOwner(role)||!o.IsOriginal(item)||!o.HasOriginalAttachment(role))throw new InvalidDataException("原移出待办与实物或附魔正文不一致。");
        state.PlacementStarted=true;StoreLocal(o,state);
        bool originalFlag=role.IsMoveOn;
        try
        {
            if(o.Unequip){role.IsMoveOn=true;role.WithoutArmedRelicList.Add(item);}
            else NativeEnchantmentBindings.ForgetMapping(role,o.Physical);
        }
        catch(Exception error)when(o.After(role)){Diag.For(log, "market.placed-listener")?.Write(("operation", o.Id), ("reason", error.GetBaseException()));}
        finally{if(o.Unequip)role.IsMoveOn=originalFlag;}
        if(!o.After(role))throw new InvalidDataException("原实物的去向或附魔仍需核对。");
        state.Moved=true;StoreLocal(o,state);
    }
    private bool AllowSaleUpload(SaveInfo save,RoleTable incoming,string? sender)
    {
        if(!NetworkServer.active||incoming.Id==null)return true;
        try
        {
            var checkedIds=new HashSet<string>(StringComparer.Ordinal);
            for(var o=StoredSale(save,incoming.Id);o!=null;o=o.Previous==""?null:StoredSale(save,incoming.Id,o.Previous)??throw new InvalidDataException("本人出售历史缺失。"))
            {
                if(!checkedIds.Add(o.Id))throw new InvalidDataException("本人出售历史有重复引用。");
                if(sender!=null&&sender!=incoming.Id)return false;
                if(o.State=="Cancelled")continue;
                bool move=incoming.SpecialVarMap.TryGetValue(o.MovedField,out var m);
                bool paid=incoming.SpecialVarMap.TryGetValue(o.PaidField,out var g);
                if(move&&m!=o.Id||paid&&(o.Unequip||o.State=="Completed"&&g!=o.GoldProof))return false;
                if(o.State=="Authorized")
                {
                    if(move&&!o.After(incoming)||!move&&paid)return false;
                    if(!move&&save.roleTable.TryGetValue(incoming.Id,out var current)&&current.SpecialVarMap.ContainsKey(o.MovedField))return false;
                }
                else if(!move||o.State=="Completed"&&!o.Unequip&&(!paid||!o.After(incoming))||
                    (o.State=="Moved"||o.State=="Crediting")&&!o.After(incoming))return false;
            }
            return true;
        }
        catch(Exception error){IssueTrade(incoming.Id,error.GetBaseException().Message);return false;}
    }
    internal bool AcceptLocalSaleRole(RoleTable incoming)=>!NetworkServer.active||WalletNative.CurrentSave() is not SaveInfo save||AllowSaleUpload(save,incoming,null);
    private Result<Unit> SendSale(SaleMessage input)
    {
        if(NetworkServer.active)return SaleAction(Adventure,host.LocalPlayer.Id,input,true);
        string key=MarketSale.Hash(input);
        if(lastSaleKey!=key){lastSaleKey=key;saleTicket=null;saleAttempt="";}
        if(saleTicket!=null)
        {
            var reply=tradeActions.GetNetworkResult(saleTicket);
            if(reply.IsSuccess&&(reply.Value.Status==OperationStatus.Accepted||reply.Value.Status==OperationStatus.Committed))return Result<Unit>.Success(Unit.Value);
            if(reply.IsSuccess)IssueTrade(host.LocalPlayer.Id,reply.Value.Error?.Message??reply.Value.Status.ToString());
            saleTicket=null;saleAttempt=Guid.NewGuid().ToString("N");
        }
        var ticket=tradeActions.SubmitNetworkAction(new NetworkActionRequest<SaleMessage>("Core/PersonalMarketSale",1,Adventure,"sale/"+key+saleAttempt,input));
        if(!ticket.IsSuccess)return Result<Unit>.Failure(ticket.Error);saleTicket=ticket.Value;return Result<Unit>.Success(Unit.Value);
    }
}
