#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Aura.Core.Presentation;

namespace Aura.Gui.Preview
{
    public sealed partial class FamiliarHousePreview
    {
        static readonly string[] Glyphs={
            "7 19 6 16 10 11 14 11 18 16 17 19 12 18 7 19;4 8 6 10 5 13 2 11 4 8;9 3 11 6 9 9 7 6 9 3;15 3 17 6 15 9 13 6 15 3;20 8 22 11 19 13 18 10 20 8",
            "4 21 17 8;7 18 5 14 6 10 9 7 21 2 20 12 17 16 13 18 7 18;12 14 16 14",
            "12 2 15 9 22 12 15 15 12 22 9 15 2 12 9 9 12 2;3 2 3 6;1 4 5 4;21 18 21 22;19 20 23 20",
            "3 4 4 9 9 7;4 9 7 4 13 3 18 5 21 10;21 20 20 15 15 17;20 15 17 20 11 21 6 19 3 14;12 8 16 12 12 16 8 12 12 8",
            "4 4 4 10 10 10;4 10 7 5 12 3 19 6 21 12 18 19 12 21 6 18;12 7 12 13 16 15",
            "2 4 7 3 12 5 17 3 22 4 22 20 17 19 12 21 7 19 2 20 2 4;12 5 12 21;17 4 17 11 19 9 21 11",
            "2 4 22 4 14 13 14 19 10 21 10 13 2 4","3 5 12 5;3 10 10 10;3 15 9 15;17 3 17 21;13 17 17 21 21 17",
            "3 3 10 3 10 10 3 10 3 3;14 3 21 3 21 10 14 10 14 3;3 14 10 14 10 21 3 21 3 14;14 14 21 14 21 21 14 21 14 14",
            "2 11 12 3 22 11;5 9 5 21 19 21 19 9;10 21 10 15 14 15 14 21",
            "4 16 17 3 21 7 8 20 3 21 4 16;14 6 18 10;12 21 21 21",
            "5 10 19 10 19 21 5 21 5 10;8 10 8 5 11 3 14 3 16 5 16 10;12 14 12 17",
            "4 12 10 18 21 5","4 12 20 12;12 4 12 20"
        };
        Sprite Mark(int i)=>SymbolPath("House"+i,Glyphs[i],Gold);
        void IconLabel(Transform r,string path,string label,int mark)
        {
            var root=At(r,path);
            var t=Write(root,"Label",label);
            float width=root.rect.width,size=Mathf.Min(t.resizeTextMaxSize,(width-48)/label.Length);
            t.resizeTextMaxSize=Mathf.FloorToInt(size);
            t.alignment=TextAnchor.MiddleCenter;
            float total=label.Length*size+37,offset=(width-total)/2;
            var icon=Show(root,"Icon",Mark(mark)).rectTransform;
            icon.anchoredPosition=new Vector2(offset,icon.anchoredPosition.y);
            var caption=At(root,"Label");
            caption.anchoredPosition=new Vector2(offset+31,-1);
            caption.sizeDelta=new Vector2(total-24,caption.sizeDelta.y);
        }
        string PathOf(string key)=>key.StartsWith("Host/",StringComparison.Ordinal)?
            Path.Combine(HostReference.Assets,key.Substring(5)):Path.Combine(Art,key.Substring("Terrias/".Length));
        Sprite Icon(string path)=>ImageFile(PathOf(path));
        public Sprite LiveArtwork(string file)=>ImageFile(file);
        public Sprite LivePortrait(string file,bool native)
        {
            var whole=ImageFile(file);
            if(!whole)throw new InvalidDataException(file);
            whole.texture.filterMode=FilterMode.Bilinear;
            if(!native)return whole;
            string key=Path.ChangeExtension(file,".asset");
            if(images.TryGetValue(key,out var slice))return slice;
            // Match the unpacked game's actual Sprite rect and normalized pivot, including fractional edges.
            var header=File.ReadLines(key).Take(24).Select(s=>s.Trim()).ToArray();
            float Number(string raw)=>float.Parse(raw,System.Globalization.CultureInfo.InvariantCulture);
            float Read(string field)=>Number(header.First(l=>l.StartsWith(field+": ",StringComparison.Ordinal)).Substring(field.Length+2));
            var region=new Rect(Read("x"),Read("y"),Read("width"),Read("height"));
            string pivot=header.Single(l=>l.StartsWith("m_Pivot: ",StringComparison.Ordinal));
            string[] coords=pivot.Substring(pivot.IndexOf('{')+1).TrimEnd('}').Split(',');
            var center=new Vector2(Number(coords[0].Split(':')[1]),Number(coords[1].Split(':')[1]));
            return images[key]=Own(Sprite.Create(whole.texture,region,center,Read("m_PixelsToUnits"),0,SpriteMeshType.FullRect));
        }
        Sprite PortraitOf(Member m)
        {
            if(images.TryGetValue(m.portrait,out var sprite))return sprite;
            var path=PathOf(m.portrait);
            if(!File.Exists(path))return images[m.portrait]=null;
            var texture=Own(new Texture2D(2,2,TextureFormat.RGBA32,true));
            if(!texture.LoadImage(File.ReadAllBytes(path)))throw new InvalidDataException(path);
            var bounds=InkBounds(texture,path);
            texture.wrapMode=TextureWrapMode.Clamp;
            texture.filterMode=FilterMode.Trilinear;
            texture.Apply(true,true);
            sprite=Own(Sprite.Create(texture,bounds,Vector2.one*.5f,100,0,SpriteMeshType.FullRect));
            sprite.name=m.id;
            return images[m.portrait]=sprite;
        }
        public static Rect InkBounds(Texture2D texture,string path)
        {
            int w=texture.width,h=texture.height,l=w,t=h,r=0,b=0;
            // Native preparation illustrations often occupy only a part of a 1920 × 1080 canvas.
            var pixels=texture.GetPixels32();
            for(int y=0;y<h;y++)for(int x=0;x<w;x++)
            {
                if(pixels[y*w+x].a<8)continue;
                l=Math.Min(l,x);t=Math.Min(t,y);r=Math.Max(r,x+1);b=Math.Max(b,y+1);
            }
            if(l>=r||t>=b)throw new InvalidDataException("Empty illustration: "+path);
            return new Rect(l,t,r-l,b-t);
        }
        public Dictionary<string,Sprite> HouseSymbols()
        {
            var symbols=new Dictionary<string,Sprite>{
                ["Light"]=Light(),["Fade"]=Fade(),["Plate"]=Plate(false),["LitPlate"]=Plate(true),
                ["Pad"]=Platform(false),["LitPad"]=Platform(true),["Pointer"]=Pointer(),
                ["Seal"]=Seal(),["Ring"]=Seal(true),["ChosenBall"]=Ball(true),["EmptyBall"]=Ball(false),
                ["DarkCheck"]=Check(),["Glyph7"]=Mark(2),["Glyph8"]=Mark(0)
            };
            for(int i=0;i<Glyphs.Length;i++)symbols.Add("Mark"+i,Mark(i));
            return symbols;
        }
        Sprite Fade()=>PaintIcon("Fade",96,p=>new Color(.118f,.106f,.22f,Mathf.SmoothStep(0,1,p.x)));
        Sprite Ball(bool on)=>PaintIcon(on?"ChosenBall":"EmptyBall",80,v=>{
            float d=(v-Vector2.one*.5f).magnitude;
            return d>.5f?Color.clear:on?Gold:d>.44f?Hue("746D88"):Hue("100E29");
        });
        Sprite Check()=>SymbolPath("DarkCheck",Glyphs[12],Hue("211638"));
        Sprite Light()=>PaintIcon("Light",128,p=>new Color(1,1,1,Mathf.Pow(Mathf.Clamp01(1-2*(p-Vector2.one*.5f).magnitude),1.3f)));
        void Glow(Transform parent,Member m,bool chosen=false)
        {
            var tint=chosen?Gold:Hue(m.tint);
            tint.a=chosen?.94f:.73f;
            Show(parent,"Glow",Light()).color=tint;
        }
        Sprite Platform(bool lit)=>PaintIcon(lit?"LitPad":"Pad",160,p=>{
            float d=2*(p-Vector2.one*.5f).magnitude;
            if(d>1)return Color.clear;
            if(d>.966f||d>.816f&&d<.832f)return lit?Hue("FFF4B6"):Hue("F5D5AAC0");
            return lit?Color.Lerp(Hue("E28F39C8"),Hue("FFDA75F0"),d):Color.Lerp(Hue("0C072BD0"),Hue("CDAEBA95"),d);
        });
        Sprite Plate(bool lit)=>PaintIcon(lit?"LitPlate":"Plate",112,p=>{
            var c=p.y<.03f||lit&&p.y>.972f?Hue("F9CF8F"):Hue(lit?"512537":"100B29");
            c.a=Mathf.Clamp01(Mathf.Min(p.x,1-p.x)*5.5f)*.91f;return c;
        });
        Sprite Pointer()=>PaintIcon("Pointer",72,p=>{
            float dx=Mathf.Abs(p.x-.5f);
            return p.y>.41f-.45f*dx&&p.y<.97f-dx*1.6f?p.y>.48f-.52f*dx&&p.y<.82f-dx*1.5f?Hue("F2AB48"):Gold:Color.clear;
        });
        readonly List<(RectTransform portrait,float y)> floating=new();
        readonly Dictionary<RectTransform,Vector2> homePositions=new();
        void Animate()
        {
            float t=Time.unscaledTime;
            for(int i=0;i<floating.Count;i++)
            {
                var item=floating[i];var p=item.portrait.anchoredPosition;
                item.portrait.anchoredPosition=new Vector2(p.x,item.y+2.5f*Mathf.Sin(t*1.7f+i*2));
            }
        }
        void Selection()
        {
            var p=At(window,"Selection");
            bool none=visible.Length==0;
            Active(p,"Empty",none);Active(p,"Roster",cards&&!none);Active(p,"Room",!cards||none);
            IconLabel(p,"Sort",new[]{"排序","等级 ↓","资质 ↓","名字"}[sort],7);
            IconLabel(p,"Filter",new[]{"筛选","待选","可重生","已重生"}[filter],6);
            Command(p,"Filter",filter!=0);Command(p,"Sort",sort!=0);
            IconLabel(p,"Switch",cards?"小屋视图":"名册视图",cards?9:8);
            Active(p,"Search/Clear",search.text.Length>0);
            var group=At(p,cards&&!none?"Roster":"Room");
            if(cards&&!none)
            {
                Write(group,"Heading/Title",search.text.Length==0?Filters[filter]:"搜索结果");
                Write(group,"Heading/Note",visible.Length+" / "+all.Length);
            }
            foreach(var item in floating)Y(item.portrait,-item.y);
            floating.Clear();
            for(int i=0;i<(cards&&!none?9:8);i++)
            {
                string key=(cards&&!none?"Member":"Resident")+i;
                Active(group,key,i<visible.Length);
                if(i>=visible.Length)continue;
                var slot=At(group,key);var m=visible[i];bool on=m==selected;
                Click(group,key,()=>Pick(m));
                var image=Show(slot,"Portrait",PortraitOf(m));
                if(!cards)
                {
                    if(!image.TryGetComponent<PlatformFade>(out var fade))fade=image.gameObject.AddComponent<PlatformFade>();
                    fade.enabled=m.id is "Partner_10001" or "Partner_10002" or "Partner_10003" or "Partner_10005";
                }
                Glow(slot,m,on);
                FitName(slot,"Name",m.nickname,on?Gold:Ivory);
                if(cards)
                {
                    Select(group,key,on);
                    Write(slot,"Status",m.Pending?"待选祝福":m.Ready?"可重生":"",m.Ready?Green:Gold);
                    Write(slot,"Level",Level(m.level));
                    Write(slot,"Info","资质 "+m.aptitude+"　·　"+RoundName(m));
                    continue;
                }
                if(!homePositions.TryGetValue(slot,out var authored))homePositions[slot]=authored=slot.anchoredPosition;
                int count=visible.Length,cols=Math.Min(count-4*(i/4),4);
                slot.anchoredPosition=authored+new Vector2((4-cols)*117.5f,count<=4?-150:0);
                Show(slot,"Base",Platform(on)).preserveAspect=false;
                Show(slot,"Plate",Plate(on)).preserveAspect=false;
                Show(slot,"Pointer",on?Pointer():null);
                string status=m.Pending?"  |  待选":m.Ready?"  |  可重生":"";
                Write(slot,"Level",Level(m.level)+status,m.Ready?Green:m.Pending?Gold:Muted);
                if(m.id=="Terrias_terrias_dusk"||m.id=="Terrias_terrias_star_clay_doll")
                    floating.Add((image.rectTransform,image.rectTransform.anchoredPosition.y));
            }
        }
        void FitName(Transform p,string key,string name,Color color)
        {
            var label=Write(p,key,name,color);
            int capacity=Mathf.FloorToInt(label.rectTransform.parent.GetComponent<RectTransform>().rect.width/label.resizeTextMinSize);
            if(name.Length>capacity)
            {
                int end=Math.Max(1,capacity-1);
                if(char.IsHighSurrogate(name[end-1]))end--;
                label.text=name.Substring(0,end)+"…";
            }
        }
    }
}
#endif
