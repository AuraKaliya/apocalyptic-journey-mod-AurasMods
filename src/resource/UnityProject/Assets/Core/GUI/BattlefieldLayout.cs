using UnityEngine;

namespace Aura.Core.Presentation
{
    // Authoring coordinates are top-left. World and texture coordinates are bottom-left.
    public readonly struct BattlefieldLayout
    {
        public const int Width=1600, Height=900, AtlasHeight=1440;

        public readonly Rect Sky, Floor, Left, Right;
        readonly float markScale, vertical, left, floorTop;

        public BattlefieldLayout(Rect sight,float groundY,int groundRow,float shift=0)
        {
            float w=sight.width,h=sight.height;
            float zoom=Mathf.Max(w/Width,h/Height);
            float extra=zoom*Width-w;
            Sky=new Rect(sight.xMin-extra*.5f+Mathf.Clamp(shift*.08f,-extra*.5f,extra*.5f),
                sight.yMin-(zoom*Height-h)*.74f,Width*zoom,Height*zoom);

            // Keep the landing line fixed even when only the camera moves. Extra margin allows a small pan.
            markScale=w/Width*1.025f;
            left=sight.center.x-Width*.5f*markScale+Mathf.Clamp(shift*.25f,-w*.012f,w*.012f);
            // Keep the foot line invariant while extending the supports to the bottom on tall views.
            vertical=Mathf.Max(markScale,(groundY-sight.yMin)/(Height-groundRow));
            floorTop=groundY+(groundRow-540)*vertical;
            Floor=new Rect(left,floorTop-360*vertical,Width*markScale,360*vertical);

            // Anchor each wing to its own edge. Neither should slide into the centre on a narrow display.
            float wing=Mathf.Min(h/Height,w/Width*1.08f)*Width*.5f;
            float sway=Mathf.Clamp(shift*.45f,-w*.018f,w*.018f);
            Left=new Rect(sight.xMin-w*.018f+sway,sight.yMin,wing,h);
            Right=new Rect(sight.xMax+w*.018f+sway-wing,sight.yMin,wing,h);
        }

        public Rect Mark(int x)=>new Rect(left+(x-88)*markScale,floorTop-176*vertical,176*markScale,176*vertical);
        // Split at the bridge line. The high ruins stay behind even the outermost ally in a four-player pan.
        public (Rect Area,Rect Uv) Wing(bool right,bool upper,float ground)
        {
            Rect full=right?Right:Left,uv=WingUv(right);
            float split=Mathf.Clamp01((ground-full.yMin)/full.height);
            float low=upper?split:0,range=upper?1-split:split;
            return (new Rect(full.x,full.y+full.height*low,full.width,full.height*range),
                new Rect(uv.x,uv.y+uv.height*low,uv.width,uv.height*range));
        }
        public static Rect DeckUv=>Region(0,900,1600,360);
        public static Rect MarkUv(int i)=>Region(i*176,1264,176,176);
        public static Rect StoneUv(int i)=>Region(i%4*400+2,2,396,396);
        public static Rect WingUv(bool right)=>Region(right?800:0,0,800,900);
        // Sample within cell boundaries on bilinear samplers.
        static Rect Region(int x,int y,int w,int h)=>new Rect((x+.5f)/Width,(AtlasHeight-y-h+.5f)/AtlasHeight,
            (w-1f)/Width,(h-1f)/AtlasHeight);
    }
    // Preserve a round moon or gate. Stretch only the flanks and map the walkway to the same columns.
    public readonly struct BattlefieldWaterLayout
    {
        public const float ReflectionDepth=143,ReflectionScale=.68f;
        readonly Rect bounds;
        readonly float middle,half,scale,left,right,line,vertical,depth,groundRow,drift;
        public BattlefieldWaterLayout(Rect sight,float ground,float row,float shift=0)
        {
            bounds=sight;line=ground;groundRow=row;
            float w=sight.width,h=sight.height;
            vertical=Mathf.Max((sight.yMax-ground)/row,h/1800f);
            scale=Mathf.Clamp(vertical,w/2400,w/1220);
            depth=Mathf.Max((ground-sight.yMin)/(900-row),h/1800f);
            drift=Mathf.Clamp(shift*.23f,-w*.012f,w*.012f);
            middle=sight.center.x+drift;half=296*scale;
            left=sight.xMin-.013f*w+drift;right=sight.xMax+.013f*w+drift;
        }
        public Vector2 At(float x,float y)
        {
            float across=x<504?Mathf.LerpUnclamped(left,middle-half,x/504):
                x>1096?Mathf.LerpUnclamped(middle+half,right,(x-1096)/504):middle+(x-800)*scale;
            return new Vector2(across,line-(y-groundRow)*(y<groundRow?vertical:depth));
        }
        public (Rect Area,Rect Uv) Section(int i,bool sky)
        {
            int x=i==0?0:i==1?504:1096,x2=i==0?504:i==1?1096:1600;
            var uv=sky?new Rect(0,0,1,1):BattlefieldLayout.DeckUv;
            float bottom=sky?line-vertical*2:line-(900-groundRow)*depth;
            float top=sky?line+groundRow*vertical:line+(groundRow-540)*vertical;
            return (Rect.MinMaxRect(At(x,groundRow).x,bottom,At(x2,groundRow).x,top),
                new Rect(uv.x+uv.width*x/1600,uv.y,uv.width*(x2-x)/1600,uv.height));
        }
        public Rect Flower(int x,int y,int size)
        {
            var foot=At(x,y);
            float d=size*Mathf.Min(bounds.width/1600,bounds.height/900);
            return new Rect(foot.x-d*.5f,foot.y-d*.28f,d,d);
        }
        public Rect Stone(int x,int y,int size,float lift)
        {
            float u=Mathf.Min(bounds.width/1600,bounds.height/900);
            float anchor=x<800?bounds.xMin+x*u:bounds.xMax-(1600-x)*u;
            return new Rect(anchor+drift-size*u*.5f,bounds.yMax-y*bounds.height/900+(lift-size*.5f)*u,size*u,size*u);
        }
        public static int Bloom(int slot,int level,int count)=>slot>=level?0:slot==count-1?2:1;
    }
}
