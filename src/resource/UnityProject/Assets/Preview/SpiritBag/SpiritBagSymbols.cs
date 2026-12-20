#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Gui.Preview
{
    public abstract partial class SpiritDetailPreview
    {
        // Preview symbols for stats, tabs and the default passive.
        static readonly string[] Marks={
            "12 21 3 12 2 7 5 4 9 4 12 7 15 4 19 4 22 7 21 12 12 21",
            "3 21 8 16;4 12 12 20;7 14 15 5 22 2 19 9 10 17",
            "12 2 21 6 20 15 17 19 12 22 7 19 4 15 3 6 12 2;12 7 12 16",
            "12 2 20 12 12 22 4 12 12 2;12 9 12 15;9 12 15 12",
            "3 19 7 10 14 5 22 4 20 13 15 18 8 18;3 22 15 12",
            "2 21 22 21;4 19 4 10 8 10 8 19;10 19 10 3 14 3 14 19;16 19 16 7 20 7 20 19",
            "3 7 12 4 18 19 9 22 3 7;15 4 21 5 20 18;8 11 12 13;11 10 9 14",
            "12 2 21 7 16 13 15 20 12 22 9 20 8 13 3 7 12 2;8 8 12 12 16 8;12 12 12 18",
            "2 12 7 7 12 5 17 7 22 12 17 17 12 19 7 17 2 12;12 8 15 12 12 16 9 12 12 8"
        };
        protected Sprite PaintIcon(string key,int size,Func<Vector2,Color> pixel)
        {
            if(images.TryGetValue(key,out var cached))return cached;
            var texture=Own(new Texture2D(size,size,TextureFormat.RGBA32,false));
            var colors=new Color32[size*size];
            for(int y=0;y<size;y++)for(int x=0;x<size;x++)
                colors[(size-y-1)*size+x]=pixel(new Vector2(x+.5f,y+.5f)/size);
            texture.SetPixels32(colors);texture.Apply(false,true);
            texture.wrapMode=TextureWrapMode.Clamp;
            return images[key]=Own(Sprite.Create(texture,new Rect(0,0,size,size),Vector2.one*.5f,100,0,SpriteMeshType.FullRect));
        }
        public Sprite Glyph(int number)
        {
            string key="Symbol"+number;
            if(images.TryGetValue(key,out var cached))return cached;
            return SymbolPath(key,Marks[number],number<Tones.Length?Tones[number]:Gold);
        }
        protected Sprite SymbolPath(string key,string outline,Color color)
        {
            var paths=outline.Split(';').Select(s=>s.Split(' ').Select(int.Parse).ToArray()).ToArray();
            return PaintIcon(key,96,p=>{
                float distance=24;
                foreach(int[] points in paths)for(int i=2;i<points.Length;i+=2)
                {
                    var a=new Vector2(points[i-2],points[i-1]);
                    var line=new Vector2(points[i],points[i+1])-a;
                    var delta=p*24-a;
                    distance=Mathf.Min(distance,(delta-line*Mathf.Clamp01(Vector2.Dot(delta,line)/line.sqrMagnitude)).magnitude);
                }
                Color c=color;c.a=Mathf.Clamp01((1.2f-distance)*2);return c;
            });
        }
        public Sprite Seal(bool ring=false)
        {
            Color dark=Hue("151430"),light=Hue("3E3655"),gold=Hue("FADB89"),edge=Hue("B9996A");
            return PaintIcon(ring?"GoldRing":"Medallion",192,p=>{
                float d=(p-Vector2.one*.5f).magnitude*2;
                if(d>1)return Color.clear;
                if(ring)return d>.942f?gold:Color.clear;
                if(d>.963f||d>.823f&&d<.845f)return edge;
                return Color.Lerp(light,dark,d);
            });
        }
    }
}
#endif
