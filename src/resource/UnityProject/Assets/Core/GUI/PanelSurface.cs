#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.GUI;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static Aura.Core.Api.GUI.PanelSheet;

namespace Aura.Core.Presentation
{
    // One instance per mounted window. Slot objects survive patches; input belongs to a binding generation.
    public sealed class PanelSurface : MonoBehaviour
    {
        private static readonly HashSet<Type> PassiveTypes=new()
        {
            typeof(RectTransform),typeof(CanvasRenderer),typeof(TextMeshProUGUI),typeof(Image),typeof(CanvasGroup),
            typeof(LayoutElement),typeof(HorizontalLayoutGroup),typeof(VerticalLayoutGroup),typeof(GridLayoutGroup),
            typeof(ContentSizeFitter),typeof(AspectRatioFitter),typeof(RectMask2D),typeof(Mask)
        };
        internal static bool Passive(UnityEngine.Component? item)=>item!=null&&PassiveTypes.Contains(item.GetType());
        // Validate the same serialized components in the editor and before the host instantiates a panel.
        public static void ValidatePrefab(GameObject prefab)
        {
            if(prefab==null||prefab.activeSelf||prefab.transform is not RectTransform)
                throw new InvalidOperationException("Expected an inactive GUI prefab.");
            foreach(var item in prefab.GetComponentsInChildren<UnityEngine.Component>(true))
            {
                if(Passive(item))continue;
                if(item is Button b&&b.GetType()==typeof(Button)&&b.onClick.GetPersistentEventCount()==0||
                   item is ScrollRect s&&s.GetType()==typeof(ScrollRect)&&s.onValueChanged.GetPersistentEventCount()==0||
                   item is Scrollbar bar&&bar.GetType()==typeof(Scrollbar)&&bar.onValueChanged.GetPersistentEventCount()==0)continue;
                throw new InvalidOperationException("Unsupported panel component "+item?.GetType().Name);
            }
        }
        // Only normalized placement data ships. All poses still resolve from their original source.
        [Serializable] public sealed class BoundsTable { public FrameBounds[] entries=Array.Empty<FrameBounds>(); }
        [Serializable] public sealed class FrameBounds
        {
            public string name="";
            public int width,height;
            public Rect visible;
        }
        readonly Dictionary<string,FrameBounds> bounds=new(StringComparer.Ordinal);
        readonly Dictionary<string,RectTransform> slots=new(StringComparer.Ordinal);
        readonly Dictionary<string,float> positions=new(StringComparer.Ordinal);
        readonly List<RectTransform> repeats=new();
        readonly List<Image> borders=new();
        readonly List<(Image Image,Sprite[] Frames)> actors=new();
        readonly HashSet<Button> bound=new();
        RectTransform root=null!;
        Canvas canvas=null!;
        ScrollRect? scroll;
        Action<float>? syncScroll;
        string page="";
        int generation;
        float density;
        int tick=-1;
        Action<Button> decorate=null!;
        public void Initialize(TMP_FontAsset? font,Action<Button> feedback,TextAsset? placements=null)
        {
            if(placements!=null)
                foreach(var item in JsonUtility.FromJson<BoundsTable>(placements.text).entries)bounds.Add(item.name,item);
            root=(RectTransform)transform;
            canvas=GetComponentInParent<Canvas>(true);
            decorate=feedback;
            foreach(var label in GetComponentsInChildren<TMP_Text>(true))
            {
                if(font!=null)label.font=font;
                label.richText=false;
                label.raycastTarget=false;
            }
            foreach(var button in GetComponentsInChildren<Button>(true))button.interactable=false;
            Resize();
        }
        RectTransform At(string path)
        {
            if(!slots.TryGetValue(path,out var r)||r==null)
            {
                r=root.Find(path) as RectTransform;
                if(r==null)throw new InvalidOperationException("Missing panel slot "+path);
                slots[path]=r;
            }
            return r;
        }
        void Resize()
        {
            if(root==null||root.parent is not RectTransform parent||!canvas)return;
            float scale=Mathf.Min(parent.rect.width/(root.rect.width+72),parent.rect.height/(root.rect.height+70));
            if(scale<=0)return;
            if(!Mathf.Approximately(root.localScale.x,scale))root.localScale=Vector3.one*scale;
            float screen=scale*canvas.scaleFactor;
            if(Mathf.Approximately(screen,density))return;
            density=screen;
            foreach(var icon in borders)icon.pixelsPerUnitMultiplier=screen/Mathf.Max(1,Mathf.Round(screen));
        }
        void OnRectTransformDimensionsChange()=>Resize();
        void LateUpdate()
        {
            Resize();
            int frame=(int)(Time.unscaledTime*9);
            if(frame==tick)return;
            tick=frame;
            foreach(var a in actors)if(a.Frames.Length>1)a.Image.sprite=a.Frames[frame%a.Frames.Length];
        }
        static void Show(Image image,Sprite? sprite)
        {
            image.sprite=sprite;image.enabled=sprite!=null;
        }
        void Portrait(RectTransform area,Sprite[] frames,Part part)
        {
            var box=area.GetComponent<Image>();
            box.enabled=false;
            var child=area.Find("BoundPortrait") as RectTransform;
            if(child==null)
            {
                child=SceneSurface.Child(area,"BoundPortrait");
                child.anchorMin=child.anchorMax=child.pivot=new Vector2(.5f,0);
                child.gameObject.AddComponent<Image>().raycastTarget=false;
                if(!area.TryGetComponent<RectMask2D>(out _))area.gameObject.AddComponent<RectMask2D>();
            }
            var image=child.GetComponent<Image>();
            var first=frames.FirstOrDefault();
            Show(image,first);
            if(first==null)return;
            var rect=first.rect;var visible=new Rect(0,0,1,1);
            if(bounds.TryGetValue(first.name,out var item)&&rect.width==item.width&&rect.height==item.height)visible=item.visible;
            float w=Mathf.Min(area.rect.width,part.Width),h=Mathf.Min(area.rect.height,part.Height);
            float scale=Mathf.Min(w/(rect.width*visible.width),h/(rect.height*visible.height));
            child.sizeDelta=rect.size*scale;
            child.anchoredPosition=new Vector2((.5f-visible.center.x)*child.sizeDelta.x,-visible.y*child.sizeDelta.y);
            image.preserveAspect=true;
            actors.Add((image,frames));
        }
        void Hook(Button button,Action run,bool enabled)
        {
            button.onClick.RemoveAllListeners();
            button.interactable=enabled;
            if(!enabled)return;
            bound.Add(button);
            decorate(button);
            if(!button.TryGetComponent<PanelPress>(out var guard))guard=button.gameObject.AddComponent<PanelPress>();
            guard.Generation=generation;
            int version=generation;
            button.onClick.AddListener(()=>{if(version==generation&&guard.Accept&&button.isActiveAndEnabled)run();});
        }
        static Color Tint(string value)=>ColorUtility.TryParseHtmlString("#"+value,out var c)?c:Color.white;
        public void Bind(IReadOnlyList<Part> parts,Func<string,Sprite?> palette,Func<string,Sprite?> resource,
            Func<string,Sprite[]> portraits,Action<Button,string> input)
        {
            ++generation;
            if(scroll!=null)
            {
                if(positions.Count>64)positions.Clear();
                positions[page]=Mathf.Clamp01(scroll.verticalNormalizedPosition);
                scroll.onValueChanged.RemoveAllListeners();scroll.StopMovement();scroll=null;syncScroll=null;
            }
            // Disabling a Selectable clears the EventSystem focus, even when the next page reuses that slot.
            var previous=bound.ToArray();
            foreach(var b in previous)b.onClick.RemoveAllListeners();
            bound.Clear();
            foreach(var r in repeats)r.gameObject.SetActive(false);
            foreach(var a in actors)Show(a.Image,null);
            borders.Clear();actors.Clear();density=0;
            Part? view=null;
            foreach(var p in parts)
            {
                if(p.Type==Kind.Shortcut)continue;
                if(p.Type==Kind.Scroll){view=p;continue;}
                if(p.Type==Kind.Repeat&&!slots.ContainsKey(p.Path))
                {
                    var source=At(p.Value);
                    var copy=Instantiate(source,source.parent,false);
                    copy.name=p.Path.Substring(p.Path.LastIndexOf('/')+1);
                    slots.Add(p.Path,copy);repeats.Add(copy);
                }
                var r=At(p.Path);
                switch(p.Type)
                {
                    case Kind.Visible:
                        if(r.gameObject.activeSelf!=p.Enabled)r.gameObject.SetActive(p.Enabled);break;
                    case Kind.Text:
                        var label=r.GetComponent<TMP_Text>();
                        label.text=p.Value;
                        if(p.Color.Length>0)label.color=Tint(p.Color);
                        break;
                    case Kind.Tint:
                        r.GetComponent<Image>().color=Tint(p.Color);break;
                    case Kind.Image:
                    case Kind.Resource:
                        var image=r.GetComponent<Image>();
                        Show(image,p.Value.Length==0?null:p.Type==Kind.Resource?resource(p.Value):palette(p.Value));
                        if(p.Color.Length>0)image.color=Tint(p.Color);
                        if(p.Type==Kind.Image&&p.Enabled){image.type=Image.Type.Sliced;borders.Add(image);}
                        break;
                    case Kind.Portrait:
                        Portrait(r,portraits(p.Key),p);break;
                    case Kind.Button:
                        var button=r.GetComponent<Button>();
                        Hook(button,()=>input(button,p.Key),p.Enabled);break;
                    case Kind.Chart:
                        var chart=r.GetComponentInChildren<PanelRadar>(true);
                        if(chart==null)
                        {
                            var chartRoot=SceneSurface.Child(r,"Radar");
                            chartRoot.anchorMin=Vector2.zero;chartRoot.anchorMax=Vector2.one;
                            chartRoot.sizeDelta=chartRoot.anchoredPosition=Vector2.zero;
                            chart=chartRoot.gameObject.AddComponent<PanelRadar>();chart.raycastTarget=false;
                        }
                        chart.Set(p.Actual.Values(),p.Baseline.Values());
                        break;
                    case Kind.Repeat:
                    case Kind.Rect:
                        if(p.Type==Kind.Repeat)r.gameObject.SetActive(true);
                        var pos=r.anchoredPosition;
                        if(p.X!=Unchanged)pos.x=p.X;
                        if(p.Y!=Unchanged)pos.y=-p.Y;
                        r.anchoredPosition=pos;
                        if(p.Width!=Unchanged)r.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,p.Width);
                        if(p.Height!=Unchanged)r.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,p.Height);
                        break;
                }
            }
            gameObject.SetActive(true);
            Resize();
            if(view.HasValue)BindScroll(view.Value);
            foreach(var b in previous)if(!bound.Contains(b))b.interactable=false;
        }
        void BindScroll(Part p)
        {
            var s=scroll=At(p.Path+"/Scroll").GetComponent<ScrollRect>();
            var jump=At(p.Path+"/Actions/Jump").GetComponent<Button>();
            var text=At(p.Path+"/Actions/Jump/Text").GetComponent<TMP_Text>();
            var note=At(p.Path+"/Actions/Note");
            page=p.Key;
            Canvas.ForceUpdateCanvases();
            float space=s.content.rect.height-s.viewport.rect.height;
            float destination=space>2?Mathf.Clamp01(1-(p.Y-6)/space):1;
            bool over=space>2;
            var bar=s.verticalScrollbar;
            if(bar!=null)
            {
                bar.gameObject.SetActive(over);
                if(over)bar.size=Mathf.Clamp01(s.viewport.rect.height/s.content.rect.height);
            }
            syncScroll=y=>
            {
                if(over&&bar!=null)bar.SetValueWithoutNotify(Mathf.Clamp01(y));
                text.text=y<=destination+.01f?"↑  返回顶部":"↓  "+p.Value;
            };
            jump.gameObject.SetActive(over);note.gameObject.SetActive(!over&&p.Enabled);
            Hook(jump,()=>Jump(s.verticalNormalizedPosition>destination+.01f?destination:1),over);
            if(p.ReturnPath.Length>0&&At(p.ReturnPath).gameObject.activeInHierarchy&&EventSystem.current!=null)
                EventSystem.current.SetSelectedGameObject(At(p.ReturnPath).gameObject);
            Jump(p.Jump?destination:positions.TryGetValue(page,out var saved)?saved:1);
            s.onValueChanged.AddListener(position=>syncScroll?.Invoke(position.y));
        }
        void Jump(float value)
        {
            if(scroll==null)return;
            scroll.StopMovement();
            scroll.verticalNormalizedPosition=Mathf.Clamp01(value);
            syncScroll?.Invoke(scroll.verticalNormalizedPosition);
        }
        public void ScrollPage(int delta)
        {
            if(scroll==null)return;
            float room=scroll.content.rect.height-scroll.viewport.rect.height;
            if(room>2)Jump(Mathf.Abs(delta)>1?(delta>0?0:1):scroll.verticalNormalizedPosition-delta*scroll.viewport.rect.height/room);
        }
    }

    // A pointer released after the visible item was rebound must not activate the replacement.
    internal sealed class PanelPress : MonoBehaviour, IPointerDownHandler,IPointerUpHandler,ISubmitHandler
    {
        internal int Generation;
        int down,up=-1;
        internal bool Accept=>up!=Time.frameCount||Generation==down;
        public void OnPointerDown(PointerEventData data)=>down=Generation;
        public void OnPointerUp(PointerEventData data)=>up=Time.frameCount;
        public void OnSubmit(BaseEventData data)=>up=-1;
    }
}
