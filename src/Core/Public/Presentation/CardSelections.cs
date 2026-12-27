using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Combat.Cards;
using Aura.Core.Api.Combat.Careers;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

/// <summary>Limits apply to the live candidates. A smaller pool lowers the minimum.
/// Only an explicit cancellation has Cancelled=true. Expiration never executes the result handler.</summary>
public sealed class CardSelectionRequest
{
    public bool RefreshPool { get; }
    public bool RequiresBattleDeck { get; }
    public string Channel { get; }
    public string Title { get; }
    public int Minimum { get; }
    public int Maximum { get; }
    public string? CancelLabel { get; }
    public bool CompleteAtLimit { get; }
    public bool SelectFirstShownOnCancel { get; private set; }
    public bool WaitForPool { get; private set; }
    /// <summary>Keep a live request queued while the host is still opening its card zones.
    /// Empty pools complete normally. Scope expiry and evaluation errors still end the request.</summary>
    public CardSelectionRequest WithPoolWait()
    {
        var copy=(CardSelectionRequest)MemberwiseClone();
        copy.WaitForPool=true;
        return copy;
    }
    public GuiText? LocalizedTitle { get; private set; }
    public GuiText? Instruction { get; private set; }
    public GuiText? LocalizedCancel { get; private set; }
    /// <summary>Local text for the picker. Leaves the record title, cancellation policy and physical choices intact.</summary>
    public CardSelectionRequest WithPresentation(GuiText title,GuiText instruction,GuiText? cancel=null)
    {
        if(cancel!=null&&CancelLabel==null)throw new InvalidOperationException("This choice cannot be cancelled.");
        var copy=(CardSelectionRequest)MemberwiseClone();
        copy.LocalizedTitle=title??throw new ArgumentNullException(nameof(title));
        copy.Instruction=instruction??throw new ArgumentNullException(nameof(instruction));
        copy.LocalizedCancel=cancel;
        return copy;
    }
    /// <summary>For a single choice, explicitly closing returns the first card the player saw.
    /// If that physical card is no longer eligible, present the current pool again.</summary>
    public CardSelectionRequest WithFirstShownOnCancel()
    {
        if(Maximum!=1||CancelLabel==null)throw new InvalidOperationException("A cancellable single choice is required.");
        var copy=(CardSelectionRequest)MemberwiseClone();
        copy.SelectFirstShownOnCancel=true;
        return copy;
    }
    public CardSelectionRequest(string title,int minimum,int maximum,string? cancelLabel=null,bool completeAtLimit=false,string channel="",bool refreshPool=false,bool requiresBattleDeck=false)
    {
        if(string.IsNullOrWhiteSpace(title)||minimum<0||maximum<1||minimum>maximum)
            throw new ArgumentException("Invalid card selection limits or title.");
        RefreshPool=refreshPool;RequiresBattleDeck=requiresBattleDeck;Channel=channel;Title=title;Minimum=minimum;Maximum=maximum;CancelLabel=cancelLabel;
        CompleteAtLimit=completeAtLimit||minimum==maximum&&maximum==1;
    }
}
public sealed class CardSelectionResult
{
    public bool Cancelled { get; }
    public IReadOnlyList<CombatCardView> Selected { get; }
    public IReadOnlyList<CombatCardView> Candidates { get; }
    public IReadOnlyList<CombatCardView> RemainingOriginal { get; }
    internal string? OutcomeDefinition,OutcomeInstance,OutcomeLabel;
    /// <summary>Report the actual committed replacement for cancellation or an empty pool.
    /// This only annotates the local battle record and cannot execute or redirect the selection.</summary>
    public void ReportOutcome(string definition,string? instance,string label)
    {
        if(string.IsNullOrWhiteSpace(definition)||string.IsNullOrWhiteSpace(label))throw new ArgumentException("Missing card identity.");
        if(!string.IsNullOrEmpty(instance)&&!Candidates.Any(c=>c.InstanceId==instance&&c.NativeId==definition))
            throw new ArgumentException("The reported card is not an original candidate.");
        OutcomeDefinition=definition;OutcomeInstance=instance;OutcomeLabel=label;
    }
    internal CardSelectionResult(bool cancelled,CombatCardView[] selected,CombatCardView[] current,CombatCardView[] remaining)
    {Cancelled=cancelled;Selected=Array.AsReadOnly(selected);Candidates=Array.AsReadOnly(current);RemainingOriginal=Array.AsReadOnly(remaining);}
}
/// <summary>Optional capability of IChoiceApi. Reads only the caller's local combatant.
/// The predicate is read-only and is re-evaluated at admission and submission. An empty pool completes immediately.</summary>
public interface ICardSelectionApi
{
    Result<Unit> ChooseCards(ScopeRef battle,CardSelectionRequest request,Func<CombatCardView,bool> eligible,Action<CardSelectionResult> complete);
}
/// <summary>Available on live career turns. Continuations are scoped to the originating actor.
/// Automated units resolve locally, in the authority's current action, without opening a player request.</summary>
public interface ICardSelectionTurn
{
    bool IsChoosing(string channel);
    void ChooseCards(CardSelectionRequest request,Func<CombatCardView,bool> eligible,
        Action<ICareerBoardTurn,CardSelectionResult> complete,bool requireOriginalTarget=false,
        Func<IReadOnlyList<CombatCardView>,IEnumerable<string>>? automatic=null);
}
