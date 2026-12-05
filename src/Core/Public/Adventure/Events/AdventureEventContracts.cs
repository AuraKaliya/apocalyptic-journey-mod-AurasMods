using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Registration;
using Aura.Core.Api.Networking;

namespace Aura.Core.Api.Adventure.Events
{
    public enum EventDecision { Personal, Host, DesignatedMember, Majority, Unanimous }
    public enum EmptyEventAction { NativeEntry, Branch, Block }
    public enum EventChoiceState { AwaitingVotes, Submitted, WaitingForParty, Completed, NeedsReconciliation }
    public sealed class EventOption
    {
        public string Id { get; }
        public string Label { get; }
        public string? DisabledReason { get; }
        public int Gold { get; }
        public string? Branch { get; }
        public int? NativeIndex { get; }
        public EventOption(string id,string label,string? branch=null,int gold=0,string? disabledReason=null,int? nativeIndex=null)
        { Id=id;Label=label;Branch=branch;Gold=gold;DisabledReason=disabledReason;NativeIndex=nativeIndex; }
    }
    public sealed class EventDecisionSpec
    {
        public EventDecision Kind { get; }
        public string? Member { get; }
        public EventDecisionSpec(EventDecision kind=EventDecision.Personal,string? member=null){Kind=kind;Member=member;}
    }
    public sealed class EventPage
    {
        public ScopeRef Adventure { get; }
        public ScopeRef Interaction { get; }
        public string PageId { get; }
        public string EventId { get; }
        public OwnerRef Player { get; }
        public Revision Revision { get; }
        public EventDecisionSpec Decision { get; }
        public IReadOnlyList<EventOption> Options { get; }
        public int PageCount => Math.Max(1,(Options.Count+3)/4);
        internal EventPage(ScopeRef adventure,ScopeRef interaction,string page,string nativeId,OwnerRef player,Revision revision,
            EventDecisionSpec decision,IEnumerable<EventOption> options)
        { Adventure=adventure;Interaction=interaction;PageId=page;EventId=nativeId;Player=player;Revision=revision;Decision=decision;Options=Array.AsReadOnly(options.ToArray()); }
    }
    public enum EventEditKind { Add, Replace, Remove, Clear }
    public sealed class EventOptionEdit
    {
        public EventEditKind Kind { get; }
        public string? Id { get; }
        public EventOption? Option { get; }
        public int? Position { get; }
        public EventOptionEdit(EventEditKind kind,string? id=null,EventOption? option=null,int? position=null)
        {Kind=kind;Id=id;Option=option;Position=position;}
    }
    public sealed class EventChanges
    {
        public IReadOnlyList<EventOptionEdit> Edits { get; }
        public EventDecisionSpec? Decision { get; }
        public EmptyEventAction? OnEmpty { get; }
        public string? EmptyBranchOrReason { get; }
        public EventChanges(IEnumerable<EventOptionEdit>? edits=null,EventDecisionSpec? decision=null,EmptyEventAction? onEmpty=null,string? emptyBranchOrReason=null)
        {Edits=Array.AsReadOnly(edits?.ToArray()??Array.Empty<EventOptionEdit>());Decision=decision;OnEmpty=onEmpty;EmptyBranchOrReason=emptyBranchOrReason;}
    }
    public sealed class EventChoiceReceipt
    {
        public string PageId { get; }
        public string OptionId { get; }
        public OwnerRef Player { get; }
        public OperationId Operation { get; }
        public EventChoiceState Status { get; }
        public int WalletBefore { get; }
        public int WalletAfter { get; }
        public string Reason { get; }
        internal EventChoiceReceipt(string page,string option,OwnerRef player,OperationId op,EventChoiceState status,int before,int after,string reason="")
        {PageId=page;OptionId=option;Player=player;Operation=op;Status=status;WalletBefore=before;WalletAfter=after;Reason=reason;}
    }
    public static class AdventureEventPoints
    {
        public static readonly TransformPoint<EventPage,EventChanges> BeforeOptions=new TransformPoint<EventPage,EventChanges>("Adventure.BeforeEventOptions");
        public static readonly AppendPoint<EventChoiceReceipt> AfterChoice=new AppendPoint<EventChoiceReceipt>("Adventure.AfterEventChoice");
    }
    public interface IEventApi
    {
        Result<EventPage> GetEventOptions(ScopeRef adventure,OwnerRef player);
        Result<EventChanges> SetEventOptions(EditToken token,Revision expected,EventChanges edits);
        Result<EventChoiceReceipt> Choose(EventPage page,string optionId,string intentId);
        Result<EventChoiceReceipt> GetChoiceReceipt(ScopeRef adventure,OperationId operation);
        Result<NetworkTicket> SubmitTeamChoice(EventPage page,string optionId,string intentId);
    }
}
