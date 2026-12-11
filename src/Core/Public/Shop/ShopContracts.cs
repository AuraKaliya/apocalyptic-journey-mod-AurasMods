using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;

namespace Aura.Core.Api.Shop
{
    public enum ShopItemKind { Card, Relic, Blessing, Enchantment, RandomBlessing, SellCard }
    public enum ShopTradeStatus { Rejected, AwaitingConfirmation, AwaitingTarget, AwaitingReveal, ChoicePurchased, Delivered, Refreshed, Cancelled, NeedsReconciliation }
    public enum ShopChangeKind { Insert, Remove, Replace, SetPrice, Move }

    public sealed class ShopRef
    {
        public string Id { get; }
        public string Name { get; }
        public ScopeRef Adventure { get; }
        public ScopeRef Scope { get; }
        public OwnerRef Owner { get; }
        internal ShopRef(string id,string name,ScopeRef adventure,ScopeRef scope,OwnerRef owner)
        { Id=id; Name=name; Adventure=adventure; Scope=scope; Owner=owner; }
    }
    public sealed class ShopEntry
    {
        public string Id { get; }
        public string DefinitionId { get; }
        public string InstanceId { get; }
        public string Title { get; }
        public ShopItemKind Kind { get; }
        public int Price { get; }
        internal ShopEntry(string id,string definition,string instance,string title,ShopItemKind kind,int price)
        { Id=id; DefinitionId=definition; InstanceId=instance; Title=title; Kind=kind; Price=price; }
    }
    public sealed class ShopShelf
    {
        public ShopRef Shop { get; }
        public Revision Revision { get; }
        public IReadOnlyList<ShopEntry> Entries { get; }
        public int Wallet { get; }
        public int Refreshes { get; }
        public int RefreshLimit { get; }
        public int RefreshCost { get; }
        internal ShopShelf(ShopRef shop,Revision revision,IEnumerable<ShopEntry> entries,int wallet,int refreshes,int limit,int cost)
        { Shop=shop;Revision=revision;Entries=Array.AsReadOnly(entries.ToArray());Wallet=wallet;Refreshes=refreshes;RefreshLimit=limit;RefreshCost=cost; }
    }
    /// <summary>For an insert or replacement, Kind, DefinitionId and optional fixed price specify the new row.
    /// Remaining changes operate on the live entry identity. Index is the zero-based position among buying rows.</summary>
    public sealed class ShopChange
    {
        public ShopChangeKind Change { get; }
        public string EntryId { get; }
        public ShopItemKind Kind { get; }
        public string DefinitionId { get; }
        public int? Price { get; }
        public int Index { get; }
        public ShopChange(ShopChangeKind change,string entryId="",ShopItemKind kind=ShopItemKind.Card,string definitionId="",int? price=null,int index=-1)
        {Change=change;EntryId=entryId;Kind=kind;DefinitionId=definitionId;Price=price;Index=index;}
    }
    public sealed class ShopEdit
    {
        public IReadOnlyList<ShopChange> Changes { get; }
        public ShopEdit(params ShopChange[] changes){Changes=Array.AsReadOnly((changes??throw new ArgumentNullException(nameof(changes))).ToArray());}
    }
    public sealed class ShopQuote
    {
        public ShopRef Shop { get; }
        public ShopEntry? Entry { get; }
        public bool IsRefresh => Entry==null;
        public OwnerRef Actor { get; }
        public Revision ShelfRevision { get; }
        public int Price { get; }
        internal ShopQuote(ShopRef shop,ShopEntry? entry,OwnerRef actor,Revision revision,int price)
        {Shop=shop;Entry=entry;Actor=actor;ShelfRevision=revision;Price=price;}
    }
    public sealed class ShopTradePreview
    {
        public ShopQuote Quote { get; }
        public int CurrentPrice { get; }
        public int Wallet { get; }
        internal ShopTradePreview(ShopQuote quote,int price,int wallet){Quote=quote;CurrentPrice=price;Wallet=wallet;}
    }
    public sealed class ShopTradeChange
    {
        public int? Price { get; }
        public string? RejectReason { get; }
        public ShopTradeChange(int? price=null,string? rejectReason=null){Price=price;RejectReason=rejectReason;}
    }
    public sealed class ShopOption
    {
        public string Id { get; }
        public string Title { get; }
        public IReadOnlyList<string> DefinitionIds { get; }
        internal ShopOption(string id,string title,IEnumerable<string> assets){Id=id;Title=title;DefinitionIds=Array.AsReadOnly(assets.ToArray());}
    }
    /// <summary>What the original order can still do. A delivery already has a frozen selection.</summary>
    public enum ShopContinuation { None, Reveal, ReconcilePayment, Choose, ResumeDelivery }
    public sealed class ShopReceipt
    {
        public ShopContinuation Continuation {get;internal set;}
        public OperationId Operation { get; }
        public ShopTradeStatus Status { get; }
        public OwnerRef Actor { get; }
        public string EntryId { get; }
        public int SeenPrice { get; }
        /// <summary>Amount actually paid, or proceeds actually credited on a sale.</summary>
        public int ActualAmount { get; }
        public int WalletBefore { get; }
        public int WalletAfter { get; }
        public Revision ShelfRevision { get; }
        public string Reason { get; }
        public IReadOnlyList<ShopOption> Options { get; }
        public IReadOnlyList<string> DeliveredInstances { get; }
        public string? TargetCard { get; }
        internal ShopReceipt(OperationId operation,ShopTradeStatus status,OwnerRef actor,string entry,int seen,int amount,int before,int after,
            Revision revision,string reason="",IEnumerable<ShopOption>? options=null,IEnumerable<string>? instances=null,string? target=null)
        {Operation=operation;Status=status;Actor=actor;EntryId=entry;SeenPrice=seen;ActualAmount=amount;WalletBefore=before;WalletAfter=after;
         ShelfRevision=revision;Reason=reason;Options=Array.AsReadOnly((options??Array.Empty<ShopOption>()).ToArray());
         DeliveredInstances=Array.AsReadOnly((instances??Array.Empty<string>()).ToArray());TargetCard=target;}
    }
    public static class ShopPoints
    {
        public static readonly TransformPoint<ShopShelf,ShopEdit> BeforeShelf=new TransformPoint<ShopShelf,ShopEdit>("Shop.BeforeShelf");
        public static readonly TransformPoint<ShopTradePreview,ShopTradeChange> BeforeTrade=new TransformPoint<ShopTradePreview,ShopTradeChange>("Shop.BeforeTrade");
        public static readonly AppendPoint<ShopReceipt> AfterTrade=new AppendPoint<ShopReceipt>("Shop.AfterTrade");
    }
    public interface IShopApi
    {
        Result<IReadOnlyList<ShopRef>> GetShops(ScopeRef adventure);
        Result<ShopShelf> GetShopEntries(ShopRef shop);
        Result<ShopQuote> GetQuote(ShopRef shop,string entryId,OwnerRef actor);
        Result<ShopQuote> GetRefreshQuote(ShopRef shop,OwnerRef actor);
        Result<StepId> SetShopEntries(IStagingContext stage,ShopRef shop,Revision expected,ShopEdit changes);
        Result<ShopReceipt> Trade(ShopQuote quote,string intentId);
        Result<ShopReceipt> RefreshShop(ShopQuote quote,string intentId);
        Result<StepId> Trade(IStagingContext stage,ShopQuote quote,int quantity=1);
        Result<StepId> RefreshShop(IStagingContext stage,ShopQuote quote);
        Result<ShopReceipt> GetTradeReceipt(OperationId operation);
        Result<ShopReceipt> ConfirmTrade(OperationId operation,string selection);
        Result<ShopReceipt> CancelTrade(OperationId operation);
        Result<IReadOnlyList<ShopReceipt>> GetPendingChoices(ScopeRef adventure);
        Result<ShopReceipt> ResumeChoice(ScopeRef adventure,OperationId operation);
    }
}
