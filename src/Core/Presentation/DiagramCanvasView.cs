using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

/// <summary>A clipped uGUI diagram. Dragging only updates the overlay until the original bound view accepts the gesture.</summary>
internal sealed class DiagramCanvasView : Selectable, IInitializePotentialDragHandler, IBeginDragHandler,
    IDragHandler, IEndDragHandler, IScrollHandler
{
    private const float Width=ViewDiagram.ViewWidth, Height=ViewDiagram.ViewHeight;
    private const int Batch=48;
    private enum DragKind { None, Node, Port, Box, Pan }
    private readonly struct Socket
    {
        internal readonly DiagramNode Node;
        internal readonly DiagramPort Port;
        internal readonly Vector2 Position;
        internal Socket(DiagramNode node,DiagramPort port,Vector2 position){Node=node;Port=port;Position=position;}
    }

    internal string ComponentKey {get;private set;}="";
    private ViewDiagram model=null!;
    private Func<bool> permitted=null!;
    private Func<DiagramGesture,bool> submit=null!;
    private RectTransform scene=null!,labelsRoot=null!;
    private TMP_FontAsset? font;
    private Color foreground,accent;
    private readonly List<TMP_Text> labels=new();
    private readonly List<DiagramInk> layers=new();
    private readonly Dictionary<(string Node,bool Out,string Id),Socket> sockets=new();
    private readonly Dictionary<DiagramNode,Rect> rectangles=new();
    private readonly List<(DiagramNode Node,DiagramPort Port)> ports=new();
    private readonly List<DiagramNode> visibleNodes=new();
    private readonly Rect viewport=new(-9,-9,Width+18,Height+18);
    private int labelCount;
    private DragKind drag;
    private int pointer=int.MinValue;
    private DiagramNode? startNode;
    private Socket? startSocket;
    private bool additive,moved;
    private Vector2 down,position,lastPoint=new(Width/2,Height/2);
    private double originX,originY;
    private float scale;
    private Color blue=new(.38f,.68f,1,1);

    internal void Bind(string key,ViewDiagram diagram,bool usable,TMP_FontAsset? typeface,Color ink,Color highlight,
        Func<bool> allowed,Func<DiagramGesture,bool> received)
    {
        ComponentKey=key;model=diagram;interactable=usable;permitted=allowed;submit=received;
        font=typeface;foreground=ink;accent=highlight;transition=Transition.None;
        originX=model.OriginX;originY=model.OriginY;scale=(float)model.Scale;
        scene=Child("CanonicalViewport",transform);scene.anchorMin=scene.anchorMax=scene.pivot=new Vector2(0,1);
        scene.sizeDelta=new Vector2(Width,Height);
        Layer("Grid",DrawGrid);
        for(int i=0;i<model.Links.Count;i+=Batch){int first=i;Layer("Connections",v=>DrawLinks(v,first));}
        for(int i=0;i<model.Nodes.Count;i+=Batch){int first=i;Layer("Nodes",v=>DrawNodes(v,first));}
        foreach(var node in model.Nodes)foreach(var port in node.Ports)ports.Add((node,port));
        for(int i=0;i<ports.Count;i+=512){int first=i;Layer("Ports",v=>DrawPorts(v,first));}
        labelsRoot=Child("Labels",scene);Stretch(labelsRoot);
        Layer("Gesture",DrawGesture);
        Resize();Redraw();
    }
    private static RectTransform Child(string name,Transform parent)
    {
        var node=new GameObject(name,typeof(RectTransform));var rect=(RectTransform)node.transform;
        rect.SetParent(parent,false);return rect;
    }
    private static void Stretch(RectTransform rect)
    {rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;rect.pivot=new Vector2(0,1);}
    private void Layer(string name,Action<VertexHelper> draw)
    {
        var rect=Child(name,scene);Stretch(rect);
        var ink=rect.gameObject.AddComponent<DiagramInk>();ink.raycastTarget=false;ink.Draw=draw;layers.Add(ink);
    }
    protected override void OnRectTransformDimensionsChange(){base.OnRectTransformDimensionsChange();Resize();}
    private void Resize()
    {
        if(scene==null)return;
        var rect=((RectTransform)transform).rect;
        scene.localScale=new Vector3(rect.width/Width,rect.height/Height,1);
    }
    private bool Allowed()=>isActiveAndEnabled&&IsInteractable()&&permitted!=null&&permitted();
    internal void RestoreFocus()
    {if(Allowed()&&EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(gameObject);}
    internal bool Focused=>EventSystem.current!=null&&ReferenceEquals(EventSystem.current.currentSelectedGameObject,gameObject);
    protected override void OnDisable(){pointer=int.MinValue;drag=DragKind.None;base.OnDisable();}
    private void Update()
    {
        if(!Allowed())
        {if(drag!=DragKind.None)CancelDrag();return;}
        if(!Focused)return;
        var keyboard=Keyboard.current;if(keyboard==null)return;
        if(keyboard.escapeKey.wasPressedThisFrame)
        {
            if(drag!=DragKind.None)CancelDrag();else Emit(new DiagramGesture(DiagramGestureKind.Cancel));
            return;
        }
        if(drag!=DragKind.None)return;
        bool ctrl=keyboard.ctrlKey.isPressed||keyboard.leftMetaKey.isPressed||keyboard.rightMetaKey.isPressed;
        var at=World(lastPoint);
        if(ctrl&&keyboard.cKey.wasPressedThisFrame)
        {
            var request=new DiagramGesture(DiagramGestureKind.Copy);
            if(Emit(request)&&request.CopyText is string copy&&copy.Length>0&&copy.Length<=ViewDiagram.MaxClipboardCharacters&&
                model.ClipboardPrefix.Length!=0&&copy.StartsWith(model.ClipboardPrefix,StringComparison.Ordinal))
                GUIUtility.systemCopyBuffer=copy;
        }
        else if(ctrl&&keyboard.vKey.wasPressedThisFrame)
        {
            var data=GUIUtility.systemCopyBuffer??"";
            bool valid=model.ClipboardPrefix.Length!=0&&data.Length<=ViewDiagram.MaxClipboardCharacters&&data.StartsWith(model.ClipboardPrefix,StringComparison.Ordinal);
            Emit(new DiagramGesture(DiagramGestureKind.Paste,x:at.x,y:at.y,text:valid?data:null));
        }
        else if(ctrl&&keyboard.zKey.wasPressedThisFrame)Emit(new DiagramGesture(keyboard.shiftKey.isPressed?DiagramGestureKind.Redo:DiagramGestureKind.Undo));
        else if(ctrl&&keyboard.yKey.wasPressedThisFrame)Emit(new DiagramGesture(DiagramGestureKind.Redo));
        else if(!ctrl&&(keyboard.deleteKey.wasPressedThisFrame||keyboard.backspaceKey.wasPressedThisFrame))Emit(new DiagramGesture(DiagramGestureKind.Delete));
        else if(!ctrl&&keyboard.fKey.wasPressedThisFrame)Emit(new DiagramGesture(DiagramGestureKind.Fit));
    }
    private bool Emit(DiagramGesture gesture)=>Allowed()&&submit(gesture);
    private static bool Additive()=>Keyboard.current is Keyboard k&&(k.ctrlKey.isPressed||k.shiftKey.isPressed);
    private bool Point(PointerEventData ev,out Vector2 at)
    {
        var rect=(RectTransform)transform;at=default;
        if(rect.rect.width<=0||rect.rect.height<=0||!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,ev.position,ev.pressEventCamera??ev.enterEventCamera,out var local))return false;
        at=new Vector2((local.x-rect.rect.xMin)*Width/rect.rect.width,(rect.rect.yMax-local.y)*Height/rect.rect.height);
        return true;
    }
    private Vector2 World(Vector2 p)=>new((float)(originX+p.x/scale),(float)(originY+p.y/scale));
    private static Vector2 ClampPoint(Vector2 p)=>new(Mathf.Clamp(p.x,0,Width),Mathf.Clamp(p.y,0,Height));
    private bool Inside(Vector2 p)=>p.x>=0&&p.x<=Width&&p.y>=0&&p.y<=Height;
    public override void OnPointerDown(PointerEventData ev)
    {
        if(!Allowed()||pointer!=int.MinValue||!Point(ev,out var at)||!Inside(at))return;
        base.OnPointerDown(ev);RestoreFocus();
        if(!Focused)return;
        pointer=ev.pointerId;lastPoint=down=position=at;moved=false;additive=Additive();startNode=null;startSocket=null;
        bool pan=ev.button==PointerEventData.InputButton.Middle||ev.button==PointerEventData.InputButton.Right||Keyboard.current?.altKey.isPressed==true;
        if(pan)drag=DragKind.Pan;
        else
        {
            startSocket=HitSocket(at);startNode=startSocket?.Node??HitNode(at);
            drag=startSocket.HasValue?DragKind.Port:startNode!=null?DragKind.Node:DragKind.Box;
        }
        ev.Use();
    }
    public void OnInitializePotentialDrag(PointerEventData data){if(data.pointerId==pointer)data.useDragThreshold=false;}
    public void OnBeginDrag(PointerEventData data){if(data.pointerId==pointer)data.Use();}
    public void OnDrag(PointerEventData data)
    {
        if(data.pointerId!=pointer||!Point(data,out var p))return;
        if(!Allowed()||!Focused){CancelDrag();return;}
        position=lastPoint=ClampPoint(p);moved|=(position-down).sqrMagnitude>=9;
        if(moved)Redraw();data.Use();
    }
    public void OnEndDrag(PointerEventData data){Finish(data);}
    public override void OnPointerUp(PointerEventData data){base.OnPointerUp(data);Finish(data);}
    private void CancelDrag(){drag=DragKind.None;pointer=int.MinValue;startNode=null;startSocket=null;if(scene!=null)Redraw();}
    private void Finish(PointerEventData data)
    {
        if(data.pointerId!=pointer)return;
        bool accepted=Allowed()&&Focused&&Point(data,out _);
        Point(data,out var raw);var end=ClampPoint(raw);lastPoint=end;moved|=(down-end).sqrMagnitude>=9;
        var mode=drag;var original=startNode;var port=startSocket;var start=World(down);var finish=World(end);
        Socket? other=mode==DragKind.Port&&Inside(raw)?HitSocket(end):null;
        CancelDrag();data.Use();
        if(!accepted)return;
        if(mode==DragKind.Port)
        {
            if(!port.HasValue||!other.HasValue||port.Value.Port.Output==other.Value.Port.Output)return;
            var output=port.Value.Port.Output?port.Value:other.Value;var input=port.Value.Port.Output?other.Value:port.Value;
            Emit(new DiagramGesture(DiagramGestureKind.Connect,output.Node.Id,output.Port.Id,input.Node.Id,input.Port.Id));return;
        }
        var kind=mode switch{DragKind.Pan=>DiagramGestureKind.Pan,DragKind.Node when moved=>DiagramGestureKind.Move,
            DragKind.Box when moved=>DiagramGestureKind.Box,_=>DiagramGestureKind.Select};
        if(kind==DiagramGestureKind.Pan&&!moved)return;
        Emit(new DiagramGesture(kind,original?.Id??"",x:start.x,y:start.y,endX:finish.x,endY:finish.y,additive:additive));
    }
    public void OnScroll(PointerEventData data)
    {
        if(!Allowed()||drag!=DragKind.None||!Point(data,out var p)||!Inside(p)||Math.Abs(data.scrollDelta.y)<.001f)return;
        var input=UnityViewHost.SelectedObject?.GetComponentInParent<TMP_InputField>();
        if(input!=null&&input.isFocused)return;
        RestoreFocus();if(!Focused)return;
        lastPoint=p;var at=World(p);
        double units=Mathf.Clamp(data.scrollDelta.y,-3,3);
        Emit(new DiagramGesture(DiagramGestureKind.Zoom,x:at.x,y:at.y,factor:Math.Pow(1.15,units)));data.Use();
    }
    private DiagramNode? HitNode(Vector2 p)
    {for(int i=model.Nodes.Count-1;i>=0;i--)if(rectangles[model.Nodes[i]].Contains(p))return model.Nodes[i];return null;}
    private Socket? HitSocket(Vector2 p)
    {
        Socket? closest=null;float distance=100;
        foreach(var s in sockets.Values)
        {float d=(s.Position-p).sqrMagnitude;if(d<=distance&&!Covered(s.Node,new Rect(s.Position,Vector2.one))){closest=s;distance=d;}}
        return closest;
    }
    private void Redraw()
    {
        if(scene==null||labelsRoot==null)return;
        labelCount=0;sockets.Clear();rectangles.Clear();visibleNodes.Clear();
        foreach(var node in model.Nodes)
        {
            Vector2 offset=drag==DragKind.Pan&&moved?position-down:Vector2.zero;
            if(drag==DragKind.Node&&moved&&startNode!=null&&(ReferenceEquals(startNode,node)||startNode.Selected&&node.Selected))offset+=position-down;
            var rect=new Rect((float)((node.X-originX)*scale)+offset.x,(float)((node.Y-originY)*scale)+offset.y,(float)node.Width*scale,(float)node.Height*scale);
            rectangles[node]=rect;
            if(viewport.Overlaps(rect))visibleNodes.Add(node);
        }
        foreach(var node in model.Nodes)
        {
            var rect=rectangles[node];
            bool visible=viewport.Overlaps(rect);float header=Math.Min(rect.height*.35f,24*scale);
            float detail=string.IsNullOrEmpty(node.Detail)?0:Math.Min(15*scale,rect.height*.18f);
            if(visible){Label(node,node.Title,new Rect(rect.x+6,rect.y,rect.width-12,header),Math.Min(16*scale,header),true,false);
                if(detail>0)Label(node,node.Detail,new Rect(rect.x+6,rect.y+header,rect.width-12,detail),Math.Min(12*scale,detail),false,false);}
            var counts=new[]{node.Ports.Count(p=>!p.Output),node.Ports.Count(p=>p.Output)};int inputs=0,outputs=0;
            foreach(var port in node.Ports)
            {
                int index=port.Output?outputs++:inputs++;
                float gap=(rect.height-header-detail)/Math.Max(1,counts[port.Output?1:0]);
                float y=rect.y+header+detail+(index+.5f)*gap;
                sockets.Add((node.Id,port.Output,port.Id),new Socket(node,port,new Vector2(port.Output?rect.xMax:rect.x,y)));
                if(visible)Label(node,port.Label,new Rect(port.Output?rect.center.x:rect.x+7,y-gap/2,rect.width/2-7,gap),Math.Min(12*scale,gap),false,port.Output);
            }
        }
        for(int i=labelCount;i<labels.Count;i++)labels[i].gameObject.SetActive(false);
        foreach(var layer in layers)layer.SetVerticesDirty();
    }
    private bool Covered(DiagramNode owner,Rect area)
    {
        for(int i=visibleNodes.Count-1;i>=0;i--)
        {
            var front=visibleNodes[i];
            if(ReferenceEquals(front,owner))break;
            if(rectangles[front].Overlaps(area))return true;
        }
        return false;
    }
    private void Label(DiagramNode owner,string value,Rect where,float size,bool bold,bool alignRight)
    {
        if(string.IsNullOrEmpty(value)||size<6||where.width<10||where.height<6||!viewport.Overlaps(where)||Covered(owner,where))return;
        TMP_Text text;
        if(labelCount==labels.Count)
        {
            var node=Child("DiagramLabel",labelsRoot);text=node.gameObject.AddComponent<TextMeshProUGUI>();labels.Add(text);
            text.raycastTarget=false;text.richText=false;text.textWrappingMode=TextWrappingModes.NoWrap;text.overflowMode=TextOverflowModes.Ellipsis;
            if(font!=null)text.font=font;
        }
        else text=labels[labelCount];
        labelCount++;text.gameObject.SetActive(true);var rect=text.rectTransform;
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);rect.anchoredPosition=new Vector2(where.x,-where.y);rect.sizeDelta=where.size;
        text.text=value;text.fontSize=size;text.color=foreground;text.fontStyle=bold?FontStyles.Bold:FontStyles.Normal;
        text.alignment=alignRight?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.MidlineLeft;
    }
    private static void Quad(VertexHelper mesh,Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color color)
    {
        int first=mesh.currentVertCount;
        void Add(Vector2 p)=>mesh.AddVert(new Vector3(p.x,-p.y),color,Vector2.zero);
        Add(a);Add(b);Add(c);Add(d);mesh.AddTriangle(first,first+1,first+2);mesh.AddTriangle(first,first+2,first+3);
    }
    private static void Fill(VertexHelper mesh,Rect r,Color color)
    {Quad(mesh,new Vector2(r.xMin,r.yMin),new Vector2(r.xMax,r.yMin),new Vector2(r.xMax,r.yMax),new Vector2(r.xMin,r.yMax),color);}
    private static void Line(VertexHelper mesh,Vector2 a,Vector2 b,float thickness,Color color)
    {var d=b-a;if(d.sqrMagnitude<.001f)return;var n=new Vector2(-d.y,d.x).normalized*(thickness*.5f);Quad(mesh,a+n,b+n,b-n,a-n,color);}
    private static void Stroke(VertexHelper mesh,Rect r,float t,Color c)
    {Fill(mesh,new Rect(r.x,r.y,r.width,t),c);Fill(mesh,new Rect(r.x,r.yMax-t,r.width,t),c);Fill(mesh,new Rect(r.x,r.y,t,r.height),c);Fill(mesh,new Rect(r.xMax-t,r.y,t,r.height),c);}
    private static Color PortColor(DiagramPort p)=>ColorUtility.TryParseHtmlString(p.Color,out var color)?color:Color.gray;
    private void DrawGrid(VertexHelper mesh)
    {
        if(model==null)return;
        double step=40*scale;if(step<1||!double.IsFinite(step))return;
        while(step<18)step*=2;
        var shift=drag==DragKind.Pan&&moved?position-down:Vector2.zero;
        float Offset(double n)=>(float)((n%step+step)%step);
        var c=new Color(.26f,.29f,.32f,.40f);
        for(float x=Offset(-originX*scale+shift.x);x<Width;x+=(float)step)Line(mesh,new Vector2(x,0),new Vector2(x,Height),1,c);
        for(float y=Offset(-originY*scale+shift.y);y<Height;y+=(float)step)Line(mesh,new Vector2(0,y),new Vector2(Width,y),1,c);
    }
    private static void Link(VertexHelper mesh,Vector2 a,Vector2 b,Color color)
    {
        float bend=Mathf.Clamp(Mathf.Abs(b.x-a.x)*.5f,24,180);
        var c1=a+new Vector2(bend,0);var c2=b-new Vector2(bend,0);var prev=a;
        for(int i=1;i<=14;i++)
        {
            float t=i/14f,u=1-t;var point=u*u*u*a+3*u*u*t*c1+3*u*t*t*c2+t*t*t*b;
            Line(mesh,prev,point,2.2f,color);prev=point;
        }
    }
    private void DrawLinks(VertexHelper mesh,int first)
    {
        for(int i=first;i<Math.Min(model.Links.Count,first+Batch);i++)
        {
            var link=model.Links[i];if(!sockets.TryGetValue((link.From,true,link.Output),out var from)||!sockets.TryGetValue((link.To,false,link.Input),out var to))continue;
            var a=from.Position;var b=to.Position;
            if(Math.Max(a.x,b.x)+180<0||Math.Min(a.x,b.x)-180>Width||Math.Max(a.y,b.y)<0||Math.Min(a.y,b.y)>Height)continue;
            Link(mesh,a,b,PortColor(from.Port));
        }
    }
    private void DrawNodes(VertexHelper mesh,int first)
    {
        for(int i=first;i<Math.Min(model.Nodes.Count,first+Batch);i++)
        {
            var node=model.Nodes[i];if(!rectangles.TryGetValue(node,out var rect)||!viewport.Overlaps(rect))continue;
            Fill(mesh,rect,new Color(.12f,.15f,.19f,.99f));Fill(mesh,new Rect(rect.x,rect.y,rect.width,Math.Min(rect.height*.35f,24*scale)),new Color(.18f,.24f,.30f));
            Stroke(mesh,rect,node.Selected?2.5f:1,node.Selected?accent:new Color(.42f,.47f,.5f));
        }
    }
    private void DrawPorts(VertexHelper mesh,int first)
    {
        for(int i=first;i<Math.Min(ports.Count,first+512);i++)
        {
            var (node,port)=ports[i];
            if(!sockets.TryGetValue((node.Id,port.Output,port.Id),out var socket))continue;
            float r=Mathf.Clamp(4*scale,3,7);var where=socket.Position;
            if(!viewport.Contains(where)||Covered(node,new Rect(where,Vector2.one)))continue;
            Quad(mesh,where+Vector2.left*r,where+Vector2.up*r,where+Vector2.right*r,where+Vector2.down*r,PortColor(port));
        }
    }
    private void DrawGesture(VertexHelper mesh)
    {
        if(drag==DragKind.Box&&moved)
        {
            var min=Vector2.Min(down,position);var area=new Rect(min,Vector2.Max(down,position)-min);
            Fill(mesh,area,new Color(blue.r,blue.g,blue.b,.16f));Stroke(mesh,area,1.5f,blue);
        }
        if(drag==DragKind.Port&&startSocket is Socket from)
        {
            var target=HitSocket(position);bool good=target.HasValue&&from.Port.Output!=target.Value.Port.Output;
            var end=good?target!.Value.Position:position;
            if(from.Port.Output)Link(mesh,from.Position,end,good?Color.white:PortColor(from.Port));
            else Link(mesh,end,from.Position,good?Color.white:PortColor(from.Port));
        }
    }
}

internal sealed class DiagramInk:MaskableGraphic
{
    internal Action<VertexHelper>? Draw;
    protected override void OnPopulateMesh(VertexHelper mesh){mesh.Clear();Draw?.Invoke(mesh);}
}
