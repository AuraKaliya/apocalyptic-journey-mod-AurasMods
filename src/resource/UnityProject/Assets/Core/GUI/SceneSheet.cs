#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;

namespace Aura.Core.Api.GUI
{
    public enum SceneInk { Ivory, Gold, Soft, Mint, Coral, Lilac }
    public enum SceneStyle { Text, Row, Selected, Action, Primary, Tab, Icon, Bar, Rule, Close }
    public enum ScenePlace { Normal, Side, Pin, Dress }

    /// <summary>One independent scene window. All coordinates use the top left of its local design area.</summary>
    public sealed class SceneSheet
    {
        public sealed class Part
        {
            public readonly string Key,Text,Icon;
            public readonly int X,Y,W,H,Size,Align;
            public readonly bool Enabled;
            public readonly SceneInk Ink;
            public readonly SceneStyle Style;
            public readonly double Value;
            internal Part(string key,string text,int x,int y,int w,int h,int size,int align,SceneInk ink,
                SceneStyle style,bool enabled,string icon,double value)
            {
                Key=key; Text=text; X=x; Y=y; W=w; H=h; Size=size; Align=align;
                Ink=ink; Style=style; Enabled=enabled; Icon=icon; Value=value;
            }
        }
        public int Width {get;}
        public int Height {get;}
        public ScenePlace Place {get;}
        public IReadOnlyList<Part> Parts {get;}
        private readonly List<Part> items=new List<Part>();
        private bool sealedSheet;

        public SceneSheet(int width,int height,string title,string icon,ScenePlace place=ScenePlace.Normal,
            bool back=false,bool pin=false)
        {
            if(width<240||width>900||height<96||height>820)throw new ArgumentOutOfRangeException();
            Width=width; Height=height; Place=place; Parts=items.AsReadOnly();
            bool small=place==ScenePlace.Pin;
            int h=small?44:60, start=back?54:16;
            if(back)Button("Back","‹",10,5,42,h-10,SceneStyle.Close,size:32);
            Add("","",start,small?8:14,small?28:34,small?28:34,0,0,SceneInk.Gold,SceneStyle.Icon,icon:icon);
            Label(title,start+(small?34:45),1,width-start-(pin?150:100),h-2,small?21:27,SceneInk.Gold);
            if(pin)Button("Pin",small?"取消固定":"固定",width-(small?142:118),5,small?94:64,h-10,SceneStyle.Close,size:18,icon:"Pin");
            Button("Close","×",width-51,4,43,h-8,SceneStyle.Close,size:34);
            Add("","",16,h-1,width-32,2,0,0,SceneInk.Gold,SceneStyle.Rule);
        }
        private void Add(string key,string text,int x,int y,int w,int h,int size,int align,SceneInk ink,SceneStyle style,
            bool enabled=true,string icon="",double value=0)
        {
            if(sealedSheet)throw new InvalidOperationException("Scene already published.");
            if(w<1||h<1||x<0||y<0||x+w>Width||y+h>Height||items.Count>=256)
                throw new ArgumentOutOfRangeException(nameof(x),$"{key} ({x},{y},{w},{h}) in {Width}x{Height}");
            items.Add(new Part(key,text??"",x,y,w,h,size,align,ink,style,enabled,icon,value));
        }
        public void Label(string text,int x,int y,int w,int h,int size=21,SceneInk ink=SceneInk.Ivory,int align=-1)
            =>Add("",text,x,y,w,h,size,align,ink,SceneStyle.Text);
        public void Button(string key,string text,int x,int y,int w,int h,SceneStyle style=SceneStyle.Action,
            bool enabled=true,int size=20,int align=0,string icon="")
            =>Add(key,text,x,y,w,h,size,align,style==SceneStyle.Primary||style==SceneStyle.Close?SceneInk.Gold:SceneInk.Ivory,style,enabled,icon);
        public void Row(int y,int height,string key="",bool selected=false,int inset=18)
            =>Add(key,"",inset,y,Width-2*inset,height,0,0,SceneInk.Ivory,selected?SceneStyle.Selected:SceneStyle.Row);
        public void Bar(int x,int y,int w,int h,double fraction,SceneInk color=SceneInk.Gold)
            =>Add("","",x,y,w,h,0,0,color,SceneStyle.Bar,value:Math.Max(0,Math.Min(1,fraction)));
        public void Footer(string key,string title,bool enabled=true)
            =>Button(key,title,20,Height-62,Width-40,43,SceneStyle.Primary,enabled);
        public void Tabs(int y,IReadOnlyList<(string Key,string Title)> tabs,string selected)
        {
            int step=(Width-36)/tabs.Count;
            for(int i=0;i<tabs.Count;i++)Button(tabs[i].Key,tabs[i].Title,18+step*i,y,step-3,39,
                tabs[i].Key==selected?SceneStyle.Primary:SceneStyle.Tab);
        }
        public void Seal()
        {
            if(items.Where(p=>p.Key.Length!=0).GroupBy(p=>p.Key).Any(g=>g.Count()>1))
                throw new ArgumentException("Duplicate scene action.");
            sealedSheet=true;
        }
        public void ScoreLine(int y,string total,string rate)
        {
            int half=Width/2;
            Label("总伤害",25,y,77,40,19,SceneInk.Soft);
            Label(total,103,y,half-124,40,26,SceneInk.Ivory,1);
            Label("队伍 DPT",half+12,y,95,40,19,SceneInk.Gold);
            Label(rate,half+110,y,half-136,40,26,SceneInk.Gold,1);
        }
        public void Contribution(int y,string key,string name,string damage,string percent,double fraction,bool alternate)
        {
            Row(y,51,key);
            Label(name,30,y+1,Width-249,34,20);
            Label(damage,Width-218,y+1,110,34,21,SceneInk.Ivory,1);
            Label(percent,Width-104,y+1,71,34,18,SceneInk.Soft,1);
            Bar(32,y+37,Width-64,7,fraction,alternate?SceneInk.Lilac:SceneInk.Gold);
        }
        public static SceneSheet PinnedScore(string rounds,string total,string dpt,string members="")
        {
            var s=new SceneSheet(384,members.Length==0?117:150,"本场  "+rounds,"Dpt",ScenePlace.Pin,pin:true);
            s.Label("总伤害",19,54,72,44,18,SceneInk.Soft);
            s.Label(total,91,54,94,44,23);
            s.Label("队伍 DPT",187,54,91,44,18,SceneInk.Gold);
            s.Label(dpt,278,54,87,44,24,SceneInk.Gold,1);
            if(members.Length>0)s.Label(members,19,98,346,35,18,SceneInk.Ivory,0);
            return s;
        }
        public static SceneSheet Dressing(string title,string status,bool reset,bool apply)
            => Dressing(title,status,reset,apply,true);
        public static SceneSheet Dressing(string title,string status,bool reset,bool apply,bool canManage)
        {
            var s=new SceneSheet(370,300,"角色皮肤","Cape",ScenePlace.Dress);
            s.Row(76,63);
            s.Button("Prev","‹",25,86,43,43,SceneStyle.Action,size:32);
            s.Label(title,72,80,226,54,26,SceneInk.Ivory,0);
            s.Button("Next","›",302,86,43,43,SceneStyle.Action,size:32);
            s.Label(status,20,140,330,43,20,SceneInk.Gold,0);
            s.Button("Reset","恢复默认",21,185,canManage?158:328,39,enabled:reset);
            if(canManage)s.Button("Manage","管理皮肤",191,185,158,39);
            s.Button("Cancel","取消",21,236,158,45);
            s.Button("Apply","应用",191,236,158,45,SceneStyle.Primary,apply);
            return s;
        }
    }
}
