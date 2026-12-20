using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation.Library;

/// <summary>One book owns the navigation, per-page search state and selected identities until the library closes.</summary>
internal sealed partial class ArchiveBookView : MonoBehaviour, IArchiveNavigation
{
    private sealed class SourceState
    {
        internal ArchiveQuery? Query;
        internal IReadOnlyList<ArchiveLine> All=Array.Empty<ArchiveLine>();
        internal string Selection="";
        internal Dictionary<string,string> Filters=new(StringComparer.Ordinal);
        internal bool Dirty=true;
    }
    private readonly List<GameObject> suspended=new();
    private readonly Dictionary<string,BookGrid> grids=new();
    private readonly Dictionary<LibraryArchive,SourceState> sources=new();
    private readonly Dictionary<string,LibraryArchive> lists=new();
    private readonly Stack<(string Chapter,string Context,GameObject? Focus)> history=new();
    private LibraryArchive archive=null!;
    private ArchivePages controller=null!;
    private IReadOnlyList<string> tabs=null!;
    internal string Provider="",Module="";
    private readonly Dictionary<string,(string Query,int Category,int Order,string Selection,Dictionary<string,string> Filters)> savedSearch=new();
    private string chapter="",context="";
    private bool closed,busy;
    private Action? onClose;
    private Func<bool> live=null!,writable=null!;
    private BookArtwork art=null!;
    private Sprite? ribbonArt;
    private TMP_FontAsset font=null!;
    private int generation;
    private Action<string> log=null!;
    private ArchiveRibbon? entry;
    private Transform pages=null!,marks=null!;
    private Image? actor;
    private Sprite[] frames=Array.Empty<Sprite>();
    private int frame;
    private float nextFrame;

    internal void Show(LibraryArchive definition,HouseManager house,Transform content,ArchiveRibbon ribbon,
        BookArtwork artwork,Action<string> write,Action finish,Func<bool> live,Func<bool> writable)
    {
        entry=ribbon;
        var window=house.WindowItemParent.parent.parent;
        var left=content.Find("Left");
        var right=content.Find("Right");
        var exit=window.Find("ExitButton");
        var title=left.Find("Title").GetComponent<TMP_Text>();
        if(!exit || !right || !house.WindowButtonParent || !title.font)
            throw new InvalidOperationException("Missing book host or navigation");
        var red=right.Find("按钮1/Normal/Top")?.GetComponent<Image>()?.sprite;
        var cross=exit.Find("Normal")?.GetComponentsInChildren<Image>(true).FirstOrDefault(i=>i.sprite!=null)?.sprite;
        Bind(definition,title.font,title.gameObject.layer,red,cross,artwork,write,finish,live,writable);
        if(closed)return;
        Suspend(house.WindowButtonParent);
        Suspend(left);Suspend(right);Suspend(exit);
        Suspend(window.Find("Doll1"));Suspend(window.Find("Doll2"));
    }

    internal void Bind(LibraryArchive definition,TMP_FontAsset face,int layer,Sprite? red,Sprite? cross,
        BookArtwork artwork,Action<string> write,Action finish,Func<bool> live,Func<bool> writable)
    {
        this.live=live;this.writable=writable;
        onClose=finish;archive=definition;log=write;art=artwork;
        pages=transform.Find("Pages");marks=transform.Find("Bookmarks");
        if(!pages||!marks||!face)throw new InvalidOperationException("Missing book pages or font");
        font=face;ribbonArt=red;
        foreach(var node in GetComponentsInChildren<Transform>(true))node.gameObject.layer=layer;
        foreach(var text in GetComponentsInChildren<TMP_Text>(true))
        {
            text.font=font;
            text.fontSharedMaterial=font.material;
            text.richText=false;
            if(text.text=="▾" && !font.HasCharacter('▾'))text.text="▼";
            if(text.text=="✧" && !font.HasCharacter('✧'))text.text="◇";
        }
        var close=transform.Find("Close").GetComponent<Button>();
        if(cross!=null)
        {
            var image=close.GetComponent<Image>();
            image.sprite=cross;image.color=Color.white;image.preserveAspect=true;
            close.transform.Find("Cross").gameObject.SetActive(false);
        }
        close.onClick.AddListener(Close);
        var book=definition.Book!;
        controller=book.Factory?.Invoke(this)??throw new InvalidOperationException("Missing archive controller");
        tabs=book.Chapters;
        foreach(string id in tabs)
        {
            var source=controller.Source(id,archive);
            if(!ArchiveCatalog.ValidSource(source))throw new InvalidOperationException("档案数据源无效 "+id);
            lists.Add(id,source);
            if(!sources.ContainsKey(source))sources.Add(source,new SourceState());
            marks.Find(id).GetComponent<Button>().onClick.AddListener(()=>Guard(()=>Open(id)));
            foreach(var b in pages.Find(id+"/Right").GetComponentsInChildren<Button>(true))
            {
                if(red==null||b.transform.Find("Label")==null)continue;
                var image=b.GetComponent<Image>();image.sprite=red;image.color=Color.white;image.type=Image.Type.Simple;
            }
        }
        Open(tabs[0]);if(closed)return;
        gameObject.SetActive(true);
        EventSystem.current?.SetSelectedGameObject(marks.Find(tabs[0]).gameObject);
    }
    private ArchiveQuery? Read(LibraryArchive source)
    {
        try
        {
            var result=source.Open();
            if(result.IsSuccess)return result.Value;
            Diag.For(log, "gui.library.source-failed")?.Write(("id", source.Id), ("reason", result.Error.Message));
        }
        catch(Exception ex)
        { Diag.For(log, "gui.library.source-failed")?.Write(("id", source.Id), ("reason", ex.GetBaseException())); }
        return null;
    }
    private void Suspend(Transform? t)
    {
        if(t==null || !t.gameObject.activeSelf)return;
        suspended.Add(t.gameObject);
        t.gameObject.SetActive(false);
    }

    private void Guard(Action run)
    {
        if(closed||busy)return;
        if(!live()){Close();return;}
        busy=true;
        try{run();}
        catch(Exception e){Diag.For(log,"gui.library.chapter-failed")?.Write(("key",chapter),("reason",e.GetBaseException()));Message(e.GetBaseException().Message);}
        finally{busy=false;}
    }
    private void Invoke(int epoch,Action action,bool write)
    {
        if(epoch!=generation||closed)return;
        Guard(()=>{
            if(write&&!writable()){Message("当前有待处理的选择或本人资料不可写。请先返回完成原操作。");return;}
            if(write)foreach(var state in sources.Values)state.Dirty=true;
            if(write)Diag.For(log,"gui.library.action")?.Write(("provider",Provider),("module",Module),("archive",archive.Id),("page",chapter),("status","Submit"));
            action();
        });
    }
    public void Open(string id,string argument="",int? filter=null,bool shortcut=false)
    {
        if(closed||!lists.ContainsKey(id))return;
        if(shortcut&&chapter.Length!=0)history.Push((chapter,context,UnityViewHost.SelectedObject));
        else history.Clear();
        Enter(id,argument,filter);
    }
    private void Enter(string id,string argument,int? filter)
    {
        ClearSheets();
        if(grids.TryGetValue(chapter,out var previous))previous.HideMenu();
        if(grids.TryGetValue(chapter,out var leaving)&&savedSearch.TryGetValue(chapter,out var original)&&(id!=chapter||context!=argument))
        {
            leaving.Restore(original.Query,original.Category,original.Order);
            var old=sources[lists[chapter]];old.Selection=original.Selection;old.Filters=original.Filters;
            savedSearch.Remove(chapter);
        }
        chapter=id;context=argument;
        foreach(string key in tabs)
        {
            var mark=marks.Find(key);
            mark.Find("Selected").gameObject.SetActive(key==id);
            mark.Find("Paper").gameObject.SetActive(key!=id);
            pages.Find(key).gameObject.SetActive(key==id);
        }
        var source=lists[id];var state=sources[source];
        if(state.Dirty)
        {
            state.Query=Read(source);
            try{state.All=state.Query?.Invoke("",0,0)??Array.Empty<ArchiveLine>();}
            catch(Exception ex)
            {
                Diag.For(log,"gui.library.source-failed")?.Write(("id",source.Id),("reason",ex.GetBaseException()));
                state.All=Array.Empty<ArchiveLine>();state.Query=null;Message("资料暂不可用，可以返回或切换书签。");
            }
            state.Dirty=false;
        }
        if(!grids.TryGetValue(id,out var grid))
        {
            grid=new BookGrid(pages.Find(id+"/Left"),source,state.Query,art.Card,
                row=>{
                    if(chapter!=id||closed)return;
                    try{BindRecord(row);}
                    catch(Exception ex){Diag.For(log,"gui.library.chapter-failed")?.Write(("key",id),("reason",ex.GetBaseException()));Close();}
                },log);
            grids.Add(id,grid);
        }
        grid.Replace(state.Query==null?null:(text,category,order)=>{
            var rows=state.Query(text,category,order);
            return state.Filters.Count==0?rows:rows.Where(r=>state.Filters.All(p=>r.Facets.TryGetValue(p.Key,out var value)&&value==p.Value)).ToArray();
        });
        if(filter.HasValue)
        {
            if(argument.Length!=0&&!savedSearch.ContainsKey(id))
                savedSearch[id]=(grid.Search,grid.Category,grid.Order,state.Selection,state.Filters);
            state.Filters=new(StringComparer.Ordinal);
        }
        grid.Enter(filter.HasValue?"":state.Selection,filter);
        if(!closed&&gameObject.activeInHierarchy)KeepBookFocus();
    }
    public void Refine(IReadOnlyDictionary<string,string> fields)
    {
        if(closed)return;
        sources[lists[chapter]].Filters=fields.ToDictionary(p=>p.Key,p=>p.Value,StringComparer.Ordinal);
        ReturnToPage();
    }
    public void Select(string key)
    {
        if(closed)return;
        var state=sources[lists[chapter]];
        var row=state.All.FirstOrDefault(x=>x.Key==key);
        if(row==null){Message("原记录已不可用。");return;}
        if(state.Filters.Any(p=>!row.Facets.TryGetValue(p.Key,out var value)||value!=p.Value))state.Filters.Clear();
        state.Selection=key;
        Enter(chapter,context,null);
    }
    public void Refresh()
    {
        if(closed)return;
        foreach(var state in sources.Values)state.Dirty=true;
        if(sheets.Count!=0)DrawSheet();else Enter(chapter,context,null);
    }
    public void ReturnToPage(bool origin=false)
    {
        if(closed)return;
        foreach(var state in sources.Values)state.Dirty=true;
        ClearSheets();
        if(origin&&history.Count!=0){Back();return;}
        Enter(chapter,context,null);
    }
    public void Back()
    {
        if(closed)return;
        if(sheets.Count!=0){PopSheet();return;}
        if(!grids.TryGetValue(chapter,out var grid)){Close();return;}
        if(grid.MenuOpen){grid.HideMenu();return;}
        if(grid.IsTyping)return;
        if(history.Count!=0)
        {
            var previous=history.Pop();Enter(previous.Chapter,previous.Context,null);
            RestoreFocus(previous.Focus);
            return;
        }
        Close();
    }
    private void RestoreFocus(GameObject? focus)
    {
        if(EventSystem.current==null)return;
        EventSystem.current.SetSelectedGameObject(focus!=null&&focus.activeInHierarchy?focus:marks.Find(chapter).gameObject);
    }
    private void PresentActor(Image body,Sprite[] idle)
    {
        actor=body;frames=idle;
        actor.enabled=frames.Length!=0;
        actor.useSpriteMesh=true;
        actor.sprite=frames.FirstOrDefault();
        if(actor.isActiveAndEnabled)
        {
            actor.CrossFadeAlpha(0f,0f,true);
            actor.CrossFadeAlpha(1f,.16f,true);
        }
        frame=0;nextFrame=Time.unscaledTime+.1f;
    }
    private void KeepBookFocus()
    {
        if(EventSystem.current==null||EventSystem.current.alreadySelecting)return;
        var current=UnityViewHost.SelectedObject;
        if(current!=null&&current.activeInHierarchy)
        {
            // Other modal surfaces own their focus. Only restore a lost book selection.
            return;
        }
        if(sheets.Count==0)RestoreFocus(null);
        else if(surface!=null)EventSystem.current.SetSelectedGameObject(surface.GetComponentsInChildren<Selectable>().FirstOrDefault(x=>x.IsInteractable())?.gameObject);
    }
    private void Update()
    {
        if(closed)return;
        if(!live()){Close();return;}
        if(art.Changed())
        {
            actor=null;frames=Array.Empty<Sprite>();
            Guard(Refresh);
        }
        KeepBookFocus();
        if(notice!=null&&Time.unscaledTime>=hideNotice)Remove(ref notice);
        if(actor==null || frames.Length<2 || Time.unscaledTime<nextFrame)return;
        frame=(frame+1)%frames.Length;
        actor.sprite=frames[frame];
        nextFrame=Time.unscaledTime+.1f;
    }
    private void OnDisable()=>Close();
    internal void Close()
    {
        if(closed)return;
        closed=true;
        try
        {
            if(UnityViewHost.SelectedObject is GameObject selected && selected.transform.IsChildOf(transform))
                EventSystem.current?.SetSelectedGameObject(null);
            if(gameObject.activeInHierarchy)gameObject.SetActive(false);
            foreach(var native in suspended)if(native!=null)native.SetActive(true);
            suspended.Clear();
            if(entry!=null && entry.gameObject.activeInHierarchy)EventSystem.current?.SetSelectedGameObject(entry.gameObject);
        }
        finally
        {
            try{controller?.Dispose();}catch(Exception e){Diag.For(log,"gui.library.chapter-failed")?.Write(("reason",e.GetBaseException()));}
            art?.Dispose();
            try{onClose?.Invoke();}
            finally{Destroy(gameObject);}
        }
    }
}
