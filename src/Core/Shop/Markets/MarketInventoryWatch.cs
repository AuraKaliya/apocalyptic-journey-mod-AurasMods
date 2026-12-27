using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Collections.Specialized;
using System.Linq;
using Aura.Core.Api.Operations;
using Mirror;
using Witch;

namespace Aura.Core.Shop;

internal sealed partial class PersonalMarketService
{
    private MarketReceipt? pendingReceipt;
    private RoleTable? watched;
    private bool inventoryChanged,watching;
    private RoleTable? InventoryOwner=>RoleTable.Instance is {} role&&role.Id==local?.Player&&
        !string.IsNullOrEmpty(GameRuntimeData.Instance?.PlayerId)?role:null;
    private readonly INotifyCollectionChanged?[] collections=new INotifyCollectionChanged[4];
    private int lastRate,lastReserve,lastMinimum,lastTruth,lastEnchants;
    private void TrackCollections(RoleTable? role)
    {
        for(int i=0;i<collections.Length;i++)
        {
            var next=role==null?null:MarketSale.Collection(role,MarketSale.Collections[i]);
            var prior=collections[i];
            if(ReferenceEquals(prior,next))continue;
            if(prior!=null)prior.CollectionChanged-=InventoryListChanged;
            if(next!=null)next.CollectionChanged+=InventoryListChanged;
            collections[i]=next;
            inventoryChanged=true;
        }
    }
    private void InventoryListChanged(object? sender,NotifyCollectionChangedEventArgs args)=>inventoryChanged=true;
    private bool ValuesChanged(RoleTable role)
    {
        int truth=GameRuntimeData.Instance?.Truth??0,count=role.enchasedDict?.Count??0;
        bool changed=lastRate!=role.MoneyMultiplier||lastReserve!=role.MaxAlCardCount||
            lastMinimum!=role.CardBottomCount||lastTruth!=truth||lastEnchants!=count;
        lastRate=role.MoneyMultiplier;lastReserve=role.MaxAlCardCount;lastMinimum=role.CardBottomCount;
        lastTruth=truth;lastEnchants=count;
        return changed;
    }
    private void StopWatching()
    {
        if(watched!=null)watched.PropertyChanged-=InventoryChanged;
        if(watching)network.Ticked-=RefreshInventory;
        watching=false;
        TrackCollections(null);
        watched=null;pendingReceipt=null;inventoryChanged=false;
        selectedSale="";
    }
    private void WatchInventory()
    {
        // The visit can outlive the role object during a reconnect.
        if(!watching){network.Ticked+=RefreshInventory;watching=true;}
        var next=InventoryOwner;
        if(ReferenceEquals(watched,next))return;
        TrackCollections(next);
        if(watched!=null)watched.PropertyChanged-=InventoryChanged;
        watched=next;inventoryChanged=false;
        if(watched==null)return;
        ValuesChanged(watched);
        watched.PropertyChanged+=InventoryChanged;
    }
    private void InventoryChanged(object? sender,PropertyChangedEventArgs args)
    {
        if(args.PropertyName is null or "" or "Money" or "MoneyMultiplier" or "cardList" or "UnCardList"
            or "relicList" or "WithoutArmedRelicList" or "enchasedDict" or "MaxAlCardCount" or "CardBottomCount")
            inventoryChanged=true;
    }
    // Never rebuild during a remove/add pair, or assume the reserve is the final location.
    private void RefreshInventory()
    {
        if(!watching)return;
        if(!ReferenceEquals(watched,InventoryOwner))inventoryChanged=true;
        else if(watched!=null)
        {
            TrackCollections(watched);
            if(ValuesChanged(watched))inventoryChanged=true;
        }
        if(pendingReceipt is {} original&&CurrentReceipt(original,receiptIntent))
        {
            var reply=original.Read(tradeActions,network.CurrentMembership);
            if(reply.IsSuccess&&reply.Value.Status==OperationStatus.Committed)RecoverMarketProjection(original);
            if(!ReferenceEquals(pendingReceipt,original))return;
            if(reply.IsSuccess&&reply.Value.Status==OperationStatus.NeedsReconciliation)
            {
                const string notice="交易结果待核对，已保留原单。";
                if(detail!=notice){detail=notice;inventoryChanged=true;}
            }
            else if(reply.IsSuccess&&reply.Value.Status is OperationStatus.Rejected or OperationStatus.Cancelled)
            {
                pendingReceipt=null;inventoryChanged=true;
                detail="原报价未生效，请核对物品和价格。";
            }
        }
        if(!inventoryChanged)return;
        inventoryChanged=false;
        if(!Waiting){StopWatching();return;}
        WatchInventory();
        Changed();
    }
    private Result<Unit> TrackReceipt(Visit visit,Result<Unit> result,MarketReceipt? ticket)
    {
        if(!result.IsSuccess)IssueTrade(visit.Player,result.Error.Message);
        else
        {
            if(!NetworkServer.active)pendingReceipt=ticket;
            Changed();
        }
        return result;
    }

    internal static string HeldCost(string basic,IDictionary<string,string> variables)
    {
        int Value(string field)=>int.TryParse(MarketCatalog.Read(variables,field),out int n)?n:0;
        int cost=int.TryParse(basic,out int printed)?printed:0;
        return Math.Max(0,cost+Value("TotalExCost")+Value("ExCost")+Value("OnceExCost")).ToString();
    }

    private string ExplainTerms(string body,string[] tags)
    {
        try
        {
            var words=new List<string>();
            body.Highlight(words);
            words.AddRange(tags.Select(t=>t.Trim().Localize("Glossary")));
            var table=Singleton<TempDataManager>.Instance?.keyWordsDic;
            if(table==null)return "";
            table.TryGetValue(Globals.Language??"Default",out var language);
            table.TryGetValue("Default",out var fallback);
            var lines=new List<string>();
            foreach(string word in words.Where(x=>!string.IsNullOrWhiteSpace(x)).Distinct())
            {
                var text=language?.GetValueOrDefault(word)??fallback?.GetValueOrDefault(word);
                if(!string.IsNullOrWhiteSpace(text)&&text!=word)
                    lines.Add("<color=#ffe6a3>"+word+"</color>\n"+text.Description());
            }
            return string.Join("\n\n",lines);
        }
        catch(Exception error){Log(error);return "";}
    }
}
