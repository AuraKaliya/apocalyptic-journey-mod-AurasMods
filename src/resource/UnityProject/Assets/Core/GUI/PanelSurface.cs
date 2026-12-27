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
        readonly Dictionary<string,RectTransform> slots=new(StringComparer.Ordinal);
        readonly Dictionary<string,float> positions=new(StringComparer.Ordinal);
        readonly HashSet<RectTransform> repeats=new();
        readonly HashSet<RectTransform> activeRepeats=new();
        readonly List<Part> tags=new();
        readonly List<Image> borders=new();
        readonly HashSet<Button> bound=new();
        RectTransform root=null!;
        Canvas canvas=null!;
        ScrollRect? scroll;
        Action<float>? syncScroll;
        string page="";
        int generation;
        string continuous="";
        public sealed class ViewportState
        {
            internal readonly Dictionary<string,float> Offsets=new(StringComparer.Ordinal);
        }
        public ViewportState ViewportOffsets {get;set;}=new();
        readonly List<(ScrollRect Scroll,string Key,int InitialTop)> viewports=new();
        readonly List<PanelSeek> ranges=new();
        readonly List<TMP_InputField> fields=new();
        Action? pendingEdit;
        readonly List<PanelDrop> drops=new();
        float density;
        bool fitWindow;
        Action<Button> decorate=null!;
        public void Initialize(TMP_FontAsset? font,Action<Button> feedback,TextAsset? placements=null,bool fitWindow=false,
            Action<string>? report=null)
        {
            this.fitWindow=fitWindow;
            placementSource=placements;
            reportPortrait=report;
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
            TickPortraits(Time.unscaledTime);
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
        public void RememberViewports()
        {
            var offsets=ViewportOffsets.Offsets;
            if(offsets.Count>128)offsets.Clear();
            foreach(var (area,key,_) in viewports)
            {
                if(!area)continue;
                offsets[key]=area.content.rect.height<=area.viewport.rect.height+1?1:Mathf.Clamp01(area.verticalNormalizedPosition);
                area.StopMovement();
            }
            viewports.Clear();
        }
        void PlaceTag(Part p)
        {
            var r=At(p.Path);var text=At(p.Value);
            var title=text.GetComponent<TMP_Text>();
            // An inactive parent can defer TextMeshProUGUI.Awake. Measure in canvas units even then.
            title.isOrthographic=true;
            float room=Mathf.Max(1,p.Width-(p.Enabled?r.rect.width+8:0));
            float measured=title.font==null?title.fontSizeMax*title.text.Length:title.preferredWidth;
#if UNITY_EDITOR
            // The preview substitutes a local uGUI label for the game's font.
            if(!title.enabled&&text.GetComponentInChildren<Text>(true) is {} sample)
            {
                sample.text=title.text;
                measured=sample.preferredWidth;
            }
#endif
            float width=Mathf.Min(room,Mathf.Ceil(measured));
            float left=p.Jump?p.X+Mathf.Round((room-width)*.5f):p.X;
            text.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,p.Jump?width:room);
            text.anchoredPosition=new Vector2(left,text.anchoredPosition.y);
            r.anchoredPosition=new Vector2(left+width+8,Mathf.Round(text.anchoredPosition.y-
                (text.rect.height-r.rect.height)*.5f-title.fontSize*.14f));
        }
        public void Bind(IReadOnlyList<Part> parts,Func<string,Sprite?> palette,Func<string,Sprite?> resource,
            Func<string,PanelPose> portraits,Action<Button,string> input,Action<string,int>? seek=null,string stream="",
            Action<string,string>? change=null,Func<string,string?>? movieFile=null,Func<string,bool>? finished=null,Action<string>? previewed=null)
        {
            ++generation;
            pendingEdit=null;
            continuous=stream;
            RememberViewports();
            tags.Clear();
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
            foreach(var b in previous)
            {
                b.onClick.RemoveAllListeners();
                if(b.TryGetComponent<PanelPress>(out var guard))guard.Alternate=guard.Preview=null;
            }
            bound.Clear();
            activeRepeats.Clear();
            ClearPortraits();
            borders.Clear();density=0;
            // Material rows can repeat a slot that also receives a pose in this binding.
            // Clone before any template image or input handler is populated.
            foreach(var p in parts)
            {
                if(p.Type!=Kind.Repeat)continue;
                if(slots.TryGetValue(p.Path,out var existing)){activeRepeats.Add(existing);continue;}
                var source=At(p.Value);
                int separator=p.Path.LastIndexOf('/');
                var parent=separator<0?root:At(p.Path.Substring(0,separator));
                var copy=Instantiate(source,parent,false);
                copy.name=p.Path.Substring(separator+1);
                slots.Add(p.Path,copy);repeats.Add(copy);activeRepeats.Add(copy);
            }
            foreach(var r in repeats)if(!activeRepeats.Contains(r)&&r.gameObject.activeSelf)r.gameObject.SetActive(false);
            Part? view=null;
            RectTransform? focus=null;
            foreach(var p in parts)
            {
                if(p.Type==Kind.Shortcut)continue;
                if(p.Type==Kind.Scroll){view=p;continue;}
                var r=At(p.Path);
                switch(p.Type)
                {
                    case Kind.Focus:focus=r;break;
                    case Kind.Preview:
                        var preview=r.GetComponent<Button>();
                        if(!bound.Contains(preview))throw new InvalidOperationException("Preview requires an enabled button.");
                        int stamp=generation;
                        preview.GetComponent<PanelPress>().Preview=()=>{
                            if(stamp==generation&&preview.isActiveAndEnabled&&preview.IsInteractable())
                                previewed?.Invoke(p.Key);
                        };
                        break;
                    case Kind.Alternate:
                        var target=r.GetComponent<Button>();
                        if(!bound.Contains(target))throw new InvalidOperationException("Alternate action requires an enabled button.");
                        var alternate=target.GetComponent<PanelPress>();
                        int revision=generation;
                        alternate.Alternate=()=>{
                            if(revision==generation&&target.isActiveAndEnabled&&target.IsInteractable()&&alternate.Accept)
                                input(target,p.Key);
                        };
                        break;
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
                    case Kind.Effect:
                    case Kind.Text:
                        var label=r.GetComponent<TMP_Text>();
                        label.richText=p.Type==Kind.Effect;
                        label.text=!label.richText?p.Value:System.Text.RegularExpressions.Regex.Replace(
                            p.Value.Replace('<','＜').Replace('>','＞'),@"「[^」\n]+」|\d+(?:/\d+)?%?",m=>
                                m.Value[0]=='「'?"<nobr><color=#FFE29C>"+m.Value+"</color></nobr>":"<color=#97EDE9>"+m.Value+"</color>");
                        if(p.Color.Length>0)label.color=Tint(p.Color);
                        break;
                    case Kind.Viewport:
                        viewports.Add((r.GetComponent<ScrollRect>(),p.Path+"/"+p.Key,p.Y));
                        break;
                    case Kind.Slider:
                        var slider=r.GetComponent<Slider>();
                        if(!slider.TryGetComponent<PanelSeek>(out var range))range=slider.gameObject.AddComponent<PanelSeek>();
                        ranges.Add(range);
                        range.Bind(slider,p,stream,seek);
                        break;
                    case Kind.Tag:
                        r.gameObject.SetActive(p.Enabled);
                        tags.Add(p);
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
            foreach(var tag in tags)PlaceTag(tag);
            Resize();
            if(viewports.Count>0)Canvas.ForceUpdateCanvases();
            foreach(var (area,key,top) in viewports)
            {
                float room=Mathf.Max(1,area.content.rect.height-area.viewport.rect.height);
                PositionViewport(area,ViewportOffsets.Offsets.TryGetValue(key,out var offset)?offset:1-Math.Max(0,top)/room);
            }
            if(view.HasValue)BindScroll(view.Value);
            foreach(var b in previous)if(!bound.Contains(b))b.interactable=false;
            if(focus!=null&&focus.gameObject.activeInHierarchy&&EventSystem.current is {alreadySelecting:false} events)
                events.SetSelectedGameObject(focus.gameObject);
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
        // Map the entire single column into its viewport for navigation only. A fixed footer
        // must come after the last row, even when that row is currently clipped.
        public Vector3 NavigationCenter(RectTransform rect)
        {
            var center=rect.TransformPoint(rect.rect.center);
            foreach(var (area,_,_) in viewports)
            {
                var content=area.content;var viewport=area.viewport;
                if(rect.parent!=content||!area.vertical||rect.rect.width<content.rect.width*.5f||
                    content.rect.height<=viewport.rect.height+1)continue;
                var local=viewport.InverseTransformPoint(center);
                float t=Mathf.InverseLerp(content.rect.yMin,content.rect.yMax,content.InverseTransformPoint(center).y);
                local.y=Mathf.Lerp(viewport.rect.yMin,viewport.rect.yMax,t);
                return viewport.TransformPoint(local);
            }
            return center;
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
    internal sealed class PanelPress : MonoBehaviour, IPointerDownHandler,IPointerUpHandler,ISubmitHandler,IPointerClickHandler,IPointerEnterHandler,ISelectHandler,IDeselectHandler
    {
        internal int Generation;
        internal Action? Alternate,Preview;
        public void OnPointerEnter(PointerEventData data)=>Preview?.Invoke();
        public void OnSelect(BaseEventData data)
        {
            transform.Find("Focus")?.gameObject.SetActive(true);
            if(data is not PointerEventData)Preview?.Invoke();
        }
        public void OnDeselect(BaseEventData data)=>transform.Find("Focus")?.gameObject.SetActive(false);
        public void OnPointerClick(PointerEventData data)
        {
            if(data.button==PointerEventData.InputButton.Right)Alternate?.Invoke();
        }
        int down,up=-1;
        internal string Continuous="";
        string pressed="";
        internal bool Accept=>up!=Time.frameCount||Generation==down||pressed.Length>0&&pressed==Continuous;
        public void OnPointerDown(PointerEventData data){down=Generation;pressed=Continuous;}
        public void OnPointerUp(PointerEventData data)=>up=Time.frameCount;
        public void OnSubmit(BaseEventData data)=>up=-1;
    }
}
