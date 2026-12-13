using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation
{
    public sealed class ChoiceOption
    {
        public string Id { get; }
        public string Label { get; }
        public ChoiceOption(string id,string label) { Id=id; Label=label; }
    }
    public sealed class ChoiceRequest
    {
        public string Id { get; }
        public ScopeRef Parent { get; }
        public string Title { get; }
        public bool CanCancel { get; }
        public bool AllowReselect { get; }
        public bool AllowInspection { get; }
        public IReadOnlyList<ChoiceOption> Options { get; }
        public string? DialogMessage {get;private set;}
        public bool Destructive {get;private set;}
        /// <summary>Two actions, with focus initially on the first safe action. Dismissal never submits either option.</summary>
        public ChoiceRequest AsDialog(string message,bool destructive=false)
        {
            if(Options.Count!=2||AllowInspection||string.IsNullOrWhiteSpace(message))
                throw new ArgumentException("A confirmation needs two options, no inspectors and a message.");
            var copy=(ChoiceRequest)MemberwiseClone();copy.DialogMessage=message;copy.Destructive=destructive;
            return copy;
        }
        public ChoiceRequest(string id,ScopeRef parent,string title,IEnumerable<ChoiceOption> options,bool canCancel=true,bool allowReselect=true,bool allowInspection=true)
        { Id=id; Parent=parent; Title=title; Options=Array.AsReadOnly(options.ToArray()); CanCancel=canCancel; AllowReselect=allowReselect; AllowInspection=allowInspection; }
    }
    public enum ChoiceStatus { Queued, Active, Suspended, Submitted, Cancelled, Invalidated }
    public sealed class ChoiceState
    {
        public ScopeRef Request { get; }
        public ChoiceStatus Status { get; }
        public string Selection { get; }
        public string Reason { get; }
        internal ChoiceState(ScopeRef request,ChoiceStatus status,string selection="",string reason="")
        { Request=request; Status=status; Selection=selection; Reason=reason; }
    }
    public interface IChoiceApi
    {
        bool HasPendingInput { get; }
        Result<Unit> RegisterInspector(string id,string label,Action<ScopeRef> open);
        Result<ScopeRef> Request(ChoiceRequest request,Func<string,Result<Unit>> submit,Action<ChoiceState>? changed=null);
        Result<ChoiceState> Read(ScopeRef request);
        Result<ChoiceState> Confirm(ScopeRef request,string selectedId);
        Result<ChoiceState> Cancel(ScopeRef request);
        Result<IDisposable> OpenReadOnly(ScopeRef parent);
    }
    /// <summary>Bind an issuer's cancellable choice to its editing page. Disposing withdraws that request on the Core thread.</summary>
    public interface IChoiceViewLifetime
    {
        Result<IDisposable> TrackChoice(ScopeRef request);
    }
}
