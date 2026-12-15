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
    private DiagramViewport frame=new(ViewDiagram.ViewWidth,ViewDiagram.ViewHeight);
    private float Width=>frame.Width;
    private float Height=>frame.Height;
    private const int Batch=48;
    private enum DragKind { None, Node, Port, Box, Pan, Overview }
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
    private readonly List<TMP_Text> labels=new();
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
    private static readonly Color Positive=new(.49f,.91f,.75f);
    private static readonly Color Negative=new(.97f,.46f,.50f);

    internal void Bind(string key,ViewDiagram diagram,bool usable,TMP_FontAsset? typeface,Color ink,Color highlight,
        Func<bool> allowed,Func<DiagramGesture,bool> received)
    {
        ComponentKey=key;permitted=allowed;submit=received;
        font=typeface;foreground=ink;transition=Transition.None;
        scene=Child("DiagramSpace",transform);scene.anchorMin=scene.anchorMax=scene.pivot=new Vector2(0,1);
        Layer("Grid",DrawGrid,scene);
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
        ports.Clear();
        foreach(var node in model.Nodes)foreach(var port in node.Ports)ports.Add((node,port));
        while(edgesCapacity<model.Links.Count)
        {
            int first=edgesCapacity;Layer("Edges",v=>DrawLinks(v,first),edgesRoot);edgesCapacity+=Batch;
        }
        while(nodesCapacity<model.Nodes.Count)
        {
            int first=nodesCapacity;Layer("Bodies",v=>DrawNodes(v,first),nodesRoot);nodesCapacity+=Batch;
        }
        while(portsCapacity<ports.Count)
        {
            int first=portsCapacity;Layer("Pins",v=>DrawPorts(v,first),portsRoot);portsCapacity+=512;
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
    protected override void OnDisable(){pointer=int.MinValue;drag=DragKind.None;base.OnDisable();}
    private void Update()
    {
        if(!Allowed())
        {if(drag!=DragKind.None)CancelDrag();return;}
        if(!Focused)return;
        var keyboard=Keyboard.current;if(keyboard==null)return;
        if(keyboard.escapeKey.wasPressedThisFrame)return; // Only the owning window consumes Back.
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
    private Vector2 World(Vector2 p)=>new((float)frame.FromX(p.x,originX,scale),(float)frame.FromY(p.y,originY,scale));
    private Vector2 ClampPoint(Vector2 p)=>new(Mathf.Clamp(p.x,0,Width),Mathf.Clamp(p.y,0,Height));
    private bool Inside(Vector2 p)=>p.x>=0&&p.x<=Width&&p.y>=0&&p.y<=Height;
    public override void OnPointerDown(PointerEventData ev)
    {
        if(!Allowed()||pointer!=int.MinValue||!Point(ev,out var at)||!Inside(at))return;
        base.OnPointerDown(ev);RestoreFocus();
        if(!Focused)return;
        pointer=ev.pointerId;lastPoint=down=position=at;moved=false;additive=Additive();startNode=null;startSocket=null;
        bool pan=ev.button==PointerEventData.InputButton.Middle||ev.button==PointerEventData.InputButton.Right||Keyboard.current?.altKey.isPressed==true||Keyboard.current?.spaceKey.isPressed==true;
        if(pan)drag=DragKind.Pan;
        else if(overviewScale>0 && overview.Contains(at))
        {
            drag=DragKind.Overview;
            Redraw();
        }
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
        position=lastPoint=ClampPoint(p);
        bool started=!moved;
        moved|=(position-down).sqrMagnitude>=9;
        if(moved||drag==DragKind.Overview)
        {
            if(drag==DragKind.Port||drag==DragKind.Box)
            {
                if(started && drag==DragKind.Port)
                {
                    overviewLayer.SetVerticesDirty();
                    foreach(var layer in layers)if(layer.transform.parent==portsRoot)layer.SetVerticesDirty();
                }
                gestureLayer.SetVerticesDirty();
            }
            else Redraw();
        }
        data.Use();
    }
    public void OnEndDrag(PointerEventData data){Finish(data);}
    public override void OnPointerUp(PointerEventData data){base.OnPointerUp(data);Finish(data);}
    internal bool CancelActiveGesture()
    {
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
        CancelDrag();data.Use();
        if(!accepted)return;
        if(mode==DragKind.Overview)
        {
            Emit(new DiagramGesture(DiagramGestureKind.Pan,x:start.x,y:start.y,endX:finish.x,endY:finish.y));
            return;
        }
        if(mode==DragKind.Port)
        {
            if(!port.HasValue||!other.HasValue)return;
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
        foreach(var node in model.Nodes)
        {
            var rect=rectangles[node];
            bool visible=viewport.Overlaps(rect);
            float header=HeaderHeight(rect);
            float actualScale=scale*frame.Scale;
            float detail=string.IsNullOrEmpty(node.Detail)?0:Math.Min(21*scale,rect.height*.23f);
            if(visible)
            {
                float margin=11*scale;
                Label(node,node.Title,new Rect(rect.x+margin,rect.y,rect.width-2*margin,header),Math.Min(18*scale,header*.78f),true,false);
                if(detail>0&&actualScale>=.52f)
                    Label(node,node.Detail,new Rect(rect.x+margin,rect.y+header+2*scale,rect.width-2*margin,detail),
                        Math.Min(14*scale,detail*.82f),false,false);
            }
            int outputCount=node.Ports.Count(p=>p.Output),inputs=0,outputs=0;
            foreach(var port in node.Ports)
            {
                int index=port.Output?outputs++:inputs++;
                float gap=(rect.height-header-detail)/Math.Max(1,port.Output?outputCount:node.Ports.Count-outputCount);
                float y=rect.y+header+detail+(index+.5f)*gap;
                sockets.Add((node.Id,port.Output,port.Id),new Socket(node,port,new Vector2(port.Output?rect.xMax:rect.x,y)));
                if(visible&&actualScale>=.63f)
                {
                    float inset=10*scale;
                    Label(node,port.Label,new Rect(port.Output?rect.center.x:rect.x+inset,y-gap/2,rect.width/2-inset,gap),
                        Math.Min(14*scale,gap*.77f),false,port.Output);
                }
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
        text.text=value;text.fontSize=size;
        text.color=bold?(owner.Selected?Selection:new Color(.96f,.90f,.78f)):foreground;
        text.fontStyle=bold?FontStyles.Bold:FontStyles.Normal;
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
        var c=new Color(.5f,.44f,.72f,.34f);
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
        var size=new Vector2(136,88)*unit;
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
            Fill(mesh,new Rect(Map(rect.center)-size*.5f,size),node.Selected?Selection:Edge);
        }
        var min=Vector2.Max(overview.min+Vector2.one*edge*2,Map(Vector2.zero));
        var max=Vector2.Min(overview.max-Vector2.one*edge*2,Map(new Vector2(Width,Height)));
        var view=new Rect(min,Vector2.Max(Vector2.one*edge*2,max-min));
        Fill(mesh,view,new Color(.67f,.83f,.99f,.09f));
        Stroke(mesh,view,edge,new Color(.75f,.88f,.99f,.94f));
    }
    private float HeaderHeight(Rect area)=>Math.Min(area.height*.35f,32*scale);
    private void Link(VertexHelper mesh,Vector2 a,Vector2 b,Color color)
    {
        float bend=Mathf.Clamp(Mathf.Abs(b.x-a.x)*.5f,24,180);
        var c1=a+new Vector2(bend,0);var c2=b-new Vector2(bend,0);var prev=a;
        for(int i=1;i<=14;i++)
        {
            float t=i/14f,u=1-t;var point=u*u*u*a+3*u*u*t*c1+3*u*t*t*c2+t*t*t*b;
            Line(mesh,prev,point,Math.Clamp(2.5f/frame.Scale,2,4),color);prev=point;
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
            float edge=Math.Clamp(1.45f/frame.Scale,1,3);
            if (rect.width<edge*3 || rect.height<edge*3){Fill(mesh,rect,node.Selected?Selection:Edge);continue;}
            Fill(mesh,new Rect(rect.x+3,rect.y+5,rect.width,rect.height),new Color(.022f,.014f,.073f,.55f));
            Fill(mesh,rect,new Color(.106f,.087f,.207f,.99f));
            var bar=new Rect(rect.x,rect.y,rect.width,HeaderHeight(rect));
            Fill(mesh,bar,node.Selected?new Color(.30f,.22f,.21f):new Color(.211f,.162f,.328f));
            var rim=node.Selected?Selection:Edge;
            Fill(mesh,new Rect(bar.x,bar.yMax-edge*.5f,bar.width,edge*.5f),rim);
            Stroke(mesh,rect,node.Selected?edge*1.6f:edge,rim);
            float corner=Math.Min(7*scale,edge*6);
            for(int side=0;side<2;side++)
            {
                float x=side==0?rect.xMin:rect.xMax-corner;
                Fill(mesh,new Rect(x,rect.yMin,corner,edge*1.8f),node.Selected?Selection:new Color(.72f,.63f,.55f));
                Fill(mesh,new Rect(x,rect.yMax-edge*1.8f,corner,edge*1.8f),node.Selected?Selection:new Color(.72f,.63f,.55f));
            }
        }
    }
    private void DrawPorts(VertexHelper mesh,int first)
    {
        for(int i=first;i<Math.Min(ports.Count,first+512);i++)
        {
            var (node,port)=ports[i];
            if(!sockets.TryGetValue((node.Id,port.Output,port.Id),out var socket))continue;
            float r=Mathf.Clamp(5*scale,4,9);var where=socket.Position;
            if(!viewport.Contains(where)||Covered(node,new Rect(where,Vector2.one)))continue;
            Color tone=PortColor(port);
            if(drag==DragKind.Port&&startSocket is Socket start && !ReferenceEquals(start.Port,port))
            {
                if (start.Port.Accepts(port) && node!=start.Node)r*=1.3f;
                else tone=Color.Lerp(tone,new Color(.16f,.12f,.27f),.65f);
            }
            float outer=r+2;
            Quad(mesh,where+Vector2.left*outer,where+Vector2.up*outer,where+Vector2.right*outer,where+Vector2.down*outer,new Color(.05f,.04f,.12f));
            Quad(mesh,where+Vector2.left*r,where+Vector2.up*r,where+Vector2.right*r,where+Vector2.down*r,tone);
        }
    }
    private void DrawGesture(VertexHelper mesh)
    {
        if(drag==DragKind.Box&&moved)
        {
            var min=Vector2.Min(down,position);var area=new Rect(min,Vector2.Max(down,position)-min);
            Fill(mesh,area,new Color(Selection.r,Selection.g,Selection.b,.13f));Stroke(mesh,area,1.5f,Selection);
        }
        if(drag==DragKind.Port&&startSocket is Socket from)
        {
            var target=HitSocket(position);
            bool good=target.HasValue && from.Node!=target.Value.Node && from.Port.Accepts(target.Value.Port);
            Color wire=good?Positive:target.HasValue?Negative:PortColor(from.Port);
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
