using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Shop;

namespace Aura.Core.Api.Capabilities;

public readonly struct CardZoneInput
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public CardZoneInput(ScopeRef battle, OwnerRef owner)
    { Battle=battle; Owner=owner; }
}

public readonly struct DamageInput
{
    public ScopeRef Battle { get; }
    public string Intent { get; }
    public CombatEffectRequest Effect { get; }
    public DamageInput(ScopeRef battle, string intent, CombatEffectRequest effect)
    { Battle=battle; Intent=intent; Effect=effect; }
}

public readonly struct StageDamageInput
{
    public IStagingContext Stage { get; }
    public CombatEffectRequest Effect { get; }
    public StageDamageInput(IStagingContext stage, CombatEffectRequest effect)
    { Stage=stage; Effect=effect; }
}

public readonly struct SettlementInput
{
    public ScopeRef Battle { get; }
    public OperationId Operation { get; }
    public StepId Step { get; }
    public SettlementInput(ScopeRef battle, OperationId operation, StepId step)
    { Battle=battle; Operation=operation; Step=step; }
}

public readonly struct ActionReceiptInput
{
    public ScopeRef Battle { get; }
    public OperationId Operation { get; }
    public ActionReceiptInput(ScopeRef battle, OperationId operation)
    { Battle=battle; Operation=operation; }
}

public readonly struct QuoteInput
{
    public ShopRef Shop { get; }
    public string Entry { get; }
    public OwnerRef Actor { get; }
    public QuoteInput(ShopRef shop, string entry, OwnerRef actor)
    { Shop=shop; Entry=entry; Actor=actor; }
}

public readonly struct RefreshQuoteInput
{
    public ShopRef Shop { get; }
    public OwnerRef Actor { get; }
    public RefreshQuoteInput(ShopRef shop, OwnerRef actor)
    { Shop=shop; Actor=actor; }
}

public readonly struct TradeInput
{
    public ShopQuote Quote { get; }
    public string Intent { get; }
    public TradeInput(ShopQuote quote, string intent)
    { Quote=quote; Intent=intent; }
}

public readonly struct ResumeTradeInput
{
    public ScopeRef Adventure { get; }
    public OperationId Operation { get; }
    public ResumeTradeInput(ScopeRef adventure,OperationId operation) { Adventure=adventure; Operation=operation; }
}

public readonly struct ConfirmTradeInput
{
    public OperationId Operation { get; }
    public string Selection { get; }
    public ConfirmTradeInput(OperationId operation,string selection) { Operation=operation; Selection=selection; }
}

public readonly struct StageTradeInput
{
    public IStagingContext Stage { get; }
    public ShopQuote Quote { get; }
    public StageTradeInput(IStagingContext stage, ShopQuote quote)
    { Stage=stage; Quote=quote; }
}

/// <summary>保留原快照的身份和修订。BattleDeckComplete 仅说明牌籍证据，不能据此推断其他牌区的完整度。</summary>
public sealed class CardSelectionSnapshot
{
    /// <summary>Filter the same ordered physical cards, retaining their original owner, scope and revision.</summary>
    public static CardSelectionSnapshot FromZones(CardZoneSnapshot zones,Func<CombatCardView,bool> predicate) =>
        new CardSelectionSnapshot(zones,Array.AsReadOnly(zones.Cards.Where(predicate).ToArray()));
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public Revision Revision { get; }
    public bool BattleDeckComplete { get; }
    public IReadOnlyList<CombatCardView> Cards { get; }
    /// <summary>保留原件身份、范围及修订。自定义筛选不能提升牌籍的完整度。</summary>
    public CardSelectionSnapshot Filter(Func<CombatCardView,bool> predicate) =>
        new CardSelectionSnapshot(this,Array.AsReadOnly(Cards.Where(predicate).ToArray()));
    private CardSelectionSnapshot(CardSelectionSnapshot original,IReadOnlyList<CombatCardView> cards)
    {
        Battle=original.Battle; Owner=original.Owner; Revision=original.Revision;
        BattleDeckComplete=original.BattleDeckComplete; Cards=cards;
    }
    internal CardSelectionSnapshot(CardZoneSnapshot zones,IReadOnlyList<CombatCardView> cards)
    {
        Battle=zones.Battle; Owner=zones.Owner; Revision=zones.Revision;
        BattleDeckComplete=zones.BattleDeckComplete; Cards=cards;
    }
}

/// <summary>通过 IBusinessCapabilities.Bind 取得当前模块的类型化调用。完整操作沿用原意图与回执，Stage 仅将步骤加入调用者的原操作。</summary>
public static partial class GameCapabilities
{
    public static partial class Cards
    {
        public static readonly CapabilityKey<CardZoneInput,CardZoneSnapshot> GetZones = new("Core",CapabilityKind.Query,"Cards.GetZones");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetBattleDeck = new("Core",CapabilityKind.Query,"Cards.GetBattleDeck");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetHand = new("Core",CapabilityKind.Query,"Cards.GetHand");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetDrawPile = new("Core",CapabilityKind.Query,"Cards.GetDrawPile");
        public static readonly CapabilityKey<CardZoneInput,CardSelectionSnapshot> GetDiscardPile = new("Core",CapabilityKind.Query,"Cards.GetDiscardPile");
    }

    public static class Combat
    {
        public static readonly CapabilityKey<DamageInput,CombatActionReceipt> DealDamage = new("Core",CapabilityKind.Action,"Combat.DealDamage");
        public static readonly CapabilityKey<StageDamageInput,StepId> StageDamage = new("Core",CapabilityKind.Action,"Combat.StageDamage");
        public static readonly CapabilityKey<SettlementInput,CombatSettlement> GetSettlement = new("Core",CapabilityKind.Query,"Combat.GetSettlement");
        public static readonly CapabilityKey<ActionReceiptInput,CombatActionReceipt> GetActionReceipt = new("Core",CapabilityKind.Query,"Combat.GetActionReceipt");
        public static readonly CapabilityKey<ScopeRef,IReadOnlyList<CombatDamageType>> ListDamageTypes = new("Core",CapabilityKind.Query,"Combat.ListDamageTypes");
    }

    public static class Shop
    {
        public static readonly CapabilityKey<ConfirmTradeInput,ShopReceipt> ConfirmTrade = new("Core",CapabilityKind.Action,"Shop.ConfirmTrade");
        public static readonly CapabilityKey<OperationId,ShopReceipt> CancelTrade = new("Core",CapabilityKind.Action,"Shop.CancelTrade");
        public static readonly CapabilityKey<ScopeRef,IReadOnlyList<ShopReceipt>> GetPendingChoices = new("Core",CapabilityKind.Query,"Shop.GetPendingChoices");
        public static readonly CapabilityKey<ResumeTradeInput,ShopReceipt> ResumeChoice = new("Core",CapabilityKind.Action,"Shop.ResumeChoice");
        public static readonly CapabilityKey<QuoteInput,ShopQuote> GetQuote = new("Core",CapabilityKind.Query,"Shop.GetQuote");
        public static readonly CapabilityKey<TradeInput,ShopReceipt> Trade = new("Core",CapabilityKind.Action,"Shop.Trade");
        public static readonly CapabilityKey<StageTradeInput,StepId> StageTrade = new("Core",CapabilityKind.Action,"Shop.StageTrade");
        public static readonly CapabilityKey<TradeInput,ShopReceipt> RefreshShelf = new("Core",CapabilityKind.Action,"Shop.RefreshShelf");
        public static readonly CapabilityKey<StageTradeInput,StepId> StageRefreshShelf = new("Core",CapabilityKind.Action,"Shop.StageRefreshShelf");
        public static readonly CapabilityKey<RefreshQuoteInput,ShopQuote> GetRefreshQuote = new("Core",CapabilityKind.Query,"Shop.GetRefreshQuote");
        public static readonly CapabilityKey<OperationId,ShopReceipt> GetTradeReceipt = new("Core",CapabilityKind.Query,"Shop.GetTradeReceipt");
    }
}
