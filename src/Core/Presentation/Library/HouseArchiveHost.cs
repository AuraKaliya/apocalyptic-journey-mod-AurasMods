using System;
using System.Collections.Generic;
using System.Linq;
using Data.Save;
using Aura.Core.Hosting.Modules;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation.Media;
using Aura.Foundation.Storage;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Witch.UI;
using Witch.UI.Window;
using Object=UnityEngine.Object;

namespace Aura.Core.Presentation.Library;

internal sealed partial class LibraryArchiveHost
{
    private readonly List<(HouseEntranceView View,ResourceLease<Texture2D> Texture,SessionAccess Owner)> entrances=new();
    private int entranceCount;
    private bool houseSeen,available;
    private float nextFind;
    private MoonlitHouseMenu? menu;
    private MoonlitGroveView? grove;
    private GraphicRaycaster? houseRay;
    private TMP_FontAsset? houseFont;
    private Transform? bubble;
    private RectTransform? shore;
    private RectTransform? windowRoot,paper;
    private CanvasGroup? blocker,windowInput;
    private Vector2 lastArea;
    private Func<bool>? panelLive;
    private HouseEntranceView? returnFocus;
    internal RectTransform? Gate {get;private set;}
    internal GameObject? HouseScene=>menu==null?null:menu.gameObject;
    internal TMP_FontAsset? HouseFont=>houseFont;
    internal bool MayTravel=>available&&!IsOpen;
    internal bool CanTravel()=>MayTravel&&!choices.Pending&&HouseInput();

    private void ScanEntrances()=>entranceCount=catalog.Pages.Values.Count(x=>x.Book?.Entrance!=null);
    private void CatalogChanged()
    {
        DropHouse();ScanEntrances();Rebuild();
    }

    // GameApp reuses an inactive scene between visits. Find it only on an actual entry or after replacement.
    internal void TickHouse(bool free,bool observeGate)
    {
        if(entranceCount==0&&!observeGate)
        {
            if(houseSeen)DropHouse();
            return;
        }
        if(GameApp.Instance==null||!GameApp.Instance.IsHouseOpen)
        {
            if(houseSeen)DropHouse();
            return;
        }
        if(houseSeen&&(menu==null||!menu.gameObject.activeInHierarchy||grove==null))DropHouse();
        if(!houseSeen)
        {
            if(Time.unscaledTime<nextFind)return;
            nextFind=Time.unscaledTime+.5f;
            var active=Object.FindAnyObjectByType<MoonlitHouseMenu>();
            if(active==null||!active.TryGetComponent<MoonlitGroveView>(out var scene)||scene.sceneRoot==null)return;
            menu=active;grove=scene;houseSeen=true;
            houseRay=active.GetComponent<GraphicRaycaster>();
            houseFont=active.GetComponentInChildren<TMP_Text>(true)?.font??TMP_Settings.defaultFontAsset;
            shore=scene.sceneRoot.Find("CharacterWitch") as RectTransform;
            Gate=scene.sceneRoot.Find("Gate") as RectTransform;
            bubble=DialogueBubble(active);
            foreach(var page in catalog.Pages.Where(p=>p.Value.Book?.Entrance!=null))
                MountEntrance(page.Key,page.Value,scene);
        }
        if(bubble==null&&menu!=null)bubble=DialogueBubble(menu);
        bool speaking=bubble!=null&&bubble.gameObject.activeInHierarchy;
        available=free&&!speaking&&!choices.Pending&&HouseInput();
        if(panelLive!=null&&(!panelLive()||speaking||choices.Pending||!HouseInput()))close?.Invoke();
        if(windowRoot!=null)
        {
            if(speaking)close?.Invoke();
            else
            {
                if(windowInput!=null&&windowInput.interactable!=available)
                    windowInput.interactable=windowInput.blocksRaycasts=available;
                FitWindow();
            }
        }
        // Pending dialogue actors are children of the witch layer. Reserve their landing area before playback.
        float limit=float.PositiveInfinity;
        if(shore!=null)
            for(int i=0;i<shore.childCount;i++)
                if(shore.GetChild(i) is RectTransform actor&&actor.gameObject.activeSelf&&
                   actor.name.StartsWith("DialogueActor_",StringComparison.Ordinal)&&actor.anchoredPosition.x<0)
                    limit=Mathf.Min(limit,actor.anchoredPosition.x-108);
        foreach(var slot in entrances)
            if(slot.View!=null)slot.View.Advance(Time.unscaledDeltaTime,speaking,available&&!IsOpen&&CurrentOwner(slot.Owner),limit);
        // Overlay removal is reconciled after this tick. Restore a keyboard launch once it actually releases input.
        if(returnFocus!=null)
        {
            if(speaking||choices.Pending||!HouseInput()||IsOpen)returnFocus=null;
            else if(free)
            {
                if(returnFocus.IsInteractable()&&EventSystem.current!=null)
                    EventSystem.current.SetSelectedGameObject(returnFocus.gameObject);
                returnFocus=null;
            }
        }
    }

    private static Transform? DialogueBubble(MoonlitHouseMenu scene)=>
        scene.transform.Find("Design/HouseMenu/DialogueBubble")??scene.transform.Find("DialogueBubble");

    private static bool CurrentOwner(SessionAccess owner)=>owner.IsActive&&owner.HasLocalPlayer&&
        owner.LocalPlayer.Id==GameRuntimeData.Instance?.PlayerId;

    private bool HouseInput()
    {
        if(menu==null||!menu.isActiveAndEnabled||houseRay==null||!houseRay.isActiveAndEnabled||
            bubble!=null&&bubble.gameObject.activeInHierarchy)return false;
        var ui=UIManager.Instance;
        if(ui==null||ui.WindowObj!=null||ui.InputObj!=null)return false;
        foreach(var page in ui.GetAllUI())
            if(page!=null&&page.isActiveAndEnabled&&(page.IsUpperUI||page is AnnouncementUI or SettingUI or DictionaryUI
                or DialogueUI or GameEntryUI or OutsiderShopUI or AchievementUI or CardEditorUI or ModeChoiceUI))return false;
        return true;
    }
    private bool HouseLive(HouseEntranceView portal)=>menu!=null&&menu.gameObject.activeInHierarchy&&
        portal!=null&&portal.gameObject.activeInHierarchy&&windowRoot!=null&&
        (bubble==null||!bubble.gameObject.activeInHierarchy);
    private bool CanEnter(HouseEntranceView portal)=>!IsOpen&&available&&!choices.Pending&&HouseInput()&&
        portal!=null&&portal.isActiveAndEnabled&&portal.IsInteractable();

    private void MountEntrance(string id,LibraryArchive page,MoonlitGroveView scene)
    {
        var entry=page.Book!.Entrance!;
        string layerName=entry.Anchor==HouseAnchor.Shore?"CharacterWitch":"Gate";
        ResourceLease<Texture2D>? lease=null;
        HouseEntranceView? view=null;
        try
        {
            var layer=scene.layers.First(l=>l?.source!=null&&l.source.name==layerName);
            var image=layer.reflection!=null?layer.reflection.GetComponent<Image>():null;
            var owner=catalog.Owner(id);
            var data=readAsset(owner.Provider.Value,entry.Atlas);
            lease=appearances.Resources.Texture(AtomicFileStore.Digest(data),()=>data,TextureWrapMode.Clamp);
            var point=SceneSurface.Child(layer.source,"Aura.House."+page.Id);
            view=point.gameObject.AddComponent<HouseEntranceView>();
            view.Mount(entry,lease.Value,image,scene.gameObject,page.Title,houseFont,()=>
            {
                if(CurrentOwner(owner)&&catalog.Pages.TryGetValue(id,out var live)&&ReferenceEquals(live,page))
                    Toggle(id,page,null,view);
            });
            entrances.Add((view,lease,owner));
            Diag.For(log,"gui.house.attached")?.Write(("page",id),("layer",layerName),("reflection",image!=null));
        }
        catch(Exception error)
        {
            if(view!=null)view.Retire();
            lease?.Dispose();
            Diag.For(log,"gui.house.unavailable")?.Write(("page",id),("reason",error.GetBaseException()));
        }
    }

    private Sprite? HouseRibbon()
    {
        var legacy=GameApp.Instance?.HouseItem;
        if(legacy==null)return null;
        var original=legacy.GetComponent<HouseManager>();
        return original!=null&&original.WindowItemParent!=null?
            original.WindowItemParent.Find("图书馆/Content/Right/按钮1/Normal/Top")?.GetComponent<Image>()?.sprite:null;
    }

    private RectTransform OpenWindow()
    {
        // A sibling of Design keeps the native camera and canvas order. No legacy UI is activated.
        windowRoot=SceneSurface.Child(menu!.transform,"Aura.House.Book");
        windowRoot.anchorMin=Vector2.zero;windowRoot.anchorMax=Vector2.one;
        windowRoot.anchoredPosition=windowRoot.sizeDelta=Vector2.zero;
        windowRoot.gameObject.AddComponent<HouseBookShield>();
        windowInput=windowRoot.gameObject.AddComponent<CanvasGroup>();
        var shade=windowRoot.gameObject.AddComponent<Image>();
        shade.color=new Color32(6,5,35,182);
        blocker=grove!.sceneRoot.parent.gameObject.AddComponent<CanvasGroup>();
        blocker.interactable=blocker.blocksRaycasts=false;
        paper=SceneSurface.Child(windowRoot,"Paper");
        paper.sizeDelta=new Vector2(1920,1080);
        var background=paper.gameObject.AddComponent<Image>();
        var sprite=NativeMediaSource.Sprite("icon/ui_icons/native/魔女小镇/书籍底面");
        if(sprite!=null)background.sprite=sprite;
        else background.color=new Color32(238,218,176,255);
        lastArea=Vector2.zero;FitWindow();
        return paper;
    }
    private void FitWindow()
    {
        if(windowRoot==null||paper==null)return;
        var size=windowRoot.rect.size;
        if(size==lastArea||size.x<=0||size.y<=0)return;
        lastArea=size;
        paper.localScale=Vector3.one*Mathf.Min(size.x/1920,size.y/1080);
    }

    private void ReleaseWindow(HouseEntranceView portal)
    {
        if(blocker!=null)
        {
            blocker.interactable=blocker.blocksRaycasts=true;
            Object.Destroy(blocker);blocker=null;
        }
        if(windowRoot!=null){windowRoot.gameObject.SetActive(false);Object.Destroy(windowRoot.gameObject);}
        windowRoot=paper=null;windowInput=null;
        if(portal!=null&&portal.KeyboardActivation&&houseSeen&&portal.gameObject.activeInHierarchy&&!choices.Pending&&HouseInput()&&EventSystem.current!=null)
        {
            if(!available){returnFocus=portal;return;}
            portal.interactable=true;
            EventSystem.current.SetSelectedGameObject(portal.gameObject);
        }
    }

    private void DropHouse()
    {
        houseSeen=available=false;nextFind=0;returnFocus=null;
        if(windowRoot!=null||panelLive!=null)close?.Invoke();
        foreach(var slot in entrances)
        {
            if(slot.View!=null)slot.View.Retire();
            slot.Texture.Dispose();
        }
        entrances.Clear();
        menu=null;grove=null;houseRay=null;houseFont=null;shore=null;bubble=null;Gate=null;
    }
}
