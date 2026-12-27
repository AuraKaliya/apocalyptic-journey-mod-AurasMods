using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using Aura.Core.Api.Operations;
using Aura.Core.Api.Presentation;
using Aura.Core.Presentation;
using Aura.Core.Presentation.Media;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object=UnityEngine.Object;

namespace Aura.Core.GUI;

internal sealed class FloatingToolbar : MonoBehaviour
{
    private GuiCatalog catalog=null!;
    private GuiCatalog.Route launcher=null!;
    private Action<Result<Unit>> submit=null!;
    private Func<GuiCatalog.Route,string,ResourceLease<Sprite>?> icon=null!;
    private readonly GuiResourceSet<GuiCatalog.Item,Sprite> icons=new();
    private RectTransform host=null!,root=null!,rail=null!,content=null!,detail=null!;
    private TMP_Text tip=null!;
    private ScrollRect scroll=null!;
    private Button main=null!;
    private readonly List<(GuiCatalog.Route Route,Button Button)> buttons=new();
    private GuiCatalog.Item? showing,hinted;
    private readonly Dictionary<GuiCatalog.Item,(string Icon,string Caption)> appearance=new();
    private long iconRevision=-1;
    private bool expanded,right,wide,visiting;
    private SceneSheet? sheet;
    internal bool Pinned=>sheet?.Place==ScenePlace.Pin;
    internal void SetSheet(SceneSheet? value)
    {
        if(sheet?.Width==value?.Width&&sheet?.Height==value?.Height&&sheet?.Place==value?.Place)return;
        sheet=value;Layout();
    }
    private float height=ToolboxLayout.DefaultHeight;
    private ToolboxLayout.Clearance clearance;
    private float? dragCenter;
    private bool changedSource;
    internal Transform? Source {get;private set;}
    internal Action? DetailLayoutChanged;
    internal Func<FloatingToolbar,bool>? Interactive;
    internal ViewSurface Host=>launcher.Host;
    internal bool Browsing=>visiting;
    internal bool Current=>launcher.Stage==null||launcher.Stage==catalog.Toolbox;
    internal Transform? Detail=>showing!=null?detail:null;
    internal bool Matches(GuiCatalog.Route route)=>launcher.Item==route.Item&&
        (route.Stage!=null?launcher.Stage?.Session==route.Stage.Session:launcher.Context.Scope.Equals(route.Context.Scope));

    internal void BindSource(GuiCatalog.Route route,Transform source,bool browsing)
    {
        if(launcher.Stage==route.Stage&&Source==source&&visiting==browsing)return;
        // Keep the main button, rail and detail container. A previous gesture or
        // tool callback must never migrate to a different native screen.
        main.GetComponent<ToolboxButton>().CancelGesture();
        changedSource=true;iconRevision=-1;dragCenter=null;hinted=null;tip.gameObject.SetActive(false);
        if(launcher.Stage!=route.Stage)sheet=null;
        launcher=route;Source=source;visiting=browsing;
        var spec=(GuiFloatingButtonSpec)route.Entry;
        right=spec.Dock==GuiDockEdge.Right;
        if(route.Stage!=null)
        {
            right=route.Stage.Session.Dock?.Right??right;
            height=route.Stage.Session.Dock?.Height??ToolboxLayout.DefaultHeight;
        }
        else if(route.Item.Dock is {} dock){right=dock.Right;height=dock.Height;}
        if(visiting){right=false;height=.135f;}
        clearance=MeasureClearance();
    }

    internal static FloatingToolbar Create(RectTransform parent,GuiCatalog catalog,GuiCatalog.Route route,
        Func<GuiCatalog.Route,string,ResourceLease<Sprite>?> icon,Action<Result<Unit>> submit,int index)
    {
        var mount=Child(parent,"Aura.Floating."+route.Key);
        mount.anchorMin=Vector2.zero;mount.anchorMax=Vector2.one;mount.offsetMin=mount.offsetMax=Vector2.zero;
        var bar=mount.gameObject.AddComponent<FloatingToolbar>();
        bar.catalog=catalog;bar.launcher=route;bar.icon=icon;bar.submit=submit;bar.host=parent;bar.root=mount;
        var spec=(GuiFloatingButtonSpec)route.Entry;
        bar.right=spec.Dock==GuiDockEdge.Right;
        bar.height=Mathf.Clamp(ToolboxLayout.DefaultHeight+index*.11f,.2f,.81f);
        try{bar.Initialize(spec);return bar;}
        catch{bar.Retire();throw;}
    }
    internal void HideUnavailable(GuiCatalog.Route[] tools)
    {
        gameObject.SetActive(false);
        if(Current&&buttons.All(b=>tools.Any(t=>t.Item==b.Route.Item)))return;
        foreach(var b in buttons){b.Button.gameObject.SetActive(false);Destroy(b.Button.gameObject);}
        buttons.Clear();appearance.Clear();icons.Clear();iconRevision=-1;
        showing=hinted=null;sheet=null;changedSource=true;
    }
    internal void Retire(){gameObject.SetActive(false);icons.Dispose();Destroy(gameObject);}
    private void OnDestroy()=>icons.Dispose();
    private static RectTransform Child(Transform parent,string name)
    {
        var rect=(RectTransform)new GameObject(name,typeof(RectTransform)).transform;
        rect.gameObject.layer=parent.gameObject.layer;rect.SetParent(parent,false);return rect;
    }
    private static void Size(RectTransform rect,float x,float y,float width,float height)
    {rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.zero;rect.anchoredPosition=new Vector2(x,y);rect.sizeDelta=new Vector2(width,height);}
    private static Image Background(RectTransform rect,Color color)
    {var image=rect.gameObject.AddComponent<Image>();image.color=color;return image;}
    private void Initialize(GuiFloatingButtonSpec spec)
    {
        main=MakeButton(root,launcher,()=>submit(catalog.ToggleButton(launcher)),true);
        rail=Child(root,"Tools");SceneSurface.Frame(rail,SceneFrame.Kind.Panel,true);
        var viewport=Child(rail,"Viewport");viewport.anchorMin=Vector2.zero;viewport.anchorMax=Vector2.one;
        viewport.offsetMin=new Vector2(4,2);viewport.offsetMax=new Vector2(-4,-2);viewport.gameObject.AddComponent<RectMask2D>();
        content=Child(viewport,"Icons");scroll=rail.gameObject.AddComponent<ScrollRect>();
        scroll.viewport=viewport;scroll.content=content;scroll.vertical=false;scroll.horizontal=true;scroll.movementType=ScrollRect.MovementType.Clamped;
        detail=Child(root,"Detail");Background(detail,new Color(.095f,.073f,.13f,.98f));
        tip=Child(root,"Hint").gameObject.AddComponent<TextMeshProUGUI>();tip.alignment=TextAlignmentOptions.Center;
        tip.fontSize=20;tip.richText=false;tip.raycastTarget=false;
        rail.gameObject.SetActive(false);detail.gameObject.SetActive(false);tip.gameObject.SetActive(false);
        Layout();
    }
    private Button MakeButton(RectTransform parent,GuiCatalog.Route route,Action activate,bool primary=false)
    {
        var rect=Child(parent,route.Entry.Title);
        var hit=SceneSurface.Frame(rect,SceneFrame.Kind.Tile,true);
        ToolboxButton b;
        if(primary&&((GuiFloatingButtonSpec)route.Entry).Movable)
        {
            var drag=rect.gameObject.AddComponent<MovableToolboxButton>();
            drag.Move=Drag;drag.RestoreDock=CancelDrag;b=drag;
        }
        else b=rect.gameObject.AddComponent<ToolboxButton>();
        b.targetGraphic=hit;hit.Track(b);
        b.CanPress=()=>gameObject.activeInHierarchy&&Current&&catalog.InputBusy?.Invoke()!=true&&
            Interactive?.Invoke(this)==true&&(primary||!visiting||route.Browsing);
        b.onClick.AddListener(()=>{if(b.CanPress())activate();});
        var art=Child(rect,"Icon");art.anchorMin=Vector2.zero;art.anchorMax=Vector2.one;
        float inset=primary?8:9;art.offsetMin=new Vector2(inset,inset);art.offsetMax=-art.offsetMin;
        var image=art.gameObject.AddComponent<Image>();image.preserveAspect=true;image.raycastTarget=false;
        var hint=rect.gameObject.AddComponent<FloatingHint>();
        hint.Show=()=>{if(tip==null)return;var current=primary?launcher:route;hinted=current.Item;tip.text=EntryBadge.Hint(current,catalog.State(current));tip.gameObject.SetActive(true);Reveal(b);};
        hint.Hide=()=>{if(tip!=null&&hinted==route.Item){hinted=null;tip.gameObject.SetActive(false);}};
        return b;
    }
    private void SetButtonIcon(Button button,GuiCatalog.Route route,GuiEntryState state,bool primary)
    {
        var art=(RectTransform)button.transform.Find("Icon");
        var image=art.GetComponent<Image>();
        var path=state.Icon.Length==0?route.Entry.Icon:state.Icon;
        var sprite=icons.Replace(route.Item,icon(route,state.Icon));
        image.sprite=sprite;image.enabled=sprite!=null;
        var pixel=art.Find("Glyph");
        bool useGlyph=!image.enabled&&SceneGlyphs.Rows.ContainsKey(path);
        if(useGlyph&&pixel==null)
        {
            var node=SceneSurface.Child(art,"Glyph");pixel=node;
            node.anchorMin=Vector2.zero;node.anchorMax=Vector2.one;node.offsetMin=node.offsetMax=Vector2.zero;
            SceneSurface.Frame(node,SceneFrame.Kind.Glyph);
        }
        if(pixel!=null){pixel.gameObject.SetActive(useGlyph);if(useGlyph)pixel.GetComponent<SceneFrame>().Bind(SceneFrame.Kind.Glyph,motif:path);}
        var fallback=art.Find("Fallback");
        if(!useGlyph&&!image.enabled&&fallback==null)
        {
            var rect=Child(art,"Fallback");fallback=rect;
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            var text=rect.gameObject.AddComponent<TextMeshProUGUI>();text.text=route.Entry.Title.Substring(0,1);
            text.alignment=TextAlignmentOptions.Center;text.raycastTarget=false;
        }
        string caption=state.Caption.Length==0?route.Entry.Title:state.Caption;
        appearance[route.Item]=(state.Icon,state.Caption);
        if(fallback!=null){fallback.GetComponent<TMP_Text>().text=caption.Substring(0,1);fallback.gameObject.SetActive(!image.enabled&&!useGlyph);}
    }
    private void Reveal(Button button)
    {
        if(button==main||scroll==null||!rail.gameObject.activeSelf)return;
        float extra=content.rect.width-scroll.viewport.rect.width;if(extra<=0)return;
        var rect=(RectTransform)button.transform;
        float left=scroll.viewport.InverseTransformPoint(rect.TransformPoint(rect.rect.min)).x-scroll.viewport.rect.xMin;
        float delta=left<0?left:Mathf.Max(0,left+rect.rect.width-scroll.viewport.rect.width);
        if(delta!=0)scroll.horizontalNormalizedPosition=Mathf.Clamp01(scroll.horizontalNormalizedPosition+delta/extra);
    }
    internal void Sync(GuiCatalog.Route[] tools,long resources)
    {
        bool active=catalog.Expanded?.Item==launcher.Item;
        if(active&&!tools.Any()){catalog.CollapseFloating();active=false;}
        var nextRoute=active?catalog.Detail:null;
        var next=nextRoute?.Item;
        if(next!=null&&(!tools.Any(t=>t.Item==next)||!catalog.HasValidDetail())){catalog.CloseFloatingDetail();next=null;nextRoute=null;}
        bool nextWide=nextRoute?.Entry.WideDetail==true;
        bool rebuild=changedSource||buttons.Count!=tools.Length||buttons.Where((b,i)=>b.Route.Item!=tools[i].Item).Any();
        var launcherState=catalog.State(launcher);
        if(iconRevision!=resources||!appearance.TryGetValue(launcher.Item,out var priorLauncher)||priorLauncher!=(launcherState.Icon,launcherState.Caption))
            SetButtonIcon(main,launcher,launcherState,true);
        var prior=showing;bool was=expanded;
        int selectedIndex=-1;string? selectedKey=null;
        if(active&&rebuild&&UnityViewHost.SelectedObject is {} selected)
        {
            selectedIndex=buttons.FindIndex(pair=>pair.Button.gameObject==selected||selected.transform.IsChildOf(pair.Button.transform));
            if(selectedIndex>=0)selectedKey=buttons[selectedIndex].Route.Key;
        }
        if(rebuild)
        {
            changedSource=false;
            foreach(var b in buttons)
            {
                appearance.Remove(b.Route.Item);
                b.Button.gameObject.SetActive(false);
                if(!tools.Any(t=>t.Item==b.Route.Item))icons.Remove(b.Route.Item);
                Destroy(b.Button.gameObject);
            }
            buttons.Clear();
            foreach(var tool in tools)
                buttons.Add((tool,MakeButton(content,tool,()=>submit(catalog.ToggleTool(tool)))));
        }
        int pending=0;
        foreach(var pair in buttons)
        {
            var state=catalog.State(pair.Route);
            if(iconRevision!=resources||!appearance.TryGetValue(pair.Route.Item,out var priorArt)||priorArt!=(state.Icon,state.Caption))
                SetButtonIcon(pair.Button,pair.Route,state,false);
            if(hinted==pair.Route.Item)tip.text=EntryBadge.Hint(pair.Route,state);
            pair.Button.interactable=state.Enabled;
            pair.Button.GetComponent<SceneFrame>().Bind(SceneFrame.Kind.Tile,pair.Route.Item==next);
            EntryBadge.Set(pair.Button.transform,state.Count);
            if(state.Count>0)pending=1;
        }
        iconRevision=resources;
        EntryBadge.Set(main.transform,active?0:pending,true);
        main.GetComponent<SceneFrame>().Bind(SceneFrame.Kind.Tile,active&&!Pinned);
        if(prior!=next)sheet=null;
        bool wasWide=wide;
        expanded=active;showing=next;wide=nextWide;rail.gameObject.SetActive(active&&!Pinned);detail.gameObject.SetActive(next!=null);
        if(rebuild||was!=active||prior!=next||wasWide!=nextWide)Layout();
        if(was&&!active)main.Select();
        else if(active&&(!was||prior!=null&&next==null))
            (buttons.FirstOrDefault(p=>p.Route.Item==prior).Button??buttons.FirstOrDefault(p=>p.Button.interactable).Button??buttons.FirstOrDefault().Button)?.Select();
        else if(active&&selectedKey!=null&&buttons.Count!=0)
            (buttons.FirstOrDefault(pair=>pair.Route.Key==selectedKey).Button??buttons[Math.Min(selectedIndex,buttons.Count-1)].Button).Select();
        if(!active&&was)tip.gameObject.SetActive(false);
    }
    private void OnRectTransformDimensionsChange()
    {
        if(tip==null)return;
        clearance=MeasureClearance();
        Layout();
        if(showing!=null&&detail.gameObject.activeInHierarchy)DetailLayoutChanged?.Invoke();
    }
    private ToolboxLayout.Clearance MeasureClearance()=>launcher.Stage!=null&&Host is ViewSurface.Lobby or ViewSurface.BattleHud
        ?ToolboxLayout.Measure(host,Source,Host==ViewSurface.Lobby):default;
    internal void RefreshClearance()
    {
        var next=MeasureClearance();
        if(next.Upper==clearance.Upper&&next.Lower==clearance.Lower)return;
        clearance=next;
        bool above=DetailAbove;
        Layout();
        if(showing!=null&&above!=DetailAbove)DetailLayoutChanged?.Invoke();
    }
    private void Layout()
    {
        float w=host.rect.width,h=host.rect.height;if(w<=0||h<=0)return;
        var (x,barY,size,step)=ToolboxLayout.Dock(w,h,right,height,dragCenter,visiting?.08f:Host==ViewSurface.BattleHud?.275f:.13f,
            clearance,expanded&&!Pinned?buttons.Count:0);
        Size((RectTransform)main.transform,x,barY,size,size);
        float width=Mathf.Min(8+buttons.Count*step,Mathf.Max(1,(right?x:w-x-size)-6));
        float rx=right?x-width-6:x+size+6;
        Size(rail,rx,barY+(size-step)/2,width,step);
        content.anchorMin=content.anchorMax=content.pivot=new Vector2(0,.5f);
        content.sizeDelta=new Vector2(buttons.Count*step,step-4);
        for(int i=0;i<buttons.Count;i++)
        {
            var b=buttons[i].Button;Size((RectTransform)b.transform,(right?buttons.Count-1-i:i)*step+4,4,step-12,step-12);
            var inner=i+1<buttons.Count?buttons[i+1].Button:b;
            var outer=i>0?buttons[i-1].Button:main;
            var nav=new Navigation{mode=Navigation.Mode.Explicit,selectOnLeft=right?inner:outer,selectOnRight=right?outer:inner};
            if(showing!=null){nav.selectOnUp=b.navigation.selectOnUp;nav.selectOnDown=b.navigation.selectOnDown;}
            b.navigation=nav;
        }
        var mainNav=new Navigation{mode=Navigation.Mode.Automatic};
        if(expanded&&buttons.Count>0&&!Pinned){mainNav.mode=Navigation.Mode.Explicit;if(right)mainNav.selectOnLeft=buttons[0].Button;else mainNav.selectOnRight=buttons[0].Button;}
        main.navigation=mainNav;
        bool detailAbove;
        rail.gameObject.SetActive(expanded&&!Pinned);
        detail.GetComponent<Image>().enabled=sheet==null;
        main.GetComponent<SceneFrame>().Bind(SceneFrame.Kind.Tile,expanded&&!Pinned);
        detail.localScale=Vector3.one;
        float pw=sheet?.Width??(wide?1240:700),ph=sheet?.Height??(wide?640:435);
        var panel=ToolboxLayout.Place(w,h,x,barY,size,step,right,pw,ph,Pinned,clearance);
        Size(detail,panel.X,panel.Y,pw,ph);
        detail.localScale=new Vector3(panel.Scale,panel.Scale,1);
        detailAbove=panel.Y>barY;
        float tipY=detailAbove?Mathf.Max(0,barY-30):Mathf.Min(Mathf.Max(0,h-30),barY+size);
        float tipX=Mathf.Clamp(right?x-170:x+size,0,Mathf.Max(0,w-180));
        if(tipY<clearance.Floor(tipX+180,0))tipX=Mathf.Max(0,clearance.Lower.X-188);
        if(tipY+30>clearance.Ceiling(tipX+180,h))tipX=Mathf.Max(0,clearance.Upper.X-188);
        Size(tip.rectTransform,tipX,tipY,180,30);
    }
    internal Button? ActiveTool=>buttons.FirstOrDefault(b=>b.Route.Item==showing).Button;
    internal bool DetailAbove=>detail.anchoredPosition.y>rail.anchoredPosition.y;
    internal void NavigateTo(Selectable first)
    {
        bool above=DetailAbove;
        foreach(var pair in buttons)
        {var nav=pair.Button.navigation;nav.selectOnUp=above?first:null;nav.selectOnDown=above?null:first;pair.Button.navigation=nav;}
    }
    private (bool Right,float Height)? beforeDrag;
    private void CancelDrag()
    {
        if(beforeDrag is not {} saved)return;
        beforeDrag=null;dragCenter=null;right=saved.Right;height=saved.Height;
        if(host!=null&&detail!=null)Layout();
    }
    private bool Drag(PointerEventData data,bool finish)
    {
        if(!Current||Interactive?.Invoke(this)!=true||catalog.InputBusy?.Invoke()==true||
            !RectTransformUtility.ScreenPointToLocalPointInRectangle(host,data.position,data.pressEventCamera,out var p))
            return false;
        beforeDrag??=(right,height);
        if(finish)beforeDrag=null;
        var area=host.rect;
        bool above=DetailAbove,priorRight=right;
        dragCenter=!finish?p.x-area.xMin:null;
        height=Mathf.Clamp01((p.y-area.yMin)/area.height);right=p.x>=area.center.x;
        if(finish&&!visiting)
        {
            if(launcher.Stage is {} stage)stage.Session.Dock=(right,height);
            else launcher.Item.Dock=(launcher.Context.Scope,right,height);
        }
        Layout();
        if(expanded&&ActiveTool is {} tool&&(finish||priorRight!=right))Reveal(tool);
        if(showing!=null&&(finish||above!=DetailAbove||priorRight!=right))DetailLayoutChanged?.Invoke();
        return true;
    }
}

internal sealed class FloatingHint : MonoBehaviour,IPointerEnterHandler,IPointerExitHandler,ISelectHandler,IDeselectHandler
{
    internal Action? Show,Hide;
    public void OnPointerEnter(PointerEventData e)=>Show?.Invoke();
    public void OnPointerExit(PointerEventData e)=>Hide?.Invoke();
    public void OnSelect(BaseEventData e)=>Show?.Invoke();
    public void OnDeselect(BaseEventData e)=>Hide?.Invoke();
}
