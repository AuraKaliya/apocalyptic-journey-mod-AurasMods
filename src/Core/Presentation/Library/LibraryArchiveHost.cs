using Aura.Core.GUI;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using TMPro;
using UnityEngine;
using Witch.UI.Window;
using Object = UnityEngine.Object;

namespace Aura.Core.Presentation.Library;

/// <summary>Owns the extra native ribbons and one view per open library. No per-frame scene search.</summary>
internal sealed partial class LibraryArchiveHost : IDisposable
{
    private readonly ArchiveCatalog catalog;
    private readonly ChoiceRouter choices;
    private readonly Func<string,byte[]> readBundle;
    private readonly Func<string,string,byte[]> readAsset;
    private readonly Func<SessionAccess,string,string?> resolveIcon;
    private readonly Media.MediaService appearances;
    private readonly PrefabPool prefabs;
    private readonly GuiCatalog gui;
    private readonly Action<Result<Unit>> report;
    private int extra;
    private long revision=-1;
    private HouseManager? house;
    private readonly Action<string> log;
    private readonly List<GameObject> buttons=new();
    private Transform? book;
    private AssetBundle? bundle;
    private GameObject? prefab;
    private Action? close,back;
    internal bool IsOpen=>close!=null;
    internal void Back(){if(windowRoot==null||available&&HouseInput())back?.Invoke();}
    private string? currentId;

    internal LibraryArchiveHost(ArchiveCatalog catalog,ChoiceRouter choices,PrefabPool prefabs,GuiCatalog gui,Action<Result<Unit>> report,Func<string,byte[]> readBundle,Func<string,string,byte[]> readAsset,
        Action<string> log,Func<SessionAccess,string,string?> resolveIcon,Media.MediaService appearances)
    {
        this.prefabs=prefabs;this.gui=gui;this.report=report;this.catalog=catalog;this.choices=choices;this.readBundle=readBundle;this.readAsset=readAsset;this.log=log;this.resolveIcon=resolveIcon;
        this.appearances=appearances;
        catalog.Changed+=CatalogChanged;
        ScanEntrances();
    }
    internal void Attach(HouseManager? house)
    {
        if (house==null || house.WindowItemParent==null) return;
        this.house=house;
        var target=house.WindowItemParent.Find("图书馆/Content");
        if (target==null || target==book && buttons.Count==catalog.Pages.Count-entranceCount+extra && revision==gui.Revision && buttons.All(b=>b!=null)) return;
        book=target;
        Rebuild();
    }
    private void Reset()
    {
        close?.Invoke();
        close=null;back=null;currentId=null;
        extra=0;
        foreach(var button in buttons) if (button!=null) {button.SetActive(false); Object.Destroy(button);}
        buttons.Clear();
    }
    private void Rebuild()
    {
        Reset();
        revision=gui.Revision;
        if (book==null || catalog.Pages.Count==0&&!gui.Has(GuiArea.Library)) return;
        var original=book.Find("Right/按钮1") as RectTransform;
        if(original==null)
        { Diag.For(log, "gui.library.unavailable")?.Write(("reason", "missing-native-ribbon"));return; }
        int index=0;
        foreach(var item in catalog.Pages.Where(v=>v.Value.Book?.Entrance==null).OrderBy(item=>item.Value.Book?.Order??0))
        {
            ArchiveRibbon copy;
            try { copy=ArchiveRibbon.Create(original,item.Key,index++); }
            catch(Exception ex) { Diag.For(log, "gui.library.unavailable")?.Write(("reason", ex.GetBaseException()));break; }
            buttons.Add(copy.gameObject);
            copy.SetText(item.Value.Title);
            copy.onClick.AddListener(()=>Toggle(item.Key,item.Value,copy));
            copy.gameObject.SetActive(true);
        }
        foreach(var route in gui.Routes(GuiArea.Library))
        {
            var copy=ArchiveRibbon.Create(original,route.Key,index++);
            copy.SetText(route.Entry.Title);
            copy.onClick.AddListener(()=>report(gui.Invoke(route)));
            buttons.Add(copy.gameObject);extra++;copy.gameObject.SetActive(true);
        }
        Diag.For(log, "gui.library.attached")?.Write(("entries", buttons.Count));
    }
    private void Toggle(string id,LibraryArchive archive,ArchiveRibbon? button,HouseEntranceView? portal=null)
    {
        bool home=portal!=null;
        if(home ? !CanEnter(portal!) : book==null||!book.gameObject.activeInHierarchy)return;
        if(close!=null)
        {
            bool same=id==currentId;
            close();
            if(same)return;
        }
        IDisposable? inspection=null;
        void Released()
        {
            Diag.For(log,"gui.library.closed")?.Write(("page",id));
            Diag.Owner(log)?.ViewChanged("library/"+id,false);
            close=null;back=null;currentId=null;panelLive=null;
            if(home)ReleaseWindow(portal!);
            var pending=inspection;
            inspection=null;
            pending?.Dispose();
        }
        try
        {
            var left=home?null:book!.Find("Left");
            if (!home&&(left==null || left.Find("Scroll View")==null || left.Find("Title")==null))
                throw new InvalidOperationException("Missing native library page");
            var owner=catalog.Owner(id);
            string provider=owner.Provider.Value;
            var reader=choices.Inspect(owner);
            if(!reader.IsSuccess)
            {
                Diag.For(log, "gui.library.open-blocked")?.Write(("page", id), ("reason", reader.Error.Message));
                return;
            }
            inspection=reader.Value;
            BookArtwork Artwork()=>new(k=>resolveIcon(owner,k),appearances,owner,log);
            if(archive.Book is ArchiveBook volume)
            {
                if(home&&volume.OpenPanel!=null)
                {
                    var portalPlayer=owner.LocalPlayer;
                    currentId=id;
                    panelLive=()=>CurrentOwner(owner)&&portalPlayer.Equals(owner.LocalPlayer)&&portal!=null&&
                        portal.gameObject.activeInHierarchy&&volume.PanelVisible!();
                    close=()=>{
                        try{if(owner.IsActive&&volume.PanelVisible!())volume.DismissPanel!();}
                        finally{Released();}
                    };
                    var opened=volume.OpenPanel();
                    if(!opened.IsSuccess){close();report(opened);return;}
                    Diag.Owner(log)?.ViewChanged("library/"+id,true);
                    return;
                }
                if(!home&&house==null)throw new InvalidOperationException("Missing library owner");
                var asset=prefabs.Get(provider,volume.Bundle,volume.Prefab);
                var operations=volume.OperationPrefab==null?null:prefabs.Get(provider,volume.Bundle,volume.OperationPrefab);
                var instance=Object.Instantiate(asset,home?OpenWindow():book,false);
                var view=instance.AddComponent<ArchiveBookView>();
                view.OperationPrefab=operations;view.Provider=owner.Provider.Value;view.Module=owner.Module.Value;
                close=view.Close;back=view.Back;currentId=id;
                var player=owner.LocalPlayer;bool ready=owner.HasLocalPlayer;
                bool Live()=>owner.IsActive&&ready==owner.HasLocalPlayer&&(!ready||player.Equals(owner.LocalPlayer))&&
                    (!home||HouseLive(portal!)&&CurrentOwner(owner))&&catalog.Pages.TryGetValue(id,out var current)&&ReferenceEquals(current,archive);
                bool Writable()=>Live()&&!choices.Pending&&owner.CheckControl().IsSuccess&&(!home||available&&HouseInput());
                if(home)view.Bind(archive,houseFont!,portal!.gameObject.layer,HouseRibbon(),null,Artwork(),log,Released,Live,Writable);
                else view.Show(archive,house!,book!,button!,Artwork(),log,Released,Live,Writable);
                if(currentId!=id)return;
                Diag.Owner(log)?.ViewChanged("library/"+id,true);
                Diag.For(log, "gui.library.open")?.Write(("provider",provider),("page", id));
                return;
            }
            if(prefab==null)
            {
                if (bundle==null) bundle=AssetBundle.LoadFromMemory(readBundle(ArchiveSearchBindings.BundleSha256));
                if(bundle==null)throw new InvalidOperationException("Cannot load librarysearch.bundle");
                prefab=bundle.LoadAsset<GameObject>(ArchiveSearchBindings.PageAsset);
                if(prefab==null)throw new InvalidOperationException("Missing ArchiveSearchPage");
            }
            var go=Object.Instantiate(prefab,left,false);
            go.name="Archive."+id;
            var current=go.AddComponent<ArchivePage>();
            close=current.Close;back=current.Back;
            currentId=id;
            current.Show(archive,name=>readAsset(provider,name),
                left!.Find("Title").GetComponent<TMP_Text>(),left.Find("Scroll View").gameObject,
                button!,Artwork(),log,Released);
            Diag.Owner(log)?.ViewChanged("library/"+id,true);
            Diag.For(log, "gui.library.open")?.Write(("provider",provider),("page", id));
        }
        catch(Exception ex)
        {
            try { close?.Invoke(); }
            finally
            {
                if(currentId==id)Released();
                if(home&&windowRoot!=null)ReleaseWindow(portal!);
                inspection?.Dispose();
            }
            Diag.For(log, "gui.library.open-failed")?.Write(("page", id), ("reason", ex.GetBaseException()));
        }
    }
    public void Dispose()
    {
        catalog.Changed-=CatalogChanged;
        DropHouse();Reset();
        if(bundle!=null)bundle.Unload(true);
        prefab=null;bundle=null;book=null;
    }
}
