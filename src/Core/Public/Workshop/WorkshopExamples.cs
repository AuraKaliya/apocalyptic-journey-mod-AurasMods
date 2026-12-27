#nullable enable
using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

/// <summary>Register through IResourceApi. The calling session owns the immutable package bytes and lifetime.</summary>
public static class WorkshopExamples
{
    public static ResourceDescriptor Describe(string id, WorkKind kind, Version version, string sha256)
    {
        var resource = kind switch
        {
            WorkKind.Card => ResourceKind.CardTemplate,
            WorkKind.PixelEmoji => ResourceKind.PixelEmoji,
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };
        return new ResourceDescriptor(id, resource, version, "Resources/Workshop/"+id+".json", sha256,
            ResourceSyncPolicy.SyncFromHost);
    }
}

public enum TemplateCategory { Basic=1, Condition, Sequence, Trigger }

public sealed class CardTemplate
{
    public PublishedResourceRef Reference { get; }
    public string Name { get; }
    public TemplateCategory Category { get; }
    public bool Combination { get; }
    public int Order { get; }
    public string PreviewCardId { get; }
    public string Caption { get; }
    internal CardTemplate(PublishedResourceRef reference, string name, TemplateCategory category, int order,
        string previewCardId, string caption, bool combination)
    { Reference=reference; Name=name; Category=category; Order=order; PreviewCardId=previewCardId; Caption=caption; Combination=combination; }
}

/// <summary>ObserveAvailable covers template changes. Templates are never published cards or pool entries.</summary>
public interface IWorkshopExamples
{
    Result<IReadOnlyList<CardTemplate>> ListCardTemplates();
    /// <summary>Requires the current local provider's grant. Returns a detached, unsaved draft owned by the caller.</summary>
    Result<WorkDraft> CopyExample(PublishedResourceRef reference);
}
