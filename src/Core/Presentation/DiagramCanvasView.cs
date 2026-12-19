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
internal sealed partial class DiagramCanvasView : Selectable, IInitializePotentialDragHandler, IBeginDragHandler,
    IDragHandler, IEndDragHandler, IDropHandler, IScrollHandler, IPointerMoveHandler
{
    private DiagramViewport frame=new(ViewDiagram.ViewWidth,ViewDiagram.ViewHeight);
    private float Width=>frame.Width;
    private float Height=>frame.Height;
    private const int Batch=6, PortBatch=192, WireBatch=6;
    private Socket? dragTarget;
    private enum DragKind { None, Node, Port, Box, Pan, Overview, Field, Waypoint }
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
    private Color foreground;
    private readonly List<DiagramInk> layers=new();
    private readonly Dictionary<(string Node,bool Out,string Id),Socket> sockets=new();
    private readonly Dictionary<DiagramNode,Rect> rectangles=new();
    private readonly List<(DiagramNode Node,DiagramPort Port)> ports=new();
    private readonly List<DiagramNode> visibleNodes=new();
    private Rect viewport=new(-9,-9,ViewDiagram.ViewWidth+18,ViewDiagram.ViewHeight+18);
    private RectTransform edgesRoot=null!,nodesRoot=null!,portsRoot=null!;
    private DiagramInk gestureLayer=null!,overviewLayer=null!;
    private int edgesCapacity, nodesCapacity, portsCapacity;
    private int labelCount;
    private DragKind drag;
    private int pointer=int.MinValue;
    private DiagramNode? startNode;
    private Socket? startSocket;
    private bool additive,moved;
    private Vector2 down,position,lastPoint=new(ViewDiagram.ViewWidth/2,ViewDiagram.ViewHeight/2);
    private Rect overview,overviewBounds;
    private Vector2 overviewOffset;
    private float overviewScale;
    private double originX,originY;
    private float scale;
    private static readonly Color Selection=new(.98f,.84f,.49f);
    private static readonly Color Edge=new(.50f,.43f,.63f);
    private static readonly Color Negative=new(.97f,.46f,.50f);

    internal void Bind(string key,ViewDiagram diagram,bool usable,TMP_FontAsset? typeface,Color ink,Color highlight,
        Func<bool> allowed,Func<DiagramGesture,bool> received)
    {
        ComponentKey=key;permitted=allowed;submit=received;
        font=typeface;foreground=ink;transition=Transition.None;
        scene=Child("DiagramSpace",transform);scene.anchorMin=scene.anchorMax=scene.pivot=new Vector2(0,1);
        Layer("Grid",DrawGrid,scene);
        Layer("Frames",DrawFrames,scene);
        edgesRoot=Child("Connections",scene);Stretch(edgesRoot);
        nodesRoot=Child("Nodes",scene);Stretch(nodesRoot);
        portsRoot=Child("Ports",scene);Stretch(portsRoot);
        labelsRoot=Child("Labels",scene);Stretch(labelsRoot);
        overviewLayer=Layer("Overview",DrawOverview,scene);
        gestureLayer=Layer("Gesture",DrawGesture,scene);
        Resize();
        Rebind(diagram,usable);
    }

    internal void Rebind(ViewDiagram diagram,bool usable)
    {
        // Gesture callbacks use the host's current binding. A new snapshot cannot inherit a partial drag.
        drag=DragKind.None;pointer=int.MinValue;startNode=null;startSocket=null;
        interactable=usable;model=diagram;
        originX=model.OriginX;originY=model.OriginY;scale=(float)model.Scale;
        Dismiss(false);CancelDrop();
        draggedWire=hotWire=null;draggedTemplate=null;dragTarget=null;
        attached.Clear();
        foreach(var edge in model.Links)
        {
            attached.Add((edge.From,true,edge.Output));
            attached.Add((edge.To,false,edge.Input));
        }
        ports.Clear();
        foreach(var node in model.Nodes)foreach(var port in node.Ports)ports.Add((node,port));
        while(edgesCapacity<model.Links.Count)
        {
            int first=edgesCapacity;Layer("Edges",v=>DrawLinks(v,first),edgesRoot);edgesCapacity+=WireBatch;
        }
        while(nodesCapacity<model.Nodes.Count)
        {
            int first=nodesCapacity;Layer("Bodies",v=>DrawNodes(v,first),nodesRoot);nodesCapacity+=Batch;
        }
        while(portsCapacity<ports.Count)
        {
            int first=portsCapacity;Layer("Pins",v=>DrawPorts(v,first),portsRoot);portsCapacity+=PortBatch;
        }
        Redraw();
    }
    private static RectTransform Child(string name,Transform parent)
    {
        var node=new GameObject(name,typeof(RectTransform));var rect=(RectTransform)node.transform;
        rect.SetParent(parent,false);return rect;
    }
    private static void Stretch(RectTransform rect)
    {rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;rect.pivot=new Vector2(0,1);}
    private DiagramInk Layer(string name,Action<VertexHelper> draw,RectTransform parent)
    {
        var rect=Child(name,parent);Stretch(rect);
        rect.gameObject.AddComponent<CanvasRenderer>();
        var ink=rect.gameObject.AddComponent<DiagramInk>();ink.raycastTarget=false;ink.Draw=draw;layers.Add(ink);return ink;
    }
    protected override void OnRectTransformDimensionsChange(){base.OnRectTransformDimensionsChange();Resize();}
    private void Resize()
    {
        if(scene==null)return;
        var rect=((RectTransform)transform).rect;
        frame=new DiagramViewport(rect.width,rect.height);
        viewport=new Rect(-9,-9,Width+18,Height+18);
        scene.localScale=new Vector3(frame.Scale,frame.Scale,1);
        scene.sizeDelta=new Vector2(Width,Height);
        if(model!=null && labelsRoot!=null)
        {
            drag=DragKind.None;pointer=int.MinValue;startSocket=null;startNode=null;
            Redraw();
        }
    }
    private bool Allowed()=>isActiveAndEnabled&&IsInteractable()&&permitted!=null&&permitted();
    internal void RestoreFocus()
    {if(Allowed()&&EventSystem.current!=null)EventSystem.current.SetSelectedGameObject(gameObject);}
    internal bool Focused=>EventSystem.current!=null&&ReferenceEquals(EventSystem.current.currentSelectedGameObject,gameObject);
    protected override void OnDisable(){Dismiss(false);CancelDrop(); pointer=int.MinValue;drag=DragKind.None;base.OnDisable();}
    // The editor preview does not load the game's input package. Delay access to
    // package-specific types until we know this is the player.
    private static bool KeyDown(KeyCode key,bool held=false) =>
        Application.isEditor ? (held?Input.GetKey(key):Input.GetKeyDown(key)) : PlayerKey(key,held);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static bool PlayerKey(KeyCode key,bool held)
    {
        var k=Keyboard.current;
        if(k==null)return false;
        var button=key switch
        {
            KeyCode.LeftControl=>k.ctrlKey, KeyCode.LeftShift=>k.shiftKey, KeyCode.LeftAlt=>k.altKey,
            KeyCode.LeftCommand=>k.leftMetaKey, KeyCode.RightCommand=>k.rightMetaKey,
            KeyCode.Space=>k.spaceKey, KeyCode.Return=>k.enterKey, KeyCode.KeypadEnter=>k.numpadEnterKey,
            KeyCode.UpArrow=>k.upArrowKey,KeyCode.DownArrow=>k.downArrowKey,
            KeyCode.Z=>k.zKey, KeyCode.Y=>k.yKey, KeyCode.C=>k.cKey, KeyCode.V=>k.vKey, KeyCode.S=>k.sKey,
            KeyCode.F=>k.fKey, KeyCode.G=>k.gKey, KeyCode.D=>k.dKey,
            KeyCode.Delete=>k.deleteKey, KeyCode.Backspace=>k.backspaceKey,
            KeyCode.Tab=>k.tabKey, KeyCode.Escape=>k.escapeKey,_=>null
        };
        return button!=null && (held?button.isPressed:button.wasPressedThisFrame);
    }

    private static bool Shift=>KeyDown(KeyCode.LeftShift,true)||Application.isEditor&&Input.GetKey(KeyCode.RightShift);
    private static bool Control=>KeyDown(KeyCode.LeftControl,true)||KeyDown(KeyCode.LeftCommand,true)||KeyDown(KeyCode.RightCommand,true)||
        Application.isEditor&&Input.GetKey(KeyCode.RightControl);
    private static bool Additive()=>Control||Shift;
    private bool Emit(DiagramGesture gesture)=>Allowed()&&submit(gesture);
    private void Copy(string id="")
    {
        var prefix=model.ClipboardPrefix;
        var request=new DiagramGesture(DiagramGestureKind.Copy,id);
        if(Emit(request)&&request.CopyText is string copy && copy.Length>0 && copy.Length<=ViewDiagram.MaxClipboardCharacters &&
           prefix.Length!=0&&copy.StartsWith(prefix,StringComparison.Ordinal))GUIUtility.systemCopyBuffer=copy;
    }
    private void Update()
    {
        if(!Allowed())
        {
            if(drag!=DragKind.None)CancelDrag();
            CancelDrop();
            if(popup!=null)Dismiss(false);
            return;
        }
        if(popup!=null){MenuKeys();return;}
        if(palettePointer!=null)
        {
            if(KeyDown(KeyCode.Escape)){consumedBack=Time.frameCount;CancelDrop();}
            return;
        }
        if(!Focused||drag!=DragKind.None||KeyDown(KeyCode.Escape))return;
        if(Control)
        {
            if(KeyDown(KeyCode.C))Copy();
            else if(KeyDown(KeyCode.V))
            {
                var at=World(lastPoint);
                var data=GUIUtility.systemCopyBuffer??"";
                bool valid=model.ClipboardPrefix.Length!=0&&data.Length<=ViewDiagram.MaxClipboardCharacters&&data.StartsWith(model.ClipboardPrefix,StringComparison.Ordinal);
                Emit(new DiagramGesture(DiagramGestureKind.Paste,x:at.x,y:at.y,text:valid?data:null));
            }
            else if(KeyDown(KeyCode.Z))Emit(new DiagramGesture(Shift?DiagramGestureKind.Redo:DiagramGestureKind.Undo));
            else if(KeyDown(KeyCode.Y))Emit(new DiagramGesture(DiagramGestureKind.Redo));
            else if(KeyDown(KeyCode.D))Emit(new DiagramGesture(DiagramGestureKind.Duplicate));
            else if(KeyDown(KeyCode.G))Emit(new DiagramGesture(Shift?DiagramGestureKind.Ungroup:DiagramGestureKind.Group));
            else if(KeyDown(KeyCode.S))Emit(new DiagramGesture(DiagramGestureKind.Save));
        }
        else if(KeyDown(KeyCode.Delete)||KeyDown(KeyCode.Backspace))Emit(new DiagramGesture(DiagramGestureKind.Delete));
        else if(KeyDown(KeyCode.F))Emit(new DiagramGesture(Shift?DiagramGestureKind.Focus:DiagramGestureKind.Fit));
        else if(KeyDown(KeyCode.Tab))Emit(new DiagramGesture(DiagramGestureKind.ToggleSides));
    }
    private bool Point(PointerEventData ev,out Vector2 at)
    {
        var rect=(RectTransform)transform;at=default;
        if(rect.rect.width<=0||rect.rect.height<=0||!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect,ev.position,ev.pressEventCamera??ev.enterEventCamera,out var local))return false;
        at=new Vector2((local.x-rect.rect.xMin)*Width/rect.rect.width,(rect.rect.yMax-local.y)*Height/rect.rect.height);
        return true;
    }
    private Vector2 World(Vector2 p)=>new((float)frame.FromX(p.x,originX,scale),(float)frame.FromY(p.y,originY,scale));
    private Vector2 ClampPoint(Vector2 p)=>new(Mathf.Clamp(p.x,0,Width),Mathf.Clamp(p.y,0,Height));
    private bool Inside(Vector2 p)=>p.x>=0&&p.x<=Width&&p.y>=0&&p.y<=Height;
    public override void OnPointerDown(PointerEventData ev)
    {
        if(!Allowed()||pointer!=int.MinValue||!Point(ev,out var at)||!Inside(at))return;
        if(popup!=null)
        {
            if(MenuPointer(ev,at)){ev.Use();return;}
            Dismiss(true);
            ev.Use();return;
        }
        base.OnPointerDown(ev);RestoreFocus();
        if(!Focused)return;
        pointer=ev.pointerId;lastPoint=down=position=at;moved=false;additive=Additive();startNode=null;startSocket=null;
        bool pan=ev.button==PointerEventData.InputButton.Middle||ev.button==PointerEventData.InputButton.Right||KeyDown(KeyCode.LeftAlt,true)||KeyDown(KeyCode.Space,true);
        if(pan)drag=DragKind.Pan;
        else if(overviewScale>0 && overview.Contains(at))
        {
            drag=DragKind.Overview;
            Redraw();
        }
        else
        {
            startSocket=Full?HitSocket(at):null;startNode=startSocket?.Node??HitNode(at);
            if(startSocket==null&&!additive&&startNode!=null&&Full)
            {
                foreach(var field in fields)
                {
                    if(field.Node!=startNode||!field.Rect.Contains(at))continue;
                    if(field.Data.Kind is "invalid" or "linked")break;
                    drag=DragKind.Field;ev.Use();return;
                }
            }
            if(startNode==null)
            {
                var wire=HitWire(at,out int index,out bool onPoint);
                if(onPoint){draggedWire=wire;draggedPoint=index;drag=DragKind.Waypoint;ev.Use();return;}
            }
            drag=startSocket.HasValue?DragKind.Port:startNode!=null?DragKind.Node:DragKind.Box;
        }
        ev.Use();
    }
    public void OnInitializePotentialDrag(PointerEventData data)
    {
        if(data.pointerId==pointer){data.useDragThreshold=false;return;}
        if(palettePointer==null&&Allowed()&&popup==null&&drag==DragKind.None&&ReadTemplate(data) is {} type)
        {
            palettePointer=data;paletteSource=data.pointerDrag;originalTemplate=type;
        }
    }
    public void OnBeginDrag(PointerEventData data){if(data.pointerId==pointer)data.Use();}
    public void OnDrag(PointerEventData data)
    {
        if(data.pointerId!=pointer||!Point(data,out var p))return;
        if(!Allowed()||!Focused){CancelDrag();return;}
        position=lastPoint=ClampPoint(p);
        bool started=!moved;
        moved|=(position-down).sqrMagnitude>=9;
        if(moved||drag==DragKind.Overview)
        {
            if(drag==DragKind.Port||drag==DragKind.Box)
            {
                if(drag==DragKind.Port)
                {
                    dragTarget=HitSocket(position);
                    overviewLayer.SetVerticesDirty();
                    foreach(var layer in layers)if(layer.transform.parent==edgesRoot||started&&layer.transform.parent==portsRoot)layer.SetVerticesDirty();
                }
                gestureLayer.SetVerticesDirty();
            }
            else Redraw();
        }
        data.Use();
    }
    public void OnEndDrag(PointerEventData data)
    {
        if(palettePointer==data)CancelDrop();
        Finish(data);
    }
    public override void OnPointerUp(PointerEventData data)
    {
        base.OnPointerUp(data);
        if(!ReleaseMenu(data))Finish(data);
    }
    internal bool CancelActiveGesture()
    {
        if(Time.frameCount==consumedBack)return true;
        if(palettePointer!=null){CancelDrop();return true;}
        if(popup!=null){Dismiss(true);return true;}
        if(drag==DragKind.None||!Allowed())return false;
        CancelDrag();
        return true;
    }
    private void CancelDrag(){drag=DragKind.None;pointer=int.MinValue;startNode=null;startSocket=null;if(scene!=null)Redraw();}
    private void Finish(PointerEventData data)
    {
        if(data.pointerId!=pointer)return;
        bool accepted=Allowed()&&Focused&&Point(data,out _);
        Point(data,out var raw);var end=ClampPoint(raw);lastPoint=end;moved|=(down-end).sqrMagnitude>=9;
        var mode=drag;var original=startNode;var port=startSocket;var start=World(down);var finish=World(end);
        if(mode==DragKind.Overview)
        {
            // The regular pan gesture subtracts end - start. Move the chosen point to the center.
            start=World(OverviewPoint(end));
            lastPoint=new Vector2(Width/2,Height/2);
            finish=World(lastPoint);
        }
        Socket? other=mode==DragKind.Port&&Inside(raw)?HitSocket(end):null;
        var wasShift=Shift;var wire=draggedWire;var point=draggedPoint;
        CancelDrag();data.Use();
        if(!accepted)return;
        if(mode==DragKind.Waypoint)
        {
            draggedWire=null;
            if(moved&&Inside(raw)&&wire!=null)Emit(WireRequest(wire,DiagramGestureKind.MoveWaypoint,end,point));
            return;
        }
        if(mode==DragKind.Field)
        {
            if(!moved)foreach(var field in fields)
                if(field.Node==original&&field.Rect.Contains(end)){EditField(field.Node,field.Data,field.Rect,end);break;}
            return;
        }
        if(mode==DragKind.Pan&&!moved&&data.button==PointerEventData.InputButton.Right&&Inside(raw)){ContextAt(end);return;}
        if(mode==DragKind.Overview)
        {
            Emit(new DiagramGesture(DiagramGestureKind.Pan,x:start.x,y:start.y,endX:finish.x,endY:finish.y));
            return;
        }
        if(mode==DragKind.Port)
        {
            if(!port.HasValue)return;
            if(!other.HasValue)
            {
                if(moved&&Inside(raw)&&HitNode(end)==null)CreationMenu(end,port,null);
                return;
            }
            if(!moved&&ReferenceEquals(port.Value.Port,other.Value.Port))
            {
                Emit(new DiagramGesture(port.Value.Port.Output?DiagramGestureKind.ChooseOutput:DiagramGestureKind.ChooseInput,
                    port.Value.Node.Id,port.Value.Port.Id));
                return;
            }
            if(port.Value.Port.Output==other.Value.Port.Output)return;
            var output=port.Value.Port.Output?port.Value:other.Value;var input=port.Value.Port.Output?other.Value:port.Value;
            Emit(new DiagramGesture(DiagramGestureKind.Connect,output.Node.Id,output.Port.Id,input.Node.Id,input.Port.Id));return;
        }
        if(!moved&&data.button==PointerEventData.InputButton.Left&&!additive)
        {
            if(original==null)
            {
                foreach(var section in model.Frames)
                {
                    var rect=FrameBounds(section);
                    if(rect.Contains(end)&&end.y-rect.y<=56*scale&&(end.x>rect.xMax-130*scale||data.clickCount>=2))
                    {Emit(new DiagramGesture(DiagramGestureKind.Fold,section.Id));return;}
                }
                var hit=HitWire(end,out int ix,out _);
                if(hit!=null)
                {
                    if(data.clickCount>=2)Emit(WireRequest(hit,DiagramGestureKind.AddWaypoint,end,ix));
                    else Highlight(hit);
                    return;
                }
            }
            else if(data.clickCount>=2||original.Folded&&end.y-rectangles[original].y<37*scale&&rectangles[original].xMax-end.x<35*scale)
            {
                Emit(new DiagramGesture(!Full?DiagramGestureKind.Focus:DiagramGestureKind.OpenNode,original.Id));return;
            }
        }
        var kind=mode switch{DragKind.Pan=>DiagramGestureKind.Pan,DragKind.Node when moved=>DiagramGestureKind.Move,
            DragKind.Box when moved=>DiagramGestureKind.Box,_=>DiagramGestureKind.Select};
        if(kind==DiagramGestureKind.Pan&&!moved)return;
        if(kind==DiagramGestureKind.Select&&wasShift)kind=DiagramGestureKind.AddSelection;
        Emit(new DiagramGesture(kind,original?.Id??"",x:start.x,y:start.y,endX:finish.x,endY:finish.y,additive:additive));
    }
    public void OnScroll(PointerEventData data)
    {
        if(!Allowed()||drag!=DragKind.None||!Point(data,out var p)||!Inside(p)||Math.Abs(data.scrollDelta.y)<.001f)return;
        if(popup!=null){ScrollMenu(data.scrollDelta.y);data.Use();return;}
        var input=EventSystem.current?.currentSelectedGameObject?.GetComponentInParent<TMP_InputField>();
        if(input!=null&&input.isFocused)return;
        RestoreFocus();if(!Focused)return;
        lastPoint=p;var at=World(overviewScale>0&&overview.Contains(p)?OverviewPoint(p):p);
        double units=Mathf.Clamp(data.scrollDelta.y,-3,3);
        Emit(new DiagramGesture(DiagramGestureKind.Zoom,x:at.x,y:at.y,factor:Math.Pow(1.15,units)));data.Use();
    }
    private DiagramNode? HitNode(Vector2 p)
    {for(int i=model.Nodes.Count-1;i>=0;i--)if(rectangles[model.Nodes[i]].Contains(p))return model.Nodes[i];return null;}
    private Socket? HitSocket(Vector2 p)
    {
        Socket? closest=null;float distance=Mathf.Pow(Mathf.Clamp(12/frame.Scale,10,24),2);
        foreach(var s in sockets.Values)
        {float d=(s.Position-p).sqrMagnitude;if(d<=distance&&!Covered(s.Node,new Rect(s.Position,Vector2.one))){closest=s;distance=d;}}
        return closest;
    }
    private void Redraw()
    {
        if(scene==null||labelsRoot==null)return;
        labelCount=0;sockets.Clear();rectangles.Clear();visibleNodes.Clear();
        var shift=PanOffset();
        foreach(var node in model.Nodes)
        {
            Vector2 offset=shift;
            if(drag==DragKind.Node&&moved&&startNode!=null&&(ReferenceEquals(startNode,node)||startNode.Selected&&node.Selected))offset+=position-down;
            var rect=new Rect((float)frame.ToX(node.X,originX,scale)+offset.x,(float)frame.ToY(node.Y,originY,scale)+offset.y,(float)node.Width*scale,(float)node.Height*scale);
            rectangles[node]=rect;
            if(viewport.Overlaps(rect))visibleNodes.Add(node);
        }
        if(drag!=DragKind.Overview)LayoutOverview();
        fields.Clear();
        if(scale>=.55f)foreach(var group in model.Frames)
        {
            var r=FrameBounds(group);
            Label(null,group.Title,new Rect(r.x+45*scale,r.y,r.width-180*scale,51*scale),20*scale,true,false,Selection);
            Label(null,"折叠组合",new Rect(r.xMax-126*scale,r.y,112*scale,51*scale),16*scale,false,true,Selection);
        }
        foreach(var node in model.Nodes)LayoutNode(node,rectangles[node],viewport.Overlaps(rectangles[node]));
        LayoutLegend();
        for(int i=labelCount;i<captions.Count;i++)captions[i].gameObject.SetActive(false);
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
        Fill(mesh,new Rect(0,0,Width,Height),new Color(.051f,.044f,.15f));
        double step=24*scale;if(step<=0||!double.IsFinite(step))return;
        while(step<18 || (Width/step+1)*(Height/step+1)>11500)step*=2;
        while(step>60)step*=.5;
        // Cap the vertex budget again for the transient extreme ratios seen during resize.
        while((Width/step+1)*(Height/step+1)>11500)step*=2;
        var shift=PanOffset();
        float Offset(double n)=>(float)((n%step+step)%step);
        float x0=Offset(-originX*scale+frame.Left+shift.x),y0=Offset(-originY*scale+frame.Top+shift.y);
        float dot=Math.Clamp(1.5f/frame.Scale,1.2f,3f);
        var c=new Color(.5f,.44f,.72f,.24f);
        for(float x=x0;x<Width;x+=(float)step)
            for(float y=y0;y<Height;y+=(float)step)
                Fill(mesh,new Rect(x-dot/2,y-dot/2,dot,dot),c);
    }
    private Vector2 PanOffset()=>drag==DragKind.Overview ? new Vector2(Width/2,Height/2)-OverviewPoint(position) :
        drag==DragKind.Pan&&moved ? position-down : Vector2.zero;

    // Use the same top-left diagram coordinates as the canvas, including the extra space on wide displays.
    // Freeze the projection while dragging the overview so the pointer never chases a moving destination.
    private Vector2 OverviewPoint(Vector2 at)
    {
        if(overviewScale<=0)return new Vector2(Width/2,Height/2);
        var point=(at-overviewOffset)/overviewScale;
        return new Vector2(Mathf.Clamp(point.x,overviewBounds.xMin,overviewBounds.xMax),
            Mathf.Clamp(point.y,overviewBounds.yMin,overviewBounds.yMax));
    }
    private void LayoutOverview()
    {
        overviewScale=0;
        if(!interactable||model.Nodes.Count==0||Width*frame.Scale<320||Height*frame.Scale<172)return;
        float unit=Math.Clamp(1/frame.Scale,.85f,1.45f);
        var size=new Vector2(176,118)*unit;
        var low=Vector2.zero;
        var high=new Vector2(Width,Height);
        foreach(var r in rectangles.Values)
        {
            low=Vector2.Min(low,r.min);high=Vector2.Max(high,r.max);
        }
        // Prefer the original bottom right corner, but do not cover a small graph merely to show it twice.
        int best=int.MaxValue;
        for(int i=0;i<4;i++)
        {
            float margin=8*unit;
            var p=new Vector2((i&1)==0?Width-size.x-margin:margin,i<2?Height-size.y-margin:margin);
            var area=new Rect(p-Vector2.one*12,size+Vector2.one*24);
            int cost=0;
            foreach(var n in visibleNodes)
                if(area.Overlaps(rectangles[n]))cost+=n.Selected?4:1;
            if(cost>=best)continue;
            overview=new Rect(p,size);
            best=cost;
            if(cost==0)break;
        }
        if(best>0 && low==Vector2.zero && high==new Vector2(Width,Height))return;
        overviewBounds=new Rect(low,high-low);
        overviewScale=Math.Min((size.x-12*unit)/overviewBounds.width,(size.y-12*unit)/overviewBounds.height);
        overviewOffset=overview.center-overviewBounds.center*overviewScale;
    }
    private Rect legend;
    private void LayoutLegend()
    {
        legend=default;
        if(model.Legend.Count==0||model.Legend.Count>12||!Full||drag!=DragKind.None)return;
        float w=18;
        foreach(var port in model.Legend)w+=42+port.Label.Length*16;
        var area=new Rect(10,Height-48,w,38);
        if(area.width>Width*.75f||overviewScale>0&&area.Overlaps(overview))return;
        foreach(var n in visibleNodes)if(area.Overlaps(rectangles[n]))return;
        legend=area;
        float x=area.x+12;
        foreach(var port in model.Legend)
        {
            Label(null,port.Label,new Rect(x+18,area.y,port.Label.Length*16+6,area.height),15,false,false,Muted);
            x+=42+port.Label.Length*16;
        }
    }
    private void DrawLegend(VertexHelper mesh)
    {
        if(legend.width==0)return;
        Fill(mesh,legend,new Color(.051f,.044f,.15f,.92f));
        float x=legend.x+12;
        foreach(var port in model.Legend)
        {
            PortShape(mesh,new Vector2(x,legend.center.y),port.SignalType,.95f,PortColor(port),true);
            x+=42+port.Label.Length*16;
        }
    }
    private void DrawOverview(VertexHelper mesh)
    {
        if(overviewScale<=0||drag==DragKind.Port||drag==DragKind.Node)return;
        float edge=Math.Clamp(1.3f/frame.Scale,1,2.4f);
        Fill(mesh,overview,new Color(.042f,.033f,.128f,.96f));
        Stroke(mesh,overview,edge,drag==DragKind.Overview?Selection:Edge);
        var shift=drag==DragKind.Overview?PanOffset():Vector2.zero;
        Vector2 Map(Vector2 p)=>overviewOffset+(p-shift)*overviewScale;
        foreach(var link in model.Links)
        {
            if(sockets.TryGetValue((link.From,true,link.Output),out var from) &&
                sockets.TryGetValue((link.To,false,link.Input),out var to))
                Line(mesh,Map(from.Position),Map(to.Position),edge*.7f,new Color(.56f,.50f,.67f,.64f));
        }
        foreach(var node in model.Nodes)
        {
            var rect=rectangles[node];
            var size=Vector2.Max(Vector2.one*edge*1.8f,rect.size*overviewScale);
            Fill(mesh,new Rect(Map(rect.center)-size*.5f,size),node.Selected?Selection:DiagramGlyph.Tint(node.Style));
        }
        var min=Vector2.Max(overview.min+Vector2.one*edge*2,Map(Vector2.zero));
        var max=Vector2.Min(overview.max-Vector2.one*edge*2,Map(new Vector2(Width,Height)));
        var view=new Rect(min,Vector2.Max(Vector2.one*edge*2,max-min));
        Fill(mesh,view,new Color(.67f,.83f,.99f,.09f));
        Stroke(mesh,view,edge,new Color(.75f,.88f,.99f,.94f));
    }
    private void DrawGesture(VertexHelper mesh)
    {
        if(draggedTemplate!=null)
        {
            var color=canPlace?Selection:Negative;
            var rect=new Rect(lastPoint.x-29,lastPoint.y-22,58,44);
            Octagon(mesh,rect,5,color);
            Octagon(mesh,Pad(rect,-2),4,Night);
            DiagramGlyph.Draw(mesh,canPlace?draggedTemplate.Icon:"Warn",lastPoint.x,lastPoint.y,24,color);
        }
        if(popup!=null&&pendingPort is Vector2 pin)
        {
            bool before=pin.x>menuRect.center.x;
            var edge=new Vector2(before?menuRect.xMax:menuRect.xMin,menuRect.y+78);
            Link(mesh,before?edge:pin,before?pin:edge,Cyan,2,true);
        }
        if(drag==DragKind.Box&&moved)
        {
            var min=Vector2.Min(down,position);var area=new Rect(min,Vector2.Max(down,position)-min);
            Fill(mesh,area,new Color(Selection.r,Selection.g,Selection.b,.13f));Stroke(mesh,area,1.5f,Selection);
        }
        if(drag==DragKind.Port&&startSocket is Socket from)
        {
            var target=dragTarget;
            bool good=target.HasValue && from.Node!=target.Value.Node && from.Port.Accepts(target.Value.Port);
            Color wire=good?PortColor(from.Port):target.HasValue?Negative:PortColor(from.Port);
            var end=good?target!.Value.Position:position;
            if(from.Port.Output)Link(mesh,from.Position,end,wire);
            else Link(mesh,end,from.Position,wire);
        }
    }
}

internal sealed class DiagramInk:MaskableGraphic
{
    internal Action<VertexHelper>? Draw;
    protected override void OnPopulateMesh(VertexHelper mesh){mesh.Clear();Draw?.Invoke(mesh);}
}
