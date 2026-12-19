using System;
using System.Collections.Generic;
using System.Linq;
using Aura.Core.Api.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Aura.Core.Presentation;

internal sealed partial class DiagramCanvasView
{
    private static readonly Color Caption=new Color32(242,235,217,255);
    private static readonly Color Muted=new Color32(199,193,215,255);
    private static readonly Color Night=new Color32(12,11,38,255);
    private static readonly Color Cyan=new Color32(114,216,247,255);
    private readonly HashSet<(string,bool,string)> attached = new();
    private readonly List<(DiagramNode Node,DiagramField Data,Rect Rect)> fields=new();
    private bool Full => scale>=.65f;
    private bool Summary => scale>=.35f && !Full;

    private Rect FrameBounds(DiagramFrame area)
    {
        var delta=PanOffset();
        return new Rect((float)frame.ToX(area.X,originX,scale)+delta.x,(float)frame.ToY(area.Y,originY,scale)+delta.y,
            (float)area.Width*scale,(float)area.Height*scale);
    }

    private static void Octagon(VertexHelper mesh, Rect r, float cut, Color c)
    {
        float n=Math.Min(cut,Math.Min(r.height,r.width)*.42f);
        float x=r.x, y=r.y, a=r.xMax, b=r.yMax;
        int i=mesh.currentVertCount;
        void Add(float p,float q)=>mesh.AddVert(new Vector3(p,-q),c,Vector2.zero);
        Add(x+n,y);Add(a-n,y);Add(a,y+n);Add(a,b-n);Add(a-n,b);Add(x+n,b);Add(x,b-n);Add(x,y+n);
        for(int j=1;j<7;j++)mesh.AddTriangle(i,i+j,i+j+1);
    }

    private static Rect Pad(Rect r,float m)=>new(r.x-m,r.y-m,r.width+2*m,r.height+2*m);
    private static void Corners(VertexHelper vh,Rect r,float s,Color c)
    {
        for(int i=0;i<4;i++)
        {
            float x=i%2==0?1:-1,y=i<2?1:-1;
            Vector2 p=new(x>0?r.x:r.xMax,y>0?r.y:r.yMax);
            Vector2 a=new(s*x,0),b=new(0,s*y);
            Line(vh,p+a*20,p+a*8,s*2.6f,c);
            Line(vh,p+a*8,p+b*8,s*2.6f,c);
            Line(vh,p+b*8,p+b*20,s*2.6f,c);
            Line(vh,p+a,p+b,s*3,c);
        }
    }
    private static void Disc(VertexHelper m,Vector2 center,float r,Color c)
    {
        int first=m.currentVertCount;
        for(int i=0;i<14;i++)
        {
            float t=i*Mathf.PI/7;
            m.AddVert(new Vector3(center.x+r*Mathf.Cos(t),-center.y+r*Mathf.Sin(t)),c,Vector2.zero);
        }
        for(int j=1;j<13;j++) m.AddTriangle(first,first+j,first+j+1);
    }
    private static void PortShape(VertexHelper m,Vector2 p,string type,float s,Color color,bool on)
    {
        void Shape(float r,Color c)
        {
            float a=r*s;
            if(type=="Execution")
                Quad(m,p+new Vector2(-a*.76f,-a),p+new Vector2(a,0),p+new Vector2(-a*.76f,a),p+new Vector2(-a*.76f,0),c);
            else if(type=="Boolean")
                Quad(m,p+Vector2.up*a,p+Vector2.right*a,p-Vector2.up*a,p-Vector2.right*a,c);
            else Disc(m,p,a,c);
        }
        var lower=p;
        for(int i=0;i<(type=="Actors"?2:1);i++)
        {
            if(type=="Actors")p=lower+new Vector2((i==0?4:-4)*s,0);
            Shape(8.5f,Night);Shape(7,color);
            if(!on)Shape(4.7f,Night);
            if(type=="Actor"||type=="Actors")
            {
                if(!on)Disc(m,p,3.6f*s,color);
                Disc(m,p,2.3f*s,Night);
            }
        }
    }

    private Rect FieldRect(DiagramNode n,DiagramField f)
    {
        var rect=rectangles[n];
        float space=rect.width/scale;
        float width=Mathf.Min(space-f.Label.Length*16-39,Mathf.Max(114,32+f.Value.Length*16));
        if(f.Kind=="text")width=space-44-f.Label.Length*16;
        width=Mathf.Clamp(width,80,space-36);
        return new Rect(rect.xMax-(width+15)*scale,rect.y+(45+36*f.Row)*scale,width*scale,28*scale);
    }
    private void LayoutNode(DiagramNode n, Rect r, bool visible)
    {
        float s=scale;
        if(visible&&scale>=.35f)
        {
            if(Summary)
            {
                if(n.Badge.Length>0)Label(n,n.Badge,new Rect(r.x,r.y-18,r.width,17),12,true,true,Selection);
                float fontSize=Mathf.Clamp(23*s,11,15);
                Label(n,n.Title,new Rect(r.x+7,r.y,r.width-14,Math.Min(r.height,36*s+5)),fontSize,true,false);
                if(n.Detail.Length>0 && r.height>39)
                    Label(n,n.Detail,new Rect(r.x+7,r.y+36*s+6,r.width-14,Math.Max(16,r.height-36*s-10)),fontSize*.91f,false,false,Muted);
            }
            else
            {
                Label(n,n.Title,new Rect(r.x+43*s,r.y,r.width-73*s,37*s),19*s,true,false,Caption);
                if(n.Badge.Length>0)Label(n,n.Badge,new Rect(r.x,r.y-27*s,r.width,25*s),16*s,true,true,Selection);
                foreach(var f in n.Fields)
                {
                    var box=FieldRect(n,f);
                    if(!box.Overlaps(viewport))continue;
                    fields.Add((n,f,box));
                    var c=f.Kind=="invalid"?Negative:f.Kind=="linked"?Cyan:Caption;
                    if(f.Kind=="linked")
                        foreach(var p in n.Ports)if(!p.Output&&p.Id==f.Port){c=PortColor(p);break;}
                    if(n.Style=="note"&&f.Kind=="text")
                    {
                        Label(n,f.Value,new Rect(r.x+14*s,r.y+44*s,r.width-28*s,r.height-50*s),16*s,false,false,Caption,false,true);
                        continue;
                    }
                    Label(n,f.Label,new Rect(r.x+17*s,box.y,box.x-r.x-21*s,box.height),16*s,false,false,f.Kind=="invalid"?Negative:Muted);
                    float left=f.Kind switch {"number"=>26,"linked" or "invalid" or "status"=>23,_=>4};
                    float right=f.Kind switch {"number"=>26,"choice" or "status"=>22,_=>4};
                    var value=new Rect(box.x+left*s,box.y,box.width-(left+right)*s,box.height);
                    Label(n,string.IsNullOrEmpty(f.Value)&&f.Kind=="text"?"未命名":f.Value,value,16*s,false,false,c,true);
                }
            }
        }
        int inputs=0,outputs=0;
        foreach(var port in n.Ports)
        {
            int index=port.Output?outputs++:inputs++;
            float y=r.y+(59+36*(port.Row<0?index:port.Row))*s;
            y=Math.Min(y,r.yMax-9*s);
            if(Summary)y=Mathf.Lerp(r.y+10,r.yMax-6,Mathf.InverseLerp(r.y+36*s,r.yMax,y));
            sockets[(n.Id,port.Output,port.Id)]=new Socket(n,port,new Vector2(port.Output?r.xMax:r.x,y));
            if(!visible||!Full||y<viewport.yMin-16*s||y>viewport.yMax+16*s)continue;
            bool isField=false;
            if(!port.Output)foreach(var f in n.Fields)if(f.Port==port.Id){isField=true;break;}
            if(isField)continue;
            float pad=17*s;
            var slot=new Rect(port.Output?r.center.x:r.x+pad,y-15*s,r.width*.5f-pad,30*s);
            Label(n,port.Label,slot,16*s,false,port.Output,port.SignalType=="Execution"?Selection:PortColor(port));
        }
    }
    private void DrawFrames(VertexHelper m)
    {
        foreach(var area in model.Frames)
        {
            var r=FrameBounds(area);
            if(!r.Overlaps(viewport))continue;
            Octagon(m,r,9,new Color(.19f,.15f,.29f,.65f));
            Stroke(m,r,1.1f,new Color(.71f,.57f,.39f,.78f));
            Line(m,new Vector2(r.x+12*scale,r.y+54*scale),new Vector2(r.xMax-12*scale,r.y+54*scale),1,Edge);
            DiagramGlyph.Draw(m,"Layers",r.x+25*scale,r.y+26*scale,22*scale,Selection);
        }
    }

    private void DrawNodes(VertexHelper m,int first)
    {
        for(int i=first;i<Math.Min(model.Nodes.Count,first+Batch);i++)
        {
            var n=model.Nodes[i];var r=rectangles[n];
            if(!viewport.Overlaps(r))continue;
            var tone=DiagramGlyph.Tint(n.Style);
            float s=scale;
            if(s<.35f)
            {
                if(r.width<3||r.height<3){Fill(m,r,tone);continue;}
                Octagon(m,r,3,n.Selected?Selection:tone);
                Octagon(m,Pad(r,-1),2,Color.Lerp(Night,tone,.33f));
                Fill(m,new Rect(r.x+2,r.y+2,Math.Max(0,r.width-4),Math.Min(6,r.height*.24f)),tone);
                if(n.Selected)Corners(m,Pad(r,2),Math.Min(.64f,s*2),Selection);
                continue;
            }
            Octagon(m,new Rect(r.x+1,r.y+4*s,r.width+s,r.height+s),8*s,new Color(.021f,.019f,.073f,.85f));
            Octagon(m,r,8*s,n.Selected?Selection:n.Folded?new Color32(176,138,94,255):Edge);
            var inside=Pad(r,-Math.Max(1,(n.Selected?2:1.3f)*s));
            Color body=n.Style=="note"?new Color32(49,39,53,255):new Color32(26,23,51,255);
            Octagon(m,inside,7*s,body);
            float h=(Full?37:36)*s;
            var header=new Rect(inside.x,inside.y,inside.width,h);
            Color band=n.Style switch
            {
                "entry"=>new Color32(75,54,51,255),"effect"=>new Color32(59,45,91,255),
                "read"=>new Color32(30,58,87,255),"flow"=>new Color32(79,46,67,255),
                "cond"=>new Color32(78,43,74,255),"actor"=>new Color32(29,61,65,255),
                "math"=>new Color32(30,65,83,255),"variable"=>new Color32(52,54,94,255),
                _=>new Color32(60,48,68,255)
            };
            Octagon(m,header,7*s,band);
            Fill(m,new Rect(header.x,header.yMax-9*s,header.width,9*s),band);
            Fill(m,new Rect(header.x,header.yMax-s,header.width,s),Color.Lerp(tone,body,.44f));
            if(n.Selected)Corners(m,Pad(r,5*s),s,Selection);
            if(!Full)continue;
            DiagramGlyph.Draw(m,n.Icon,r.x+23*s,r.y+19*s,22*s,tone);
            Line(m,new Vector2(r.x+9*s,r.y+2*s),new Vector2(r.x+39*s,r.y+2*s),1.7f*s,tone);
            Line(m,new Vector2(r.x+2*s,r.y+9*s),new Vector2(r.x+9*s,r.y+2*s),1.8f*s,tone);
            if(n.Issue||n.Folded)DiagramGlyph.Draw(m,n.Issue?"Warn":"Fold",r.xMax-18*s,r.y+19*s,19*s,n.Issue?Negative:tone);
            else for(int p=0;p<4;p++)Fill(m,new Rect(r.xMax-(21-p%2*6)*s,r.y+(14+p/2*6)*s,3*s,3*s),Color.Lerp(body,tone,.6f));
            foreach(var f in n.Fields)
            {
                var v=FieldRect(n,f);
                if(!viewport.Overlaps(v))continue;
                if(f.Kind=="invalid")
                {
                    Octagon(m,new Rect(r.x+6*s,v.y-s,r.width-12*s,v.height+2*s),3*s,new Color32(67,32,53,255));
                    DiagramGlyph.Draw(m,"Warn",v.x+11*s,v.center.y,16*s,Negative);
                }
                else if(f.Kind=="linked")
                {
                    var ink=sockets.TryGetValue((n.Id,false,f.Port),out var pin)?PortColor(pin.Port):Cyan;
                    DiagramGlyph.Draw(m,"Link",v.x+11*s,v.center.y,16*s,ink);
                }
                else if(n.Style!="note")
                {
                    Octagon(m,v,3*s,Edge);Octagon(m,Pad(v,-1),2*s,Night);
                    if(f.Kind=="number")
                    {
                        foreach(int dir in Directions)
                        {
                            float x=dir<0?v.x+14*s:v.xMax-14*s;
                            Fill(m,new Rect(x-13*s,v.y+2*s,26*s,24*s),new Color32(42,36,67,255));
                            DiagramGlyph.Draw(m,dir<0?"Equal":"Plus",x,v.center.y,17*s,Selection);
                        }
                    }
                    else if(f.Kind=="choice"||f.Kind=="status")
                    {
                        DiagramGlyph.Draw(m,"Down",v.xMax-13*s,v.center.y,15*s,Selection);
                        if(f.Kind=="status")DiagramGlyph.Draw(m,"Hex",v.x+13*s,v.center.y,17*s,Selection);
                    }
                }
            }
        }
    }
    private static readonly int[] Directions={-1,1};

    private void DrawPorts(VertexHelper m,int first)
    {
        if(first==0)DrawLegend(m);
        if(scale<.35f)return;
        for(int i=first;i<Math.Min(ports.Count,first+PortBatch);i++)
        {
            var (n,p)=ports[i];
            if(!sockets.TryGetValue((n.Id,p.Output,p.Id),out var socket))continue;
            var pt=socket.Position;
            if(!viewport.Contains(pt)||Covered(n,new Rect(pt,Vector2.one)))continue;
            bool on=attached.Contains((n.Id,p.Output,p.Id));
            Color tone=p.Required&&!on&&!p.Output?Negative:PortColor(p);
            float s=Math.Clamp(scale,.72f,1.65f);
            if(drag==DragKind.Port && startSocket is Socket start && !ReferenceEquals(start.Port,p))
            {
                if(start.Port.Accepts(p)&&n!=start.Node)
                {
                    Disc(m,pt,12*s,Color.Lerp(Night,tone,.46f));s*=1.15f;
                }
                else tone=Color.Lerp(tone,Night,.65f);
            }
            PortShape(m,pt,p.SignalType,s,tone,on);
        }
    }

    // Captions belong to the viewport. Reuse slots across panning, zooming and edits.
    // The isolated editor supplies its substitute font before Bind. No preview font is packaged.
    internal Font? PreviewTypeface;
    private readonly List<Graphic> captions=new();

    private Graphic CaptionAt(Transform owner,string name)
    {
        var go=Child(name,owner).gameObject;
        go.layer=gameObject.layer;
        if(PreviewTypeface!=null)
        {
            var native=go.AddComponent<Text>();
            native.font=PreviewTypeface;native.supportRichText=false;
            native.raycastTarget=false;
            native.verticalOverflow=VerticalWrapMode.Truncate;
            return native;
        }
        var tmp=go.AddComponent<TextMeshProUGUI>();
        tmp.raycastTarget=false;tmp.richText=false;
        tmp.overflowMode=TextOverflowModes.Ellipsis;
        if(font!=null)tmp.font=font;
        return tmp;
    }
    private static void Place(RectTransform rect,Rect where)
    {
        rect.anchorMin=rect.anchorMax=rect.pivot=new Vector2(0,1);
        rect.anchoredPosition=new Vector2(where.x,-where.y);
        rect.sizeDelta=where.size;
    }

    private static void Typeset(Graphic graphic,string value,float size,bool bold,Color ink,bool right=false,bool center=false,bool wrap=false)
    {
        graphic.color=ink;
        if(graphic is TMP_Text text)
        {
            text.text=value;text.fontSize=size;
            text.fontStyle=bold?FontStyles.Bold:FontStyles.Normal;
            text.textWrappingMode=wrap?TextWrappingModes.Normal:TextWrappingModes.NoWrap;
            text.alignment=wrap?TextAlignmentOptions.TopLeft:center?TextAlignmentOptions.Midline:right?TextAlignmentOptions.MidlineRight:TextAlignmentOptions.MidlineLeft;
        }
        else if(graphic is Text label)
        {
            label.text=value;label.fontSize=Math.Max(8,Mathf.RoundToInt(size));
            label.fontStyle=bold?FontStyle.Bold:FontStyle.Normal;
            label.alignment=wrap?TextAnchor.UpperLeft:center?TextAnchor.MiddleCenter:right?TextAnchor.MiddleRight:TextAnchor.MiddleLeft;
            label.horizontalOverflow=HorizontalWrapMode.Wrap;
            label.resizeTextForBestFit=!wrap;
            label.resizeTextMinSize=Math.Max(8,label.fontSize-3);label.resizeTextMaxSize=label.fontSize;
        }
    }

    private void Label(DiagramNode? owner,string value,Rect where,float size,bool bold,bool alignRight,Color? ink=null,bool center=false,bool wrap=false)
    {
        if(string.IsNullOrEmpty(value)||size<6||where.width<9||where.height<6||!viewport.Overlaps(where)||
            owner!=null&&Covered(owner,where))return;
        if(labelCount==captions.Count)captions.Add(CaptionAt(labelsRoot,"DiagramLabel"));
        var label=captions[labelCount++];
        label.gameObject.SetActive(true);
        Place(label.rectTransform,where);
        Typeset(label,value,size,bold,ink??foreground,alignRight,center,wrap);
    }
}
