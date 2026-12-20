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
    public sealed partial class PanelSurface : MonoBehaviour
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
                if(item is RawImage raw&&raw.GetType()==typeof(RawImage)||item is Outline outline&&outline.GetType()==typeof(Outline))continue;
                if(item is TMP_InputField field&&field.GetType()==typeof(TMP_InputField)&&
                    field.onValueChanged.GetPersistentEventCount()==0&&field.onEndEdit.GetPersistentEventCount()==0&&
                    field.onSubmit.GetPersistentEventCount()==0&&field.onSelect.GetPersistentEventCount()==0&&
                    field.onDeselect.GetPersistentEventCount()==0&&field.onTextSelection.GetPersistentEventCount()==0&&
                    field.onEndTextSelection.GetPersistentEventCount()==0&&field.onTouchScreenKeyboardStatusChanged.GetPersistentEventCount()==0)continue;
                if(item is Button b&&b.GetType()==typeof(Button)&&b.onClick.GetPersistentEventCount()==0||
                   item is ScrollRect s&&s.GetType()==typeof(ScrollRect)&&s.onValueChanged.GetPersistentEventCount()==0||
                   item is Slider slider&&slider.GetType()==typeof(Slider)&&slider.onValueChanged.GetPersistentEventCount()==0||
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
        readonly Dictionary<(string Name,int Width,int Height),FrameBounds> bounds=new();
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
        string continuous="";
        readonly Dictionary<string,float> offsets=new(StringComparer.Ordinal);
        readonly List<(ScrollRect Scroll,string Key)> viewports=new();
        readonly List<PanelSeek> ranges=new();
        readonly List<TMP_InputField> fields=new();
        Action? pendingEdit;
        readonly List<PanelDrop> drops=new();
        float density;
        bool fitWindow;
        int tick=-1;
        Action<Button> decorate=null!;
        public void Initialize(TMP_FontAsset? font,Action<Button> feedback,TextAsset? placements=null,bool fitWindow=false)
        {
            this.fitWindow=fitWindow;
            if(placements!=null)
                foreach(var item in JsonUtility.FromJson<BoundsTable>(placements.text).entries)
                    bounds.Add((item.name,item.width,item.height),item);
            root=(RectTransform)transform;
            root.anchorMin=root.anchorMax=root.pivot=Vector2.one*.5f;
            root.anchoredPosition=Vector2.zero;
            canvas=GetComponentInParent<Canvas>(true);
            decorate=feedback;
            foreach(var label in GetComponentsInChildren<TMP_Text>(true))
            {
                if(font!=null)label.font=font;
                label.richText=false;
                label.raycastTarget=false;
            }
            foreach(var button in GetComponentsInChildren<Button>(true))button.interactable=false;
            foreach(var field in GetComponentsInChildren<TMP_InputField>(true))field.interactable=false;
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
            float scale=Mathf.Min(parent.rect.width/(root.rect.width+(fitWindow?0:72)),parent.rect.height/(root.rect.height+(fitWindow?0:70)));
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
            FlushEdit();
            Resize();
            TickEffects();
            int frame=(int)(Time.unscaledTime*9);
            if(frame==tick)return;
            tick=frame;
            foreach(var a in actors)if(a.Frames.Length>1)a.Image.sprite=a.Frames[frame%a.Frames.Length];
        }
        // TMP emits one notification per pasted character. Submit the final value once per binding.
        internal void FlushEdit()
        {
            var edit=pendingEdit;pendingEdit=null;
            edit?.Invoke();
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
            if(bounds.TryGetValue((first.name,(int)rect.width,(int)rect.height),out var item))visible=item.visible;
            float w=Mathf.Min(area.rect.width,part.Width),h=Mathf.Min(area.rect.height,part.Height);
            float scale=Mathf.Min(w/(rect.width*visible.width),h/(rect.height*visible.height));
            child.sizeDelta=rect.size*scale;
            child.anchoredPosition=new Vector2((.5f-visible.center.x)*child.sizeDelta.x,-visible.y*child.sizeDelta.y);
            image.preserveAspect=true;
            actors.Add((image,frames));
        }
        void Hook(Button button,Action run,bool enabled,string binding="")
        {
            button.onClick.RemoveAllListeners();
            button.interactable=enabled;
            if(!enabled)return;
            bound.Add(button);
            decorate(button);
            if(!button.TryGetComponent<PanelPress>(out var guard))guard=button.gameObject.AddComponent<PanelPress>();
            guard.Generation=generation;guard.Continuous=continuous.Length==0||binding.Length==0?"":continuous+"|"+binding;
            int version=generation;
            button.onClick.AddListener(()=>{if(version==generation&&guard.Accept&&button.isActiveAndEnabled)run();});
        }
        static Color Tint(string value)=>ColorUtility.TryParseHtmlString("#"+value,out var c)?c:Color.white;
        public void Bind(IReadOnlyList<Part> parts,Func<string,Sprite?> palette,Func<string,Sprite?> resource,
            Func<string,Sprite[]> portraits,Action<Button,string> input,Action<string,int>? seek=null,string stream="",
            Action<string,string>? change=null,Func<string,string?>? movieFile=null,Func<string,bool>? finished=null)
        {
            ++generation;
            pendingEdit=null;
            continuous=stream;
            if(offsets.Count>128)offsets.Clear();
            foreach(var (area,key) in viewports)
            {
                offsets[key]=Mathf.Clamp01(area.verticalNormalizedPosition);
                area.StopMovement();
            }
            viewports.Clear();
            foreach(var bar in ranges)bar.Commit=null;
            ranges.Clear();
            if(scroll!=null)
            {
                if(positions.Count>64)positions.Clear();
                positions[page]=Mathf.Clamp01(scroll.verticalNormalizedPosition);
                scroll.onValueChanged.RemoveAllListeners();scroll.StopMovement();scroll=null;syncScroll=null;
            }
            // Disabling a Selectable clears the EventSystem focus, even when the next page reuses that slot.
            var previous=bound.ToArray();
            var priorFields=fields.ToArray();
            foreach(var field in priorFields)field.onValueChanged.RemoveAllListeners();
            fields.Clear();
            foreach(var drop in drops)drop.Cancel();
            drops.Clear();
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
                    int separator=p.Path.LastIndexOf('/');
                    var parent=separator<0?root:At(p.Path.Substring(0,separator));
                    var copy=Instantiate(source,parent,false);
                    copy.name=p.Path.Substring(separator+1);
                    slots.Add(p.Path,copy);repeats.Add(copy);
                }
                var r=At(p.Path);
                switch(p.Type)
                {
                    case Kind.Group:
                        if(!r.TryGetComponent<CanvasGroup>(out var group))group=r.gameObject.AddComponent<CanvasGroup>();
                        group.interactable=group.blocksRaycasts=p.Enabled;
                        break;
                    case Kind.Field:
                        var field=r.GetComponent<TMP_InputField>();
                        if(field.targetGraphic==null)field.targetGraphic=r.GetComponent<Image>();
                        field.targetGraphic.raycastTarget=true;
                        if(field.textComponent!=null&&field.textComponent.font!=null)field.fontAsset=field.textComponent.font;
                        field.characterLimit=p.Width;
                        field.richText=false;
                        field.interactable=change!=null;
                        fields.Add(field);
                        if(field.placeholder is TMP_Text hint)hint.text=p.ReturnPath;
                        if(field.text!=p.Value)field.SetTextWithoutNotify(p.Value);
                        int binding=generation;
                        field.onValueChanged.AddListener(value=>pendingEdit=()=>{
                            if(binding==generation&&field.isActiveAndEnabled&&field.IsInteractable())change?.Invoke(p.Key,value);
                        });
                        break;
                    case Kind.Visible:
                        if(r.gameObject.activeSelf!=p.Enabled)r.gameObject.SetActive(p.Enabled);break;
                    case Kind.Text:
                        var label=r.GetComponent<TMP_Text>();
                        label.text=p.Value;
                        if(p.Color.Length>0)label.color=Tint(p.Color);
                        break;
                    case Kind.Viewport:
                        viewports.Add((r.GetComponent<ScrollRect>(),p.Path+"/"+p.Key));
                        break;
                    case Kind.Slider:
                        var slider=r.GetComponent<Slider>();
                        if(!slider.TryGetComponent<PanelSeek>(out var range))range=slider.gameObject.AddComponent<PanelSeek>();
                        ranges.Add(range);
                        range.Bind(slider,p,stream,seek);
                        break;
                    case Kind.Tag:
                        var text=At(p.Value);
                        var title=text.GetComponent<TMP_Text>();
                        r.gameObject.SetActive(p.Enabled);
                        float room=Mathf.Max(1,p.Width-(p.Enabled?r.rect.width+8:0));
                        float measured=title.font==null?title.fontSizeMax*title.text.Length:title.preferredWidth;
                        float width=Mathf.Min(room,Mathf.Ceil(measured));
                        float left=p.Jump?p.X+Mathf.Round((room-width)*.5f):p.X;
                        text.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,p.Jump?width:room);
                        text.anchoredPosition=new Vector2(left,text.anchoredPosition.y);
                        r.anchoredPosition=new Vector2(left+width+8,Mathf.Round(text.anchoredPosition.y-
                            (text.rect.height-r.rect.height)*.5f-title.fontSize*.14f));
                        break;
                    case Kind.Tint:
                        r.GetComponent<Image>().color=Tint(p.Color);break;
                    case Kind.Image:
                    case Kind.Resource:
                        var image=r.GetComponent<Image>();
                        Show(image,p.Value.Length==0?null:p.Type==Kind.Resource?resource(p.Value):palette(p.Value));
                        if(p.Color.Length>0)
                        {
                            image.color=Tint(p.Color);
                            if(image.TryGetComponent<Outline>(out var outline))outline.effectColor=image.color;
                        }
                        if(p.Type==Kind.Image&&p.Enabled){image.type=Image.Type.Sliced;borders.Add(image);}
                        break;
                    case Kind.Portrait:
                        Portrait(r,portraits(p.Key),p);break;
                    case Kind.Button:
                        var button=r.GetComponent<Button>();
                        if(button==null&&r.TryGetComponent<Image>(out var face))
                        {
                            button=r.gameObject.AddComponent<Button>();
                            button.targetGraphic=face;face.raycastTarget=true;
                        }
                        if(button==null)throw new InvalidOperationException("Missing panel button "+p.Path);
                        if(p.ReturnPath.Length>0&&change!=null&&p.Enabled)
                        {
                            if(!r.TryGetComponent<PanelDrop>(out var drop))drop=r.gameObject.AddComponent<PanelDrop>();
                            drops.Add(drop);drop.Bind(this,p,change);
                        }
                        Hook(button,()=>input(button,p.Key),p.Enabled,p.Key);break;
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
            if(viewports.Count>0)Canvas.ForceUpdateCanvases();
            foreach(var (area,key) in viewports)
                PositionViewport(area,offsets.TryGetValue(key,out var offset)?offset:1);
            if(view.HasValue)BindScroll(view.Value);
            foreach(var b in previous)if(!bound.Contains(b))b.interactable=false;
            foreach(var field in priorFields)if(!fields.Contains(field))field.interactable=false;
            BindEffects(parts,movieFile,finished);
        }
        static void PositionViewport(ScrollRect area,float value)
        {
            float height=area.content.rect.height, visible=area.viewport.rect.height;
            bool over=height>visible+1;
            area.StopMovement();
            area.verticalNormalizedPosition=over?Mathf.Clamp01(value):1;
            var bar=area.verticalScrollbar;
            if(bar==null)return;
            if(area.verticalScrollbarVisibility!=ScrollRect.ScrollbarVisibility.Permanent)
                bar.gameObject.SetActive(over);
            bar.size=over?Mathf.Clamp01(visible/height):1;
            bar.SetValueWithoutNotify(area.verticalNormalizedPosition);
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
            var active=viewports.Count>0?viewports[viewports.Count-1].Scroll:scroll;
            if(active==null)return;
            float room=active.content.rect.height-active.viewport.rect.height;
            if(room<=2)return;
            float value=Mathf.Abs(delta)>1?(delta>0?0:1):active.verticalNormalizedPosition-delta*active.viewport.rect.height/room;
            if(active==scroll)Jump(value);
            else PositionViewport(active,value);
        }
    }

    internal sealed class PanelSeek:MonoBehaviour,IPointerDownHandler,IPointerUpHandler
    {
        Slider slider=null!;
        string identity="";
        bool held;
        internal Action<int>? Commit;
        internal void Bind(Slider target,Part p,string stream,Action<string,int>? commit)
        {
            var current=stream+"|"+p.Key;
            if(identity!=current||!p.Enabled)held=false;
            identity=current;
            slider=target;
            target.interactable=p.Enabled&&commit!=null;
            target.navigation=new Navigation{mode=Navigation.Mode.None};
            if(!held)target.SetValueWithoutNotify(Mathf.Lerp(target.minValue,target.maxValue,p.X/10000f));
            Commit=target.interactable?n=>commit!(p.Key,n):null;
        }
        public void OnPointerDown(PointerEventData data)=>held=data.button==PointerEventData.InputButton.Left&&slider.interactable;
        public void OnPointerUp(PointerEventData data)
        {
            if(!held)return;
            held=false;
            if(data.button==PointerEventData.InputButton.Left)Commit?.Invoke(Mathf.RoundToInt(slider.normalizedValue*10000));
        }
        void OnDisable()=>held=false;
    }

    // A pointer released after the visible item was rebound must not activate the replacement.
    internal sealed class PanelPress : MonoBehaviour, IPointerDownHandler,IPointerUpHandler,ISubmitHandler
    {
        internal int Generation;
        int down,up=-1;
        internal string Continuous="";
        string pressed="";
        internal bool Accept=>up!=Time.frameCount||Generation==down||pressed.Length>0&&pressed==Continuous;
        public void OnPointerDown(PointerEventData data){down=Generation;pressed=Continuous;}
        public void OnPointerUp(PointerEventData data)=>up=Time.frameCount;
        public void OnSubmit(BaseEventData data)=>up=-1;
    }
}
