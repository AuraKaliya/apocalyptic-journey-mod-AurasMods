using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Shop;

namespace Aura.Core.Shop
{
    // The adapter returns a live materialized price. Reading an offer is never a generation or pricing operation.
    internal sealed class ShopLine
    {
        internal readonly string Key,Definition,Instance,Title;
        internal readonly int Price;
        internal readonly ShopItemKind Kind;
        internal readonly object Subject;
        internal ShopLine(string key,string definition,string instance,string title,ShopItemKind kind,int price,object subject)
        {Key=key;Definition=definition;Instance=instance;Title=title;Kind=kind;Price=price;Subject=subject;}
    }
    internal sealed class NativeTrade
    {
        internal readonly bool Delivered;
        internal readonly string Reason;
        internal readonly string[] Instances;
        internal int? SettlementAmount { get; private set; }
        internal NativeTrade(bool delivered,string reason,params string[] instances){Delivered=delivered;Reason=reason;Instances=instances;}
        internal NativeTrade WithSettlement(int amount){SettlementAmount=amount;return this;}
    }
    internal sealed class ShelfChange
    {
        internal readonly ShopChange Change;
        internal readonly ShopLine? Target;
        internal ShelfChange(ShopChange change,ShopLine? target){Change=change;Target=target;}
    }
    internal interface IShopAccount
    {
        string Player { get; }
        string Adventure { get; }
        int Money { get; }
        int Purchases { get; }
        bool CanCheckpoint { get; }
        string? PaymentMarker(string operation);
        void SetPaymentMarker(string operation,string stage);
        void Charge(int amount);
        void CountPurchase();
        bool Owns(ShopAsset asset);
        void Grant(ShopAsset asset);
        void Checkpoint();
    }
    internal interface IShopWindow
    {
        string Name { get; }
        bool Active { get; }
        IShopAccount Account { get; }
        int Refreshes { get; }
        int RefreshLimit { get; }
        int RefreshCost { get; }
        IReadOnlyList<ShopLine> Lines();
        Result<Unit> CheckChanges(IReadOnlyList<ShelfChange> changes);
        void ApplyChanges(IReadOnlyList<ShelfChange> changes);
        bool NeedsRelicConfirmation(ShopLine line);
        void AskRelic(Action confirm,Action cancel);
        NativeTrade Trade(ShopLine line,int price);
        IReadOnlyList<ShopOption> EnchantTargets(ShopLine line);
        void AskEnchantment(ShopLine line,Action<string> select,Action cancel);
        void DismissPrompt();
        NativeTrade Enchant(ShopLine line,string target,int price);
        void Refresh();
        ShopBundle[] DrawBlessings();
        void RepaintRandom();
    }
    internal sealed class ShopAsset
    {
        public string Definition { get; set; }="";
        public string Instance { get; set; }="";
        public SortedDictionary<string,string> Variables { get; set; }=new SortedDictionary<string,string>(StringComparer.Ordinal);
    }
    internal sealed class ShopBundle
    {
        public string Id { get; set; }="";
        public string Title { get; set; }="";
        // Preserve the native split between illustrated blessings and paired descriptions.
        public int? IllustratedCount { get; set; }
        public ShopAsset[] Assets { get; set; }=Array.Empty<ShopAsset>();
        internal ShopOption Option()=>new ShopOption(Id,Title,Assets.Select(a=>a.Definition));
    }
}
