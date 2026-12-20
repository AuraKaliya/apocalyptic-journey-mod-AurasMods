#nullable enable
using System;
using System.Collections.Generic;

namespace Aura.Core.Api.GUI
{
    /// <summary>Bindings for one inactive, provider-owned GUI prefab. No Unity objects or callbacks cross this boundary.</summary>
    public sealed class PanelSheet
    {
        public enum Kind { Visible, Text, Image, Portrait, Resource, Button, Shortcut, Rect, Chart, Scroll, Repeat, Tint }
        [Serializable]
        public struct Axes
        {
            public int First,Second,Third,Fourth;
            internal Axes(IReadOnlyList<int> values)
            {First=values[0];Second=values[1];Third=values[2];Fourth=values[3];}
            public int[] Values()=>new[]{First,Second,Third,Fourth};
        }
        [Serializable]
        public struct Part
        {
            public Kind Type;
            public string Path,Value,Color,Key;
            public int X,Y,Width,Height;
            public bool Enabled,Jump;
            public string ReturnPath;
            public Axes Actual,Baseline;
        }

        public const int Unchanged=int.MinValue;
        public string Bundle {get;}
        public string Prefab {get;}
        public string Palette {get;}
        public IReadOnlyList<Part> Parts {get;}
        readonly List<Part> items=new();
        bool published;
        public PanelSheet(string bundle,string prefab,string palette)
        {
            if(string.IsNullOrEmpty(bundle)||!bundle.EndsWith(".bundle",StringComparison.Ordinal)||bundle.IndexOfAny(new[]{'/','\\',':'})>=0||
                !prefab.StartsWith("Assets/",StringComparison.Ordinal)||!prefab.EndsWith(".prefab",StringComparison.Ordinal)||
                !palette.StartsWith("Assets/",StringComparison.Ordinal)||!palette.EndsWith(".asset",StringComparison.Ordinal))
                throw new ArgumentException("Expected a GUI bundle, prefab and sprite palette.");
            Bundle=bundle;Prefab=prefab;Palette=palette;Parts=items.AsReadOnly();
        }
        internal void Seal()=>published=true;
        void Add(Kind type,string path,string value="",string color="",string key="",bool enabled=true,
            int x=Unchanged,int y=Unchanged,int w=Unchanged,int h=Unchanged,
            string returnPath="",bool jump=false,Axes actual=default,Axes baseline=default)
        {
            if(published||items.Count>=1024)throw new InvalidOperationException("Invalid panel state.");
            if(string.IsNullOrEmpty(path)||path.Contains("..")||path.StartsWith("/",StringComparison.Ordinal))
                throw new ArgumentException(nameof(path));
            items.Add(new Part{Type=type,Path=path,Value=value,Color=color,Key=key,Enabled=enabled,X=x,Y=y,Width=w,Height=h,
                ReturnPath=returnPath,Jump=jump,Actual=actual,Baseline=baseline});
        }
        public void Visible(string path,bool visible)=>Add(Kind.Visible,path,enabled:visible);
        public void Text(string path,string text,string color="")=>Add(Kind.Text,path,text,color);
        public void Image(string path,string sprite,string tint="",bool pixelBorder=false)=>Add(Kind.Image,path,sprite,tint,enabled:pixelBorder);
        public void Tint(string path,string color)=>Add(Kind.Tint,path,color:color);
        public void Resource(string path,string resource)=>Add(Kind.Resource,path,resource);
        public void Portrait(string path,string appearanceKey,int maxWidth,int maxHeight)
            =>Add(Kind.Portrait,path,key:appearanceKey,w:maxWidth,h:maxHeight);
        public void Button(string path,string key,string label,bool enabled=true)=>Add(Kind.Button,path,label,key:key,enabled:enabled);
        public void Shortcut(string key,string label,bool enabled=true)=>Add(Kind.Shortcut,key,label,key:key,enabled:enabled);
        public void Rect(string path,int x=Unchanged,int y=Unchanged,int width=Unchanged,int height=Unchanged)
            =>Add(Kind.Rect,path,x:x,y:y,w:width,h:height);
        public void Radar(string path,IReadOnlyList<int> actual,IReadOnlyList<int> baseline)
        {
            if(actual.Count!=4||baseline.Count!=4)throw new ArgumentException("Four axes required.");
            Add(Kind.Chart,path,actual:new Axes(actual),baseline:new Axes(baseline));
        }
        /// <summary>Clone a non-scripted slot when a real collection exceeds the authored examples.</summary>
        public void Repeat(string path,string template,int x,int y)=>Add(Kind.Repeat,path,template,x:x,y:y);
        /// <summary>The fixed viewport keeps scroll state by page identity. Returning restores the source control.</summary>
        public void Scroll(string path,string page,string jumpLabel,int section,bool showNote=false,string returnPath="",bool jump=false)
            =>Add(Kind.Scroll,path,jumpLabel,key:page,enabled:showNote,y:section,returnPath:returnPath,jump:jump);
    }
}
