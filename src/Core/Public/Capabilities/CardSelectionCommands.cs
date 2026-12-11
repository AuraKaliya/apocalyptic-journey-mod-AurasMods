using System;
using System.Collections.Generic;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Presentation;

namespace Aura.Core.Api.Capabilities;

/// <summary>从抽牌堆、弃牌堆或先抽区固定原候选。只执行一次，取消及空池均不取牌。</summary>
public sealed class SelectCardPlan
{
    public string Title { get; }
    public CardZone Source { get; }
    public bool Copy { get; }
    public string? RequiredTag { get; }
    public OverflowPolicy Overflow { get; }
    public SelectCardPlan(string title,CardZone source,bool copy=false,string? requiredTag=null,OverflowPolicy? overflow=null)
    { Title=title; Source=source; Copy=copy; RequiredTag=requiredTag; Overflow=overflow??new OverflowPolicy(); }
}

public enum CardSelectionStatus { Waiting, Empty, Cancelled, Invalidated, Submitted, Rejected, NeedsReconciliation }

public sealed class SelectedCardReceipt
{
    public string Intent { get; }
    public CardSelectionStatus Status { get; }
    public string? SelectedInstance { get; }
    public Receipt? Submission { get; }
    public CoreError? Error { get; }
    internal SelectedCardReceipt(string intent,CardSelectionStatus status,string? selected=null,Receipt? submission=null,CoreError? error=null)
    { Intent=intent; Status=status; SelectedInstance=selected; Submission=submission; Error=error; }
}

public readonly struct ChoiceLookup
{
    public ScopeRef Battle { get; }
    public OwnerRef Owner { get; }
    public string Intent { get; }
    public ChoiceLookup(ScopeRef battle,OwnerRef owner,string intent){Battle=battle;Owner=owner;Intent=intent;}
}

public readonly struct ChooseCardsInput
{
    public ScopeRef Battle { get; }
    public CardSelectionRequest Request { get; }
    public Func<CombatCardView,bool> Eligible { get; }
    public Action<CardSelectionResult> Complete { get; }
    public ChooseCardsInput(ScopeRef battle,CardSelectionRequest request,Func<CombatCardView,bool> eligible,Action<CardSelectionResult> complete)
    {Battle=battle;Request=request;Eligible=eligible;Complete=complete;}
}

public static partial class GameCapabilities
{
    public static class Interaction
    {
        public static readonly CapabilityKey<ChooseCardsInput,Unit> ChooseCards=new("Core",CapabilityKind.Action,"Interaction.ChooseCards");
    }

    public static partial class Cards
    {
        public static readonly CapabilityKey<CardCommand<SelectCardPlan>,SelectedCardReceipt> SelectAndAcquire=new("Core",CapabilityKind.Action,"Cards.SelectAndAcquire");
        public static readonly CapabilityKey<ChoiceLookup,SelectedCardReceipt> GetSelectionReceipt=new("Core",CapabilityKind.Query,"Cards.GetSelectionReceipt");
    }
}
