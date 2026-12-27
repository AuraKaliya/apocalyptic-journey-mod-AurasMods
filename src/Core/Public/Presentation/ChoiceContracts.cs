using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation
{
    /// <summary>A semantic reference to table artwork, never a file name, address or script instance.</summary>
    public sealed class SelectionArtwork
    {
        public Content.ContentKind Kind {get;}
        public string Definition {get;}
        /// <summary>Use the original card table image instead of a personal visual replacement.</summary>
        public bool UseTableIcon {get;}
        public Content.PublishedResourceRef? CreatorResource {get;}
        public SelectionArtwork(Content.ContentKind kind,string definition,bool useTableIcon=false,
            Content.PublishedResourceRef? creatorResource=null)
        {
            if(kind is not (Content.ContentKind.Card or Content.ContentKind.CardPack or Content.ContentKind.Relic or Content.ContentKind.Blessing or
                Content.ContentKind.Career or Content.ContentKind.Partner)||string.IsNullOrWhiteSpace(definition))
                throw new ArgumentException("A supported content definition is required.");
            if(creatorResource.HasValue&&(kind!=Content.ContentKind.Card||!useTableIcon))
                throw new ArgumentException("A creation source requires a card illustration.");
            Kind=kind;Definition=definition;UseTableIcon=useTableIcon;CreatorResource=creatorResource;
        }
    }
    public sealed class ChoiceOption
    {
        public string Id { get; }
        public string Label { get; }
        public SelectionArtwork? Artwork { get; }
        public bool Current { get; }
        public ChoiceOption(string id,string label,SelectionArtwork? artwork=null,bool current=false)
        { Id=id; Label=label;Artwork=artwork;Current=current; }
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
