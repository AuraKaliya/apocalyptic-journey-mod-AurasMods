using System;
using Aura.Core.GUI;
using Aura.Core.Api.GUI;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Hosting;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Hosting.Modules;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;
using Witch.Core;
using Witch.UI;
using Witch.UI.Window;

namespace Aura.Core.Presentation
{
    internal sealed partial class UnityViewHost : MonoBehaviour
    {
        private static UnityViewHost? current;
        private BreaksUI? rest;
        private ScopeCatalog scopes=null!;
        private ViewHost views=null!;
        private ChoiceRouter choices=null!;
        private Func<SessionAccess,string,ScopeRef,Result<string>> resource=null!;
        private Func<long> resourceRevision=null!;
        private Media.MediaService appearances=null!;
        private Action<string> log=null!;
        private readonly Dictionary<(ViewId,ScopeRef),Mounted> mounted=new Dictionary<(ViewId,ScopeRef),Mounted>();
        private readonly Dictionary<ViewSurface,Transform?> containers=new Dictionary<ViewSurface,Transform?>();
        private Canvas? overlay;
        private GameObject? modal;
        private GuiResourceSet<string,Sprite>? choiceArt;
        private GameObject? priorSelection;
        private GameObject? inputShield;
        private GameObject? overlayFocus;
        private GameObject? navigationRoot;
        private ChoicePopup? choiceMenu;
        private Vector2 navigationExtent;
        private GameObject? previousWindowFocus;
        private readonly List<InputAction> muted=new List<InputAction>();
        private bool modalArmed;
        private bool verticalChoice;
        private bool overlayOwnsInput;
        private bool mapChoicePending;
        private ScopeRef? modalScope;
        private long lastView=-1, lastChoices=-1, lastResources=-1;
        private long lastCardVisual=-1;
        private float nextSurfaceCheck;
        private bool nativeChanged=true;
        private Library.LibraryArchiveHost library=null!;
        private JourneyWindow journey=null!;
        private PrefabPool prefabs=null!;
        private CommonControls common=null!;
        private NativeSlots nativeSlots=null!;

        private sealed class Mounted
        {
            internal ViewHost.Instance Instance;
            internal Transform? Map,Bar,ToolSource;
            internal GuiCatalog.Route? Tool;
            internal string? Member;
            internal ConversationSurface? Conversation;
            internal SceneSurface? Scene;
            internal PanelRenderer? Panel;
            // Preserve only geometry during a same-view detour to a different root (e.g. record management).
            internal (string Bundle,string Prefab,PanelSurface.ViewportState Positions)? PanelScroll;
            internal readonly ViewDefinition Definition;
            internal Dictionary<string,Widget> Widgets=new(StringComparer.Ordinal);
            internal readonly GameObject Root;
            internal readonly Transform Container;
            internal readonly Dictionary<string,string?> ResourceFiles=new Dictionary<string,string?>(StringComparer.Ordinal);
            internal readonly Media.AppearanceSprites Portraits=new();
            internal TileStore? Tiles;
            internal SelectionCache? Images;
            internal bool Illustrated;
            internal Mounted(ViewHost.Instance instance,GameObject root,Transform container)
            { Instance=instance;Definition=instance.View.Definition;Root=root; Container=container; }
        }

        internal static UnityViewHost Attach(ScopeCatalog scopes,ViewHost views,ChoiceRouter choices,
            Func<SessionAccess,string,ScopeRef,Result<string>> resource,Func<long> resourceRevision,Action<string> log,
            Func<string,byte[]> libraryBundle,Func<byte[]> readCommon,Func<string,string,byte[]> archiveAsset,
            Func<ScopeRef,string,string?> guiEntryArtwork,Func<long> guiIconRevision,Media.MediaService appearances,Adventure.Worlds.WorldCatalog worlds)
        {
            var owner=new GameObject("Aura.Core.Views");
            DontDestroyOnLoad(owner);
            var host=owner.AddComponent<UnityViewHost>();
            host.scopes=scopes; host.views=views; host.choices=choices; host.resource=resource;
            host.guiEntryArtwork=guiEntryArtwork;host.guiIconRevision=guiIconRevision;
            host.appearances=appearances;
            host.resourceRevision=resourceRevision; host.log=log; current=host;
            host.prefabs=new PrefabPool(archiveAsset,log);
            host.common=new CommonControls(readCommon,log);
            views.Language=Globals.Language??"zh-CN";
            views.MapInteractive=host.MapInteractive;
            views.FloatingInteractive=host.FloatingInteractive;
            views.Gui.ToolbarInteractive=host.ToolbarInteractive;
            host.nativeSlots=new NativeSlots(views.Gui,views.Navigation!,host.Result,log);
            host.library=new Library.LibraryArchiveHost(views.Archives,choices,host.prefabs,views.Gui,host.Result,libraryBundle,archiveAsset,log,(owner,key)=>
            {
                var file=resource(owner,key,owner.Runtime);
                return file.IsSuccess?file.Value:null;
            },appearances);
            host.library.Attach(UnityEngine.Object.FindAnyObjectByType<HouseManager>());
            host.journey=new JourneyWindow(worlds,host.library,appearances,host.Overlay,log);
            foreach(string key in new[]{"MainMenuUI.Awake","MainMenuUI.DataUpdate","MainMenuUI.OnDisable","SettingUI.OnEnable","SettingUI.Start","SettingUI.DataUpdate","SettingUI.Load","SettingUI.OnDestroy","SettingUI.Close",
                "GameEntryUI.Init","GameEntryUI.Close","GameEntryUI.OnDisable","GameEntryUI.OpenWindow","GameEntryUI.CloseWindow","GameEntryUI.OpenSelectHard",
                "HouseManager.Start","HouseManager.Openwindow","HouseManager.DataUpdate","HouseManager.OpenLibrary",
                "SettingUI.Hide","FightUI.Init","FightUI.Close","DictionaryUI.Init","DictionaryUI.Close","TopBarUI.FadeIn",
                "BattleRewardsUI.Awake","CardChoiceUI.Start","ShopUI.Start","SafeBoxUI.Awake","BreaksUI.Awake","BreaksUI.OnDestroy"})
                ModHookRegistry.AddAfter(key,SurfaceChanged);
            host.rest = UnityEngine.Object.FindAnyObjectByType<BreaksUI>();
            scopes.Changed+=host.ScopeChanged;
            InputSystem.onBeforeUpdate+=host.BeforeFloatingInput;
            return host;
        }

        private static void SurfaceChanged(ModHookContext context)
        {
            if (current == null) return;
            if (context.Target is HouseManager house) {current.library.Attach(house); return;}
            if (context.Target is BreaksUI rest) current.rest = rest;
            current.nativeChanged = true;
        }
        private void ScopeChanged(ScopeChange _) {nativeChanged=true;}
        internal void Detach()
        {
            if(ReferenceEquals(current,this))current=null;
            views.MapInteractive=views.FloatingInteractive=null;
            views.Gui.ToolbarInteractive=null;
            windows.Clear();
            scopes.Changed-=ScopeChanged;
            InputSystem.onBeforeUpdate-=BeforeFloatingInput;
            ClearFloating();nativeSlots.Dispose();journey.Dispose();library.Dispose();
            foreach(var item in mounted.Values.ToArray())Remove(item);
            mounted.Clear(); CloseModal();prefabs.Dispose();common.Dispose();ReleaseSettingsIcons();
            RestoreGameplayInput();
            enabled=false; Destroy(gameObject);
        }

        private Vector2Int screenSize;
        private void Update()
        {
            if(!ReferenceEquals(this,current))return;
            appearances.TickScenes(rest,overlayFocus!=null||modal!=null||choices.Pending||views.Gui.InputBusy?.Invoke()==true,
                appearances.InBattle&&Witch.UI.UIManager.Instance is {} manager&&BattleBlocked(manager));
            views.Language=Globals.Language??"zh-CN";
            var screen=new Vector2Int(Screen.width,Screen.height);
            if(screen!=screenSize&&screen.x>0&&screen.y>0)
            {
                screenSize=screen;
                // Same match factor as the overlay CanvasScaler. Only page-capacity changes invalidate a list.
                float scale=Mathf.Sqrt((screen.x/1920f)*(screen.y/1080f));
                var extent=(Vector2)screen/scale;
                views.DetailCapacity(DetailGridLayout.PageSize(extent,true),DetailGridLayout.PageSize(extent,false),InventoryCell.Compact(screen.x,screen.y));
            }
            choices.Tick();
            // A pending choice temporarily covers map windows. Do not cache a hidden
            // provider model for this condition; reconcile both edges of the transition.
            if(mapChoicePending!=choices.Pending){mapChoicePending=choices.Pending;nativeChanged=true;}
            bool choiceResourcesChanged=choiceArt!=null&&lastResources!=resourceRevision();
            if(lastChoices!=choices.Revision||choices.Active?.Cards!=null||choiceResourcesChanged)
            {
                if(choiceResourcesChanged)CloseModal();
                lastChoices=choices.Revision;DrawChoice();
            }
            if(!modalArmed && !UIHeld())modalArmed=true;
            SyncForcedVisibility();
            SyncConversations();
            library.TickHouse(modal==null&&!overlayOwnsInput&&!journey.Open,journey.Enabled);
            journey.Tick(modal==null&&!overlayOwnsInput&&!choices.Pending);
            if(journey.NavigationChanged){navigationRoot=null;journey.NavigationChanged=false;}
            // A playback notification can invalidate the previous controls earlier in this frame.
            // Dispatch keys once, after reconciling, if the same session still owns the overlay.
            var rebinding=overlayFocus==null?null:mounted.Values.FirstOrDefault(m=>m.Root==overlayFocus&&
                m.Instance.Root.PanelPlayback!=null&&!views.IsCurrent(m.Instance))?.Instance.Root.PanelPlayback;
            // A late search edit can invalidate the menu just before Escape. Keep the key
            // for this view and field only, never for a replacement page underneath it.
            var pendingMenu=modal==null&&choiceMenu!=null&&choiceMenu.isActiveAndEnabled&&BackPressed?
                mounted.Values.FirstOrDefault(m=>choiceMenu.transform.IsChildOf(m.Root.transform)&&
                    m.Instance.OpenField!=null&&!views.IsCurrent(m.Instance))?.Instance:null;
            if(rebinding==null&&pendingMenu==null){HandleBack();PanelKeys();}
            SettingsSearchShortcut();
            var front=modal!=null?modal:overlayFocus!=null?overlayFocus:journey.FocusRoot;
            if(front==null&&nativeSlots.SettingsPage!=null)
            {
                var native=settingsDetail??settingsDirectory;
                if(native!=null&&native.Instance.OpenField!=null)front=native.Root;
            }
            KeepFocus(front);
            if(modal!=null&&modalArmed&&picker!=null)ReadPickerInput(picker);
            UpdateGameplayInput(HasWindow);
            bool visuals=appearances.CardVisualRevision!=lastCardVisual||lastIconStyle!=guiIconRevision();
            bool dirty=nativeChanged||lastView!=views.Revision||lastResources!=resourceRevision()||visuals;
            // Native hide/show and pool reuse can occur without an owned method callback.
            bool pollContainers=Time.unscaledTime>=nextSurfaceCheck;
            bool iconsChanged=lastIconStyle!=guiIconRevision();
            if(!dirty&&!iconsChanged&&!pollContainers)return;
            nextSurfaceCheck=Time.unscaledTime+0.35f;
            bool changed=RefreshContainers();
            if(!dirty&&!changed)
                changed=mounted.Values.Any(m=>m.Root==null||m.Container==null||!m.Container.gameObject.activeInHierarchy);
            RefreshEntryIcons();
            try{nativeSlots.Sync(containers,FloatingIcon,iconGeneration,MapInputBlocked);}
            catch(Exception ex){Diag.For(log,"gui.native.unavailable")?.Write(("reason",ex.GetBaseException()));}
            if(dirty||changed||iconsChanged||views.Gui.HasFloatingHost(ViewSurface.Map)||battleToolbarMounted)SyncFloating();
            BindSettingsSurface(ViewSurface.FloatingDetail,floatingDetail);
            BindSettingsSurface(ViewSurface.SettingsPage,nativeSlots.SettingsPage);
            BindSettingsSurface(ViewSurface.SettingsDetail,nativeSlots.SettingsPage);
            void BindSettingsSurface(ViewSurface surface,Transform? target)
            {
                if(containers.TryGetValue(surface,out var previous)&&ReferenceEquals(previous,target))return;
                containers[surface]=target;changed=true;
            }
            if(!dirty&&!changed)return;
            nativeChanged=false;lastView=views.Revision;
            long catalogRevision=resourceRevision();
            bool resourcesChanged=catalogRevision!=lastResources||visuals;lastResources=catalogRevision;
            lastCardVisual=appearances.CardVisualRevision;
            try
            {
                Reconcile(resourcesChanged);
                if(pendingMenu!=null)
                {
                    if(modal==null&&choiceMenu!=null&&choiceMenu.isActiveAndEnabled&&
                        mounted.TryGetValue((pendingMenu.View.Id,pendingMenu.Context.Scope),out var menu)&&
                        menu.Instance.Owner==pendingMenu.Owner&&menu.Instance.Root.Key==pendingMenu.Root.Key&&
                        menu.Instance.OpenField?.Children[0].Key==pendingMenu.OpenField!.Children[0].Key&&
                        choiceMenu.transform.IsChildOf(menu.Root.transform)&&views.IsCurrent(menu.Instance))HandleBack();
                }
                else if(rebinding!=null&&mounted.Values.Any(m=>m.Root==overlayFocus&&m.Instance.Root.PanelPlayback==rebinding))
                {HandleBack();PanelKeys();}
            }
            catch(Exception ex){Diag.For(log, "view.native-failed")?.Write(("reason", ex.GetBaseException()));}
        }

        private bool RefreshContainers()
        {
            var ui=UIManager.Instance;
            if(ui==null)
            {
                bool lost=containers.Values.Any(t=>!ReferenceEquals(t,null));
                foreach(ViewSurface surface in Enum.GetValues(typeof(ViewSurface)))containers[surface]=null;
                lobbyToolboxVisible=false;return lost;
            }
            bool changed=views.Gui.RefreshToolboxMode();
            if(toolbox!=null&&toolbox.Current&&toolbox.isActiveAndEnabled)toolbox.RefreshClearance();
            bool Needs(ViewSurface surface)=>views.Uses(surface);
            Set(ViewSurface.Menu,Needs(ViewSurface.Menu)||views.Gui.Has(GuiArea.MainMenu)?ui.GetUI<MainMenuUI>("MainMenuUI"):null);
            Set(ViewSurface.Settings,ui.GetUI<SettingUI>("SettingUI"));
            var lobby=Needs(ViewSurface.Lobby)||views.Gui.HasFloatingHost(ViewSurface.Lobby)?ui.GetUI<GameEntryUI>("GameEntryUI"):null;
            Set(ViewSurface.Lobby,lobby);
            bool mainPage=lobby!=null&&lobby.isActiveAndEnabled&&containers[ViewSurface.Settings]==null&&ui.WindowObj==null&&
                ui.InputObj==null&&modal==null&&views.Gui.InputBusy?.Invoke()!=true&&LobbyMain(lobby.transform);
            if(mainPage&&views.Gui.Toolbox==null)views.Gui.SyncToolbox();
            if(mainPage!=lobbyToolboxVisible){lobbyToolboxVisible=mainPage;changed=true;}
            Set(ViewSurface.BattleHud,Needs(ViewSurface.BattleHud)||views.Gui.HasFloatingHost(ViewSurface.BattleHud)?ui.GetUI<FightUI>("FightUI"):null);
            Set(ViewSurface.Codex,Needs(ViewSurface.Codex)?ui.GetUI<DictionaryUI>("DictionaryUI"):null);
            Set(ViewSurface.BattleRewards,Needs(ViewSurface.BattleRewards)?ui.GetUI<BattleRewardsUI>("BattleRewardsUI"):null);
            Set(ViewSurface.RewardChoice,Needs(ViewSurface.RewardChoice)?ui.GetUI<CardChoiceUI>("CardChoiceUI"):null);
            var shop=Needs(ViewSurface.Shop)?ui.GetUI<ShopUI>("ShopUI"):null;
            if(Needs(ViewSurface.Shop)&&(shop==null||!shop.isActiveAndEnabled))shop=ui.GetUI<DestinyTreeUI>("DestinyTreeUI");
            Set(ViewSurface.Shop,shop);
            Set(ViewSurface.Vault,Needs(ViewSurface.Vault)?ui.GetUI<SafeBoxUI>("SafeBoxUI"):null);
            Set(ViewSurface.Rest,rest);
            Set(ViewSurface.Map,Needs(ViewSurface.Map)||views.Gui.HasFloatingHost(ViewSurface.Map)?ui.GetUI<MapSelectUI>("MapSelectUI"):null);
            Set(ViewSurface.MapTopBar,containers[ViewSurface.Map]!=null||Needs(ViewSurface.MapTopBar)||views.Gui.Has(GuiArea.MapTopBar)||views.Gui.Has(GuiArea.MapAction)||views.Gui.HasFloatingHost(ViewSurface.Map)?NativeMapTopBar.Visible(ui):null);
            return changed;
            void Set(ViewSurface surface,MonoBehaviour? panel)
            {
                var target=panel!=null&&panel.isActiveAndEnabled?panel.transform:null;
                containers.TryGetValue(surface,out var old);
                if(ReferenceEquals(target,old)&&containers.ContainsKey(surface))return;
                containers[surface]=target;changed=true;
                if(target!=null&&surface is ViewSurface.Rest or ViewSurface.Shop or ViewSurface.BattleRewards or ViewSurface.RewardChoice)
                    views.RefreshSurface(surface);
            }
        }

        internal const int OverlayOrder=29000;
        private Transform Overlay()
        {
            if(overlay!=null)return overlay.transform;
            var root=new GameObject("Aura.Core.Overlay",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            root.transform.SetParent(transform,false);
            overlay=root.GetComponent<Canvas>();overlay.renderMode=RenderMode.ScreenSpaceOverlay;overlay.sortingOrder=OverlayOrder;
            var scaler=root.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1920,1080);scaler.matchWidthOrHeight=0.5f;
            return root.transform;
        }

        internal static GameObject? SelectedObject=>SceneSurface.SelectedObject;

        private void Reconcile(bool resourcesChanged)
        {
            Records.RecordPerformance.Active?.Count("guiReconcile");
            var retain=new HashSet<(ViewId,ScopeRef)>();
            bool closedInline=false;
            DiagramCanvasView? restoreDiagram=null;
            foreach(ViewSurface surface in Enum.GetValues(typeof(ViewSurface)))
            {
                Transform? panel;
                if(!views.Uses(surface))continue;
                if(surface==ViewSurface.Overlay)panel=Overlay();else containers.TryGetValue(surface,out panel);
                if(panel==null)continue;
                bool CanMount(ViewHost.View view)
                {
                    if(view.Definition.WindowKind==GuiWindowKind.MapWindow&&(mapChoicePending||containers[ViewSurface.MapTopBar]==null))return false;
                    if(!views.Navigation!.CanMount(view))return false;
                    var parent=string.IsNullOrEmpty(view.Definition.Mount.Container)?panel:panel.Find(view.Definition.Mount.Container);
                    if(parent==null || !parent.gameObject.activeInHierarchy)return false;
                    var targets=views.Targets(view);
                    if(!view.Definition.Replaces.HasValue)return targets.Any();
                    return targets.Any(scope=>
                    {
                        var model=views.Mount(view,scope);
                        return model.IsSuccess && model.Value.Root.Kind!=ComponentKind.Hidden;
                    });
                }
                var visible=views.Visible(surface,CanMount);
                foreach(var view in visible)
                {
                    var parent=string.IsNullOrEmpty(view.Definition.Mount.Container)?panel:panel.Find(view.Definition.Mount.Container);
                    if(parent==null)continue;
                    foreach(var scope in views.Targets(view))
                    {
                        if(!views.Navigation!.CanMount(view,scope))continue;
                        var key=(view.Id,scope);
                        mounted.TryGetValue(key,out var old);
                        bool onMap=view.Definition.WindowKind==GuiWindowKind.MapWindow||surface==ViewSurface.Map&&old?.Instance.Root.Panel!=null||
                            surface==ViewSurface.FloatingDetail&&views.Gui.Expanded?.Host==ViewSurface.Map;
                        bool mapChanged=old!=null&&onMap&&(old.Map!=containers[ViewSurface.Map]||old.Bar!=containers[ViewSurface.MapTopBar]||old.Member!=RoleTable.Instance?.Id);
                        var tool=surface==ViewSurface.FloatingDetail?views.Gui.Detail:null;
                        var toolSource=tool!=null?parent.GetComponentInParent<FloatingToolbar>()?.Source:null;
                        if(old!=null && (mapChanged||old.Tool!=tool||old.ToolSource!=toolSource||old.Container!=parent || old.Root==null ||
                            (resourcesChanged && (old.Illustrated||old.ResourceFiles.Any(file=>CurrentFile(old.Instance,file.Key)!=file.Value)))))
                        {Remove(old,mapChanged);mounted.Remove(key);old=null;}
                        if(old!=null&&resourcesChanged&&surface==ViewSurface.Overlay)views.RefreshMarket(old.Instance);
                        var model=views.Mount(view,scope);
                        if(!model.IsSuccess||model.Value.Root.Kind==ComponentKind.Hidden)
                        {if(surface==ViewSurface.SettingsDetail)closedInline=true;continue;}
                        if(surface==ViewSurface.Map&&model.Value.Root.Panel!=null)
                        {
                            if(containers[ViewSurface.MapTopBar]==null)continue;
                            onMap=true;
                        }
                        retain.Add(key);
                        if(old!=null&&resourcesChanged)
                        {
                            bool same=ReferenceEquals(old.Instance,model.Value);
                            InvalidateTileImages(old,same);
                            if(same&&MarketPage.TryGet(model.Value.Root,out var page)&&
                                old.Widgets.TryGetValue(model.Value.Root.Key,out var main)&&marketViews.TryGetValue(main,out var market))
                                market.Bind(page);
                        }
                        if(surface==ViewSurface.FloatingDetail)parent.GetComponentInParent<FloatingToolbar>()?.SetSheet(model.Value.Root.Scene);
                    if(old!=null && ReferenceEquals(old.Instance,model.Value))continue;
                        if(old!=null)
                        {
                            try{if(TryPatch(old,model.Value))continue;}
                            catch(Exception ex)
                            {
                                Diag.For(log,"gui.view.refresh-loop")?.Write(("view",view.Id.LocalId),("reason",ex.GetBaseException()));
                                mounted.Remove(key);RetireVisuals(old);old=null;
                            }
                        }
                        var scrollPositions=old?.Root==null||old.Instance.Root.Panel!=null ? null : old.Root.GetComponentsInChildren<ScrollRect>()
                            .ToDictionary(s=>s.gameObject.name,s=>s.verticalNormalizedPosition,StringComparer.Ordinal);
                        var focused=old==null ? null : SelectedObject?.GetComponent<DiagramCanvasView>();
                        string? focusedDiagram=focused!=null&&old?.Root!=null&&ReferenceEquals(old.Instance.Owner,model.Value.Owner)&&
                            focused.transform.IsChildOf(old.Root.transform)?focused.ComponentKey:null;
                        var panelScroll=old!=null&&old.Instance.Owner==model.Value.Owner&&old.Definition==view.Definition
                            ?old.PanelScroll:null;
                        if(old!=null)Remove(old);
                        // Preserve the live source for withdrawal checks. Only the visual parent moves to the overlay.
                        bool detail=UsesDetailWindow(model.Value);
                        var item=Node("Aura."+view.Id.Provider+"."+view.Id.LocalId,detail?Overlay():parent);
                        Rect(item,detail?GuiControls.DetailBounds:view.Definition.Mount.Rect);
                        if(surface==ViewSurface.MapTopBar)NativeMapTopBar.Reserve(item,parent);
                        mounted[key]=new Mounted(model.Value,item,parent){PanelScroll=panelScroll,Tool=tool,ToolSource=toolSource};
                        if(onMap){mounted[key].Map=containers[ViewSurface.Map];mounted[key].Bar=containers[ViewSurface.MapTopBar];mounted[key].Member=RoleTable.Instance?.Id;}
                        if(model.Value.Root.Conversation!=null)
                        {
                            MountConversation(mounted[key]);
                            continue;
                        }
                        if(model.Value.Root.Panel!=null)
                        {
                            DrawPanel(mounted[key]);
                            continue;
                        }
                        if(model.Value.Root.Scene is {} sheet&&surface==ViewSurface.FloatingDetail)
                        {
                            var frame=mounted[key];
                            var font=parent.GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true)?.font;
                            frame.Scene=SceneSurface.Create(item.transform,font,keyName=>
                            {
                                if(frame.Root!=null&&frame.Root.activeInHierarchy&&modal==null&&(!overlayOwnsInput||MarketReader(frame.Container))&&
                                    views.IsCurrent(frame.Instance))
                                    Result(views.Input(frame.Instance,keyName));
                            });
                            frame.Scene.Bind(sheet);
                            continue;
                        }
                        var skin=view.Definition.Theme;
                        var content=Draw(model.Value.Root,item.transform,skin,model.Value,_=>false);
                        Stretch(content);
                        PlanAdjacent(mounted[key]);
                        Diag.Owner(log)?.Measure("gui.created",model.Value.Components.Count,0);
                        Diag.For(log,"gui.view.rebuilt")?.Write(("provider",view.Id.Provider),("view",view.Id.LocalId),("components",model.Value.Components.Count));
                        if(focusedDiagram!=null)restoreDiagram=content.GetComponentsInChildren<DiagramCanvasView>(true)
                            .FirstOrDefault(d=>d.ComponentKey==focusedDiagram);
                        if(scrollPositions!=null && scrollPositions.Count>0)
                        {
                            LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)content.transform);
                            foreach(var scroll in content.GetComponentsInChildren<ScrollRect>())
                                if(scrollPositions.TryGetValue(scroll.gameObject.name,out var position))scroll.verticalNormalizedPosition=position;
                        }
                    }
                }
            }
            foreach(var key in mounted.Keys.Where(k=>!retain.Contains(k)).ToArray()){Remove(mounted[key],true);mounted.Remove(key);}
            if(closedInline)views.Gui.LeaveTool(false);
            ReconcileWindows();
            if(toolbox!=null&&toolbox.isActiveAndEnabled&&MarketTools(toolbox.transform))toolbox.transform.SetAsLastSibling();
            SetSettingsFocus();
            SetFloatingFocus();
            if(modal!=null)modal.transform.SetAsLastSibling();
            if(restoreDiagram!=null&&overlayFocus!=null&&restoreDiagram.transform.IsChildOf(overlayFocus.transform)&&SelectedObject?.GetComponentInParent<TMP_InputField>()==null)
                restoreDiagram.RestoreFocus();
            var front=modal!=null?modal:overlayFocus!=null?overlayFocus:journey.FocusRoot;
            if(front==null&&nativeSlots.SettingsPage!=null)
            {
                var native=settingsDetail??settingsDirectory;
                if(native!=null&&native.Instance.OpenField!=null)front=native.Root;
            }
            KeepFocus(front);
            UpdateGameplayInput(HasWindow);
        }

        private string? CurrentFile(ViewHost.Instance binding,string key)
        {
            var path=resource(binding.Owner,key,binding.Context.Scope);
            return path.IsSuccess?path.Value:null;
        }

        private void KeepFocus(GameObject? top)
        {
            if(top==null || EventSystem.current==null){navigationRoot=null;choiceMenu=null;return;}
            if(top==modal&&picker!=null)
            {
                // The picker moves by physical index. Its visible rows can recycle
                // without a canvas resize, so cached spatial neighbours go stale.
                var selection=SelectedObject;
                if(selection==null||!selection.activeInHierarchy||!selection.transform.IsChildOf(top.transform)||
                    selection.GetComponent<Button>() is not {interactable:true})
                    pickerFocus?.Invoke()?.Select();
                return;
            }
            var extent=((RectTransform)top.transform).rect.size;
            bool changed=navigationRoot!=top||navigationExtent!=extent;
            if(changed)choiceMenu=top.GetComponentInChildren<ChoicePopup>();
            if(choiceMenu!=null&&choiceMenu.isActiveAndEnabled)
            {
                navigationExtent=extent;navigationRoot=top;
                if(changed)Canvas.ForceUpdateCanvases();
                choiceMenu.Navigate(changed);
                return;
            }
            if(changed)
            {
                navigationExtent=extent;
                navigationRoot=top;
                Canvas.ForceUpdateCanvases();
                IEnumerable<Selectable> candidates=top.GetComponentsInChildren<Selectable>();
                if(top==overlayFocus&&toolbox!=null&&MarketTools(toolbox.transform))
                    candidates=candidates.Concat(toolbox.GetComponentsInChildren<Selectable>());
                var options=candidates.Where(s=>s.isActiveAndEnabled&&s.IsInteractable()&&
                    s is not MarketButton {InViewport:false}).ToArray();
                // A long picker is a single ordered list. Its links need no pairwise transform search.
                if(verticalChoice&&top==modal)
                {
                    for(int i=0;i<options.Length;i++)
                        options[i].navigation=new Navigation{mode=Navigation.Mode.Explicit,
                            selectOnUp=options[Math.Max(i-1,0)],selectOnDown=options[Math.Min(i+1,options.Length-1)]};
                }
                else
                {
                    var sheet=top.GetComponentInChildren<PanelSurface>();
                    Vector2 Center(Selectable s)
                    {
                        var rect=(RectTransform)s.transform;
                        var point=sheet!=null?sheet.NavigationCenter(rect):rect.TransformPoint(rect.rect.center);
                        return top.transform.InverseTransformPoint(point);
                    }
                    var centers=options.ToDictionary(control=>control,Center);
                    bool shopping=ActiveMarket!=null&&top==overlayFocus;
                    foreach(var option in options)
                    {
                        if(shopping&&option.GetComponentInParent<FloatingToolbar>()!=null&&
                           option.navigation.mode==Navigation.Mode.Explicit)continue;
                        Vector2 origin=centers[option];
                        Selectable Next(Vector2 direction)
                        {
                            var next=option;float best=0;
                            foreach(var candidate in options)
                            {
                                var delta=centers[candidate]-origin;
                                float projection=Vector2.Dot(direction,delta);
                                if(projection<=0.01f)continue;
                                float score=projection/delta.sqrMagnitude;
                                if(score>best){next=candidate;best=score;}
                            }
                            return next;
                        }
                        option.navigation=new Navigation{mode=Navigation.Mode.Explicit,selectOnUp=Next(Vector2.up),
                            selectOnDown=Next(Vector2.down),selectOnLeft=Next(Vector2.left),selectOnRight=Next(Vector2.right)};
                    }
                }
            }
            var current=SelectedObject;
            if(current==null || !current.activeInHierarchy || !current.transform.IsChildOf(top.transform)&&!(top==overlayFocus&&MarketTools(current.transform)) ||
                current.TryGetComponent<Selectable>(out var selected)&&!selected.IsInteractable())
            {
                var first=top.GetComponentsInChildren<Selectable>().FirstOrDefault(s=>s.isActiveAndEnabled && s.IsInteractable());
                EventSystem.current.SetSelectedGameObject(first==null?null:first.gameObject);
            }
        }

        private void BeforeFloatingInput()
        {
            // Input Actions run before MonoBehaviour.Update. Cover the first submit on a focused, still collapsed HUD launcher.
            if((battleToolbarMounted||appearances.SceneCaptures||ConversationFocus||muted.Count>0)&&ReferenceEquals(current,this))UpdateGameplayInput(HasWindow);
        }
        private void UpdateGameplayInput(bool captures)
        {
            captures|=appearances.SceneCaptures||ConversationFocus;
            bool expanded=FloatingActive&&!PinnedSummary;
            bool battleFocus=battleToolbarMounted&&SelectedObject?.GetComponentInParent<FloatingToolbar>() is {} toolbar&&
                toolbar.Host==ViewSurface.BattleHud&&toolbar.Current&&toolbar.isActiveAndEnabled;
            battleFocus|=SelectedObject is {} selected&&selected.activeInHierarchy&&selected.GetComponentInParent<ConversationSurface>()!=null;
            if(!captures&&!expanded&&!battleFocus&&!Media.CareerWardrobe.IsOpen&&muted.Count==0)return;
            var player=KeyManager.playerAction;
            if(player==null)return;
            var main=player.Main;
            for(int i=muted.Count-1;i>=0;i--)if(muted[i].actionMap!=main.Get())muted.RemoveAt(i);
            var ui=EventSystem.current?.currentInputModule as InputSystemUIInputModule;
            bool held=muted.Count!=0&&UIHeld();
            void Set(InputAction action,bool block)
            {
                if(block)
                {
                    if(action.enabled){if(!muted.Contains(action))muted.Add(action);action.Disable();}
                    return;
                }
                if(!held&&muted.Remove(action)&&action.actionMap.enabled)action.Enable();
            }
            bool Overlaps(InputAction action)
            {
                if(!battleFocus)return false;
                if(ui?.submit?.action==null)return action==main.EndTurn||action==main.Submit;
                return SharesControl(action,ui.submit.action)||SharesControl(action,ui.cancel?.action);
            }
            Set(main.EndTurn,captures||Overlaps(main.EndTurn));
            Set(main.EndSelect,captures||Overlaps(main.EndSelect));
            Set(main.RestartFight,captures||Overlaps(main.RestartFight));
            Set(main.Submit,captures||Overlaps(main.Submit));
            Set(main.Cancel,captures||expanded||Media.CareerWardrobe.IsOpen||Overlaps(main.Cancel));
        }
        private static bool SharesControl(InputAction gameplay,InputAction? ui)
        {
            if(ui==null||ReferenceEquals(gameplay,ui))return false;
            foreach(var control in gameplay.controls)foreach(var other in ui.controls)if(ReferenceEquals(control,other))return true;
            return false;
        }
        private void RestoreGameplayInput()
        {
            var main=KeyManager.playerAction;
            foreach(var action in muted)
                if(main!=null && action.actionMap==main.Main.Get() && action.actionMap.enabled)action.Enable();
            muted.Clear();
        }
        private static bool UIHeld()
        {
            var input=EventSystem.current?.currentInputModule as InputSystemUIInputModule;
            return (input?.submit?.action?.IsPressed()??false)||(input?.cancel?.action?.IsPressed()??false);
        }

        private void RetireWidget(Widget widget)
        {
            if(widget.Retired)return;
            widget.Retired=true;
            ReleaseIllustration(widget,null);
            widget.SelectionArt?.Dispose();widget.SelectionArt=null;
            widget.Landscape?.Dispose();widget.Landscape=null;
            if(widget.Media!=null)widget.Media.Retire();
            settingsIcons.Remove(widget);
            if(marketViews.TryGetValue(widget,out var market))market.Dispose();
        }
        private void RetireVisuals(Mounted old)
        {
            old.Panel?.Dispose();
            old.Images?.Dispose();
            old.Tiles?.Dispose();
            foreach(var widget in old.Widgets.Values)RetireWidget(widget);
            if(old.Root!=null){old.Root.SetActive(false);Destroy(old.Root);}
            old.Portraits.Dispose();
        }
        private void Remove(Mounted old,bool sourceLost=false)
        {
            Diag.Owner(log)?.Measure("gui.disposed",old.Widgets.Count,0);
            RetireVisuals(old);
            views.Unmount(old.Instance,sourceLost);
        }
        private void Result(Result<Unit> outcome)
        {
            if(!outcome.IsSuccess){Diag.For(log, "view.input-rejected")?.Write(("reason", outcome.Error.Code), ("detail", outcome.Error.Message));ShowNotice(outcome.Error.Message);}
        }

        private void DrawChoice()
        {
            var entry=choices.Active;
            if(entry?.Cards is {} offer)
            {
                if(!offer.Live()){choices.RetireCards(entry);CloseModal();return;}
                if(UIManager.Instance==null||UIManager.Instance.GetUI<DeckUI>("DeckUI") is {} deck&&deck!=null&&deck.gameObject.activeInHierarchy)
                {CloseModal();return;}
                if(modal!=null&&modalScope.Equals(entry.State.Request)&&cardRevision==offer.Revision&&pickerLanguage==views.Language)return;
                if(!choices.PrepareCards(entry,ShowNotice)){CloseModal();return;}
            }
            else if(entry!=null && modal!=null && modalScope.Equals(entry.State.Request))return;
            CloseModal();
            if(entry==null)return;
            var theme=new ViewTheme();
            priorSelection=SelectedObject;
            modalScope=entry.State.Request;
            modalArmed=!UIHeld();
            modal=Node("Aura.Core.Choice."+entry.State.Request.InstanceId,Overlay());Stretch(modal);
            var shade=modal.AddComponent<Image>();shade.color=new Color(0,0,0,0.52f);shade.raycastTarget=true;
            if(entry.Cards!=null){cardRevision=entry.Cards.Revision;DrawCardPicker(entry,entry.Cards);return;}
            HashSet<string>? unavailable=null;
            if(Shop.ShopBlessings.TryGet(entry.Definition,out var bundles))
            {
                try{NativeBlessingPicker.Show(modal.transform,bundles,key=>Submit("Option/"+key),
                    error=>Diag.For(log,"view.native-failed")?.Write(("reason",error.GetBaseException())));
                    return;
                }
                catch(Exception ex)
                {
                    Diag.For(log,"view.native-failed")?.Write(("reason",ex.GetBaseException()));
                    // Keep the paid request if the native prefab or its artwork is missing.
                    foreach(Transform part in modal.transform){part.gameObject.SetActive(false);Destroy(part.gameObject);}
                    unavailable=new HashSet<string>(bundles.Where(bundle=>!NativeBlessingPicker.Available(bundle,
                        e=>Diag.For(log,"view.native-failed")?.Write(("reason",e.GetBaseException())))).Select(b=>b.Id));
                }
            }
            if(entry.Definition.DialogMessage!=null){DrawDialog(entry.Definition,Submit);return;}
            verticalChoice=true;
            var choice=common.Create(CommonBindings.ChoiceDialog.Asset,modal.transform,t=>new CommonBindings.ChoiceDialog(t));
            var panel=choice?.Root.gameObject??Node("Choices",modal.transform);
            var children=new List<ViewComponent>();
            if(choice==null)
            {
                Rect(panel,new ViewRect(.31f,.24f,.69f,.76f));
                children.Add(new ViewComponent("Title",ComponentKind.Text,entry.Definition.Title));
            }
            else
            {
                StyleDialog(choice.Background,choice.Emblem,choice.Title,entry.Definition.Title);
                var available=((RectTransform)modal.transform).rect.size;
                choice.Root.anchorMin=choice.Root.anchorMax=choice.Root.pivot=Vector2.one*.5f;
                choice.Root.anchoredPosition=Vector2.zero;
                choice.Root.sizeDelta=new Vector2(available.x>0?Mathf.Min(826,available.x*.89f):826,
                    available.y>0?Mathf.Min(620,available.y*.86f):620);
            }
            if(unavailable?.Count>0)children.Add(new ViewComponent("Unavailable",ComponentKind.Text,"部分祝福缺少内容。可选择其余项，或恢复对应模组后从待领取继续。"));
            foreach(var option in entry.Definition.Options)
            {
                bool missing=unavailable?.Contains(option.Id)==true;
                var control=GuiControls.Choice("Option/"+option.Id,option.Label+(missing?"（暂不可用）":""),option.Current,!missing);
                children.Add(option.Artwork==null?control:control.WithArtwork(option.Artwork));
            }
            if(entry.Definition.AllowInspection)
                foreach(var inspector in choices.Inspectors)children.Add(new ViewComponent("Inspect/"+inspector.Key,ComponentKind.Button,inspector.Value.Label));
            if(entry.Definition.CanCancel)children.Add(new ViewComponent("Cancel",ComponentKind.Button,LocalCancel()));
            bool Submit(string key)
            {
                if(!modalArmed||choices.Active!=entry)return false;
                if(key.StartsWith("Inspect/",StringComparison.Ordinal))
                {
                    if(!choices.Inspectors.TryGetValue(key.Substring(8),out var inspector))return false;
                    try{inspector.Open(entry.State.Request);return true;}
                    catch(Exception error)
                    {
                        Diag.For(log,"view.input-rejected")?.Write(("reason",error.GetBaseException()));
                        ShowNotice(new GuiText("暂时无法查看详情。","暫時無法查看詳情。","Details are unavailable.","詳細を表示できません。").Resolve(views.Language));
                        return false;
                    }
                }
                var applied=choices.Input(entry,key=="Cancel"?null:key.Substring("Option/".Length));
                if(!applied.IsSuccess)ShowNotice(applied.Error.Message);
                return applied.IsSuccess;
            }
            var body=Draw(GuiControls.List("Body",children),choice?.Body??panel.transform,theme,null,key=>Submit(key));
            Stretch(body);
            ControlFeedback.Open((RectTransform)panel.transform);
            panel.SetActive(true);
            foreach(var button in body.GetComponentsInChildren<Button>())
            {
                var cancel=button.gameObject.AddComponent<ViewCancel>();
                cancel.CancelChoice=()=>{if(backFrame==Time.frameCount||!entry.Definition.CanCancel)return;backFrame=Time.frameCount;Submit("Cancel");};
            }
            var first=body.GetComponentInChildren<Button>();
            if(first!=null)EventSystem.current?.SetSelectedGameObject(first.gameObject);
        }
        private void CloseModal()
        {
            picker=null;pickerFocus=null;
            pickerSpare?.Dispose();pickerSpare=null;
            choiceArt?.Dispose();choiceArt=null;
            if(modal==null)return;
            verticalChoice=false;
            modal.SetActive(false);Destroy(modal);modal=null;modalScope=null;
            if(priorSelection!=null && priorSelection.activeInHierarchy)EventSystem.current?.SetSelectedGameObject(priorSelection);
            priorSelection=null;
        }
        private static string LocalCancel()=>new GuiText("取消","取消","Cancel","キャンセル").Resolve(Globals.Language);

        private string? BindMedia(GameObject target,Widget widget,string key,ComponentKind kind)
        {
            var binding=widget.Binding;
            var mount=(binding.View.Id,binding.Context.Scope);
            var path=resource(binding.Owner,key,binding.Context.Scope);
            mounted[mount].ResourceFiles[key]=path.IsSuccess?path.Value:null;
            bool audition=kind==ComponentKind.Audio&&widget.Data.PreviewEnded!=null;
            if(!path.IsSuccess&&!audition)return path.Error.Message;
            long epoch=resourceRevision();
            var media=widget.Media=target.AddComponent<ViewMedia>();
            media.Begin(appearances.Resources,path.IsSuccess?path.Value:null,kind,()=>target!=null&&!widget.Retired&&views.IsCurrent(widget.Binding)&&
                (!path.IsSuccess||resourceRevision()==epoch||CurrentFile(widget.Binding,key)==path.Value)&&
                mounted.TryGetValue(mount,out var active)&&ReferenceEquals(active.Instance,widget.Binding),log,
                audition?played=>views.PreviewEnded(widget.Binding,widget.Data.Key,played):null,
                kind==ComponentKind.Image&&target.GetComponentInParent<DetailPicture>(true)!=null?
                    ()=>MissingDetailImage(target,binding.View.Definition.Theme):null);
            return null;
        }
        private void MissingDetailImage(GameObject parent,ViewTheme theme)
        {
            var fallback=Node("Unavailable",parent.transform);
            Stretch(fallback);
            Text(fallback,new GuiText("预览暂不可用","預覽暫不可用","Preview unavailable","プレビューできません").Resolve(views.Language),theme,true);
        }
        private GameObject Draw(ViewComponent node,Transform parent,ViewTheme theme,ViewHost.Instance? binding,Func<string,bool> pressed)
        {
            Records.RecordPerformance.Active?.Count("guiComponents");
            bool settings=binding?.View.Definition.Style?.Id==GuiControls.SettingsTheme.Id||
                binding?.View.Definition.Mount.Surface is ViewSurface.SettingsPage or ViewSurface.SettingsDetail;
            bool component=CommonControls.UsesTemplate(node,settings||UsesPanelControls(binding),binding==null);
            // Settings rows need a single layout group that can switch axes after the actual width is known.
            var parts=component&&!IsSettingsRow(node)&&node.Resource!="gui.inventory"&&node.GridColumns==0&&!node.DetailLayout.HasValue&&
                !DetailCard.IsCard(node.Resource)&&!DetailStrip.Uses(node.Resource)&&node.Resource is not ("detail.header" or "detail.sheet")?
                common.Create(node,parent):null;
            var obj=parts?.Size.gameObject??Node(node.Key,parent);
            obj.name=node.Key;
            DrawContent(node,theme,binding,pressed,settings,obj,parts);
            if(parts!=null)obj.SetActive(true);
            return obj;
        }
        private GameObject DrawContent(ViewComponent node,ViewTheme theme,ViewHost.Instance? binding,
            Func<string,bool> pressed,bool settings,GameObject obj,CommonControls.Parts? parts)
        {
            Widget? widget=null;
            if(binding!=null)
            {
                var tree=mounted[(binding.View.Id,binding.Context.Scope)];
                widget=new Widget(node,binding,obj);tree.Widgets.Add(node.Key,widget);
            }
            var style=binding?.View.Definition.Style;
            bool roster=binding?.Root.Resource=="roster.panel";
            bool panel=UsesPanelControls(binding);
            if(node.Kind==ComponentKind.Hidden){obj.SetActive(false);return obj;}
            if(node.Resource=="gui.inventory"&&node.Kind==ComponentKind.Column)
            {
                obj.AddComponent<InventoryLayout>();
                foreach(var child in node.Children)Draw(child,obj.transform,theme,binding,pressed);
                return obj;
            }
            if(widget!=null&&DrawMarket(widget))return obj;
            if(widget!=null&&node.PickupDeadline.HasValue&&binding?.View.Definition.Mount.Surface==ViewSurface.BattleHud)
            {DrawPickup(widget);return obj;}
            if(node.GridColumns>0||node.Kind==ComponentKind.SplitColumns&&node.Resource=="gui.detail-split")
            {
                if(node.GridColumns>0)
                {
                    var grid=obj.AddComponent<DetailGridLayout>();
                    grid.Limit=node.GridColumns;
                    if(node.Children.Count>0&&node.Children[0].Resource=="detail.subject")grid.Gap=24;
                    grid.Minimum=node.GridMinimum;
                }
                else
                {
                    var panes=obj.AddComponent<DetailPanes>();
                    panes.Ratio=(float)node.Fraction;
                    panes.Portrait=node.Children[1].Resource=="detail.inspector";
                    panes.Gap=panes.Portrait?24:obj.GetComponentInParent<DetailLayout>(true)?.Log==true?28:16;
                }
                for(int i=0;i<node.Children.Count;i++)
                {
                    var child=node.Children[i];
                    var drawn=Draw(child,obj.transform,theme,binding,pressed);
                    if(node.GridColumns>0)ApplyCell(node,drawn,child,i);
                }
                return obj;
            }
            if(node.Kind==ComponentKind.SplitColumns)
            {
                for(int index=0;index<node.Children.Count;index++)
                    PlaceSplitColumn(Draw(node.Children[index],obj.transform,theme,binding,pressed),index);
                return obj;
            }
            if(node.Kind==ComponentKind.SettingsColumns)
            {
                for(int index=0;index<node.Children.Count;index++)
                    PlaceSettingsColumn(Draw(node.Children[index],obj.transform,theme,binding,pressed),index);
                return obj;
            }
            if(node.Kind==ComponentKind.Column || node.Kind==ComponentKind.Row || node.Kind==ComponentKind.Scroll)
            {
                var background=parts?.Background??obj.AddComponent<Image>();background.color=ColorOf(theme.Background,new Color(.13f,.13f,.15f));background.raycastTarget=false;
                Transform body=obj.transform;
                bool scroll=node.Kind==ComponentKind.Scroll;
                if(scroll)
                {
                    if(binding==null||binding.Root.Resource==GuiControls.WorkspaceLayout||binding.View.Definition.WindowKind==GuiWindowKind.MapWindow||binding?.View.Definition.Mount.Surface is ViewSurface.SettingsPage or ViewSurface.SettingsDetail or ViewSurface.FloatingDetail)background.raycastTarget=true;
                    var allocation=parts?.Size??obj.AddComponent<LayoutElement>();allocation.flexibleHeight=1;allocation.minHeight=theme.FontSize*2;
                    // ScrollRect must not request the height of its content or a frame sprite.
                    allocation.layoutPriority=4;allocation.preferredHeight=allocation.minHeight;
                    var scrollParts=parts?.Scroll;
                    var viewport=scrollParts?.Viewport.gameObject??Node("Viewport",obj.transform);
                    if(scrollParts==null){Stretch(viewport);viewport.AddComponent<RectMask2D>();}
                    var content=scrollParts?.Content.gameObject??Node("Content",viewport.transform);
                    var rect=(RectTransform)content.transform;rect.anchorMin=new Vector2(0,1);rect.anchorMax=Vector2.one;rect.pivot=new Vector2(.5f,1);rect.anchoredPosition=Vector2.zero;rect.sizeDelta=Vector2.zero;
                    var fitter=scrollParts?.Fitter??content.AddComponent<ContentSizeFitter>();fitter.verticalFit=ContentSizeFitter.FitMode.PreferredSize;
                    var scroller=scrollParts?.Scroller??obj.AddComponent<ScrollRect>();scroller.viewport=(RectTransform)viewport.transform;scroller.content=rect;scroller.horizontal=false;
                    if(settings||panel||binding==null)AdaptiveSettingsRow.TrackFocus(scroller);
                    if(settings||panel||roster||binding==null){scroller.movementType=ScrollRect.MovementType.Clamped;scroller.scrollSensitivity=46;}
                    bool nativeSetting=binding?.View.Definition.Mount.Surface is ViewSurface.SettingsPage or ViewSurface.SettingsDetail;
                    if(binding!=null&&(nativeSetting||binding.Root.DetailLayout.HasValue&&node.Resource.Length>0))
                    {
                        var position=obj.AddComponent<SettingsListPosition>();
                        position.CanFocus=()=>modal==null&&(!overlayOwnsInput||overlayFocus!=null&&obj.transform.IsChildOf(overlayFocus.transform))&&(!nativeSetting||nativeSlots.SettingsPage!=null);
                        position.Bind(nativeSetting?nativeSlots.SettingsSession:null,scroller,binding.Owner.LocalPlayer.Id+"/"+binding.View.Id.Provider+"/"+binding.View.Id.LocalId+"/"+binding.Context.Scope.Kind+"/"+node.Key);
                        position.Locate(node.Resource);
                    }
                    body=content.transform;
                }
                HorizontalOrVerticalLayoutGroup layout=node.DetailLayout.HasValue?body.gameObject.AddComponent<DetailLayout>():
                    node.Resource=="detail.header"?body.gameObject.AddComponent<DetailHeaderStack>():
                    node.Resource=="detail.sheet"?body.gameObject.AddComponent<DetailSheet>():
                    DetailStrip.Uses(node.Resource)?body.gameObject.AddComponent<DetailStrip>():
                    DetailCard.IsCard(node.Resource)?body.gameObject.AddComponent<DetailCard>():
                    parts?.Layout??(node.Kind!=ComponentKind.Row
                    ?body.gameObject.AddComponent<VerticalLayoutGroup>()
                    :IsSettingsRow(node)?body.gameObject.AddComponent<AdaptiveSettingsRow>():body.gameObject.AddComponent<HorizontalLayoutGroup>());
                if(node.Kind==ComponentKind.Row)
                {
                    var rowHeight=parts?.Size??obj.AddComponent<LayoutElement>();
                    rowHeight.layoutPriority=2;
                    rowHeight.flexibleHeight=0;
                }
                if(widget!=null)widget.Content=body;
                int padding=style?.Padding??6;
                layout.spacing=style?.Gap??5;layout.padding=new RectOffset(padding,padding,padding,padding);layout.childControlWidth=true;layout.childControlHeight=true;
                layout.childForceExpandWidth=true;layout.childForceExpandHeight=node.Kind==ComponentKind.Row;
                if(settings||panel||roster||binding==null||node.Resource=="settings.segments"||IsSettingsRow(node))StylePanel(node,layout,background,settings);
                if(binding?.Root.Resource==GuiControls.WorkspaceLayout&&node!=binding.Root&&node.Kind!=ComponentKind.Row)
                {
                    // A header may be a group of rows. Its cells must align with rows in the scroll viewport.
                    layout.padding=new RectOffset(0,0,3,3);
                    if(!scroll)background.color=Color.clear;
                }
                if(node.DetailLayout.HasValue)StyleDetailPage(node,layout,background);
                else if(obj.transform.parent.TryGetComponent<DetailGridLayout>(out _))DetailLayout.Tile(layout,background);
                else if(node.Resource is "gui.detail-header" or "gui.detail-tools" or "gui.stepper")
                {
                    layout.childForceExpandWidth=layout.childForceExpandHeight=false;
                    layout.childAlignment=TextAnchor.MiddleLeft;
                    if(node.Resource=="gui.stepper")obj.AddComponent<DetailStepper>();
                    layout.spacing=node.Resource=="gui.stepper"?0:16;
                    layout.padding=new RectOffset();
                    background.color=Color.clear;
                }
                if(StudioLayout.IsRegion(node.Resource))StudioLayout.Apply(node.Resource,layout,background);
                else if(scroll&&obj.GetComponentInParent<StudioPanes>(true)!=null)StudioLayout.PaneList(layout,background);
                if(binding!=null&&(binding.Root.DetailLayout!=null||node.Resource is "detail.select" or "detail.dropdown" or "detail.catalog-row"))
                {
                    DetailSurface.Panel(node.Resource,layout,background,common.Theme);
                    if(node.Resource=="detail.dropdown")
                    {
                        body=ChoicePopup.Attach(body,common.Theme,mounted[(binding.View.Id,binding.Context.Scope)].Widgets[binding.Root.Key].Object.transform);
                        if(widget!=null)widget.Content=body;
                    }
                }
                int cell=0;
                foreach(var child in node.Children)
                {
                    var drawn=Draw(child,body,theme,binding,pressed);
                    ApplyCell(node,drawn,child,cell++);
                }
                if(node.Resource=="detail.select"&&node.Placement is {} bounds)
                    obj.AddComponent<InventoryPosition>().Data=bounds;
                if(layout is DetailLayout frame)
                    DetailSurface.ReturnHint(frame,node.DetailBackText??new GuiText("返回","返回","Back","戻る").Resolve(views.Language));
                if(node.Resource==GuiControls.WorkspaceLayout&&node.DetailLayout==null&&node==binding?.Root&&common.Theme is {} studioArt)
                    StudioLayout.Skin((RectTransform)obj.transform,studioArt.Sprite);
                return obj;
            }
            var size=parts?.Size??obj.AddComponent<LayoutElement>();size.minHeight=Math.Max(style?.ControlHeight??24,theme.FontSize+6);size.flexibleWidth=1;
            if(node.Pose is {Slot:PresentationSlot.BattlefieldBackdrop} fieldPose&&binding!=null)
            {
                size.minHeight=size.preferredHeight=592;
                DetailSurface.Picture(obj,common.Theme);
                var frame=Node("Field",obj.transform);Stretch(frame);
                try
                {
                    widget!.Landscape=Media.FieldPreview.Bind(frame,appearances,fieldPose,ex=>
                    {
                        Diag.For(log,"gui.field-preview")?.Write(("reason",ex.GetBaseException().Message));
                        if(!widget.Retired&&frame!=null)MissingDetailImage(frame,theme);
                    });
                }
                catch(Exception ex)
                {
                    Diag.For(log,"gui.pose")?.Write(("reason",ex.GetBaseException().Message));
                    MissingDetailImage(frame,theme);
                }
            }
            else if(node.Pose is {} pose&&binding!=null)
            {
                size.minHeight=82;size.preferredHeight=250;
                var display=Node("Pose",obj.transform);Stretch(display);
                obj.AddComponent<RectMask2D>();
                try{display.AddComponent<Media.VisualPoseView>().Bind(appearances,binding.Context.Scope,pose);}
                catch(Exception ex){Diag.For(log,"gui.pose")?.Write(("reason",ex.GetBaseException().Message));Text(obj,"当前动作暂不可用",theme,true);}
            }
            else if(node.Kind==ComponentKind.CardPreview&&node.Card is {} proof)
            {
                DrawProof(obj,proof,theme,size,binding!.Context.Scope);
            }
            else if(node.Kind==ComponentKind.NativePortrait)
            {
                size.minHeight=165;size.preferredHeight=190;
                if(widget!=null)DrawNativePortrait(widget,theme);else Text(obj,node.Text,theme,true);
            }
            else if(node.Kind==ComponentKind.Prefab && node.Template!=null)
            {
                if(!prefabs.Draw(obj.transform,node,size))Text(obj,node.Text,theme,false);
            }
            else if(node.Kind==ComponentKind.Button)
            {
                var fill=parts?.Background??obj.AddComponent<Image>();fill.color=ColorOf(theme.Accent,new Color(.4f,.32f,.28f));
                var button=obj.AddComponent<BoundButton>();button.targetGraphic=fill;button.interactable=node.Enabled&&!node.Waiting;
                if(StudioLayout.IsCommand(obj.transform.parent))StudioLayout.Availability(obj,button.interactable);
                if(style!=null)
                {
                    var colors=button.colors;colors.highlightedColor=ColorOf(style.Highlight,Color.white);
                    colors.disabledColor=ColorOf(style.Disabled,Color.gray);button.colors=colors;
                }
                var label=parts?.Caption?.gameObject??Node("Label",obj.transform);
                if(parts==null)Stretch(label);
                Text(label,node.Text,theme,true);
                bool styled=CommonControls.UsesTemplate(node,settings||panel,binding==null);
                var feedback=styled||roster?StyleAction(node,button,fill,label.GetComponent<TMP_Text>(),size,parts,widget):null;
                if(widget==null)
                    button.onClick.AddListener(()=>{
                        if(!modalArmed||feedback?.TryActivate()==false)return;
                        bool success=pressed(node.Key);
                        if(feedback!=null)feedback.Complete(success);
                    });
                else BindButton(button,widget,feedback);
                if(!styled&&!roster&&binding?.View.Definition.Mount.Surface==ViewSurface.FloatingDetail)
                {
                    var caption=label.GetComponent<TMP_Text>();caption.textWrappingMode=TextWrappingModes.Normal;
                    obj.AddComponent<FloatingCaptionLayout>().Caption=caption;
                }
                if(node.Artwork!=null&&node.Placement==null)DrawSelectionArt(obj,label.GetComponent<TMP_Text>(),size,node.Artwork,widget);
                if(IsCategory(node))
                {
                    if(node.Resource.StartsWith(CategoryIconPrefix,StringComparison.Ordinal))AddSettingsIcon(obj,node.Resource.Substring(CategoryIconPrefix.Length),widget,parts?.Icon);
                    StyleCategory(obj,node);
                }
            }
            else if(node.Kind==ComponentKind.Diagram && node.Diagram is ViewDiagram model && binding!=null)
            {
                size.minHeight=190;size.preferredHeight=ViewDiagram.ViewHeight;
                var surface=Node("DiagramViewport",obj.transform);Stretch(surface);
                var background=surface.AddComponent<Image>();background.color=ColorOf(theme.Background,new Color(.10f,.12f,.15f));
                surface.AddComponent<RectMask2D>();
                var owner=widget!;
                var diagram=owner.Diagram=surface.AddComponent<DiagramCanvasView>();diagram.targetGraphic=background;
                var font=surface.GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true)?.font;
                bool InFront()=>surface!=null&&surface.activeInHierarchy&&Live(owner)&&choices.Active==null;
                diagram.Bind(node.Key,model,node.Enabled,font,ColorOf(theme.Foreground,Color.white),ColorOf(theme.Accent,Color.cyan),InFront,
                    gesture=>{if(!InFront())return false;var reply=views.Input(owner.Binding,owner.Data.Key,diagram:gesture);Result(reply);return reply.IsSuccess;});
            }
            else if(node.Kind==ComponentKind.PixelCanvas && node.Pixels!=null && binding!=null)
            {
                size.minHeight=140;size.preferredHeight=220;
                var background=obj.AddComponent<Image>();
                background.color=node.Pixels.Gesture==PixelCanvasGesture.Palette?Color.clear:
                    binding.Root.Key=="CardStudio"||node.Pixels.Viewport!=null?new Color32(12,10,34,255):new Color(.28f,.28f,.29f);
                background.raycastTarget=false;
                var surface=Node("Pixels",obj.transform);Stretch(surface);
                if(node.Pixels.Viewport==null)
                {
                    var fit=surface.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                    fit.aspectRatio=(float)node.Pixels.Width/node.Pixels.Height;
                }
                var owner=widget!;
                var drawing=owner.Pixels=surface.AddComponent<PixelCanvasView>();
                bool InFront()=>surface&&surface.activeInHierarchy&&Live(owner)&&choices.Active==null&&modal==null;
                drawing.Bind(node.Pixels,node.Enabled,value=>{
                    if(InFront())Result(views.Input(owner.Binding,owner.Data.Key,value));
                },InFront);
            }
            else if(node.Kind==ComponentKind.Bitmap && node.Bitmap is ViewBitmap bitmap)
            {
                size.minHeight=140;size.preferredHeight=260;
                var surface=Node("Image",obj.transform);Stretch(surface);
                var fit=surface.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio=(float)bitmap.Width/bitmap.Height;
                if(node.Sequence is {} sequence)
                    surface.AddComponent<FrameStrip>().Bind(bitmap.Width,bitmap.Height,sequence.Frames.Select(x=>x.Bytes).ToArray(),
                        sequence.Durations.ToArray(),sequence.Loop,sequence.Hover,sequence.LimitMs);
                else surface.AddComponent<ReadOnlyBitmapView>().Bind(bitmap);
            }
            else if(node.Kind is ComponentKind.Input or ComponentKind.Search or ComponentKind.ConfirmedInput && binding!=null)
            {
                var background=parts?.Background??obj.AddComponent<Image>();
                background.color=ColorOf(theme.Background,new Color(.12f,.12f,.15f));
                var input=parts?.Field??obj.AddComponent<TMP_InputField>();input.targetGraphic=background;
                var viewport=parts?.Viewport?.gameObject??Node("Viewport",obj.transform);
                if(parts==null){Stretch(viewport);viewport.AddComponent<RectMask2D>();}
                var label=parts?.Value?.gameObject??Node("Value",viewport.transform);
                Stretch(label);Text(label,node.Text,theme,false);
                input.textViewport=(RectTransform)viewport.transform;input.textComponent=label.GetComponent<TextMeshProUGUI>();
                input.richText=false;input.lineType=TMP_InputField.LineType.SingleLine;
                input.interactable=node.Enabled;
                bool search=node.Kind==ComponentKind.Search;
                if(settings||panel||roster||search)
                {
                    StyleInput(input,background,size,viewport,search);
                    if(parts!=null)common.Theme?.Bind(background,search?ControlFace.Search:
                        obj.transform.parent.TryGetComponent<DetailStepper>(out _)?ControlFace.Number:ControlFace.Input);
                    ControlFeedback.Mount(input,parts?.Focus,log:log,kind:FeedbackKind.Input,frame:parts?.Frame).Refresh();
                }
                if(node.Resource=="detail.multiline")DetailSurface.Multiline(input,size);
                input.SetTextWithoutNotify(node.Text);
                if(search)BindSearch(widget!,input,viewport,theme,parts);
                else if(parts?.Hint!=null)parts.Hint.text="";
                if(node.Kind==ComponentKind.ConfirmedInput)BindConfirmedInput(widget!,input,viewport,theme);
                else if(node.Kind==ComponentKind.Input)
                {
                    var draft=widget!.Draft=new DraftInput(node.Text);
                    input.onEndEdit.AddListener(value=>
                    {
                        if(input.wasCanceled||!Live(widget)||!widget.Data.Enabled||!draft.Changed(value))return;
                        // A pointer may have just deselected this field to press the adjacent Apply button.
                        // Preserve that one gesture while recording the new value immediately.
                        if((settings||widget.Binding.Root.Resource==GuiControls.WorkspaceLayout)&&
                           Mouse.current?.leftButton is {} pointer&&(pointer.isPressed||pointer.wasPressedThisFrame))
                        {
                            var hold=obj.GetComponent<EditPress>()??obj.AddComponent<EditPress>();
                            hold.StartPress(views.BeginGesture(widget.Binding));
                        }
                        var result=views.Input(widget.Binding,widget.Data.Key,value);
                        if(result.IsSuccess)draft.Accept(value);
                        Result(result);
                    });
                }
            }
            else if(node.Kind==ComponentKind.Slider && binding!=null)
            {
                var area=obj.AddComponent<Image>();area.color=ColorOf(theme.Background,Color.black);
                var rail=Node("Track",obj.transform);Rect(rail,new ViewRect(.02f,.38f,.98f,.62f));
                var railImage=rail.AddComponent<Image>();railImage.color=ColorOf(theme.Accent,Color.gray);railImage.raycastTarget=false;
                var travel=Node("Travel",obj.transform);Rect(travel,new ViewRect(.02f,0,.98f,1));
                var knob=Node("Handle",travel.transform);var handle=(RectTransform)knob.transform;
                handle.sizeDelta=new Vector2(14,0);var handleImage=knob.AddComponent<Image>();handleImage.color=Color.white;
                var slider=obj.AddComponent<ViewSlider>();slider.targetGraphic=handleImage;slider.handleRect=handle;
                if(settings)StyleSlider(slider,area,railImage,handleImage,travel);
                slider.SetValueWithoutNotify(Mathf.Clamp01((float)node.Fraction));slider.interactable=node.Enabled;
                if(settings)ControlFeedback.Mount(slider,log:log).Refresh();
                slider.Begin=()=>views.BeginGesture(widget!.Binding);
                slider.Changed=value=>{if(Live(widget!))Result(views.Input(widget!.Binding,widget.Data.Key,value));};
            }
            else if(node.Kind==ComponentKind.Progress)
            {
                var track=obj.AddComponent<Image>();track.color=ColorOf(theme.Background,Color.black);track.raycastTarget=false;
                var fill=Node("Value",obj.transform);
                Rect(fill,new ViewRect(0,0,Mathf.Clamp01((float)node.Fraction),1));
                var img=fill.AddComponent<Image>();img.color=ColorOf(theme.Accent,Color.gray);img.raycastTarget=false;
                var label=Node("Label",obj.transform);Stretch(label);Text(label,node.Text,theme,true);
            }
            else if(node.Kind==ComponentKind.Image || node.Kind==ComponentKind.Audio)
            {
                var surface=obj;
                if(settings)
                {
                    // Keep media aspect fitting off the parent layout element. Audio has no visual footprint.
                    if(node.Kind==ComponentKind.Image)
                    {
                        size.minHeight=size.preferredHeight=DetailLayout.ImageHeight((RectTransform)obj.transform,binding?.Root.DetailLayout==GuiDetailLayout.Objects);
                        if(binding?.Root.DetailLayout!=null)DetailSurface.Picture(obj,common.Theme);
                        surface=Node("Preview",obj.transform);Stretch(surface);
                    }
                    else size.ignoreLayout=true;
                }
                if(widget!=null&&BindMedia(surface,widget,node.Resource,node.Kind) is {} error)
                {
                    if(settings)
                    {
                        size.ignoreLayout=false;
                        size.minHeight=size.preferredHeight=48;
                        if(node.Key.StartsWith("Emblem/",StringComparison.Ordinal)&&node.AccessibleName.Length>0&&
                            obj.GetComponentInParent<ToolCardSurface>()!=null)
                            Text(obj,System.Globalization.StringInfo.GetNextTextElement(node.AccessibleName),theme,true);
                        else MissingDetailImage(surface,theme);
                    }
                    else Text(obj,string.IsNullOrEmpty(node.Text)?error:node.Text,theme,false);
                }
            }
            else if(node.Resource is "settings.heading" or "settings.section")
                DrawSection(obj,node,theme,size,parts);
            else
            {
                Text(obj,node.Text,theme,false);
                if(settings||panel||roster)StyleBody(obj.GetComponent<TMP_Text>(),node,size,settings);
            }
            if(node.Placement is {} placement&&widget!=null)
            {
                BindInventory(widget,placement);
                if(node.Artwork!=null)
                    DrawSelectionArt(obj,obj.GetComponentInChildren<TMP_Text>(),size,node.Artwork,widget);
            }
            if(node.Hover!=null)
            {
                // Images are bound asynchronously. Keep the hit area separate from their replaceable graphic.
                if(node.Kind==ComponentKind.Image)
                {
                    var hit=Node("HoverArea",obj.transform);Stretch(hit);
                    hit.AddComponent<Image>().color=Color.clear;
                }
                else obj.GetComponent<Graphic>().raycastTarget=true;
                var anchor=obj.AddComponent<HoverTableAnchor>();
                anchor.Parent=()=>(RectTransform)Overlay();
                anchor.Bind(node.Hover);
            }
            return obj;
        }
        private static void PlaceSplitColumn(GameObject column,int index)=>
            Rect(column,index==0?new ViewRect(.008f,.012f,.398f,.988f):new ViewRect(.402f,.012f,.992f,.988f));
        private static void PlaceSettingsColumn(GameObject column,int index)=>
            Rect(column,index==0?new ViewRect(.018f,.02f,.265f,.975f):new ViewRect(.28f,.02f,.982f,.975f));
        private static void StyleCategory(GameObject obj,ViewComponent node)
        {
            var label=obj.GetComponentInChildren<TMP_Text>(true);
            label.alignment=TextAlignmentOptions.MidlineLeft;
            bool framed=obj.GetComponentInParent<DetailLayout>(true)&&obj.TryGetComponent<CommonSkin>(out _);
            if(!framed)label.margin=new Vector4(obj.transform.Find("Icon")?.gameObject.activeSelf==true?41:12,4,6,4);
            label.color=node.Selected?new Color(1,.91f,.65f):new Color(.865f,.82f,.85f);
        }

        internal void ShowNotice(string message)
        {
            var obj=Node("Aura.Core.Notice",Overlay());
            var frame=obj.AddComponent<Image>();frame.raycastTarget=false;
            NativeImage(frame,DialogTemplate()?.Find("Content/Background"),PanelInk);
            var parts=common.Create(CommonBindings.Label.Asset,obj.transform,t=>new CommonBindings.Label(t));
            var label=parts?.Root.gameObject??Node("Message",obj.transform);
            Rect(label,new ViewRect(0,0,1,1,20,8,-20,-8));
            Text(label,message,new ViewTheme(),true);
            var text=label.GetComponent<TMP_Text>();
            NativeType(text,DialogTemplate()?.Find("Content/Content/Text"),23,18);
            text.textWrappingMode=TextWrappingModes.Normal;
            label.SetActive(true);
            float width=((RectTransform)obj.transform.parent).rect.width*.54f;
            float height=width>40&&text.font!=null?Mathf.Clamp(text.GetPreferredValues(message,width-40,Mathf.Infinity).y+28,64,240):74;
            Rect(obj,new ViewRect(.23f,.07f,.77f,.07f,0,0,0,height));
            Destroy(obj,3.5f);
        }
        private static GameObject Node(string key,Transform parent)
        {var node=new GameObject(key,typeof(RectTransform));node.layer=parent.gameObject.layer;node.transform.SetParent(parent,false);return node;}
        private static void Stretch(GameObject obj)=>Rect(obj,ViewRect.Fill);
        private static void Rect(GameObject obj,ViewRect pos)
        {
            var rect=(RectTransform)obj.transform;
            rect.anchorMin=new Vector2(pos.Left,pos.Bottom);rect.anchorMax=new Vector2(pos.Right,pos.Top);
            rect.offsetMin=new Vector2(pos.OffsetLeft,pos.OffsetBottom);rect.offsetMax=new Vector2(pos.OffsetRight,pos.OffsetTop);
        }
        private static Color ColorOf(string value,Color fallback)=>ColorUtility.TryParseHtmlString(value,out var parsed)?parsed:fallback;
        private static void Text(GameObject obj,string value,ViewTheme theme,bool center)
        {
            var text=obj.GetComponent<TextMeshProUGUI>()??obj.AddComponent<TextMeshProUGUI>();text.text=value;text.fontSize=theme.FontSize;
            var native=obj.transform.parent?.GetComponentInParent<Canvas>(true)?.GetComponentInChildren<TMP_Text>(true);
            if(native!=null && native.font!=null)text.font=native.font;
            else if(text.font==null&&TMP_Settings.defaultFontAsset!=null)text.font=TMP_Settings.defaultFontAsset;
            text.isOrthographic=true;
            text.color=ColorOf(theme.Foreground,Color.white);text.raycastTarget=false;text.richText=false;
            text.alignment=center?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
        }
    }

    // Unity lays out width before measuring height. Measure the actual wrapped caption at that width on each layout pass.
    internal sealed class ViewCancel:MonoBehaviour,ICancelHandler
    {
        internal Action? CancelChoice;
        public void OnCancel(BaseEventData data){CancelChoice?.Invoke();data.Use();}
    }
    internal sealed class PendingSearch:MonoBehaviour
    {
        internal Func<string,bool>? Submit;
        private string? pending;
        internal void Queue(string value){pending=value;enabled=true;}
        internal void Cancel(){pending=null;enabled=false;}
        private void OnDisable(){pending=null;}
        private void LateUpdate()
        {
            if(pending!=null&&Submit?.Invoke(pending)!=true)return;
            pending=null;enabled=false;
        }
    }
}
