using System;
using System.Collections.Generic;
using Aura.Core.Api.GUI;

namespace Aura.Core.Api.Presentation;

/// <summary>One instance per open book. Read callbacks build descriptions only. Use Write for persistent changes.
/// The host drops callbacks when a page changes and disposes the controller on close.</summary>
public abstract class ArchivePages : IDisposable
{
    public virtual LibraryArchive Source(string chapter,LibraryArchive primary)=>primary;
    public abstract void Bind(ArchiveSpread page);
    public virtual void Dispose(){}
}

/// <summary>Navigation belongs to one live reader. A shortcut remembers the originating page.
/// Refresh invalidates queries and rebinds the visible page, retaining the selected identity.</summary>
public interface IArchiveNavigation:IArchiveOperations
{
    void Open(string chapter,string context="",int? filter=null,bool shortcut=false);
    void Select(string key);
    void Refine(IReadOnlyDictionary<string,string> fields);
}

/// <summary>Operations shared by books and smaller in-game windows. The active host owns back navigation and input.</summary>
public interface IArchiveOperations
{
    void Sheet(Func<ArchiveSheet> render);
    void Confirm(string title,string consequences,Action commit);
    void Back();
    void ReturnToPage(bool origin=false);
    void Refresh();
    void Message(string text);
}

public sealed class ArchiveSpread
{
    public string Chapter {get;}
    public string Context {get;}
    public ArchiveLine? Selected {get;}
    public ArchiveDetails? Details {get;}
    public IReadOnlyDictionary<string,string> Filters {get;internal set;}=new Dictionary<string,string>();
    internal readonly Dictionary<string,string> Fallbacks=new();
    public void Fallback(string imagePath,string placeholderPath)=>Fallbacks[imagePath]=placeholderPath;
    public IReadOnlyList<ArchiveLine> Records {get;}
    internal ArchiveSpread(string id,string context,ArchiveLine? row,ArchiveDetails? info,IReadOnlyList<ArchiveLine> all)
    {Chapter=id;Context=context;Selected=row;Details=info;Records=all;}
    internal readonly Dictionary<string,string> Labels=new();
    internal readonly Dictionary<string,bool> Visibility=new();
    internal readonly Dictionary<string,(string? Icon,ArchiveLine? Row,bool Animate)> Images=new();
    internal readonly Dictionary<string,(Action? Run,string? Label,bool Write)> Actions=new();
    internal readonly Dictionary<string,HoverTable> Hints=new();
    internal readonly Dictionary<string,(string Group,string Key,Action<string>? Drop)> Drags=new();
    internal readonly List<(string Label,Action Run)> Tools=new();
    public void Text(string path,string value)=>Labels[path]=value;
    public void Show(string path,bool visible)=>Visibility[path]=visible;
    public void Image(string path,string? resource)=>Images[path]=(resource,null,false);
    public void Portrait(string path,ArchiveLine? row,bool animate=false)=>Images[path]=(null,row,animate);
    public void Button(string path,Action? run,string? label=null,bool write=false)=>Actions[path]=(run,label,write);
    public void Hint(string path,HoverTable table)=>Hints[path]=table;
    public void Tool(string label,Action run)=>Tools.Add((label,run));
    public void Drag(string path,string group,string key,Action<string>? drop)=>Drags[path]=(group,key,drop);
}

/// <summary>Temporary paired pages use the book's existing paper and ribbon artwork.
/// Navigation and edits of a draft are local. A write action must pass the live reader's input guard.</summary>
public sealed class ArchiveSheet
{
    public ArchiveColumn Left {get;}
    public ArchiveColumn Right {get;}
    public ArchiveSheet(string left,string right){Left=new ArchiveColumn(left);Right=new ArchiveColumn(right);}
}
public sealed class ArchiveColumn
{
    public string Title {get;}
    internal ArchiveColumn(string title)=>Title=title;
    private readonly List<ArchiveControl> items=new();
    public IReadOnlyList<ArchiveControl> Items=>items.AsReadOnly();
    public void Text(string text)=>items.Add(new ArchiveControl(text));
    public void Image(string resource,string fallback)=>items.Add(new ArchiveControl(fallback){Image=resource});
    public void Button(string label,Action action,bool write=false)=>items.Add(new ArchiveControl(label){Run=action,Write=write});
    public void Choice(bool selected,string label,Action action,bool write=false)=>
        items.Add(new ArchiveControl(label){Run=action,Write=write,Role=GUI.GuiActionRole.Choice,Selected=selected});
    public void Primary(string label,Action action,bool write=false)=>
        items.Add(new ArchiveControl(label){Run=action,Write=write,Role=GUI.GuiActionRole.Primary});
    public void Danger(string label,Action action,bool write=false)=>
        items.Add(new ArchiveControl(label){Run=action,Write=write,Role=GUI.GuiActionRole.Danger});
    public void Input(string value,Action<string> edit)=>items.Add(new ArchiveControl(value){Edit=edit});
}
public sealed class ArchiveControl
{
    public string Text {get;}
    public string? Image {get;internal set;}
    public Action? Run {get;internal set;}
    public bool Write {get;internal set;}
    public GUI.GuiActionRole Role {get;internal set;}
    public bool Selected {get;internal set;}
    public Action<string>? Edit {get;internal set;}
    internal ArchiveControl(string text)=>Text=text;
}
