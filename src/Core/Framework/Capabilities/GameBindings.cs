using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Effects;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Shop;
using System.Linq;
using Aura.Core.Api.Capabilities;
using static Aura.Core.Api.Capabilities.GameCapabilities;

namespace Aura.Core.Framework.Capabilities;

/// <summary>One typed declaration feeds discovery, SDK indexing and binding. Domain services own all writes.</summary>
internal sealed partial class GameBindings
{
    internal readonly Dictionary<(string,int),CapabilityRegistry.Entry> Entries=new();
    private readonly ICombatCardApi cards;
    private readonly ICombatEffectsApi effects;
    private readonly IShopApi shop;

    private readonly Aura.Core.Api.Registration.IRegistrationApi hooks;
    private readonly Aura.Core.Combat.Cards.CardDomain domainCards;
    private readonly Aura.Core.Combat.Cards.RequestCardChoice choices;
    private readonly Aura.Core.Api.Presentation.ICardSelectionApi selection;
    internal GameBindings(ICombatCardApi cards,ICombatEffectsApi effects,IShopApi shop,
        Aura.Core.Api.Registration.IRegistrationApi hooks,Aura.Core.Api.Content.IContentApi content,
        Aura.Core.Combat.Cards.RequestCardChoice choices,Aura.Core.Api.Presentation.ICardSelectionApi selection)
    {
        this.choices=choices; this.selection=selection;
        this.cards=cards; this.effects=effects; this.shop=shop; this.hooks=hooks; domainCards=new Aura.Core.Combat.Cards.CardDomain(cards,content);
        foreach(var item in Definitions.Concat(CardDefinitions))
            Entries.Add((item.Spec.Key.Id,item.Spec.Key.Major),item.Bind(this));
    }

    private sealed class Definition
    {
        internal readonly CapabilityDescriptor Spec;
        internal readonly Func<GameBindings,CapabilityRegistry.Entry> Bind;
        internal Definition(CapabilityDescriptor spec,Func<GameBindings,CapabilityRegistry.Entry> bind)
        { Spec=spec; Bind=bind; }
    }
    internal static CapabilityDescriptor[] Describe()=>Definitions.Concat(CardDefinitions).Select(x=>x.Spec).ToArray();

    private static Definition Direct<TIn,TOut>(CapabilityKey<TIn,TOut> key,CapabilityDomain domain,string title,
        CapabilityLevel level,CapabilityEffects flags,Func<GameBindings,CapabilityCall<TIn,TOut>> bind,
        ImplementationKind implementation=ImplementationKind.Primitive)
    {
        var spec=new CapabilityDescriptor(key,domain,title,level,implementation,CapabilityVisibility.Public,flags);
        return new Definition(spec,b=>CapabilityRegistry.Native(spec,bind(b)));
    }

    private static Definition Zone(CapabilityKey<CardZoneInput,CardSelectionSnapshot> key,string title,
        Func<CardZoneSnapshot,IReadOnlyList<CombatCardView>> select)
    {
        var spec=new CapabilityDescriptor(key,CapabilityDomain.Cards,title,CapabilityLevel.Business,
            ImplementationKind.Composite,CapabilityVisibility.Public,source:Cards.GetZones);
        return new Definition(spec,_=>CapabilityRegistry.Projection<CardZoneInput,CardZoneSnapshot,CardSelectionSnapshot>(spec,z=>
            Result<CardSelectionSnapshot>.Success(new CardSelectionSnapshot(z,select(z)))));
    }

    private static bool Valid(CombatEffectRequest effect)=>effect!=null && effect.Kind==CombatEffectKind.Damage &&
        !effect.All && effect.Type!="Heal" && effect.Executor!=null && effect.Target!=null && effect.Amount>=0;
    private Result<IReadOnlyList<CombatDamageType>> DamageTypes(ScopeRef battle)
    {
        var types=effects.GetDamageTypes(battle);
        return types.IsSuccess
            ? Result<IReadOnlyList<CombatDamageType>>.Success(Array.AsReadOnly(types.Value.Where(t=>t.Id!="Heal").ToArray()))
            : types;
    }
    private static Result<T> Invalid<T>()=>Result<T>.Failure(CoreErrorCode.InvalidInput,"缺少操作参数或请求超出单段能力范围。");

    private static readonly Definition[] Definitions=
    {
        Direct(GameCapabilities.Shop.ConfirmTrade,CapabilityDomain.Shop,"确认原交易",CapabilityLevel.Business,
            CapabilityEffects.Writes|CapabilityEffects.Shared|CapabilityEffects.MayWait|CapabilityEffects.Interaction|CapabilityEffects.Random|CapabilityEffects.Persistent,
            b=>x=>b.shop.ConfirmTrade(x.Operation,x.Selection)),
        Direct(GameCapabilities.Shop.CancelTrade,CapabilityDomain.Shop,"取消允许取消的交易",CapabilityLevel.Business,
            CapabilityEffects.Writes|CapabilityEffects.Shared|CapabilityEffects.Persistent,b=>b.shop.CancelTrade),
        Direct(GameCapabilities.Shop.GetPendingChoices,CapabilityDomain.Shop,"查询本人未结随机商品货单",CapabilityLevel.Business,
            CapabilityEffects.None,b=>b.shop.GetPendingChoices),
        Direct(GameCapabilities.Shop.ResumeChoice,CapabilityDomain.Shop,"恢复本人随机商品选择",CapabilityLevel.Business,
            CapabilityEffects.Writes|CapabilityEffects.Shared|CapabilityEffects.MayWait|CapabilityEffects.Interaction|CapabilityEffects.Persistent,
            b=>x=>b.shop.ResumeChoice(x.Adventure,x.Operation)),
        Direct(Cards.GetZones,CapabilityDomain.Cards,"读取同版牌区快照",CapabilityLevel.Mechanism,
            CapabilityEffects.None,
            b=>x=>b.cards.GetCardZones(x.Battle,x.Owner)),
        Zone(Cards.GetBattleDeck,"获取本场卡组",z=>z.BattleDeck),
        Zone(Cards.GetHand,"获取手牌",z=>z.Hand),
        Zone(Cards.GetDrawPile,"获取抽牌堆",z=>z.DrawPile),
        Zone(Cards.GetDiscardPile,"获取弃牌堆",z=>z.DiscardPile),
        Direct(GameCapabilities.Combat.DealDamage,CapabilityDomain.Combat,"提交单段伤害",CapabilityLevel.Business,
            CapabilityEffects.Writes|CapabilityEffects.Shared|CapabilityEffects.MayWait,
            b=>x=>Valid(x.Effect) ? b.effects.Submit(x.Battle,x.Intent,new[]{x.Effect}) : Invalid<CombatActionReceipt>()),
        Direct(GameCapabilities.Combat.StageDamage,CapabilityDomain.Combat,"向原操作暂存单段伤害",CapabilityLevel.Mechanism,
            CapabilityEffects.Stages|CapabilityEffects.Shared|CapabilityEffects.MayWait,
            b=>x=>x.Stage!=null && Valid(x.Effect) ? b.effects.DealDamage(x.Stage,x.Effect) : Invalid<StepId>()),
        Direct(GameCapabilities.Combat.GetSettlement,CapabilityDomain.Combat,"查询单步结算",CapabilityLevel.Mechanism,
            CapabilityEffects.None,
            b=>x=>b.effects.GetSettlement(x.Battle,x.Operation,x.Step)),
        Direct(GameCapabilities.Combat.GetActionReceipt,CapabilityDomain.Combat,"查询行动回执",CapabilityLevel.Business,
            CapabilityEffects.None,
            b=>x=>b.effects.GetActionReceipt(x.Battle,x.Operation)),
        Direct(GameCapabilities.Combat.ListDamageTypes,CapabilityDomain.Combat,"列出伤害类型",CapabilityLevel.Mechanism,
            CapabilityEffects.None,
            b=>b.DamageTypes),
        Direct(GameCapabilities.Shop.GetQuote,CapabilityDomain.Shop,"获取交易报价",CapabilityLevel.Business,
            CapabilityEffects.None,
            b=>x=>x.Shop!=null ? b.shop.GetQuote(x.Shop,x.Entry,x.Actor) : Invalid<ShopQuote>()),
        Direct(GameCapabilities.Shop.Trade,CapabilityDomain.Shop,"提交交易",CapabilityLevel.Business,
            CapabilityEffects.Writes|CapabilityEffects.Shared|CapabilityEffects.MayWait|CapabilityEffects.Interaction|CapabilityEffects.Random|CapabilityEffects.Persistent,
            b=>x=>x.Quote!=null ? b.shop.Trade(x.Quote,x.Intent) : Invalid<ShopReceipt>()),
        Direct(GameCapabilities.Shop.StageTrade,CapabilityDomain.Shop,"向原操作暂存交易",CapabilityLevel.Mechanism,
            CapabilityEffects.Stages|CapabilityEffects.Shared|CapabilityEffects.MayWait|CapabilityEffects.Interaction|CapabilityEffects.Random|CapabilityEffects.Persistent,
            b=>x=>x.Stage!=null && x.Quote!=null ? b.shop.Trade(x.Stage,x.Quote) : Invalid<StepId>()),
        Direct(GameCapabilities.Shop.RefreshShelf,CapabilityDomain.Shop,"提交刷新货架",CapabilityLevel.Business,
            CapabilityEffects.Writes|CapabilityEffects.Shared|CapabilityEffects.Random|CapabilityEffects.Persistent,
            b=>x=>x.Quote!=null ? b.shop.RefreshShop(x.Quote,x.Intent) : Invalid<ShopReceipt>()),
        Direct(GameCapabilities.Shop.StageRefreshShelf,CapabilityDomain.Shop,"向原操作暂存货架刷新",CapabilityLevel.Mechanism,
            CapabilityEffects.Stages|CapabilityEffects.Shared|CapabilityEffects.Random|CapabilityEffects.Persistent,
            b=>x=>x.Stage!=null && x.Quote!=null ? b.shop.RefreshShop(x.Stage,x.Quote) : Invalid<StepId>()),
        Direct(GameCapabilities.Shop.GetRefreshQuote,CapabilityDomain.Shop,"读取刷新报价",CapabilityLevel.Business,
            CapabilityEffects.None,
            b=>x=>x.Shop!=null ? b.shop.GetRefreshQuote(x.Shop,x.Actor) : Invalid<ShopQuote>()),
        Direct(GameCapabilities.Shop.GetTradeReceipt,CapabilityDomain.Shop,"查询交易回执",CapabilityLevel.Business,
            CapabilityEffects.None,
            b=>x=>b.shop.GetTradeReceipt(x)),
    };
}
