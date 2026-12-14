using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Library;

/// <summary>A prefab-sized viewport with one extra row for smooth scrolling. Only a change of
/// visible rows, filter, order or selection can touch card contents.</summary>
internal sealed class BookGrid
{
    private sealed class Card
    {
        internal readonly RectTransform Root;
        internal readonly Image Image;
        internal readonly TMP_Text Caption,Fallback;
        internal readonly GameObject Selected;
        internal readonly BookPress Press;
        internal ArchiveLine? Line;
        internal Card(RectTransform root,Action<ArchiveLine> pick)
        {
            Root=root;
            Image=root.Find("Clip/Portrait").GetComponent<Image>();
            Caption=root.Find("Caption").GetComponent<TMP_Text>();
            Fallback=root.Find("Fallback").GetComponent<TMP_Text>();
            Selected=root.Find("Selected").gameObject;
            Press=root.gameObject.AddComponent<BookPress>();
            root.GetComponent<Button>().onClick.AddListener(()=>{if(Line!=null&&Press.Accept())pick(Line);});
        }
    }
    private readonly LibraryArchive source;
    private ArchiveQuery? query;
    private readonly ArchiveSearchBindings bar;
    private readonly GameObject options;
    private readonly ScrollRect scroll;
    private readonly Button? previousEntry,nextEntry;
    private readonly TMP_Text empty;
    private readonly Card[] cards;
    private readonly int columns,visibleRows;
    private readonly List<Button> menu=new();
    private readonly Func<ArchiveLine,Sprite?> image;
    private readonly Action<ArchiveLine?> changed;
    private readonly Action<string> log;
    private readonly float stride,firstY,initialHeight;
    private IReadOnlyList<ArchiveLine> rows=Array.Empty<ArchiveLine>();
    private int filter,sort,first=-1;
    private bool filterMenu,updating;
    private string selection="";
    internal bool MenuOpen=>options.activeSelf;
    internal bool IsTyping=>bar.Query.isFocused;

    internal BookGrid(Transform left,LibraryArchive source,ArchiveQuery? query,Func<ArchiveLine,Sprite?> image,
        Action<ArchiveLine?> changed,Action<string> log)
    {
        this.source=source;this.query=query;this.image=image;this.changed=changed;this.log=log;
        bar=new ArchiveSearchBindings(left.Find("Tools/SearchBar"));
        bar.Hint.text=source.Placeholder;
        bar.Query.onValueChanged.AddListener(_=>{if(!updating)Refresh(selection,false);});
        bar.Filter.onClick.AddListener(()=>Choices(true));
        bar.Sort.onClick.AddListener(()=>Choices(false));
        bar.Clear.onClick.AddListener(()=>{bar.Query.text="";bar.Query.ActivateInputField();});
        options=left.Find("Options").gameObject;
        options.GetComponent<Button>().onClick.AddListener(HideMenu);
        scroll=left.Find("Grid").GetComponent<ScrollRect>();
        empty=scroll.transform.Find("Empty").GetComponent<TMP_Text>();
        initialHeight=scroll.viewport.rect.height;
        int count=scroll.content.childCount;
        var origin=(RectTransform)scroll.content.Find("Cell0");
        while(columns<count && Mathf.Abs(((RectTransform)scroll.content.Find("Cell"+columns)).anchoredPosition.y-
            origin.anchoredPosition.y)<.1f)columns++;
        if(columns<1 || count%columns!=0 || count/columns<2)throw new InvalidOperationException("The archive grid needs two complete rows");
        visibleRows=count/columns;
        cards=new Card[count+columns];
        for(int i=0;i<cards.Length;i++)
        {
            var rt=i<count?(RectTransform)scroll.content.Find("Cell"+i):Object.Instantiate(cards[i-count].Root,scroll.content,false);
            if(i>=count)rt.name="Cell"+i;
            cards[i]=new Card(rt,Pick);
        }
        firstY=cards[0].Root.anchoredPosition.y;
        stride=firstY-cards[columns].Root.anchoredPosition.y;
        if(stride<1)throw new InvalidOperationException("The archive grid has no row spacing");
        scroll.onValueChanged.AddListener(_=>Draw());
        scroll.transform.Find("Up").GetComponent<Button>().onClick.AddListener(()=>Move(-1));
        scroll.transform.Find("Down").GetComponent<Button>().onClick.AddListener(()=>Move(1));
        previousEntry=left.Find("PreviousEntry")?.GetComponent<Button>();
        nextEntry=left.Find("NextEntry")?.GetComponent<Button>();
        if(previousEntry!=null)previousEntry.onClick.AddListener(()=>Step(-1));
        if(nextEntry!=null)nextEntry.onClick.AddListener(()=>Step(1));
        bar.Filter.interactable=bar.Sort.interactable=bar.Query.interactable=query!=null;
    }

    internal void Replace(ArchiveQuery? next)
    {
        query=next;
        bar.Filter.interactable=bar.Sort.interactable=bar.Query.interactable=query!=null;
    }
    internal string Search=>bar.Query.text;
    internal int Category=>filter;
    internal int Order=>sort;
    internal void Restore(string text,int category,int order)
    {bar.Query.SetTextWithoutNotify(text);filter=category;sort=order;}
    internal void Enter(string preferred,int? category=null)
    {
        if(category.HasValue)
        {
            updating=true;
            bar.Query.SetTextWithoutNotify("");
            filter=category.Value>=0 && category.Value<source.Filters.Count?category.Value:0;
            sort=0;
            updating=false;
        }
        Refresh(preferred,true);
    }
    private void Refresh(string preferred,bool entering)
    {
        HideMenu();
        ArchiveLine? selected=null;
        int index=0;
        bool unavailable=query==null;
        try
        {
            rows=query?.Invoke(bar.Query.text,filter,sort)??Array.Empty<ArchiveLine>();
            selected=rows.FirstOrDefault(r=>r.Key==preferred);
            // A bookmark must follow the chosen individual even if an old search on this page hid it.
            if(entering && preferred.Length>0 && selected==null && (bar.Query.text.Length!=0 || filter!=0))
            {
                bar.Query.SetTextWithoutNotify("");filter=0;
                rows=query?.Invoke("",0,sort)??Array.Empty<ArchiveLine>();
                selected=rows.FirstOrDefault(r=>r.Key==preferred);
            }
            selected??=rows.FirstOrDefault();
            if(selected!=null)while(index<rows.Count && rows[index].Key!=selected.Key)index++;
        }
        catch(Exception ex)
        {
            rows=Array.Empty<ArchiveLine>();unavailable=true;
            Diag.For(log, "gui.library.search-unavailable")?.Write(("source", source.Id), ("reason", ex.GetBaseException()));
        }
        bar.Clear.gameObject.SetActive(bar.Query.text.Length!=0);
        bar.FilterLabel.text=filter==0?"筛选":source.Filters[filter];
        bar.SortLabel.text=sort==0?"排序":source.Sorts[sort];
        bar.FilterLabel.enableAutoSizing=bar.SortLabel.enableAutoSizing=true;
        bar.FilterLabel.fontSizeMin=bar.SortLabel.fontSizeMin=16;
        bar.FilterLabel.fontSizeMax=bar.SortLabel.fontSizeMax=24;
        empty.gameObject.SetActive(rows.Count==0);
        empty.text=unavailable?"资料暂不可用":bar.Query.text.Length>0||filter>0?"没有匹配的记录":"暂无收藏";
        bool preserve=entering&&preferred==selection&&selected?.Key==selection;
        float previous=scroll.content.anchoredPosition.y;
        selection=selected?.Key??"";
        if(previousEntry!=null)previousEntry.interactable=rows.Count>1;
        if(nextEntry!=null)nextEntry.interactable=rows.Count>1;
        float height=initialHeight+Math.Max(0,(rows.Count+columns-1)/columns-visibleRows)*stride;
        updating=true;
        scroll.StopMovement();
        scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,height);
        scroll.content.anchoredPosition=new Vector2(0,Mathf.Clamp(preserve?previous:index/columns*stride,0,height-initialHeight));
        bool scrollable=height>initialHeight;
        scroll.verticalScrollbar.gameObject.SetActive(scrollable);
        scroll.transform.Find("Up").gameObject.SetActive(scrollable);
        scroll.transform.Find("Down").gameObject.SetActive(scrollable);
        updating=false;
        first=-1;
        Draw();
        changed(selected);
    }
    private void Pick(ArchiveLine row)
    {
        selection=row.Key;
        foreach(var card in cards)card.Selected.SetActive(card.Line?.Key==selection);
        changed(row);
    }
    private void Step(int direction)
    {
        if(updating||MenuOpen||rows.Count<2)return;
        int index=0;
        while(index<rows.Count&&rows[index].Key!=selection)index++;
        if(index==rows.Count)return;
        int target=(index+direction+rows.Count)%rows.Count;
        float top=target/columns*stride;
        float offset=Mathf.Clamp(scroll.content.anchoredPosition.y,top-(visibleRows-1)*stride,top);
        scroll.StopMovement();
        scroll.content.anchoredPosition=new Vector2(0,Mathf.Clamp(offset,0,Mathf.Max(0,scroll.content.rect.height-initialHeight)));
        Draw();
        Pick(rows[target]);
    }
    private void Move(int direction)
    {
        scroll.StopMovement();
        float pos=Mathf.Clamp(scroll.content.anchoredPosition.y+direction*stride,0,scroll.content.rect.height-initialHeight);
        scroll.content.anchoredPosition=new Vector2(0,pos);
        Draw();
    }
    private void Draw()
    {
        if(updating)return;
        int start=Math.Max(0,Mathf.FloorToInt(scroll.content.anchoredPosition.y/stride));
        if(start==first)return;
        first=start;
        for(int i=0;i<cards.Length;i++)
        {
            int index=first*columns+i;
            var card=cards[i];
            card.Press.Epoch++;
            card.Line=index<rows.Count?rows[index]:null;
            card.Root.gameObject.SetActive(card.Line!=null);
            if(card.Line==null)continue;
            card.Root.anchoredPosition=new Vector2(card.Root.anchoredPosition.x,firstY-(first+i/columns)*stride);
            var sprite=image(card.Line);
            Media.AppearanceSprites.Fit(card.Image,card.Line.Avatar);
            card.Image.sprite=sprite;
            card.Image.enabled=sprite!=null;
            card.Fallback.text=sprite!=null?"":card.Line.Name;
            card.Caption.text=card.Line.Detail;
            card.Selected.SetActive(card.Line.Key==selection);
        }
    }
    internal void HideMenu()
    {
        options.SetActive(false);
        foreach(var item in menu){item.gameObject.SetActive(false);Object.Destroy(item.gameObject);}
        menu.Clear();
    }
    private void Choices(bool isFilter)
    {
        bool cancel=MenuOpen && filterMenu==isFilter;
        HideMenu();
        if(cancel)return;
        filterMenu=isFilter;
        int selected=isFilter?filter:sort;
        var values=isFilter?source.Filters:source.Sorts;
        var template=options.transform.Find(isFilter?"Filter/Choice":"Sort/Choice").GetComponent<Button>();
        for(int i=0;i<values.Count;i++)
        {
            int slot=i;
            var item=Object.Instantiate(template,template.transform.parent,false);
            item.transform.Find("Caption").GetComponent<TMP_Text>().text=values[i];
            if(i==selected)item.GetComponent<Image>().color=new Color(1,.82f,.66f);
            item.onClick.AddListener(()=>
            {
                if(isFilter)filter=slot;else sort=slot;
                Refresh(selection,false);
                EventSystem.current?.SetSelectedGameObject((isFilter?bar.Filter:bar.Sort).gameObject);
            });
            item.gameObject.SetActive(true);
            menu.Add(item);
        }
        options.SetActive(true);
        EventSystem.current?.SetSelectedGameObject(menu[selected].gameObject);
    }
}
