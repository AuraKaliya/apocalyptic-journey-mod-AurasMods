#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Simulation;

namespace Aura.Core.Api.Workshop
{
    public enum WorkKind { Card, PixelEmoji }
    public enum WorkNodeKind { Start, Damage, Shield, Heal, Named }
    public enum WorkTrigger { Use, Draw, Discard }

    /// <summary>Coordinates start at the upper left. Each frame contains unpremultiplied RGBA bytes in row order.</summary>
    public sealed class PixelFrame
    {
        public int DurationMs { get; set; } = 150;
        public byte[] Rgba { get; set; } = Array.Empty<byte>();
    }

    public sealed class PixelArt
    {
        public int Width { get; set; }
        public int Height { get; set; }
        public bool PlayOnce { get; set; }
        /// <summary>Direct drawings and local reference pictures start as personal originals.</summary>
        public string Source { get; set; } = "original";
        public List<PixelFrame> Frames { get; set; } = new List<PixelFrame>();
    }

    /// <summary>Flow has one output "next" and one input "in". An effect's target and amount are typed value inputs.</summary>
    public sealed class WorkNode
    {
        public string Id { get; set; } = "";
        public WorkNodeKind Kind { get; set; }
        /// <summary>Applies to an entry node. The default trigger is use.</summary>
        public WorkTrigger Trigger { get; set; } = WorkTrigger.Use;
        public SimulationTarget Target { get; set; } = SimulationTarget.Selected;
        public int Amount { get; set; } = 1;
        public string Scheme { get; set; } = "";
        public string SchemeVersion { get; set; } = "";
    }

    public sealed class WorkEdge
    {
        public string From { get; set; } = "";
        public string Output { get; set; } = "next";
        public string To { get; set; } = "";
        public string Input { get; set; } = "in";
        /// <summary>Blueprint editor layout only, from output to input.</summary>
        public List<WorkWaypoint> Waypoints { get; set; } = new();
    }

    /// <summary>Editable local data. Saving may keep an incomplete graph. Publishing validates it and freezes a copy.</summary>
    public sealed class WorkContent
    {
        public string Name { get; set; } = "";
        /// <summary>The active override. An automatic blueprint derives its face from the compiled rules.
        /// Public editions carry the resolved text, never an inactive author's buffer.</summary>
        public string Description
        {
            get => UseCustomDescription ? CustomDescription : "";
            set { CustomDescription = value; UseCustomDescription = !string.IsNullOrWhiteSpace(value); }
        }
        public bool UseCustomDescription { get; set; }
        public string CustomDescription { get; set; } = "";
        /// <summary>Opaque identity of the effects last reviewed alongside the author's text.</summary>
        public string ReviewedEffects { get; set; } = "";
        public string GameIcon { get; set; } = "Icon/Card/卡面占位";
        public int Cost { get; set; } = 1;
        public int Rarity { get; set; } = 1;
        /// <summary>Use the native card disposition and round retention tags.</summary>
        public bool Burnout { get; set; }
        public bool Retain { get; set; }
        public string WorkTitle { get; set; } = "";
        public string PersonalNote { get; set; } = "";
        public string Origin { get; set; } = "";
        public bool PersonalOnly { get; internal set; }
        public string Note { get; set; } = "";
        public List<string> ImportReview { get; set; } = new List<string>();
        /// <summary>Private references retained for author review. Only active dependencies and art enter a release.</summary>
        public List<OriginalWorkReference> OriginalReferences { get; set; } = new List<OriginalWorkReference>();
        public List<WorkNode> Nodes { get; set; } = new List<WorkNode>();
        public List<WorkEdge> Edges { get; set; } = new List<WorkEdge>();
        /// <summary>A typed blueprint has its own nodes and ports. Clear the simple Nodes and Edges collections when adopting one.</summary>
        public WorkBlueprint? Blueprint { get; set; }
        public PixelArt? Art { get; set; }
        public List<PublishedResourceRef> Dependencies { get; set; } = new List<PublishedResourceRef>();
    }

    /// <summary>Stable draft identity and the author's latest saved title. Does not open any editor.</summary>
    public sealed class DraftSummary
    {
        public string LocalId {get;}
        public string Name {get;}
        public string Title {get;}
        public bool Favorite {get;}
        public long CreatedUtc {get;}
        public long SavedUtc {get;}
        public long Revision {get;}
        internal DraftSummary(string id,string name,string title="",bool favorite=false,long created=0,long saved=0,long revision=0)
        { LocalId=id;Name=name;Title=string.IsNullOrWhiteSpace(title)?name:title;Favorite=favorite;CreatedUtc=created;SavedUtc=saved;Revision=revision; }
    }

    public sealed class WorkDraft
    {
        public WorkKind Kind { get; }
        public string LocalId { get; }
        public ResourceId Resource { get; }
        public Revision Revision { get; }
        public WorkContent Content { get; }
        public bool HasImportOriginal { get; }
        internal bool PreviewOnly { get; set; }
        internal WorkDraft(WorkKind kind, string localId, ResourceId resource, Revision revision, WorkContent content,bool hasImportOriginal=false)
        { Kind = kind; LocalId = localId; Resource = resource; Revision = revision; Content = content; HasImportOriginal=hasImportOriginal; }
    }

    /// <summary>Consumers use these categories to offer repairs independently of the display language.</summary>
    public enum WorkDiagnosticKind { General, UnusedNode, StatusSourceChanged }

    public sealed class WorkDiagnostic
    {
        public WorkDiagnosticKind Kind { get; }
        public string Path { get; }
        public string Message { get; }
        public bool RequiresUseTarget => TargetConflictAt.HasValue;
        public WorkTrigger? TargetConflictAt { get; }
        internal WorkDiagnostic(string path, string message, WorkTrigger? targetConflictAt = null,
            WorkDiagnosticKind kind = WorkDiagnosticKind.General)
        { Path = path; Message = message; TargetConflictAt = targetConflictAt; Kind = kind; }
    }

    public sealed class WorkRelease
    {
        public PublishedResourceRef Reference { get; }
        public WorkKind Kind { get; }
        public WorkContent Content { get; }
        public string? NativeCardId { get; }
        public CardPublication Policy { get; }
        public bool ProviderExample { get; internal set; }
        public bool CanCopy { get; internal set; }
        public string Automatic { get; }
        internal WorkRelease(PublishedResourceRef reference, WorkKind kind, WorkContent content, string? nativeCardId, CardPublication? policy=null,string automatic="")
        { Reference = reference; Kind = kind; Content = content; NativeCardId = nativeCardId; Policy=policy??new CardPublication(); Automatic=automatic; }
    }

    /// <summary>Provider-owned declarative expansion. Each element is a built-in damage, shield or healing node.</summary>
    public sealed class WorkScheme
    {
        public string LocalId { get; }
        public Version Version { get; }
        public IReadOnlyList<WorkNode> Effects { get; }
        public WorkScheme(string localId, Version version, IEnumerable<WorkNode> effects)
        { LocalId = localId; Version = version; Effects = Array.AsReadOnly(effects.ToArray()); }
    }

    public sealed class EmojiDelivery
    {
        public IReadOnlyList<string> Submitted { get; }
        public IReadOnlyList<string> Unavailable { get; }
        internal EmojiDelivery(IEnumerable<string> submitted, IEnumerable<string> unavailable)
        { Submitted = Array.AsReadOnly(submitted.ToArray()); Unavailable = Array.AsReadOnly(unavailable.ToArray()); }
    }

    public interface IWorkshopApi
    {
        Result<IDisposable> RegisterScheme(WorkScheme scheme);
        Result<IReadOnlyList<DraftSummary>> ListDrafts(WorkKind kind);
        Result<WorkDraft> OpenDraft(WorkKind kind, string localId, bool create = false);
        Result<WorkDraft> SaveDraft(WorkDraft draft);
        Result<IReadOnlyList<WorkDiagnostic>> ValidateDraft(WorkDraft draft);
        /// <summary>Publishes the saved revision. Exact repeat retrieves the same release. Historical references remain readable.</summary>
        Result<WorkRelease> PublishDraft(WorkDraft draft, Version version);
        /// <summary>Stages the exact saved edition in the author's transaction. Its reference is advertised after commit.</summary>
        Result<PublishedResourceRef> PublishDraft(IStagingContext write, WorkDraft draft, Version version);
        Result<WorkRelease> ReadRelease(PublishedResourceRef reference);
        Result<IReadOnlyList<PublishedResourceRef>> ListAvailable(WorkKind kind);
        Result<IDisposable> ObserveAvailable(Action changed);
        Result<IReadOnlyList<PublishedResourceRef>> ListFavoriteEmojis();
        Result<Unit> SetFavoriteEmoji(PublishedResourceRef reference, bool favorite);
        Result<EmojiDelivery> SendEmoji(PublishedResourceRef reference);
        /// <summary>Uses the same isolated single-step rules as a battle preview. A null snapshot uses a private sample encounter.</summary>
        Result<SimulationStep> PreviewCard(WorkDraft draft, BattleSnapshot? snapshot, string? target, IReadOnlyList<string> knownRandomTargets);
    }

    public sealed class WorkshopCardText
    {
        public string Automatic { get; }
        public string Effects { get; }
        public IReadOnlyList<WorkDiagnostic> Issues { get; }
        public bool NeedsReview(WorkContent content) =>
            content.UseCustomDescription && !string.IsNullOrWhiteSpace(content.Description) &&
            Effects.Length > 0 && Effects != content.ReviewedEffects && content.Description != Automatic;
        internal WorkshopCardText(string automatic, string effects, IReadOnlyList<WorkDiagnostic> issues)
        { Automatic = automatic; Effects = effects; Issues = issues; }
    }

    public interface IWorkshopDescriptionApi
    {
        /// <summary>Reads the current editor content. Never writes generated text back to the draft.</summary>
        Result<string> DescribeCard(WorkDraft draft);
        /// <summary>Read the generated version independently of the active selection. Layout changes do not alter Effects.</summary>
        Result<WorkshopCardText> InspectCardText(WorkDraft draft);
    }

    public interface IWorkshopTriggerPreview
    {
        /// <summary>Draw and discard simulate the effects after the native card move. Only use can spend energy or supply a selected target.</summary>
        Result<SimulationStep> PreviewTrigger(WorkDraft draft, WorkTrigger trigger, BattleSnapshot? snapshot, string? target,
            IReadOnlyList<string> knownRandomTargets);
    }
}
