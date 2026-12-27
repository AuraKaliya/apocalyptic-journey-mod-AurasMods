#nullable enable
using System;
using UnityEngine;

namespace Aura.Core.GUI
{
    public static class ToolboxLayout
    {
        // Fit the history sheet and rail between the lobby exit and invitation row.
        public const float DefaultHeight=.345f;

        // Inner corners of the native actions on the right. All values use the
        // overlay's bottom-left coordinates, even when the game uses another canvas.
        public readonly struct Clearance
        {
            public readonly (float X,float Y) Upper,Lower;
            public Clearance((float X,float Y) upper,(float X,float Y) lower){Upper=upper;Lower=lower;}
            public static Clearance Lobby(float w,float h)=>new Clearance((w*.925f,h*.818f),(w*.795f,h*.175f));
            public static Clearance Battle(float w,float h)=>new Clearance(default,(w*.83f,h*.255f));
            public float Ceiling(float right,float top)=>Upper.Y>0&&right+8>Upper.X?Math.Min(top,Upper.Y-8):top;
            public float Floor(float right,float bottom)=>Lower.Y>0&&right+8>Lower.X?Math.Max(bottom,Lower.Y+8):bottom;
        }

        public static Clearance Measure(RectTransform host,Transform? source,bool lobby)
        {
            float w=host.rect.width,h=host.rect.height;
            var fallback=lobby?Clearance.Lobby(w,h):Clearance.Battle(w,h);
            if(source==null)return fallback;
            var canvas=host.GetComponentInParent<Canvas>()?.rootCanvas;
            static Camera? CameraFor(Canvas? c)=>c==null||c.renderMode==RenderMode.ScreenSpaceOverlay?null:c.worldCamera;
            (float X,float Y) Corner(string path,bool upper,(float X,float Y) backup)
            {
                var button=source.Find(path) as RectTransform;
                if(button==null||button.rect.width<=0||button.rect.height<=0)return backup;
                var native=button.GetComponentInParent<Canvas>()?.rootCanvas;
                float x=w,y=upper?h:0;
                var rect=button.rect;
                for(int i=0;i<4;i++)
                {
                    var world=button.TransformPoint(new Vector2(i<2?rect.xMin:rect.xMax,i%2==0?rect.yMin:rect.yMax));
                    Vector2 p;
                    if(native==canvas)p=host.InverseTransformPoint(world);
                    else if(!RectTransformUtility.ScreenPointToLocalPointInRectangle(host,
                        RectTransformUtility.WorldToScreenPoint(CameraFor(native),world),CameraFor(canvas),out p))return backup;
                    p-=host.rect.min;
                    x=Math.Min(x,p.x);y=upper?Math.Min(y,p.y):Math.Max(y,p.y);
                }
                // During page transitions the host may not have positioned the button yet.
                return x>=w||y<=0||y>=h||(upper?y<h*.5f:y>h*.5f)?backup:(x,y);
            }
            return lobby?new Clearance(Corner("ExitGame",true,fallback.Upper),Corner("ForeBack/Button",false,fallback.Lower)):
                new Clearance(default,Corner("ClockBoard/结束回合",false,fallback.Lower));
        }

        public static (float X,float Y,float Size,float Step) Dock(float w,float h,bool right,float height,
            float? dragCenter=null,float bottom=.13f,Clearance clearance=default,int tools=0)
        {
            float size=Math.Min(70,Math.Min(w*.14f,h*.15f)),step=size+6;
            float edge=Math.Max(10,Math.Min(18,w*.012f));
            float x=dragCenter.HasValue?Math.Max(0,Math.Min(w-size,dragCenter.Value-size/2)):right?w-edge-size:edge;
            float end=x+size+(right||tools==0?0:14+tools*step);
            float min=clearance.Floor(end,h*bottom-3)+3,max=clearance.Ceiling(end,h*.87f+3)-step+3;
            float y=Math.Max(min,Math.Min(max,h*height-size/2));
            return (x,y,size,step);
        }

        // Host coordinates start at bottom left. Align to the outer edge of the
        // button, leaving the whole tool strip reachable on either dock.
        public static (float X,float Y,float Scale) Place(float w,float h,float x,float y,float size,float step,
            bool right,float width,float height,bool pinned=false,Clearance clearance=default)
        {
            if(pinned)
            {
                float cap=clearance.Ceiling(w,h*.905f);
                float factor=Math.Max(.01f,Math.Min(1,Math.Min((w-20)/width,(cap-clearance.Floor(w,0))/height)));
                float px=Math.Max(10,w*.99f-width*factor),py=cap-height*factor;
                if(px>x+size+8||px+width*factor<x-8||py>y+size+8||py+height*factor<y-8)
                    return (px,py,factor);
            }
            float gap=Math.Max(0,(step-size)/2)+8;
            float top=y+size+gap,bottom=y-gap;
            float end=right?Math.Max(x+size,10+width):x+width;
            float up=clearance.Ceiling(end,h*.88f)-top,down=bottom-clearance.Floor(end,h*.12f);
            bool above=up>=down;
            float scale=Math.Max(.01f,Math.Min(1,Math.Min((w-20)/width,Math.Max(up,down)/height)));
            float left=right?x+size-width*scale:x;
            return (Math.Max(10,Math.Min(w-10-width*scale,left)),above?top:bottom-height*scale,scale);
        }
    }
}
