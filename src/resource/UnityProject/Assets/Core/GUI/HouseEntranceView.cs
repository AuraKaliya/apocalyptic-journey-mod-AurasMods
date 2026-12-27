#nullable enable
using System;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // The native layers own parallax and mirror compression. This component owns only the local pose and hit area.
    public sealed class HouseEntranceView : Button, IInitializePotentialDragHandler, IBeginDragHandler, IDragHandler, IEndDragHandler
    {
        HouseEntrance spec=null!;
        RectTransform root=null!,hint=null!;
        HouseFrame pose=null!;
        HouseFrame? mirror;
        RectTransform? shade,halo;
        GameObject dragSurface=null!;
        Action activate=null!;
        PointerEventData? press;
        bool hovering,focused,dragged,ready;
        float x,start,target,elapsed,wait,clock,bodyHeight;
        int direction=-1;
        bool moving,landHere;
        public bool KeyboardActivation {get;private set;}
        public float FootX=>x;
        public static HouseEntranceView PlaceGate(Transform layer,GameObject scene,TMP_FontAsset? font,string title,Action click)
        {
            // Keep the caption above the native character and vegetation on the near bank.
            var hit=TravelSurface.Box(layer,"Aura.WorldGate",0,155,210,290);
            var gate=hit.gameObject.AddComponent<HouseEntranceView>();
            gate.MountGate(scene,font,title,click);
            return gate;
        }
        private void MountGate(GameObject scene,TMP_FontAsset? font,string title,Action click)
        {
            dragSurface=scene;
            ready=true;
            var face=gameObject.AddComponent<Image>();
            face.color=Color.clear;targetGraphic=face;transition=Transition.None;
            var plaque=TravelSurface.Box(transform,"Destination",0,-101,201,54);
            var frame=SceneSurface.Frame(plaque,SceneFrame.Kind.Button);
            frame.Track(this);
            TravelSurface.Label(plaque,font,title,28);
            onClick.AddListener(()=>{if(ready&&interactable&&!dragged)click();});
        }
        public bool Selected=>hovering||focused||press!=null;
        public bool Walking=>spec!=null&&spec.Anchor==HouseAnchor.Shore;
        public void Mount(HouseEntrance entry,Texture2D atlas,Image? reflection,GameObject scene,string title,
            TMP_FontAsset? font,Action click)
        {
            spec=entry;dragSurface=scene;activate=click;
            int rows=entry.Frames/entry.Columns;
            if(atlas.width%entry.Columns!=0||atlas.height%rows!=0)throw new ArgumentException("Invalid house atlas "+entry.Atlas);
            bodyHeight=entry.Width*(float)(atlas.height/rows)/(atlas.width/entry.Columns);
            root=(RectTransform)transform;
            root.anchorMin=root.anchorMax=new Vector2(.5f,.5f);
            root.pivot=new Vector2(.5f,0);
            root.sizeDelta=new Vector2(entry.Width,bodyHeight);
            transition=Transition.None;
            var hit=gameObject.AddComponent<Image>();hit.color=Color.clear;targetGraphic=hit;
            if(Walking)
            {
                shade=SceneSurface.Child(root,"FootShadow");
                shade.anchorMin=shade.anchorMax=new Vector2(.5f,0);
                var shadow=shade.gameObject.AddComponent<HouseAura>();
                shadow.raycastTarget=false;shadow.color=new Color32(8,5,32,195);
                halo=SceneSurface.Child(root,"Moonlight");
                halo.anchorMin=halo.anchorMax=new Vector2(.5f,0);
                halo.sizeDelta=new Vector2(spec.Width*1.42f,bodyHeight*1.3f);
                var aura=halo.gameObject.AddComponent<HouseAura>();
                aura.raycastTarget=false;aura.color=new Color32(111,197,255,85);
            }
            HouseFrame Create(Transform parent,string name)
            {
                var rect=SceneSurface.Child(parent,name);
                rect.pivot=new Vector2(.5f,0);
                rect.sizeDelta=root.sizeDelta;
                var image=rect.gameObject.AddComponent<HouseFrame>();
                image.texture=atlas;image.raycastTarget=false;
                return image;
            }
            pose=Create(root,"Pose");
            pose.rectTransform.anchorMin=pose.rectTransform.anchorMax=new Vector2(.5f,0);
            if(reflection!=null)
            {
                mirror=Create(reflection.transform,name+".Reflection");
                mirror.color=reflection.color;mirror.material=reflection.material;
            }
            hintPlate=SceneSurface.Child(root,"Plate");
            hintPlate.anchorMin=hintPlate.anchorMax=new Vector2(.5f,0);
            hintPlate.gameObject.AddComponent<HouseCaption>().raycastTarget=false;
            hint=SceneSurface.Child(root,"Caption");
            hint.anchorMin=hint.anchorMax=new Vector2(.5f,0);
            hint.sizeDelta=new Vector2(166,42);
            var label=hint.gameObject.AddComponent<TextMeshProUGUI>();
            if(font!=null)label.font=font;
            label.text=title;label.fontSize=27;label.fontStyle=FontStyles.Bold;label.richText=false;
            label.color=new Color32(255,234,176,255);label.alignment=TextAlignmentOptions.Center;label.raycastTarget=false;
            hintPlate.sizeDelta=hint.sizeDelta;
            hint.gameObject.SetActive(false);hintPlate.gameObject.SetActive(false);
            x=Walking?spec.Right-Margin:spec.Right;
            wait=.65f;ready=true;
            onClick.AddListener(()=>{if(ready&&interactable&&!dragged)activate();});
            Advance(0,false,true);
        }
        RectTransform hintPlate=null!;
        float Margin=>spec.Width*.59f+4;
        public void Advance(float dt,bool dialogue,bool input,float boundary=float.PositiveInfinity)
        {
            if(!ready||spec==null)return;
            bool visible=!dialogue||!Walking;
            if(gameObject.activeSelf!=visible)gameObject.SetActive(visible);
            if(mirror!=null&&mirror.gameObject.activeSelf!=visible)mirror.gameObject.SetActive(visible);
            if(!visible)return;
            bool allow=input&&!dialogue;
            if(interactable!=allow||targetGraphic.raycastTarget!=allow)
            {
                interactable=allow;targetGraphic.raycastTarget=allow;
                if(!allow)ResetPointer();
            }
            bool hold=Selected&&allow;
            if(!allow)dt=0;
            clock=(clock+dt)%(spec.FrameMilliseconds*spec.Frames*.001f);
            float altitude=0,squash=0,sway=0;
            if(Walking)
            {
                float min=spec.Left+Margin;
                float max=Mathf.Max(min,Mathf.Min(spec.Right,boundary)-Margin);
                if(x>max||moving&&target>max)
                {
                    x=Mathf.Min(x,max);moving=false;wait=.25f;direction=-1;
                }
                if(!moving&&!hold&&(wait-=dt)<=0&&max-min>4)
                {
                    if(x<=min+1)direction=1;
                    if(x>=max-1)direction=-1;
                    float edge=direction>0?max:min;
                    int steps=Mathf.Max(1,Mathf.RoundToInt(Mathf.Abs(edge-x)/122f));
                    start=x;target=Mathf.Lerp(x,edge,1f/steps);
                    elapsed=0;moving=true;landHere=false;
                }
                if(moving)
                {
                    if(hold)landHere=true;
                    elapsed+=dt;
                    // Compress, push off, drift ballistically, then settle with a smaller rebound.
                    float t=Mathf.Clamp01((elapsed-.15f)/.51f);
                    if(!landHere)x=Mathf.Lerp(start,target,t);
                    altitude=4*t*(1-t)*Mathf.Min(57,Mathf.Abs(target-start)*.59f);
                    sway=direction*Mathf.Sin(Mathf.PI*t)*.058f;
                    if(elapsed<.15f)squash=.22f*Mathf.Sin(elapsed*Mathf.PI/.15f);
                    else if(elapsed<.66f)squash=-.16f*Mathf.Sin(t*Mathf.PI)*Mathf.Cos(t*Mathf.PI*2);
                    else if(elapsed<.86f)
                    {
                        float land=(elapsed-.66f)/.2f;
                        squash=.38f*Mathf.Sin(land*Mathf.PI*2)*(1-land);
                    }
                    else{moving=false;wait=x<=min+1||x>=max-1?.78f:.14f;}
                }
                if(shade!=null)shade.sizeDelta=new Vector2(spec.Width*(.64f-altitude*.0033f),12-altitude*.08f);
            }
            if(halo!=null)halo.anchoredPosition=new Vector2(0,bodyHeight*.48f+altitude);
            root.anchoredPosition=new Vector2(x,spec.Bottom);
            int frame=Mathf.Min(spec.Frames-1,(int)(clock*1000/spec.FrameMilliseconds));
            int rows=spec.Frames/spec.Columns;
            var uv=new Rect((float)(frame%spec.Columns)/spec.Columns,1-(float)(1+frame/spec.Columns)/rows,1f/spec.Columns,1f/rows);
            pose.Set(uv,new Vector2(0,altitude),squash,sway,direction);
            if(mirror!=null)mirror.Set(uv,root.anchoredPosition+Vector2.up*altitude,squash,sway,direction);
            // Keep a continuous target down to the ground while the body moves through the arc.
            targetGraphic.raycastPadding=new Vector4(0,-5,0,-altitude-5);
            if(hint.gameObject.activeSelf!=hold){hint.gameObject.SetActive(hold);hintPlate.gameObject.SetActive(hold);}
            if(hold)hintPlate.anchoredPosition=hint.anchoredPosition=new Vector2(0,bodyHeight+altitude+36);
        }

        public override void OnPointerEnter(PointerEventData e){base.OnPointerEnter(e);hovering=interactable;}
        public override void OnPointerExit(PointerEventData e){base.OnPointerExit(e);hovering=false;}
        public override void OnSelect(BaseEventData e){base.OnSelect(e);focused=e is not PointerEventData;}
        public override void OnDeselect(BaseEventData e){base.OnDeselect(e);focused=false;}
        public override void OnPointerDown(PointerEventData e)
        {
            if(!ready||!IsInteractable()||press!=null||e.button!=PointerEventData.InputButton.Left)return;
            press=e;dragged=false;KeyboardActivation=false;base.OnPointerDown(e);
            if(dragSurface!=null)ExecuteEvents.Execute(dragSurface,e,ExecuteEvents.pointerDownHandler);
        }
        public void OnInitializePotentialDrag(PointerEventData e)
        {
            if(press==e&&dragSurface!=null)ExecuteEvents.Execute(dragSurface,e,ExecuteEvents.initializePotentialDrag);
        }
        public void OnBeginDrag(PointerEventData e)
        {
            if(press!=e)return;
            dragged=true;e.eligibleForClick=false;
            if(dragSurface!=null)ExecuteEvents.Execute(dragSurface,e,ExecuteEvents.beginDragHandler);
        }
        public void OnDrag(PointerEventData e)
        {
            if(press==e&&dragged&&dragSurface!=null)ExecuteEvents.Execute(dragSurface,e,ExecuteEvents.dragHandler);
        }
        public void OnEndDrag(PointerEventData e)
        {
            if(dragged&&dragSurface!=null)ExecuteEvents.Execute(dragSurface,e,ExecuteEvents.endDragHandler);
        }
        public override void OnPointerUp(PointerEventData e)
        {
            if(press!=e)return;
            press=null;
            if(dragSurface!=null)ExecuteEvents.Execute(dragSurface,e,ExecuteEvents.pointerUpHandler);
            base.OnPointerUp(e);
        }
        public override void OnSubmit(BaseEventData e)
        {
            if(ready&&IsInteractable()&&press==null){dragged=false;KeyboardActivation=true;onClick.Invoke();}
        }
        void ResetPointer()
        {
            if(press!=null){press.eligibleForClick=false;OnPointerUp(press);}
            hovering=focused=false;dragged=true;
        }
        protected override void OnDisable(){ResetPointer();base.OnDisable();}
        public void Retire()
        {
            ready=false;
            gameObject.SetActive(false);
            if(mirror!=null){mirror.gameObject.SetActive(false);Destroy(mirror.gameObject);}
            Destroy(gameObject);
        }
    }

    // Stop blank paper and the full-screen dimmer from starting a drag on the grove above them.
    public sealed class HouseBookShield : MonoBehaviour,IPointerDownHandler,IDragHandler
    {
        public void OnPointerDown(PointerEventData e) { }
        public void OnDrag(PointerEventData e) { }
    }

    // Stretch the lower body most and let the hat follow with less distortion.
    internal sealed class HouseFrame : RawImage
    {
        float compression,lean;
        public void Set(Rect uv,Vector2 at,float squash,float sway,int direction)
        {
            uvRect=uv;rectTransform.anchoredPosition=at;
            rectTransform.localScale=new Vector3(-direction,1,1);
            if(Mathf.Approximately(compression,squash)&&Mathf.Approximately(lean,sway))return;
            compression=squash;lean=sway;SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var box=rectTransform.rect;
            for(int i=0;i<=8;i++)
            {
                float t=i/8f;
                float body=1-Mathf.SmoothStep(0,1,Mathf.Clamp01((t-.23f)*3));
                float r=box.width*.5f*(1+compression*(.22f+.51f*body));
                float center=lean*box.width*t*t*rectTransform.localScale.x;
                float y=box.height*(t-compression*Mathf.Min(t,.48f));
                float v=uvRect.y+uvRect.height*t;
                mesh.AddVert(new Vector3(center-r,y,0),color,new Vector2(uvRect.xMin,v));
                mesh.AddVert(new Vector3(center+r,y,0),color,new Vector2(uvRect.xMax,v));
                if(i==0)continue;
                int n=2*i;mesh.AddTriangle(n-2,n,n+1);mesh.AddTriangle(n+1,n-1,n-2);
            }
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class HouseCaption : MaskableGraphic
    {
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var r=rectTransform.rect;
            void Quad(float x,float y,float w,float h,Color32 tint)
            {
                int n=mesh.currentVertCount;
                mesh.AddVert(new Vector3(x,y),tint,Vector2.zero);
                mesh.AddVert(new Vector3(x,y+h),tint,Vector2.zero);
                mesh.AddVert(new Vector3(x+w,y+h),tint,Vector2.zero);
                mesh.AddVert(new Vector3(x+w,y),tint,Vector2.zero);
                mesh.AddTriangle(n,n+1,n+2);mesh.AddTriangle(n+2,n+3,n);
            }
            var gold=new Color32(255,222,143,255);var navy=new Color32(9,11,46,241);
            Quad(r.xMin,r.yMin,r.width,r.height,navy);
            Quad(r.xMin+5,r.yMin,r.width-10,2,gold);Quad(r.xMin+5,r.yMax-2,r.width-10,2,gold);
            foreach(float edge in new[]{r.xMin,r.xMax-2})
            {
                Quad(edge,r.yMin+5,2,32,gold);
                Quad(edge-2,-2,6,4,gold);Quad(edge,-5,2,10,gold);
            }
            for(int i=0;i<4;i++)Quad(i*2-8,r.yMin-i*2-2,16-i*4,2,gold);
        }
    }

    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class HouseAura : MaskableGraphic
    {
        internal bool PreserveHue;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();var r=rectTransform.rect;
            mesh.AddVert(Vector3.zero,color,Vector2.zero);
            var edge=PreserveHue?new Color(color.r,color.g,color.b,0):Color.clear;
            for(int i=0;i<=24;i++)
            {
                float a=i*Mathf.PI/12;
                mesh.AddVert(new Vector3(Mathf.Cos(a)*r.width*.5f,Mathf.Sin(a)*r.height*.5f,0),edge,Vector2.zero);
                if(i!=0)mesh.AddTriangle(0,i+1,i);
            }
        }
    }
}
