using System;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class PixelCanvasView : IPointerMoveHandler,IPointerExitHandler
{
    private TMP_Text? readout;
    private int column=-1,row=-1,zoomPercent;

    private void SetReadout()
    {
        if(readout==null)return;
        if(column<0)readout.SetText("{0}%",zoomPercent);
        else readout.SetText("{0}%     X {1}   Y {2}",zoomPercent,column,row);
    }

    private void CreateReadout()
    {
        var font=GetComponentInParent<Canvas>()?.GetComponentInChildren<TMP_Text>(true)?.font;
        if(font==null)return;
        var rect=Child("CanvasPosition",transform);
        rect.anchorMin=rect.anchorMax=rect.pivot=Vector2.zero;
        rect.anchoredPosition=new Vector2(4,3);
        rect.sizeDelta=new Vector2(206,24);
        var well=rect.gameObject.AddComponent<Image>();
        well.color=new Color32(15,13,41,235);well.raycastTarget=false;
        var number=Child("Position",rect).gameObject.AddComponent<TextMeshProUGUI>();
        number.font=font;number.fontSize=16;number.color=new Color32(222,214,232,255);
        number.alignment=TextAlignmentOptions.MidlineLeft;
        number.margin=new Vector4(6,0,0,0);
        number.raycastTarget=false;
        readout=number;
        SetReadout();
    }

    public void OnPointerExit(PointerEventData e)
    {
        if(column!=-1){column=-1;SetReadout();}
    }
    public void OnPointerMove(PointerEventData e)
    {
        if(cameraState==null||readout==null||!Active)return;
        if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(image,e.position,
            e.pressEventCamera??e.enterEventCamera,out var point)||!image.rect.Contains(point))
        {OnPointerExit(e);return;}
        int x=Mathf.Clamp((int)((point.x-image.rect.xMin)/image.rect.width*source.Width),0,source.Width-1);
        int y=Mathf.Clamp((int)((image.rect.yMax-point.y)/image.rect.height*source.Height),0,source.Height-1);
        if(column==x&&row==y)return;
        column=x;row=y;SetReadout();
    }

    private bool Space=>Application.isEditor?Input.GetKey(KeyCode.Space):PlayerKey(KeyCode.Space,true);
    private static bool PlayerKey(KeyCode key,bool held)
    {
        var k=Keyboard.current;
        if(k==null)return false;
        var button=key switch
        {
            KeyCode.LeftControl=>k.ctrlKey, KeyCode.LeftAlt=>k.altKey, KeyCode.Space=>k.spaceKey,
            KeyCode.B=>k.bKey,KeyCode.E=>k.eKey,KeyCode.G=>k.gKey,KeyCode.I=>k.iKey,
            KeyCode.Y=>k.yKey,KeyCode.Z=>k.zKey,_=>null
        };
        return button!=null&&(held?button.isPressed:button.wasPressedThisFrame);
    }
    private void Update()
    {
        if(!Application.isPlaying||cameraState==null||changed==null)return;
        if(!Active){if(pointer!=int.MinValue)Cancel();return;}
        if(pointer!=int.MinValue)return;
        static bool Press(KeyCode key)=>Application.isEditor?Input.GetKeyDown(key):PlayerKey(key,false);
        if(Application.isEditor?(Input.GetKey(KeyCode.LeftAlt)||Input.GetKey(KeyCode.RightAlt)):PlayerKey(KeyCode.LeftAlt,true))return;
        bool control=Application.isEditor?Input.GetKey(KeyCode.LeftControl)||Input.GetKey(KeyCode.RightControl):PlayerKey(KeyCode.LeftControl,true);
        var key=control?Press(KeyCode.Z)?"@WorkUndo":Press(KeyCode.Y)?"@WorkRedo":null:
            Press(KeyCode.B)?"@Pencil":Press(KeyCode.E)?"@Erase":Press(KeyCode.G)?"@Flood":Press(KeyCode.I)?"@Picker":null;
        if(key==null)return;
        var selected=EventSystem.current?.currentSelectedGameObject;
        if(selected!=null&&(selected.GetComponentInParent<TMP_InputField>()?.isFocused==true||
            selected.GetComponentInParent<InputField>()?.isFocused==true))return;
        changed.Invoke(key);
    }

    private void CropWheel(PointerEventData e)
    {
        if(!Active||pointer!=int.MinValue||Math.Abs(e.scrollDelta.y)<.001f)return;
        e.Use();
        changed?.Invoke(e.scrollDelta.y>0?"@ZoomIn":"@ZoomOut");
    }
    private void CropDrag(PointerEventData e,bool release)
    {
        if(!Local(e,out var point)||source.Crop is not {} crop){Cancel();return;}
        // Moving the source right reveals the area on its left. Offsets are measured in output cells.
        var delta=point-panStart;
        int dx=(int)Math.Round(delta.x/image.rect.width*crop.Size/crop.Width);
        int dy=(int)Math.Round(-delta.y/image.rect.height*crop.Size/crop.Height);
        e.Use();
        if(!release){overlay!.Set(source,dx,dy);return;}
        ResetPointer();
        if(dx==0&&dy==0){overlay!.Set(source);return;}
        changed?.Invoke(dx+","+dy);
    }
}

internal sealed class PixelCropWheel : MonoBehaviour, IScrollHandler,IInitializePotentialDragHandler
{
    internal Action<PointerEventData>? Wheel;
    public void OnScroll(PointerEventData e)=>Wheel?.Invoke(e);
    public void OnInitializePotentialDrag(PointerEventData e)=>e.useDragThreshold=false;
}

// One overlay mesh owns the palette wells or the crop guides. These decorations never enter the pixel frame.
internal sealed class PixelOverlay : MaskableGraphic
{
    private PixelCanvas source=null!;
    private int offsetX,offsetY;
    internal void Set(PixelCanvas value,int x=0,int y=0)
    {
        source=value;offsetX=x;offsetY=y;SetVerticesDirty();
    }
    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var r=rectTransform.rect;
        if(source==null||r.width<=0||r.height<=0)return;
        void Quad(float x,float y,float w,float h,Color32 tint)
        {
            if(w<=0||h<=0)return;
            int first=mesh.currentVertCount;
            mesh.AddVert(new Vector3(x,y),tint,Vector2.zero);
            mesh.AddVert(new Vector3(x,y+h),tint,Vector2.zero);
            mesh.AddVert(new Vector3(x+w,y+h),tint,Vector2.zero);
            mesh.AddVert(new Vector3(x+w,y),tint,Vector2.zero);
            mesh.AddTriangle(first,first+1,first+2);mesh.AddTriangle(first,first+2,first+3);
        }
        if(source.Crop is {} mask)
        {
            float width=(float)mask.Width*r.width,height=(float)mask.Height*r.height;
            var x=r.xMin+(float)Math.Clamp(mask.Left-offsetX*mask.Width/mask.Size,0,1-mask.Width)*r.width;
            var y=r.yMax-(float)Math.Clamp(mask.Top-offsetY*mask.Height/mask.Size,0,1-mask.Height)*r.height-height;
            var shade=new Color32(5,4,24,153);
            Quad(r.xMin,r.yMin,x-r.xMin,r.height,shade);
            Quad(x+width,r.yMin,r.xMax-x-width,r.height,shade);
            Quad(x,r.yMin,width,y-r.yMin,shade);
            Quad(x,y+height,width,r.yMax-y-height,shade);
            for(int i=0;i<=3;i++)
            {
                bool outer=i==0||i==3;
                var c=outer?new Color32(255,219,139,255):new Color32(255,243,211,105);
                float edge=outer?2:1;
                Quad(x+i*width/3-edge/2,y,edge,height,c);
                Quad(x,y+i*height/3-edge/2,width,edge,c);
            }
            return;
        }
        float cellW=r.width/source.Width,cellH=r.height/source.Height;
        float size=Math.Max(1,Math.Min(cellW,cellH)*.78f);
        for(int i=0;i<source.SwatchCount;i++)
        {
            var bytes=source.Rgba;int p=i*4;
            var c=new Color32(bytes[p],bytes[p+1],bytes[p+2],bytes[p+3]);
            uint value=((uint)c.r<<24)|((uint)c.g<<16)|((uint)c.b<<8)|c.a;
            float x=r.xMin+(i%source.Width+.5f)*cellW-size/2;
            float y=r.yMax-(i/source.Width+.5f)*cellH-size/2;
            if(value==source.BrushRgba)
            {
                Quad(x-3,y-3,size+6,size+6,new Color32(255,239,176,255));
                Quad(x-1,y-1,size+2,size+2,new Color32(12,10,34,255));
            }
            if(c.a!=0){Quad(x,y,size,size,c);continue;}
            float square=size/4;
            for(int n=0;n<16;n++)
                Quad(x+n%4*square,y+n/4*square,square,square,
                    (n%4+n/4)%2==0?new Color32(54,49,75,255):new Color32(81,74,97,255));
            for(int n=0;n<16;n++)Quad(x+n*size/16,y+n*size/16,size/13,size/13,new Color32(236,139,137,255));
        }
    }
}
