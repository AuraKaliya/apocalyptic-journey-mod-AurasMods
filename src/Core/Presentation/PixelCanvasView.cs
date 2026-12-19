using System;
using System.Linq;
using Aura.Core.Api.Presentation;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    internal static class PixelTexture
    {
        internal static Texture2D Create(int width, int height, byte[] rgba)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point };
            Upload(texture,rgba);
            return texture;
        }
        internal static void Upload(Texture2D texture,byte[] rgba)
        {
            var bottomUp = new byte[rgba.Length];
            int stride = texture.width * 4;
            for (int y = 0; y < texture.height; y++) Buffer.BlockCopy(rgba, y * stride, bottomUp, (texture.height - 1 - y) * stride, stride);
            texture.LoadRawTextureData(bottomUp); texture.Apply();
        }
    }

    [ExecuteAlways]
    internal sealed partial class PixelCanvasView : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        private Texture2D texture = null!;
        private Color32 color;
        private Action<string>? changed;
        private readonly PixelStroke stroke = new();
        private Action<int,int> paintPixel=null!;
        // The currently painted texture can include a stroke that did not survive a failed checkpoint.
        private byte[]? visibleInk;
        private PixelCanvasViewport? cameraState;
        private RectTransform image = null!;
        private PixelGrid grid = null!;
        private RawImage backdrop = null!;
        private Texture2D? tiles;
        private PixelCanvas source = null!;
        private int pointer = int.MinValue;
        private bool panning;
        private Vector2 panStart, cameraStart, fit;
        private Func<bool>? inFront;
        private PixelOverlay? overlay;
        private bool Active=>isActiveAndEnabled&&changed!=null&&(inFront==null||inFront());

        internal bool CanRebind(PixelCanvas next,bool editable)=>
            (changed!=null)==editable&&source.Width==next.Width&&source.Height==next.Height&&
            ReferenceEquals(source.Viewport,next.Viewport)&&(source.Crop==null)==(next.Crop==null)&&
            (source.Gesture==PixelCanvasGesture.Palette)==(next.Gesture==PixelCanvasGesture.Palette);

        internal void Rebind(PixelCanvas canvas)
        {
            Cancel();
            if(texture!=null&&!(visibleInk??source.Rgba).SequenceEqual(canvas.Rgba))
            {
                var pixels=canvas.Rgba.ToArray();
                PixelTexture.Upload(texture,pixels);
                if(visibleInk!=null)visibleInk=pixels;
            }
            source=canvas;
            color=Ink(canvas.BrushRgba);
            if(overlay!=null)overlay.Set(canvas);
            if(grid){grid.Selection=canvas.Selection;grid.SetVerticesDirty();}
            if(cameraState!=null)Fit();
        }

        private static Color32 Ink(uint v)=>new((byte)(v>>24),(byte)(v>>16),(byte)(v>>8),(byte)v);

        internal void Bind(PixelCanvas canvas, bool editable, Action<string> changed,Func<bool>? inFront=null)
        {
            this.changed = editable ? changed : null;
            this.inFront=inFront;
            source = canvas;
            color=Ink(canvas.BrushRgba);
            if(canvas.Gesture==PixelCanvasGesture.Palette)
            {
                image=(RectTransform)transform;
                if(!TryGetComponent<CanvasRenderer>(out _))gameObject.AddComponent<CanvasRenderer>();
                overlay=gameObject.AddComponent<PixelOverlay>();
                overlay.raycastTarget=editable;
                overlay.Set(canvas);
                return;
            }
            var initial=canvas.Rgba.ToArray();
            texture = PixelTexture.Create(canvas.Width, canvas.Height, initial);
            if(editable&&canvas.Viewport!=null)visibleInk=initial;
            paintPixel=(x,y)=>
            {
                texture.SetPixel(x,texture.height-1-y,color);
                if(visibleInk==null)return;
                int i=(y*texture.width+x)*4;
                visibleInk[i]=color.r;visibleInk[i+1]=color.g;
                visibleInk[i+2]=color.b;visibleInk[i+3]=color.a;
            };
            cameraState=canvas.Viewport;
            if(cameraState==null)
            {
                image=(RectTransform)transform;
                var raw=gameObject.AddComponent<RawImage>();raw.texture=texture;raw.raycastTarget=editable;
                if(canvas.Crop!=null)
                {
                    texture.filterMode=FilterMode.Bilinear;texture.wrapMode=TextureWrapMode.Clamp;
                    overlay=Child("CropMask",image).gameObject.AddComponent<PixelOverlay>();
                    overlay.raycastTarget=false;
                    overlay.Set(canvas);
                    gameObject.AddComponent<PixelCropWheel>().Wheel=CropWheel;
                }
                return;
            }
            // The board handles scrolling only when opted in. Swatches and ordinary pixel views
            // still hand the wheel to their surrounding scroll area.
            if(GetComponent<CanvasRenderer>()==null)gameObject.AddComponent<CanvasRenderer>();
            var board=gameObject.AddComponent<PixelBoardInput>();
            board.raycastTarget=editable;board.color=new Color(.043f,.037f,.117f);
            board.Wheel=OnWheel;
            gameObject.AddComponent<RectMask2D>();
            image=Child("Transparency",transform);
            image.anchorMin=image.anchorMax=image.pivot=new Vector2(.5f,.5f);
            tiles=new Texture2D(2,2,TextureFormat.RGBA32,false){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Repeat};
            var light=new Color32(45,38,58,255);var dark=new Color32(32,27,45,255);
            tiles.SetPixels32(new[]{light,dark,dark,light});tiles.Apply(false,true);
            backdrop=image.gameObject.AddComponent<RawImage>();backdrop.raycastTarget=false;backdrop.texture=tiles;
            texture.wrapMode=TextureWrapMode.Clamp;
            var pixels=Child("Artwork",image).gameObject.AddComponent<RawImage>();
            pixels.raycastTarget=false;pixels.texture=texture;
            grid=Child("PixelGrid",image).gameObject.AddComponent<PixelGrid>();
            grid.raycastTarget=false;grid.Columns=canvas.Width;grid.Rows=canvas.Height;grid.Selection=canvas.Selection;
            CreateReadout();
            Fit();
        }
        private static RectTransform Child(string name,Transform parent)
        {
            var child=new GameObject(name,typeof(RectTransform),typeof(CanvasRenderer));
            var rect=(RectTransform)child.transform;rect.SetParent(parent,false);
            rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;
            return rect;
        }
        private void OnRectTransformDimensionsChange()
        {
            if(cameraState==null||grid==null)return;
            Cancel();
            Fit();
        }
        private void Fit()
        {
            if(cameraState==null)return;
            var size=((RectTransform)transform).rect.size;
            var pixels=new Vector2(texture.width,texture.height);
            // Keep an edge visible at the fitted zoom, even under a non-square layout.
            float device=grid.canvas!=null?Math.Max(.01f,grid.canvas.scaleFactor):1;
            float unit=Math.Max(1,Mathf.Floor(device*Math.Min(Math.Max(1,size.x-24)/pixels.x,Math.Max(1,size.y-24)/pixels.y)));
            float displayUnit=Math.Max(1,Mathf.Round(unit*(float)cameraState.Zoom));
            zoomPercent=(int)(displayUnit*100);SetReadout();
            fit=pixels*(unit/device);
            image.sizeDelta=pixels*(displayUnit/device);
            image.anchoredPosition=new Vector2((float)cameraState.PanX*fit.x,(float)cameraState.PanY*fit.y);
            backdrop.uvRect=new Rect(Vector2.zero,image.sizeDelta/16);
            grid.Visible=cameraState.ShowGrid;
            grid.SetVerticesDirty();
        }
        private bool Local(PointerEventData e,out Vector2 at)
        {
            var rect=(RectTransform)transform;
            bool success=RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,e.position,
                e.pressEventCamera??e.enterEventCamera,out at);
            at-=rect.rect.center;
            return success && rect.rect.width>0 && rect.rect.height>0;
        }
        private void OnWheel(PointerEventData e)
        {
            if(cameraState==null||!Active||pointer!=int.MinValue ||
                Math.Abs(e.scrollDelta.y)<.001f||!Local(e,out var at))return;
            var before=image.sizeDelta;var position=image.anchoredPosition;
            cameraState.ZoomBy(e.scrollDelta.y>0?1:-1);
            Fit();
            float ratio=image.sizeDelta.x/before.x;
            var anchor=at-(at-position)*ratio;
            cameraState.Restore(cameraState.Zoom,anchor.x/fit.x,anchor.y/fit.y);
            Fit();e.Use();
        }
        public void OnPointerDown(PointerEventData e)
        {
            if(!Active||pointer!=int.MinValue)return;
            if(source.Crop!=null)
            {
                if(e.button!=PointerEventData.InputButton.Left||!Local(e,out panStart))return;
                pointer=e.pointerId;
                e.Use();return;
            }
            if(cameraState!=null)
            {
                if(!Local(e,out panStart))return;
                panning=e.button==PointerEventData.InputButton.Middle ||
                    e.button==PointerEventData.InputButton.Left && (source.Gesture==PixelCanvasGesture.Pan||Space);
                if(panning)
                {
                    cameraStart=image.anchoredPosition;pointer=e.pointerId;e.Use();return;
                }
            }
            if(e.button!=PointerEventData.InputButton.Left)return;
            Paint(e);
            if(stroke.Started)pointer=e.pointerId;
        }
        public void OnDrag(PointerEventData e)
        {
            if(e.pointerId!=pointer)return;
            if(!Active){Cancel();return;}
            if(source.Crop!=null){CropDrag(e,false);return;}
            if(!panning){Paint(e);return;}
            if(cameraState==null||!Local(e,out var at))return;
            var offset=cameraStart+(at-panStart);
            cameraState.Restore(cameraState.Zoom,offset.x/fit.x,offset.y/fit.y);
            image.anchoredPosition=new Vector2((float)cameraState.PanX*fit.x,(float)cameraState.PanY*fit.y);
            e.Use();
        }
        public void OnPointerUp(PointerEventData e)
        {
            if(e.pointerId!=pointer)return;
            if(!Active){Cancel();return;}
            if(source.Crop!=null){CropDrag(e,true);return;}
            if(panning){OnDrag(e);ResetPointer();return;}
            Paint(e);
            string? result=stroke.Complete(source);
            ResetPointer();
            if(result!=null)changed?.Invoke(result);
        }
        private void ResetPointer()
        {
            stroke.Clear();
            pointer=int.MinValue;panning=false;
        }
        internal bool CancelActiveGesture()
        {
            if(pointer==int.MinValue||!isActiveAndEnabled)return false;
            if(panning&&cameraState!=null)
            {
                cameraState.Restore(cameraState.Zoom,cameraStart.x/fit.x,cameraStart.y/fit.y);
                Fit();
            }
            Cancel();
            return true;
        }
        private void Cancel()
        {
            if(pointer!=int.MinValue&&overlay!=null&&source.Crop!=null)overlay.Set(source);
            if(stroke.Started&&source.Gesture==PixelCanvasGesture.Brush&&texture!=null)
            {
                var pixels=source.Rgba.ToArray();
                PixelTexture.Upload(texture,pixels);
                if(visibleInk!=null)visibleInk=pixels;
            }
            ResetPointer();
        }
        private void OnDisable()=>Cancel();
        private void OnApplicationFocus(bool focus){if(!focus)Cancel();}
        private void Paint(PointerEventData e)
        {
            if (changed == null) return;
            var rect = image;
            if (cameraState!=null&&!RectTransformUtility.RectangleContainsScreenPoint((RectTransform)transform,e.position,e.pressEventCamera) ||
                !RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, e.position, e.pressEventCamera, out var p) || !rect.rect.Contains(p))
            {stroke.Leave(source.Gesture);return;}
            if(stroke.Add(source,(p.x-rect.rect.xMin)/rect.rect.width,(rect.rect.yMax-p.y)/rect.rect.height,paintPixel))
                texture.Apply(false);
        }
        private void OnDestroy()
        {
            changed=null;
            if(texture!=null){if(Application.isPlaying)Destroy(texture);else DestroyImmediate(texture);}
            if(tiles!=null){if(Application.isPlaying)Destroy(tiles);else DestroyImmediate(tiles);}
        }
    }

    internal sealed class PixelBoardInput : Image, IScrollHandler, IInitializePotentialDragHandler
    {
        internal Action<PointerEventData>? Wheel;
        public void OnScroll(PointerEventData e)=>Wheel?.Invoke(e);
        public void OnInitializePotentialDrag(PointerEventData e)=>e.useDragThreshold=false;
    }

    // One mesh for both axes. Coarsen on small displays, returning to single cells as soon as
    // they fit. A line is always at least one physical pixel, independent of canvas scaling.
    internal sealed class PixelGrid : MaskableGraphic
    {
        internal int Columns,Rows;
        internal bool Visible;
        internal System.Collections.Generic.IReadOnlyList<int>? Selection;
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var r=rectTransform.rect;
            if(Columns<=0||Rows<=0||r.width<=0||r.height<=0)return;
            float scale=canvas!=null?Math.Max(.01f,canvas.scaleFactor):1;
            float edge=1.12f/scale;
            void Quad(float x,float y,float w,float h,Color32 tint)
            {
                int first=mesh.currentVertCount;
                mesh.AddVert(new Vector3(x,y),tint,Vector2.zero);
                mesh.AddVert(new Vector3(x,y+h),tint,Vector2.zero);
                mesh.AddVert(new Vector3(x+w,y+h),tint,Vector2.zero);
                mesh.AddVert(new Vector3(x+w,y),tint,Vector2.zero);
                mesh.AddTriangle(first,first+1,first+2);mesh.AddTriangle(first,first+2,first+3);
            }
            if(Visible)
            {
                float dx=r.width/Columns,dy=r.height/Rows;
                int step=1;
                while(step<Math.Max(Columns,Rows) && Math.Min(dx,dy)*step*scale<4.5f)step*=2;
                Color32 Tone(int i)=>new(196,181,214,(byte)(i%(step*8)==0?72:38));
                for(int i=step;i<Columns;i+=step)Quad(r.xMin+dx*i-edge*.5f,r.yMin,edge,r.height,Tone(i));
                for(int i=step;i<Rows;i+=step)Quad(r.xMin,r.yMin+dy*i-edge*.5f,r.width,edge,Tone(i));
            }
            var border=new Color32(201,174,130,210);
            Quad(r.xMin-edge,r.yMin-edge,r.width+2*edge,edge,border);
            Quad(r.xMin-edge,r.yMax,r.width+2*edge,edge,border);
            Quad(r.xMin-edge,r.yMin,edge,r.height,border);
            Quad(r.xMax,r.yMin,edge,r.height,border);
            if(Selection is {Count:4} box)
            {
                var ink=new Color32(255,222,112,245);
                float x=r.xMin+r.width*box[0]/Columns,y=r.yMax-r.height*(box[3]+1)/Rows;
                float w=r.width*(box[2]-box[0]+1)/Columns,h=r.height*(box[3]-box[1]+1)/Rows;
                Quad(x,y-edge,w,2*edge,ink);Quad(x,y+h-edge,w,2*edge,ink);
                Quad(x-edge,y,2*edge,h,ink);Quad(x+w-edge,y,2*edge,h,ink);
            }
        }
    }
}
