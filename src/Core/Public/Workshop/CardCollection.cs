using System;
using System.Collections.Generic;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Workshop;

public enum CardPermission { GameOnly, Personal, Share }

/// <summary>Frozen with the release. Room admission and normal pool admission are separate decisions.</summary>
public sealed class CardPublication
{
    public CardPermission Permission { get; }
    public bool InPool { get; }
    public string Notes { get; }
    public string Signature {get;}
    public CardPublication(CardPermission permission = CardPermission.GameOnly, bool inPool = false, string notes = "",string signature = "")
    { Permission=permission; InPool=inPool; Notes=notes;Signature=signature; }
}

public sealed class CardEdition
{
    public PublishedResourceRef Reference { get; }
    public string LocalId { get; }
    public string Name { get; }
    public long SavedRevision { get; }
    public long PublishedUtc { get; }
    public bool Stopped { get; }
    public bool Active { get; }
    public bool InRoom { get; }
    public CardPublication Policy { get; }
    internal CardEdition(PublishedResourceRef reference,string local,string name,long revision,long utc,bool stopped,
        bool active,bool inRoom,CardPublication policy)
    {
        Reference=reference; LocalId=local; Name=name; SavedRevision=revision; PublishedUtc=utc;
        Stopped=stopped; Active=active; InRoom=inRoom; Policy=policy;
    }
}

/// <summary>File previews have no editor or library side effects.</summary>
public sealed class CardImport
{
    public WorkDraft Preview { get; }
    public string ExistingId { get; }
    public bool Exact { get; }
    public WorkDraft? PriorOriginal {get;internal set;}
    public Version? PriorVersion {get;internal set;}
    public string Signature {get;internal set;}="";
    public bool Allowed { get; }
    internal CardImport(WorkDraft draft,string existing,bool exact,bool allowed)
    { Preview=draft; ExistingId=existing; Exact=exact; Allowed=allowed; }
}

public interface ICardFileSelection
{
    Result<IDisposable> ChooseCards(Action<Result<IReadOnlyList<WorkImportFile>>> completed);
    Result<IDisposable> ChooseFragment(Action<Result<WorkSavedFragment>> completed);
}

public interface ICardCollection:ICardFileSelection
{
    Result<Unit> SetFavorite(WorkDraft draft,bool favorite);
    Result<IReadOnlyList<CardEdition>> Editions();
    Result<Unit> SetPublishing(PublishedResourceRef latest,bool enabled);
    Result<Unit> CheckSharing(WorkDraft draft,bool withoutArt=false);
    Result<WorkRelease> PublishCard(WorkDraft saved,Version version,CardPublication policy);
    Result<WorkEditSession> CopyRelease(PublishedResourceRef reference);
    Result<WorkEditSession> RestoreRelease(WorkEditSession editor,PublishedResourceRef reference);
    Result<CardImport> InspectCard(WorkImportFile file,int index);
    /// <summary>Read the local library once. Results retain each requested file's order and independent failure.</summary>
    Result<IReadOnlyList<Result<CardImport>>> InspectCards(IReadOnlyList<(WorkImportFile File,int Index)> requests);
    Result<WorkEditSession> ImportCard(WorkImportFile file,int index);
    Result<string> ExportWithoutArt(WorkDraft draft);
    Result<Unit> RenameFragment(WorkSavedFragment fragment,string name);
    Result<string> ExportFragment(WorkSavedFragment fragment);
    Result<WorkSavedFragment> ImportFragment(string name,string fragment);
    Result<WorkBlueprint> PreviewFragment(string fragment);
}
