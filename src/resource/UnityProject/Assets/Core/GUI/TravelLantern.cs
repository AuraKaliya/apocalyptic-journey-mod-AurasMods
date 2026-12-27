#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        public Vector2? Post {get;private set;}
        public RectTransform? Lamp {get;private set;}
        TravelLanternImage? lightPost;
        HouseAura? corona,pool;
        TravelLight? motes;
        static HouseAura Glow(Transform parent,string name,float x,float y,float width,float height,Color tint)
        {
            var glow=Box(parent,name,x,y,width,height).gameObject.AddComponent<HouseAura>();
            glow.PreserveHue=tint.r+tint.g+tint.b>1;
            glow.color=tint;glow.raycastTarget=false;return glow;
        }
        float Illumination(Vector2 point)=>Post.HasValue?
            Mathf.SmoothStep(1,0,TravelMotor.Ground(Post.Value-point).magnitude/315):0;
        public void PlaceLight(Texture picture,Vector2 spot)
        {
            Post=spot;
            Vector2 basePoint=Stage(spot);
            pool=Glow(floor,"LanternPool",basePoint.x,basePoint.y,522,109,new Color32(255,194,90,90));
            Glow(floor,"Plinth",basePoint.x+7,basePoint.y,135,28,new Color32(42,15,25,231));
            Lamp=Box(actors,"Lantern",basePoint.x,basePoint.y,1,1);
            Lamp.localScale=Vector3.one*ScaleAt(spot.y);
            const float height=362;
            lightPost=Box(Lamp,"Lantern post",0,height*.492f,height*picture.width/picture.height,height)
                .gameObject.AddComponent<TravelLanternImage>();
            lightPost.texture=picture;lightPost.raycastTarget=false;
            corona=Glow(Lamp,"Gold",0,293,147,147,new Color32(255,196,67,103));
            motes=Box(Lamp,"Lamplight",0,293,250,312).gameObject.AddComponent<TravelLight>();
            motes.raycastTarget=false;
        }
        void Light(float clock)
        {
            if(Lamp==null||!Post.HasValue||lightPost==null||pool==null||corona==null)return;
            float energy=0;
            foreach(var unit in depth)energy=Mathf.Max(energy,Illumination(unit.At));
            float cover=0;
            if(hero!=null&&hero.At.y>Post.Value.y)
            {
                var gap=hero.Body.anchoredPosition-Lamp.anchoredPosition;
                var local=gap/Lamp.localScale.y;
                float height=hero.Body.localScale.y/Lamp.localScale.y;
                cover=Mathf.SmoothStep(1,0,Mathf.InverseLerp(23,115,Mathf.Abs(gap.x)))*
                    Mathf.SmoothStep(0,1,gap.y/10);
                lightPost.Occlude(local,height,cover);
                // The flame only needs to fade if the player actually crosses it.
                cover*=Mathf.SmoothStep(1,0,Mathf.InverseLerp(37,120,Mathf.Abs(local.y+height*172-293)));
            }
            else lightPost.Occlude(Vector2.zero,1,0);
            float pulse=.04f*Mathf.Sin(clock*4);
            pool.color=new Color(1,.78f,.39f,.19f+.37f*energy+pulse);
            corona.color=new Color(1,.79f,.31f,(.33f+.47f*energy+pulse)*(1-cover));
            motes?.AtLamp(clock,(.36f+.64f*energy)*(1-cover));
        }
    }

    // The character only occludes part of the post. Keep the shaft below the feet
    // and the outside of the lamp intact, with no hard boundary between slices.
    public sealed class TravelLanternImage:RawImage
    {
        Vector2 foot;
        float unit=1,opacity;
        internal void Occlude(Vector2 at,float scale,float value)
        {
            if(opacity==0&&value==0)return;
            if((foot-at).sqrMagnitude<.04f&&Mathf.Abs(scale-unit)<.001f&&Mathf.Abs(opacity-value)<.002f)return;
            foot=at;unit=scale;opacity=value;SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            if(opacity<=0){base.OnPopulateMesh(vh);return;}
            var rect=rectTransform.rect;
            vh.Clear();
            const int columns=14,rows=32;
            for(int y=0;y<=rows;y++)
            for(int x=0;x<=columns;x++)
            {
                var uv=new Vector2(x/(float)columns,y/(float)rows);
                var point=rect.min+Vector2.Scale(uv,rect.size);
                var local=(point+rectTransform.anchoredPosition-foot)/unit;
                float edge=Mathf.SmoothStep(1,0,Mathf.InverseLerp(25,82,Mathf.Abs(local.x)));
                float vertical=Mathf.SmoothStep(0,1,Mathf.InverseLerp(-22,46,local.y))*
                    Mathf.SmoothStep(1,0,Mathf.InverseLerp(220,272,local.y));
                var ink=color;
                ink.a*=1-opacity*edge*vertical*.72f;
                int n=vh.currentVertCount;
                vh.AddVert(point,ink,uv);
                if(x==0||y==0)continue;
                vh.AddTriangle(n-columns-2,n-columns-1,n);vh.AddTriangle(n-columns-2,n,n-1);
            }
        }
    }
}
