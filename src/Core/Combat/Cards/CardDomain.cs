using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using System.Globalization;
using System.Linq;
using Aura.Core.Api.Capabilities;
using Aura.Core.Api.Content;

namespace Aura.Core.Combat.Cards;

internal sealed class CardDomain
{
    private readonly ICombatCardApi cards;
    private readonly IContentApi content;
    internal CardDomain(ICombatCardApi cards,IContentApi content){this.cards=cards;this.content=content;}
    internal ICardCommands Commands => (ICardCommands)cards;
    internal static Result<T> Bad<T>(string reason)=>Result<T>.Failure(CoreErrorCode.InvalidInput,reason);

    internal Result<T> Card<T>(CardRefInput input,Func<CombatCardView,T> select)
    {
        var read=cards.GetCardZones(input.Battle,input.Owner);
        if(!read.IsSuccess)return Result<T>.Failure(read.Error);
        var item=read.Value.Cards.FirstOrDefault(c=>c.InstanceId==input.InstanceId);
        return item==null ? Result<T>.Failure(CoreErrorCode.SourceUnavailable,"本次快照中找不到该原件。") : Result<T>.Success(select(item));
    }

    internal Result<bool?> Membership(CardRefInput input)
    {
        var read=cards.GetCardZones(input.Battle,input.Owner);
        if(!read.IsSuccess)return Result<bool?>.Failure(read.Error);
        var item=read.Value.Cards.FirstOrDefault(c=>c.InstanceId==input.InstanceId);
        return Result<bool?>.Success(item==null || !item.InBattleDeck&&!read.Value.BattleDeckComplete ? null : item.InBattleDeck);
    }

    internal Result<int> BaseCost(CardDefinitionInput input)
    {
        var row=content.ResolveNative(ContentKind.Card,input.NativeId,input.Scope);
        if(!row.IsSuccess)return Result<int>.Failure(row.Error);
        return row.Value.Effective.TryGetValue("Expend",out var raw) &&
            int.TryParse(raw,NumberStyles.Integer,CultureInfo.InvariantCulture,out var value)
            ? Result<int>.Success(value) : Result<int>.Failure(CoreErrorCode.SourceUnavailable,"有效定义缺少可解析的 Expend。");
    }

    internal Result<StepId> StageEntry(IStagingContext stage,OwnerRef owner,HandPlan plan) =>
        cards.RequestHandEntry(stage,owner,plan.Expected,plan.Entry,plan.Overflow);

    internal Result<CardSubmission<HandEntryReceipt>> Enter(CardCommand<HandPlan> input,HandEntryKind kind)
    {
        var entry=input.Request.Entry;
        if(entry==null || entry.Kind!=kind || input.Request.Overflow==null ||
            kind!=HandEntryKind.Take && entry.InstanceId!=null || kind!=HandEntryKind.Generate && entry.NativeId!=null)
            return Bad<CardSubmission<HandEntryReceipt>>("入手方式、来源或溢出策略与请求不符。");
        var name=kind==HandEntryKind.Take?"Acquire":kind==HandEntryKind.Generate?"CreateInHand":"Draw";
        return Commands.Submit(name,input,(stage,plan)=>StageEntry(stage,input.Owner,plan),cards.GetHandEntry);
    }

    internal Result<StepId> StagePlay(IStagingContext stage,OwnerRef owner,CardPlayRequest request) =>
        request?.Quote==null || !request.Quote.Owner.Equals(owner) ? Bad<StepId>("缺少本人的出牌报价。") : cards.PlayCard(stage,request);

    internal Result<CardSubmission<CardPlayReceipt>> Play(CardCommand<CardPlayRequest> input)
    {
        var quote=input.Request?.Quote;
        if(quote==null || quote.IntentId!=input.Intent)
            return Bad<CardSubmission<CardPlayReceipt>>("出牌意图与报价不符。");
        return Commands.Submit("Play",input,(s,r)=>StagePlay(s,input.Owner,r),cards.GetPlay);
    }

    internal Result<StepId> StageCopy(IStagingContext stage,OwnerRef owner,CardCopyInput r) =>
        cards.CopyCard(stage,owner,r.Expected,r.InstanceId,r.Destination,r.Options);
    internal Result<StepId> StageTransform(IStagingContext stage,OwnerRef owner,CardTransformInput r) =>
        cards.TransformCard(stage,owner,r.Expected,r.InstanceId,r.NativeId);
    internal Result<CardSubmission<CardMovement>> Move(CardCommand<CardMoveInput> x,PhysicalMove kind) =>
        Commands.Submit(kind.ToString(),x,(s,r)=>Commands.StageMove(s,x.Owner,kind,r),Commands.GetMovement);
    internal Result<CardSubmission<CardMovement>> Shuffle(CardCommand<Revision> x) =>
        Commands.Submit("Shuffle",x,(s,r)=>Commands.StageMove(s,x.Owner,PhysicalMove.Shuffle,
            new CardMoveInput(r,"",CardZone.DrawPile)),Commands.GetMovement);

    internal Result<CardSubmission<CardMutationReceipt>> Copy(CardCommand<CardCopyInput> x) =>
        Commands.Submit("Copy",x,(s,r)=>StageCopy(s,x.Owner,r),cards.GetCardMutation);
    internal Result<CardSubmission<CardMutationReceipt>> Transform(CardCommand<CardTransformInput> x) =>
        Commands.Submit("Transform",x,(s,r)=>StageTransform(s,x.Owner,r),cards.GetCardMutation);
    internal Result<CardSubmission<CardMovement>> Discard(CardCommand<CardMoveInput> x)=>Move(x,PhysicalMove.Discard);
    internal Result<CardSubmission<CardMovement>> Burn(CardCommand<CardMoveInput> x)=>Move(x,PhysicalMove.Burn);
    internal Result<bool> HasTag(CardTagInput x)=>string.IsNullOrWhiteSpace(x.Tag)?Bad<bool>("缺少标签。"):Card(x.Card,c=>c.Tags.Contains(x.Tag,StringComparer.Ordinal));
}
