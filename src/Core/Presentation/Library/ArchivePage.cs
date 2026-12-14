using System;
using System.Collections.Generic;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Aura.Core.Presentation.Library.ArchiveSearchBindings;

namespace Aura.Core.Presentation.Library;

internal sealed class ArchivePage : MonoBehaviour
{
    private sealed class Tile
    {
        internal readonly Transform Root;
        internal readonly Image Portrait;
        internal readonly TMP_Text Name,Detail;
        internal Tile(Transform root)
        {
            Root=root;
            Portrait=root.Find("Portrait").GetComponent<Image>();
            Name=root.Find("Name").GetComponent<TMP_Text>();
            Detail=root.Find("Detail").GetComponent<TMP_Text>();
        }
    }

    private readonly Tile[] tiles=new Tile[PageSize];
    private BookArtwork art=null!;
    private readonly List<(Image Image,TMP_Text Fallback,ArchiveLine Row)> stripFaces=new();
    private readonly List<Button> choices=new();
    private TMP_Text heading=null!,status=null!,counter=null!,empty=null!;
    private string nativeHeading="";
    private bool restoreDialogue,closed,filterMenu;
    private GameObject dialogue=null!,menu=null!;
    private ArchiveRibbon ribbon=null!;
    private Button previous=null!,next=null!;
    private Action? onClose;
    private Action<string> log=null!;
    private LibraryArchive archive=null!;
    private ArchiveSearchBindings bar=null!;
    private ArchiveQuery? query;
    private IReadOnlyList<ArchiveLine> filtered=Array.Empty<ArchiveLine>();
    private int filter,sort,page;
    private Texture2D? pocketTexture;
    private Sprite? pocket;

    internal void Show(LibraryArchive definition,Func<string,byte[]> readImage,TMP_Text title,GameObject scroll,
        ArchiveRibbon entry,BookArtwork artwork,Action<string> write,Action finish)
    {
        onClose=finish; log=write; archive=definition; art=artwork;
        heading=title; nativeHeading=title.text; dialogue=scroll; restoreDialogue=scroll.activeSelf; ribbon=entry;
        foreach(var node in GetComponentsInChildren<Transform>(true)) node.gameObject.layer=title.gameObject.layer;
        foreach(var text in GetComponentsInChildren<TMP_Text>(true))
        {
            text.font=title.font;
            text.fontSharedMaterial=title.font.material;
            text.richText=false;
            if(text.text=="▾" && !title.font.HasCharacter('▾'))text.text="▼";
        }

        bar=new ArchiveSearchBindings(transform.Find("ArchiveSearchBar"));
        bar.Hint.text=definition.Placeholder;
        bar.Query.onValueChanged.AddListener(_=>Refresh());
        bar.Filter.onClick.AddListener(()=>Options(true));
        bar.Sort.onClick.AddListener(()=>Options(false));
        bar.Clear.onClick.AddListener(()=>{bar.Query.text="";bar.Query.ActivateInputField();});
        status=transform.Find("Summary").GetComponent<TMP_Text>();
        empty=transform.Find("EmptyState").GetComponent<TMP_Text>();
        counter=transform.Find("Pager/Number").GetComponent<TMP_Text>();
        previous=transform.Find("Pager/Previous").GetComponent<Button>();
        next=transform.Find("Pager/Next").GetComponent<Button>();
        previous.onClick.AddListener(()=>{if(page>0){page--;ShowRows();}});
        next.onClick.AddListener(()=>{if((page+1)*PageSize<filtered.Count){page++;ShowRows();}});
        menu=transform.Find("Options").gameObject;
        menu.GetComponent<Button>().onClick.AddListener(HideMenu);
        for(int i=0;i<PageSize;i++)tiles[i]=new Tile(transform.Find("Grid/Result"+i));

        var snapshot=definition.Open();
        if(snapshot.IsSuccess)query=snapshot.Value;
        else Diag.For(log, "gui.library.source-failed")?.Write(("id", definition.Id), ("reason", snapshot.Error.Code + " " + snapshot.Error.Message));
        if(query!=null)
        {
            Refresh();
            BindStrip(readImage,filtered);
        }
        else
        {
            transform.Find("Strip").gameObject.SetActive(false);
            ShowRows();
            empty.text="暂时无法读取档案，请返回图书馆后重试。";
            status.text="";
            bar.Query.interactable=bar.Filter.interactable=bar.Sort.interactable=false;
        }
        dialogue.SetActive(false);
        heading.text=definition.Title;
        ribbon.SetText("合上档案");
        gameObject.SetActive(true);
    }

    private void Update()
    {
        if(closed||!art.Changed())return;
        ShowRows();
        foreach(var item in stripFaces)ShowFace(item.Image,item.Row,item.Fallback);
    }
    private void ShowFace(Image image,ArchiveLine row,TMP_Text? fallback=null)
    {
        var sprite=art.Card(row);
        Media.AppearanceSprites.Fit(image,row.Avatar);
        image.sprite=sprite;
        image.enabled=sprite!=null;
        if(fallback!=null)fallback.text=sprite==null?row.Name:"";
    }
    private void BindStrip(Func<string,byte[]> readImage,IReadOnlyList<ArchiveLine> all)
    {
        var strip=transform.Find("Strip");
        strip.gameObject.SetActive(archive.StripTitle!=null);
        if(archive.StripTitle==null || archive.EmptySlotImage==null)return;
        strip.Find("Heading").GetComponent<TMP_Text>().text=archive.StripTitle;
        try
        {
            var bytes=readImage(archive.EmptySlotImage);
            pocketTexture=new Texture2D(2,2,TextureFormat.RGBA32,false);
            if(!pocketTexture.LoadImage(bytes,true))throw new InvalidOperationException("Invalid strip image");
            pocketTexture.wrapMode=TextureWrapMode.Clamp;
            pocket=Sprite.Create(pocketTexture,new Rect(0,0,pocketTexture.width,pocketTexture.height),
                new Vector2(.5f,.5f),200,0,SpriteMeshType.FullRect);
        }
        catch(Exception ex) { Diag.For(log, "gui.library.strip-image-unavailable")?.Write(("id", archive.Id), ("reason", ex.GetBaseException())); }
        var occupants=new ArchiveLine?[SlotCount];
        foreach(var row in all)
            if(row.Slot is int n && n>=1 && n<=SlotCount)occupants[n-1]=row;
        for(int i=0;i<SlotCount;i++)
        {
            var slot=strip.Find("Slot"+i);
            var row=occupants[i];
            var emptySlot=slot.Find("Empty").GetComponent<Image>();
            emptySlot.sprite=row==null?pocket:null;
            emptySlot.enabled=emptySlot.sprite!=null;
            var filled=slot.Find("Filled");
            filled.gameObject.SetActive(row!=null);
            if(row==null)continue;
            var image=filled.Find("Portrait").GetComponent<Image>();
            var fallback=filled.Find("Fallback").GetComponent<TMP_Text>();
            stripFaces.Add((image,fallback,row));
            ShowFace(image,row,fallback);
        }
    }

    private void Refresh()
    {
        if(closed || query==null)return;
        HideMenu();
        page=0;
        bar.Clear.gameObject.SetActive(bar.Query.text.Length>0);
        try
        {
            filtered=query(bar.Query.text,filter,sort);
            status.text=archive.Filters[filter]+"    /    "+archive.Sorts[sort]+"    ·    共 "+filtered.Count+" 条";
            empty.text=bar.Query.text.Length==0 && filter==0 ? "暂无收藏" : "没有匹配的记录";
            ShowRows();
        }
        catch(Exception ex)
        {
            filtered=Array.Empty<ArchiveLine>();
            ShowRows();
            status.text="";
            empty.text="检索失败，请重新打开档案。";
            Diag.For(log, "gui.library.query-failed")?.Write(("id", archive.Id), ("reason", ex.GetBaseException()));
        }
    }
    private void ShowRows()
    {
        for(int i=0;i<tiles.Length;i++)
        {
            var tile=tiles[i];
            int index=page*PageSize+i;
            tile.Root.gameObject.SetActive(index<filtered.Count);
            if(index>=filtered.Count)continue;
            var row=filtered[index];
            tile.Name.text=row.Name;
            tile.Detail.text=string.IsNullOrEmpty(row.Note)?row.Detail:row.Detail+"   ·   "+row.Note;
            ShowFace(tile.Portrait,row);
        }
        empty.gameObject.SetActive(filtered.Count==0);
        int pages=(filtered.Count+PageSize-1)/PageSize;
        counter.text=pages==0?"":(page+1)+" / "+pages;
        next.interactable=page+1<pages; previous.interactable=page>0;
        previous.gameObject.SetActive(pages>1); next.gameObject.SetActive(pages>1);
    }

    private void Options(bool isFilter)
    {
        bool cancel=menu.activeSelf && filterMenu==isFilter;
        HideMenu();
        if(cancel)return;
        filterMenu=isFilter;
        var values=isFilter?archive.Filters:archive.Sorts;
        int selected=isFilter?filter:sort;
        var template=menu.transform.Find(isFilter?"Filter/Choice":"Sort/Choice").GetComponent<Button>();
        for(int i=0;i<values.Count;i++)
        {
            int option=i;
            var button=Instantiate(template,template.transform.parent,false);
            choices.Add(button);
            button.transform.Find("Caption").GetComponent<TMP_Text>().text=values[i];
            button.onClick.AddListener(()=>
            {
                if(isFilter)filter=option;else sort=option;
                Refresh();
                EventSystem.current?.SetSelectedGameObject((isFilter?bar.Filter:bar.Sort).gameObject);
            });
            if(i==selected)button.GetComponent<Image>().color=new Color(1f,.8f,.67f);
            button.gameObject.SetActive(true);
        }
        menu.SetActive(true);
        EventSystem.current?.SetSelectedGameObject(choices[selected].gameObject);
    }
    private void HideMenu()
    {
        menu.SetActive(false);
        foreach(var choice in choices){choice.gameObject.SetActive(false);Destroy(choice.gameObject);}
        choices.Clear();
    }
    internal void Back()
    {
        if(closed||bar.Query.isFocused)return;
        if(menu.activeSelf)HideMenu();else Close();
    }
    private void OnDisable()=>Close();
    internal void Close()
    {
        if(closed)return;
        closed=true;
        if(UnityViewHost.SelectedObject is GameObject selected && selected.transform.IsChildOf(transform))
            EventSystem.current?.SetSelectedGameObject(null);
        if(heading!=null && heading.text==archive.Title)heading.text=nativeHeading;
        if(dialogue!=null && restoreDialogue)dialogue.SetActive(true);
        if(ribbon!=null)ribbon.SetText(archive.Title);
        onClose?.Invoke();
        if(gameObject.activeInHierarchy)gameObject.SetActive(false);
        if(pocket!=null)Destroy(pocket);
        if(pocketTexture!=null)Destroy(pocketTexture);
        art?.Dispose();
        Destroy(gameObject);
    }
}
