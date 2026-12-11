using System;
using System.Collections.Generic;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Combat.Cards;

public readonly struct BattleCardRef
{
    public ScopeRef Battle {get;}
    public OwnerRef Owner {get;}
    public string InstanceId {get;}
    public BattleCardRef(ScopeRef battle,OwnerRef owner,string instanceId)
    {Battle=battle;Owner=owner;InstanceId=instanceId;}
}

public readonly struct AdventureCardRef
{
    public ScopeRef Adventure {get;}
    public OwnerRef Owner {get;}
    public string InstanceId {get;}
    public AdventureCardRef(ScopeRef adventure,OwnerRef owner,string instanceId)
    {Adventure=adventure;Owner=owner;InstanceId=instanceId;}
}

/// <summary>Only proven links are returned. A source is historical evidence and conveys no write authority.</summary>
public sealed class CardIdentity
{
    public BattleCardRef Card {get;}
    public string Definition {get;}
    public AdventureCardRef? AdventureOrigin {get;}
    public BattleCardRef? CopiedFrom {get;}
    public OperationId? CopyOperation {get;}
    public Revision Revision {get;}
    internal CardIdentity(BattleCardRef card,string definition,AdventureCardRef? origin,BattleCardRef? source,OperationId? copy,Revision revision)
    {Card=card;Definition=definition;AdventureOrigin=origin;CopiedFrom=source;CopyOperation=copy;Revision=revision;}
}

public enum CardContributionKind { AddTag, SuppressTag, DescriptionLine }
public enum CardContributionLifetime { Turn, Battle }

/// <summary>Applies only to the specified battle instance. Tags affect CardItem.Tags and Core views.
/// Native consumers reading the shared CardTags index directly retain their original values.
/// Text is an already localized display line.</summary>
public sealed class CardContribution
{
    public string LocalId {get;}
    public string Source {get;}
    public CardContributionKind Kind {get;}
    public string Value {get;}
    public CardContributionLifetime Lifetime {get;}
    public CardContribution(string localId,string source,CardContributionKind kind,string value,CardContributionLifetime lifetime)
    {LocalId=localId;Source=source;Kind=kind;Value=value;Lifetime=lifetime;}
}

public sealed class CardContributionView
{
    public ProviderId Provider {get;}
    public ModuleId Module {get;}
    public OperationId Operation {get;}
    public Revision Revision {get;}
    public CardContribution Spec {get;}
    internal CardContributionView(ProviderId provider,ModuleId module,OperationId operation,Revision revision,CardContribution spec)
    {Provider=provider;Module=module;Operation=operation;Revision=revision;Spec=spec;}
}

public interface ICardInstanceApi
{
    Result<CardIdentity> GetIdentity(BattleCardRef card);
    Result<IReadOnlyList<CardContributionView>> ListContributions(BattleCardRef card);
    /// <summary>Null expected creates or reuses an equivalent declaration. Updating requires the current contribution revision.</summary>
    Result<StepId> SetContribution(IStagingContext stage,BattleCardRef card,CardContribution spec,Revision? expected=null);
    Result<StepId> RemoveContribution(IStagingContext stage,BattleCardRef card,string localId,Revision expected);
}

public readonly struct SetCardContributionInput
{
    public IStagingContext Stage {get;}
    public BattleCardRef Card {get;}
    public CardContribution Spec {get;}
    public Revision? Expected {get;}
    public SetCardContributionInput(IStagingContext stage,BattleCardRef card,CardContribution spec,Revision? expected=null)
    {Stage=stage;Card=card;Spec=spec;Expected=expected;}
}

public readonly struct RemoveCardContributionInput
{
    public IStagingContext Stage {get;}
    public BattleCardRef Card {get;}
    public string LocalId {get;}
    public Revision Expected {get;}
    public RemoveCardContributionInput(IStagingContext stage,BattleCardRef card,string localId,Revision expected)
    {Stage=stage;Card=card;LocalId=localId;Expected=expected;}
}
