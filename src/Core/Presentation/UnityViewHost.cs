using System;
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
    internal sealed class UnityViewHost : MonoBehaviour
    {
        private static UnityViewHost? current;
        private BreaksUI? rest;
        private ScopeCatalog scopes=null!;
        private ViewHost views=null!;
        private ChoiceRouter choices=null!;
        private Func<SessionAccess,string,ScopeRef,Result<string>> resource=null!;
        private Func<long> resourceRevision=null!;
        private Action<string> log=null!;
        private readonly Dictionary<(ViewId,ScopeRef),Mounted> mounted=new Dictionary<(ViewId,ScopeRef),Mounted>();
        private readonly Dictionary<ViewSurface,Transform?> containers=new Dictionary<ViewSurface,Transform?>();
        private Canvas? overlay;
        private GameObject? modal;
        private GameObject? priorSelection;
        private GameObject? inputShield;
        private GameObject? overlayFocus;
        private GameObject? navigationRoot;
        private GameObject? previousWindowFocus;
        private readonly List<InputAction> muted=new List<InputAction>();
        private bool modalArmed;
        private bool overlayOwnsInput;
        private ScopeRef? modalScope;
        private long lastView=-1, lastChoices=-1, lastResources=-1;
        private float nextSurfaceCheck;
        private bool nativeChanged=true;

        private sealed class Mounted
        {
            internal readonly ViewHost.Instance Instance;
            internal readonly GameObject Root;
            internal readonly Transform Container;
            internal readonly Dictionary<string,string?> ResourceFiles=new Dictionary<string,string?>(StringComparer.Ordinal);
            internal Mounted(ViewHost.Instance instance,GameObject root,Transform container)
            { Instance=instance; Root=root; Container=container; }
        }

        internal static UnityViewHost Attach(ScopeCatalog scopes,ViewHost views,ChoiceRouter choices,
            Func<SessionAccess,string,ScopeRef,Result<string>> resource,Func<long> resourceRevision,Action<string> log)
        {
            var owner=new GameObject("Aura.Core.Views");
            DontDestroyOnLoad(owner);
            var host=owner.AddComponent<UnityViewHost>();
            host.scopes=scopes; host.views=views; host.choices=choices; host.resource=resource;
            host.resourceRevision=resourceRevision; host.log=log; current=host;
            foreach(string key in new[]{"MainMenuUI.Awake","MainMenuUI.DataUpdate","MainMenuUI.OnDisable","SettingUI.OnEnable","SettingUI.Close",
                "SettingUI.Hide","FightUI.Init","FightUI.Close","DictionaryUI.Init","DictionaryUI.Close","TopBarUI.FadeIn",
                "BattleRewardsUI.Awake","CardChoiceUI.Start","ShopUI.Start","SafeBoxUI.Awake","BreaksUI.Awake","BreaksUI.OnDestroy"})
                ModHookRegistry.AddAfter(key,SurfaceChanged);
            host.rest = UnityEngine.Object.FindAnyObjectByType<BreaksUI>();
            scopes.Changed+=host.ScopeChanged;
            return host;
        }

        private static void SurfaceChanged(ModHookContext context)
        {
            if (current == null) return;
            if (context.Target is BreaksUI rest) current.rest = rest;
            current.nativeChanged = true;
        }
        private void ScopeChanged(ScopeChange _) {nativeChanged=true;}
        internal void Detach()
        {
            if(ReferenceEquals(current,this))current=null;
            scopes.Changed-=ScopeChanged;
            foreach(var item in mounted.Values.ToArray())Remove(item);
            mounted.Clear(); CloseModal();
            RestoreGameplayInput();
            enabled=false; Destroy(gameObject);
        }

        private void Update()
        {
            if(!ReferenceEquals(this,current))return;
            choices.Tick();
            if(lastChoices!=choices.Revision){lastChoices=choices.Revision;DrawChoice();}
            if(!modalArmed && !UIHeld())modalArmed=true;
            KeepFocus(modal!=null?modal:overlayFocus);
            UpdateGameplayInput(modal!=null || overlayOwnsInput);
            bool dirty=nativeChanged||lastView!=views.Revision||lastResources!=resourceRevision();
            // Native hide/show and pool reuse can occur without an owned method callback.
            bool pollContainers=Time.unscaledTime>=nextSurfaceCheck;
            if(!dirty && !pollContainers)return;
            nextSurfaceCheck=Time.unscaledTime+0.35f;
            RefreshContainers();
            nativeChanged=false;lastView=views.Revision;
            long catalogRevision=resourceRevision();
            bool resourcesChanged=catalogRevision!=lastResources;lastResources=catalogRevision;
            try{Reconcile(resourcesChanged);}
            catch(Exception ex){log("event=view.native-failed reason="+ex.GetBaseException());}
        }

        private bool RefreshContainers()
        {
            var ui=UIManager.Instance;
            if(ui==null)return false;
            bool changed=false;
            Set(ViewSurface.Menu,ui.GetUI<MainMenuUI>("MainMenuUI"));
            Set(ViewSurface.Settings,ui.GetUI<SettingUI>("SettingUI"));
            Set(ViewSurface.Lobby,ui.GetUI<GameEntryUI>("GameEntryUI"));
            Set(ViewSurface.BattleHud,ui.GetUI<FightUI>("FightUI"));
            Set(ViewSurface.Codex,ui.GetUI<DictionaryUI>("DictionaryUI"));
            Set(ViewSurface.BattleRewards,ui.GetUI<BattleRewardsUI>("BattleRewardsUI"));
            Set(ViewSurface.RewardChoice,ui.GetUI<CardChoiceUI>("CardChoiceUI"));
            Set(ViewSurface.Shop,ui.GetUI<ShopUI>("ShopUI"));
            Set(ViewSurface.Vault,ui.GetUI<SafeBoxUI>("SafeBoxUI"));
            Set(ViewSurface.Rest,rest);
            Set(ViewSurface.Map,ui.GetUI<MapSelectUI>("MapSelectUI"));
            Set(ViewSurface.MapTopBar,NativeMapTopBar.Visible(ui));
            return changed;
            void Set(ViewSurface surface,MonoBehaviour? panel)
            {
                var target=panel!=null&&panel.isActiveAndEnabled?panel.transform:null;
                containers.TryGetValue(surface,out var old);
                if(ReferenceEquals(target,old))return;
                containers[surface]=target;changed=true;
            }
        }

        private Transform Overlay()
        {
            if(overlay!=null)return overlay.transform;
            var root=new GameObject("Aura.Core.Overlay",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));
            root.transform.SetParent(transform,false);
            overlay=root.GetComponent<Canvas>();overlay.renderMode=RenderMode.ScreenSpaceOverlay;overlay.sortingOrder=29000;
            var scaler=root.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution=new Vector2(1920,1080);scaler.matchWidthOrHeight=0.5f;
            return root.transform;
        }

        // EventSystem can retain the managed wrapper of a button destroyed during a scene change.
        // Use Unity's lifetime check before callers access the selection or its components.
        internal static GameObject? SelectedObject
        {
            get
            {
                var events=EventSystem.current;
                var selected=events!=null ? events.currentSelectedGameObject : null;
                return selected!=null ? selected : null;
            }
        }

        private void Reconcile(bool resourcesChanged)
        {
            var retain=new HashSet<(ViewId,ScopeRef)>();
            DiagramCanvasView? restoreDiagram=null;
            foreach(ViewSurface surface in Enum.GetValues(typeof(ViewSurface)))
            {
                Transform? panel;
                if(surface==ViewSurface.Overlay)panel=Overlay();else containers.TryGetValue(surface,out panel);
                if(panel==null)continue;
                bool CanMount(ViewHost.View view)
                {
                    var parent=string.IsNullOrEmpty(view.Definition.Mount.Container)?panel:panel.Find(view.Definition.Mount.Container);
                    if(parent==null || !parent.gameObject.activeInHierarchy)return false;
                    var targets=scopes.OfKind(view.Definition.Lifetime);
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
                    foreach(var scope in scopes.OfKind(view.Definition.Lifetime))
                    {
                        var key=(view.Id,scope);
                        mounted.TryGetValue(key,out var old);
                        if(old!=null && (old.Container!=parent || old.Root==null ||
                            (resourcesChanged && old.ResourceFiles.Any(file=>CurrentFile(old.Instance,file.Key)!=file.Value))))
                        {Remove(old);mounted.Remove(key);old=null;}
                        var model=views.Mount(view,scope);
                        if(!model.IsSuccess)continue;
                        retain.Add(key);
                        if(old!=null && ReferenceEquals(old.Instance,model.Value))continue;
                        var scrollPositions=old?.Root==null ? null : old.Root.GetComponentsInChildren<ScrollRect>()
                            .ToDictionary(s=>s.gameObject.name,s=>s.verticalNormalizedPosition,StringComparer.Ordinal);
                        var focused=old==null ? null : SelectedObject?.GetComponent<DiagramCanvasView>();
                        string? focusedDiagram=focused!=null&&old?.Root!=null&&ReferenceEquals(old.Instance.Owner,model.Value.Owner)&&
                            focused.transform.IsChildOf(old.Root.transform)?focused.ComponentKey:null;
                        if(old!=null)Remove(old);
                        var item=Node("Aura."+view.Id.Provider+"."+view.Id.LocalId,parent);
                        Rect(item,view.Definition.Mount.Rect);
                        if(surface==ViewSurface.MapTopBar)NativeMapTopBar.Reserve(item,parent);
                        mounted[key]=new Mounted(model.Value,item,parent);
                        var skin=view.Definition.Theme;
                        var content=Draw(model.Value.Root,item.transform,skin,model.Value,(id)=>Result(views.Input(model.Value,id)));
                        Stretch(content);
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
            foreach(var key in mounted.Keys.Where(k=>!retain.Contains(k)).ToArray()){Remove(mounted[key]);mounted.Remove(key);}
            var consuming=mounted.Values.Where(v=>v.Instance.View.Definition.Mount.Surface==ViewSurface.Overlay &&
                v.Instance.View.Definition.CapturesInput && v.Instance.Root.Kind!=ComponentKind.Hidden && v.Root!=null).ToArray();
            overlayOwnsInput=consuming.Length>0;
            if(overlayOwnsInput)
            {
                if(overlayFocus==null && modal==null)previousWindowFocus=SelectedObject;
                if(inputShield==null){inputShield=Node("Aura.Core.WindowBackdrop",Overlay());Stretch(inputShield);inputShield.AddComponent<Image>().color=new Color(0,0,0,.28f);}
                overlayFocus=consuming.OrderBy(v=>v.Root.transform.GetSiblingIndex()).Last().Root;
                inputShield.transform.SetAsLastSibling();
                overlayFocus.transform.SetAsLastSibling();
            }
            else if(inputShield!=null)
            {
                inputShield.SetActive(false);Destroy(inputShield);inputShield=null;overlayFocus=null;
                if(modal==null && previousWindowFocus!=null && previousWindowFocus.activeInHierarchy)
                    EventSystem.current?.SetSelectedGameObject(previousWindowFocus);
                previousWindowFocus=null;
            }
            if(modal!=null)modal.transform.SetAsLastSibling();
            if(restoreDiagram!=null&&SelectedObject?.GetComponentInParent<TMP_InputField>()==null)
                restoreDiagram.RestoreFocus();
            KeepFocus(modal!=null?modal:overlayFocus);
            UpdateGameplayInput(modal!=null||overlayOwnsInput);
        }

        private string? CurrentFile(ViewHost.Instance binding,string key)
        {
            var path=resource(binding.Owner,key,binding.Context.Scope);
            return path.IsSuccess?path.Value:null;
        }

        private void KeepFocus(GameObject? top)
        {
            if(top==null || EventSystem.current==null){navigationRoot=null;return;}
            if(navigationRoot!=top)
            {
                navigationRoot=top;
                Canvas.ForceUpdateCanvases();
                var options=top.GetComponentsInChildren<Selectable>().Where(s=>s.isActiveAndEnabled && s.IsInteractable()).ToArray();
                // Automatic navigation searches every Canvas in the game. Build all edges inside this window.
                foreach(var option in options)
                {
                    Vector2 Center(Selectable s)
                    {
                        var rect=(RectTransform)s.transform;
                        return top.transform.InverseTransformPoint(rect.TransformPoint(rect.rect.center));
                    }
                    Vector2 origin=Center(option);
                    Selectable Next(Vector2 direction)
                    {
                        var next=option;float best=0;
                        foreach(var candidate in options)
                        {
                            var delta=Center(candidate)-origin;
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
            var current=EventSystem.current.currentSelectedGameObject;
            if(current==null || !current.activeInHierarchy || !current.transform.IsChildOf(top.transform))
            {
                var first=top.GetComponentsInChildren<Selectable>().FirstOrDefault(s=>s.isActiveAndEnabled && s.IsInteractable());
                EventSystem.current.SetSelectedGameObject(first==null?null:first.gameObject);
            }
        }

        // UGUI's UI action map is separate. The game's Main map binds the same physical South button to EndTurn.
        private void UpdateGameplayInput(bool captures)
        {
            if(!captures){if(!UIHeld())RestoreGameplayInput();return;}
            var main=KeyManager.playerAction;
            if(main==null)return;
            var actions=main.Main;
            foreach(var action in new[]{actions.EndTurn,actions.EndSelect,actions.RestartFight,actions.Cancel,actions.Submit})
                if(action.enabled){if(!muted.Contains(action))muted.Add(action);action.Disable();}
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

        private void Remove(Mounted old)
        {
            views.Unmount(old.Instance);
            if(old.Root!=null){old.Root.SetActive(false);Destroy(old.Root);}
        }
        private void Result(Result<Unit> outcome)
        {
            if(!outcome.IsSuccess){log("event=view.input-rejected reason="+outcome.Error.Code+" detail="+outcome.Error.Message);ShowNotice(outcome.Error.Message);}
        }

        private void DrawChoice()
        {
            var entry=choices.Active;
            if(entry!=null && modal!=null && modalScope.Equals(entry.State.Request))return;
            CloseModal();
            if(entry==null)return;
            var theme=new ViewTheme();
            priorSelection=SelectedObject;
            modalScope=entry.State.Request;
            modalArmed=!UIHeld();
            modal=Node("Aura.Core.Choice."+entry.State.Request.InstanceId,Overlay());Stretch(modal);
            var shade=modal.AddComponent<Image>();shade.color=new Color(0,0,0,0.52f);shade.raycastTarget=true;
            var panel=Node("Choices",modal.transform);
            Rect(panel,new ViewRect(.31f,.24f,.69f,.76f));
            var children=new List<ViewComponent>{new ViewComponent("Title",ComponentKind.Text,entry.Definition.Title)};
            children.AddRange(entry.Definition.Options.Select(o=>new ViewComponent("Option/"+o.Id,ComponentKind.Button,o.Label)));
            if(entry.Definition.AllowInspection)
                foreach(var inspector in choices.Inspectors)children.Add(new ViewComponent("Inspect/"+inspector.Key,ComponentKind.Button,inspector.Value.Label));
            if(entry.Definition.CanCancel)children.Add(new ViewComponent("Cancel",ComponentKind.Button,LocalCancel()));
            void Submit(string key)
            {
                if(!modalArmed || choices.Active!=entry)return;
                if(key.StartsWith("Inspect/",StringComparison.Ordinal))
                {
                    if(choices.Active==entry && choices.Inspectors.TryGetValue(key.Substring(8),out var inspector))
                    { try {inspector.Open(entry.State.Request);} catch(Exception ex){ShowNotice(ex.GetBaseException().Message);} }
                    return;
                }
                var applied=choices.Input(entry,key=="Cancel"?null:key.Substring("Option/".Length));
                if(!applied.IsSuccess)ShowNotice(applied.Error.Message);
            }
            var body=Draw(new ViewComponent("Body",ComponentKind.Column,children:children),panel.transform,theme,null,Submit);
            Stretch(body);
            foreach(var button in body.GetComponentsInChildren<Button>())
            {
                var cancel=button.gameObject.AddComponent<ViewCancel>();
                cancel.CancelChoice=()=>Submit("Cancel");
            }
            var first=body.GetComponentInChildren<Button>();
            if(first!=null)EventSystem.current?.SetSelectedGameObject(first.gameObject);
        }
        private void CloseModal()
        {
            if(modal==null)return;
            modal.SetActive(false);Destroy(modal);modal=null;modalScope=null;
            if(priorSelection!=null && priorSelection.activeInHierarchy)EventSystem.current?.SetSelectedGameObject(priorSelection);
            priorSelection=null;
        }
        private static string LocalCancel()=>Globals.Language!=null && Globals.Language.StartsWith("en",StringComparison.OrdinalIgnoreCase)?"Cancel":"取消";

        private GameObject Draw(ViewComponent node,Transform parent,ViewTheme theme,ViewHost.Instance? binding,Action<string> pressed)
        {
            var obj=Node(node.Key,parent);
            if(node.Kind==ComponentKind.Hidden){obj.SetActive(false);return obj;}
            if(node.Kind==ComponentKind.Column || node.Kind==ComponentKind.Row || node.Kind==ComponentKind.Scroll)
            {
                var background=obj.AddComponent<Image>();background.color=ColorOf(theme.Background,new Color(.13f,.13f,.15f));background.raycastTarget=false;
                Transform body=obj.transform;
                bool scroll=node.Kind==ComponentKind.Scroll;
                if(scroll)
                {
                    var allocation=obj.AddComponent<LayoutElement>();allocation.flexibleHeight=1;allocation.minHeight=theme.FontSize*2;
                    var viewport=Node("Viewport",obj.transform);Stretch(viewport);viewport.AddComponent<RectMask2D>();
                    var content=Node("Content",viewport.transform);
                    var rect=(RectTransform)content.transform;rect.anchorMin=new Vector2(0,1);rect.anchorMax=Vector2.one;rect.pivot=new Vector2(.5f,1);rect.anchoredPosition=Vector2.zero;rect.sizeDelta=Vector2.zero;
                    var fitter=content.AddComponent<ContentSizeFitter>();fitter.verticalFit=ContentSizeFitter.FitMode.PreferredSize;
                    var scroller=obj.AddComponent<ScrollRect>();scroller.viewport=(RectTransform)viewport.transform;scroller.content=rect;scroller.horizontal=false;
                    body=content.transform;
                }
                HorizontalOrVerticalLayoutGroup layout=node.Kind==ComponentKind.Row?body.gameObject.AddComponent<HorizontalLayoutGroup>():body.gameObject.AddComponent<VerticalLayoutGroup>();
                if(node.Kind==ComponentKind.Row)
                {
                    var rowHeight=obj.AddComponent<LayoutElement>();
                    rowHeight.layoutPriority=2;
                    rowHeight.flexibleHeight=0;
                }
                layout.spacing=5;layout.padding=new RectOffset(6,6,6,6);layout.childControlWidth=true;layout.childControlHeight=true;
                layout.childForceExpandWidth=true;layout.childForceExpandHeight=node.Kind==ComponentKind.Row;
                foreach(var child in node.Children)Draw(child,body,theme,binding,pressed);
                return obj;
            }
            var size=obj.AddComponent<LayoutElement>();size.minHeight=Math.Max(24,theme.FontSize+6);size.flexibleWidth=1;
            if(node.Kind==ComponentKind.Button)
            {
                var fill=obj.AddComponent<Image>();fill.color=ColorOf(theme.Accent,new Color(.4f,.32f,.28f));
                var button=obj.AddComponent<Button>();button.targetGraphic=fill;button.interactable=node.Enabled;
                button.onClick.AddListener(()=>pressed(node.Key));
                var label=Node("Label",obj.transform);Stretch(label);Text(label,node.Text,theme,true);
            }
            else if(node.Kind==ComponentKind.Diagram && node.Diagram is ViewDiagram model && binding!=null)
            {
                size.minHeight=190;size.preferredHeight=ViewDiagram.ViewHeight;
                var surface=Node("DiagramViewport",obj.transform);Stretch(surface);
                var fit=surface.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio=(float)ViewDiagram.ViewWidth/ViewDiagram.ViewHeight;
                var background=surface.AddComponent<Image>();background.color=ColorOf(theme.Background,new Color(.10f,.12f,.15f));
                surface.AddComponent<RectMask2D>();
                var diagram=surface.AddComponent<DiagramCanvasView>();diagram.targetGraphic=background;
                var font=surface.GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true)?.font;
                bool InFront()=>surface!=null&&surface.activeInHierarchy&&views.IsCurrent(binding)&&modal==null&&choices.Active==null&&
                    (!overlayOwnsInput||overlayFocus!=null&&surface.transform.IsChildOf(overlayFocus.transform));
                diagram.Bind(node.Key,model,node.Enabled,font,ColorOf(theme.Foreground,Color.white),ColorOf(theme.Accent,Color.cyan),InFront,
                    gesture=>{if(!InFront())return false;var reply=views.Input(binding,node.Key,diagram:gesture);Result(reply);return reply.IsSuccess;});
            }
            else if(node.Kind==ComponentKind.PixelCanvas && node.Pixels!=null && binding!=null)
            {
                size.minHeight=140;size.preferredHeight=220;
                var background=obj.AddComponent<Image>();background.color=new Color(.28f,.28f,.29f);background.raycastTarget=false;
                var surface=Node("Pixels",obj.transform);Stretch(surface);
                var fit=surface.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio=(float)node.Pixels.Width/node.Pixels.Height;
                surface.AddComponent<PixelCanvasView>().Bind(node.Pixels,node.Enabled,value=>Result(views.Input(binding,node.Key,value)));
            }
            else if(node.Kind==ComponentKind.Bitmap && node.Bitmap is ViewBitmap bitmap)
            {
                size.minHeight=140;size.preferredHeight=260;
                var surface=Node("Image",obj.transform);Stretch(surface);
                var fit=surface.AddComponent<AspectRatioFitter>();fit.aspectMode=AspectRatioFitter.AspectMode.FitInParent;
                fit.aspectRatio=(float)bitmap.Width/bitmap.Height;
                surface.AddComponent<ReadOnlyBitmapView>().Bind(bitmap);
            }
            else if(node.Kind==ComponentKind.Input && binding!=null)
            {
                var background=obj.AddComponent<Image>();background.color=ColorOf(theme.Background,new Color(.12f,.12f,.15f));
                var input=obj.AddComponent<TMP_InputField>();input.targetGraphic=background;
                var viewport=Node("Viewport",obj.transform);Stretch(viewport);viewport.AddComponent<RectMask2D>();
                var label=Node("Value",viewport.transform);Stretch(label);Text(label,node.Text,theme,false);
                input.textViewport=(RectTransform)viewport.transform;input.textComponent=label.GetComponent<TextMeshProUGUI>();
                input.lineType=TMP_InputField.LineType.SingleLine;input.text=node.Text;input.interactable=node.Enabled;
                input.onEndEdit.AddListener(value=>{if(value!=node.Text)Result(views.Input(binding,node.Key,value));});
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
                slider.SetValueWithoutNotify(Mathf.Clamp01((float)node.Fraction));slider.interactable=node.Enabled;
                slider.Begin=()=>views.BeginGesture(binding);slider.Changed=value=>Result(views.Input(binding,node.Key,value));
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
                if(binding!=null)
                {
                    var path=resource(binding.Owner,node.Resource,binding.Context.Scope);
                    if(mounted.TryGetValue((binding.View.Id,binding.Context.Scope),out var container))
                        container.ResourceFiles[node.Resource]=path.IsSuccess?path.Value:null;
                    long epoch=resourceRevision();
                    if(path.IsSuccess)obj.AddComponent<ViewMedia>().Begin(path.Value,node.Kind,()=>obj!=null && views.IsCurrent(binding) &&
                        (resourceRevision()==epoch || CurrentFile(binding,node.Resource)==path.Value) &&
                        mounted.TryGetValue((binding.View.Id,binding.Context.Scope),out var active) && ReferenceEquals(active.Instance,binding),log);
                    else Text(obj,string.IsNullOrEmpty(node.Text)?path.Error.Message:node.Text,theme,false);
                }
            }
            else Text(obj,node.Text,theme,false);
            return obj;
        }

        internal void ShowNotice(string message)
        {
            var obj=Node("Aura.Core.Notice",Overlay());Rect(obj,new ViewRect(.23f,.07f,.77f,.14f));
            obj.AddComponent<Image>().color=new Color(.14f,.13f,.16f,.94f);
            var label=Node("Message",obj.transform);Stretch(label);Text(label,message,new ViewTheme(),true);
            Destroy(obj,3.5f);
        }
        private static GameObject Node(string key,Transform parent)
        {var node=new GameObject(key,typeof(RectTransform));node.transform.SetParent(parent,false);return node;}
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
            var text=obj.AddComponent<TextMeshProUGUI>();text.text=value;text.fontSize=theme.FontSize;
            var native=obj.transform.parent?.GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true);
            if(native!=null && native.font!=null)text.font=native.font;
            text.color=ColorOf(theme.Foreground,Color.white);text.raycastTarget=false;text.richText=false;
            text.alignment=center?TextAlignmentOptions.Center:TextAlignmentOptions.MidlineLeft;
        }
    }

    internal sealed class ViewCancel:MonoBehaviour,ICancelHandler
    {
        internal Action? CancelChoice;
        public void OnCancel(BaseEventData data){CancelChoice?.Invoke();data.Use();}
    }
}
