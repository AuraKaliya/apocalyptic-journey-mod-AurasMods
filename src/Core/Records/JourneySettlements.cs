using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Records;
using Aura.Core.Api.Rewards;
using Aura.Core.Api.Shop;
using Aura.Core.Shop;
using Aura.Core.Rewards;

namespace Aura.Core.Records;

internal sealed partial class AdventureRecordService
{
    private ShopService? journeyShop;
    private RewardService? journeyRewards;
    internal void BindJourneySettlements(ShopService shops,RewardService rewards)
    {
        journeyShop=shops;journeyRewards=rewards;
        shops.JourneyWindow=ManagedJourney;rewards.JourneyWindow=ManagedJourney;
        shops.JourneyOrder+=PrepareReceipt;shops.JourneyNotice+=ObserveShop;
        rewards.JourneyOrder+=PrepareReceipt;rewards.JourneyNotice+=ObserveReward;
    }
    private void UnbindJourneySettlements()
    {
        if(journeyShop!=null){journeyShop.JourneyWindow=null;journeyShop.JourneyOrder-=PrepareReceipt;journeyShop.JourneyNotice-=ObserveShop;journeyShop=null;}
        if(journeyRewards!=null){journeyRewards.JourneyWindow=null;journeyRewards.JourneyOrder-=PrepareReceipt;journeyRewards.JourneyNotice-=ObserveReward;journeyRewards=null;}
    }
    private JourneySession? RecordingFor(string player)
    {
        if(journey==null)PollJourney();
        return journey!=null&&journey.Book.Header.Perspective==player&&OriginalJournalBody(journey.Book,journey.Role)&&JourneyEnabled()?journey:null;
    }
    private IDisposable? ManagedJourney(string player,string operation,string stage)
    {
        IDisposable? lease=null;
        Safe(()=>{
            var session=RecordingFor(player);if(session==null)return;
            CheckpointJourney(session,"Assets","","本人资产变化");
            var frame=new JournalAction{Owner=session,Parent=doingJourney,Kind="Managed",Subject=operation,Choice=stage,Title="已观察的原结算"};
            doingJourney=frame;
            lease=new Aura.Core.Hosting.Modules.ReleaseAction(()=>Safe(()=>{
                if(doingJourney!=frame||journey!=session)return;
                doingJourney=frame.Parent;
                if(!OriginalJournalBody(session.Book,session.Role))return;
                frame.Changes.AddRange(ReadJourneyChanges(session));
                session.Managed[(operation,stage)]=frame.Changes.ToArray();
            }));
        });
        return lease;
    }
    private void PrepareReceipt(string type,string operation,string player,string kind,string item)
    {
        Safe(()=>{
            var session=RecordingFor(player);if(session==null)return;
            session.LastSeen=clock.ElapsedMilliseconds;
            CheckpointJourney(session,"Assets","","本人资产变化");
            EmitJourney(session,"ReceiptOpened",kind,item,"",Array.Empty<AdventureAssetChange>(),operation,type+".Opened");
        });
    }
    private static string ReceiptKey(JourneySession session,string order,string step)=>
        RecordJson.Key(session.Book.Header.Perspective,"",order,step,RecordObservationKind.AdventureJournal.ToString());

    private static AdventureJournalEntry? Prepared(JourneySession session,string order,string type)=>
        session.Book.Observations.TryGetValue(ReceiptKey(session,order,type+".Opened"),out var obs)?obs.Journey:null;

    private void ObserveShop(ShopReceipt receipt)=>Safe(()=>{
        var session=RecordingFor(receipt.Actor.Id);
        if(session!=null)SaveShopFact(session,receipt);
    });
    private void SaveShopFact(JourneySession session,ShopReceipt receipt)
    {
        if(receipt.Status is not (ShopTradeStatus.Delivered or ShopTradeStatus.Refreshed or ShopTradeStatus.ChoicePurchased or ShopTradeStatus.Rejected or ShopTradeStatus.Cancelled))return;
        string id=receipt.Operation.Value,step="Shop."+receipt.Status;
        if(session.Book.Observations.ContainsKey(ReceiptKey(session,id,step)))return;
        var started=Prepared(session,id,"Shop");if(started==null)return;
        string kind=started.Subject;
        bool choice=kind==nameof(ShopItemKind.RandomBlessing),sale=kind==nameof(ShopItemKind.SellCard);
        if(choice&&receipt.Status==ShopTradeStatus.Delivered && !session.Book.Observations.ContainsKey(ReceiptKey(session,id,"Shop.ChoicePurchased")))
        {
            var payment=journeyShop?.JournalPayment(receipt.Operation);
            if(payment!=null)SaveShopFact(session,payment);
        }
        if(receipt.Status is ShopTradeStatus.Cancelled or ShopTradeStatus.Rejected)
        {EmitJourney(session,"ReceiptClosed",kind,"",receipt.Reason,Array.Empty<AdventureAssetChange>(),id,step);return;}
        var changes=new List<AdventureAssetChange>();
        string label=receipt.Status switch{ShopTradeStatus.Refreshed=>"刷新商店",ShopTradeStatus.ChoicePurchased=>"购买祝福选项",
            _=>choice?"领取已购买的祝福":sale?"出售卡牌":receipt.TargetCard!=null?"购买附魔":"购买商品"};
        string detail=receipt.TargetCard==null?"":"目标 "+receipt.TargetCard;
        var bundle=choice&&receipt.Status==ShopTradeStatus.Delivered?journeyShop?.JournalBundle(receipt.Operation):null;
        foreach(var asset in receipt.DeliveredInstances)
            changes.Add(new AdventureAssetChange{Container=receipt.TargetCard!=null?"已应用附魔":"原物品（区位未记录）",Instance=asset,
                Definition=choice?bundle?.FirstOrDefault(a=>a.Instance==asset)?.Definition??"":started.Title,Before=sale?1:0,After=sale?0:1});
        if(!(choice&&receipt.Status==ShopTradeStatus.Delivered))detail+=(detail.Length>0?"　":"")+(sale?"实收 ":"实付 ")+receipt.ActualAmount;
        if(session.Managed.Remove((id,step),out var original))changes=original.ToList();
        bool recordsPayment=!(choice&&receipt.Status==ShopTradeStatus.Delivered);
        EmitJourney(session,"ShopSettlement",started.Title,label,detail,changes,id,step,recordsPayment?receipt.WalletBefore:null,
            recordsPayment?receipt.WalletAfter:null,recordsPayment?receipt.ActualAmount:null);
    }
    private void ObserveReward(RewardGrantReceipt receipt)=>Safe(()=>{
        var session=RecordingFor(receipt.Receiver.Id);if(session!=null)SaveRewardFact(session,receipt);
    });
    private void SaveRewardFact(JourneySession session,RewardGrantReceipt receipt)
    {
        string id=receipt.Operation.Value;
        if(Prepared(session,id,"Reward")==null || receipt.Status==RewardGrantStatus.NeedsReconciliation ||
            session.Book.Observations.ContainsKey(ReceiptKey(session,id,"Reward.Delivered")))return;
        var changes=new List<AdventureAssetChange>();
        int? walletAfter=receipt.WalletAfter??(receipt.Kind is RewardGrantKind.Money or RewardGrantKind.ExitConversion && receipt.Status==RewardGrantStatus.VerifiedAfterReopen?receipt.ExpectedWallet:(int?)null);
        if(walletAfter.HasValue&&walletAfter.Value!=receipt.WalletBefore)
            changes.Add(new AdventureAssetChange{Container="Wallet",Definition="Gold",Before=receipt.WalletBefore,After=walletAfter.Value});
        if(receipt.InstanceId!=null&&receipt.InstancesBefore.HasValue)
            changes.Add(new AdventureAssetChange{Container="原物品（区位未记录）",Definition=receipt.NativeId??"",
                Instance=receipt.InstanceId,Before=receipt.InstancesBefore.Value,After=receipt.InstancesAfter??receipt.InstancesNow??receipt.InstancesBefore.Value});
        if(session.Managed.Remove((id,"Reward.Delivered"),out var original))changes=original.ToList();
        string label=receipt.Kind switch{RewardGrantKind.ExitConversion=>"未领奖励折算",RewardGrantKind.Card=>"领取战后卡牌",RewardGrantKind.Relic=>"领取战后遗物",_=>"领取战后金币"};
        EmitJourney(session,"RewardSettlement",receipt.NativeId??receipt.EntryId,label,receipt.Status==RewardGrantStatus.VerifiedAfterReopen?"重开核实":"",
            changes,id,"Reward.Delivered",receipt.WalletBefore,walletAfter);
    }
    private void RecoverJourneyReceipts(JourneySession session)
    {
        foreach(var note in session.Book.Observations.Values.Where(n=>n.Journey?.Event=="ReceiptOpened").ToArray())
        {
            string order=note.OperationId;
            if(note.StepId=="Shop.Opened" && !new[]{"Shop.Delivered","Shop.Refreshed","Shop.Cancelled","Shop.Rejected"}.Any(s=>session.Book.Observations.ContainsKey(ReceiptKey(session,order,s))))
            {
                var receipt=journeyShop?.JournalResult(new OperationId(order));
                if(receipt!=null)SaveShopFact(session,receipt);
            }
            if(note.StepId=="Reward.Opened"&&!session.Book.Observations.ContainsKey(ReceiptKey(session,order,"Reward.Delivered")))
            {
                var receipt=journeyRewards?.JournalResult(new OperationId(order));
                if(receipt!=null)SaveRewardFact(session,receipt);
            }
        }
    }
}
