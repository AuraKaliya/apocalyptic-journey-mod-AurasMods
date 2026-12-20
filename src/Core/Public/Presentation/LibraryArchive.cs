using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Content;
using Aura.Core.Api.Operations;

namespace Aura.Core.Api.Presentation;

/// <summary>Read-only card. Character art and ordinary item icons are separate slots.
/// Slot is one-based in the optional six-place strip and is independent of search order.</summary>
public sealed class ArchiveLine
{
    /// <summary>Stable individual or item identity for selection across spreads. Names may repeat.</summary>
    public string Key { get; }="";
    public IReadOnlyDictionary<string,string> Facets {get;private set;}=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(new Dictionary<string,string>());
    public ArchiveLine WithFacets(IDictionary<string,string> fields)
    {
        var copy=(ArchiveLine)MemberwiseClone();
        copy.Facets=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(new Dictionary<string,string>(fields,StringComparer.Ordinal));
        return copy;
    }
    public string? Icon { get; }
    public Func<ArchiveDetails>? Describe { get; }
    public string Name { get; }
    public string Detail { get; }
    public string Note { get; }
    public CharacterAppearance? Avatar { get; private set; }
    public CharacterAppearance? Portrait { get; private set; }
    public int? Slot { get; }
    public ArchiveLine(string name,string detail,string note)
    { Name=name; Detail=detail; Note=note; }
    public ArchiveLine(string key,string name,string detail,string note,int? slot,
        string? icon,Func<ArchiveDetails> describe) : this(name,detail,note)
    { Key=key; Icon=icon; Slot=slot; Describe=describe; }

    /// <summary>Archive details never follow a personal outfit. A familiar may deliberately reuse its own face.</summary>
    public ArchiveLine WithAppearance(CharacterAppearance avatar,CharacterAppearance portrait)
    {
        if(avatar==null || portrait==null || avatar.Subject!=portrait.Subject || avatar.Form!=portrait.Form ||
           avatar.Motion!=AppearanceMotion.Still || !(avatar.Use switch
           {
               ResourceUse.Avatar or ResourceUse.ChoiceIcon=>portrait.Use==ResourceUse.ArchivePortrait && portrait.Motion==AppearanceMotion.Still,
               ResourceUse.FamiliarAvatar=>portrait.Use is ResourceUse.FamiliarPortrait or ResourceUse.FamiliarAvatar && portrait.Motion==AppearanceMotion.Still,
               ResourceUse.SpiritAvatar=>portrait.Use==ResourceUse.SpiritPortrait && portrait.Motion is AppearanceMotion.Still or AppearanceMotion.Frames,
               _=>false
           }))throw new ArgumentException("Archive avatar and portrait must describe the same subject and form.");
        var copy=(ArchiveLine)MemberwiseClone();
        copy.Avatar=avatar; copy.Portrait=portrait;
        return copy;
    }
}

/// <summary>Read-only Value.* text slots and zero-based Art.* slots. Use published image IDs or
/// GameMedia.Sprite addresses. The equipment book indexes by position. Missing text stays blank.</summary>
public sealed class ArchiveDetails
{
    public IReadOnlyDictionary<string,string> Fields { get; }
    public IReadOnlyList<string?> Icons { get; }
    public ArchiveDetails(IReadOnlyDictionary<string,string> fields,params string?[] icons)
    {
        Fields=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(fields.ToDictionary(x=>x.Key,x=>x.Value));
        Icons=Array.AsReadOnly(icons.ToArray());
    }
}

/// <summary>Optional provider-owned book. Inventory always opens the global collection.
/// A shortcut may carry a selected subject as presentation context, without changing inventory ownership.</summary>
public sealed class ArchiveBook
{
    /// <summary>Mount on the moonlit house scene instead of the legacy library ribbon.</summary>
    public HouseEntrance? Entrance {get;private set;}
    public ArchiveBook AtHouse(HouseEntrance entrance)
    {
        var copy=(ArchiveBook)MemberwiseClone();
        copy.Entrance=entrance??throw new ArgumentNullException(nameof(entrance));
        return copy;
    }
    internal string? OperationPrefab {get;private set;}
    internal Func<IArchiveNavigation,ArchivePages>? Factory {get;private set;}
    internal Func<Result<Unit>>? OpenPanel {get;private set;}
    internal Func<bool>? PanelVisible {get;private set;}
    internal Action? DismissPanel {get;private set;}
    /// <summary>Open an owner-registered overlay from a house portal. Losing the house closes the overlay.</summary>
    public ArchiveBook WithHousePanel(Func<Result<Unit>> open,Func<bool> visible,Action dismiss)
    {
        var copy=(ArchiveBook)MemberwiseClone();
        copy.OpenPanel=open??throw new ArgumentNullException(nameof(open));
        copy.PanelVisible=visible??throw new ArgumentNullException(nameof(visible));
        copy.DismissPanel=dismiss??throw new ArgumentNullException(nameof(dismiss));
        return copy;
    }
    /// <summary>Return a declaration with a provider-owned controller.</summary>
    public ArchiveBook WithPages(Func<IArchiveNavigation,ArchivePages> create,string? operationPrefab=null)
    {
        var copy=(ArchiveBook)MemberwiseClone();
        copy.OperationPrefab=operationPrefab;
        copy.Factory=create??throw new ArgumentNullException(nameof(create));
        return copy;
    }
    public string Bundle { get; }
    public string Prefab { get; }
    /// <summary>Lower values appear first in the library. Ties follow provider and local ID.</summary>
    public int Order { get; }
    /// <summary>Ordered sibling spreads that share one selected record. Each key names
    /// Bookmarks/KEY and Pages/KEY in the provider prefab.</summary>
    public IReadOnlyList<string> Chapters { get; }=Array.Empty<string>();
    public ArchiveBook(string bundle,string prefab,IEnumerable<string> chapters,int order=0)
    { Bundle=bundle;Prefab=prefab;Order=order;Chapters=Array.AsReadOnly(chapters.ToArray()); }
}

/// <summary>Bound to one open page. Search is local to the snapshot. Empty text and option
/// indices 0, 0 return the full collection including occupied slots.</summary>
public delegate IReadOnlyList<ArchiveLine> ArchiveQuery(string text, int filter, int sort);

public sealed class LibraryArchive
{
    public string Id { get; }
    public string Title { get; }
    public string Placeholder { get; }
    public IReadOnlyList<string> Filters { get; }
    public IReadOnlyList<string> Sorts { get; }
    public Func<Result<ArchiveQuery>> Open { get; }
    /// <summary>Optional strip below the results. Supply both its title and a provider-owned
    /// PNG filename under Resources/GUI, or omit both to hide the strip.</summary>
    public string? StripTitle { get; }
    public string? EmptySlotImage { get; }
    public ArchiveBook? Book { get; }
    public LibraryArchive(string id, string title, string placeholder, IEnumerable<string> filters,
        IEnumerable<string> sorts,Func<Result<ArchiveQuery>> open,ArchiveBook book)
        : this(id,title,placeholder,filters,sorts,open,null,null) { Book=book; }
    public LibraryArchive(string id, string title, string placeholder, IEnumerable<string> filters,
        IEnumerable<string> sorts, Func<Result<ArchiveQuery>> open)
        : this(id,title,placeholder,filters,sorts,open,null,null) { }
    public LibraryArchive(string id, string title, string placeholder, IEnumerable<string> filters,
        IEnumerable<string> sorts, Func<Result<ArchiveQuery>> open, string? stripTitle, string? emptySlotImage)
    {
        Id=id; Title=title; Placeholder=placeholder; Filters=Array.AsReadOnly(filters.ToArray());
        Sorts=Array.AsReadOnly(sorts.ToArray()); Open=open;
        StripTitle=stripTitle; EmptySlotImage=emptySlotImage;
    }
}

/// <summary>One entry per provider and ID. Duplicate declarations are idempotent. A conflicting
/// title, placeholder, option list, strip, handler or module is rejected. The module owns its registration.
/// At most ten choices fit in each popup.</summary>
public interface ILibraryArchiveApi
{
    Result<Unit> Register(LibraryArchive archive);
}
