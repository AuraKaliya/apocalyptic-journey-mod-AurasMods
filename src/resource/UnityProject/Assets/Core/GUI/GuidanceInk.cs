#nullable enable
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // One non-interactive canvas graphic per visible hint. No font, sprite or input targets.
    [ExecuteAlways,RequireComponent(typeof(CanvasRenderer))]
    public sealed class GuidanceInk:MaskableGraphic
    {
        public enum Face { Lead, Later, Target, Keep, Choose, Risk, Focus }
        private Face face;
        private int number;
        private Vector2 from;
        private float scale;
        private bool hot;
        public GuidanceInk(){useLegacyMeshGeneration=false;}
        public static GuidanceInk Create(RectTransform parent)
        {
            var r=SceneSurface.Child(parent,"BattleHint");
            r.anchorMin=r.anchorMax=r.pivot=new Vector2(.5f,.5f);
            var ink=r.gameObject.AddComponent<GuidanceInk>();
            ink.raycastTarget=false;
            return ink;
        }
        // Center and optional origin are in the containing canvas' centered coordinate system.
        public void Place(Face style,int index,Vector2 center,float width,float unit,bool emphasized,Vector2? origin=null)
        {
            Vector2 delta=origin.HasValue?(origin.Value-center)/unit:Vector2.zero;
            Vector2 size=new Vector2(Mathf.Max(width+32*unit,2*Mathf.Abs(delta.x)*unit)+92*unit,(2*Mathf.Abs(delta.y)+132)*unit);
            if(rectTransform.anchoredPosition!=center)rectTransform.anchoredPosition=center;
            if(rectTransform.sizeDelta!=size)rectTransform.sizeDelta=size;
            if(face==style&&number==index&&scale==unit&&hot==emphasized&&from==delta)return;
            face=style;number=index;scale=unit;hot=emphasized;from=delta;
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper v)
        {
            v.Clear();
            if(scale<=0)return;
            bool primary=face==Face.Lead||face==Face.Choose;
            Color32 edge=SceneFrame.Tint(0x170f2d),paper=SceneFrame.Tint(0x272046);
            Color32 gold=SceneFrame.Tint(0xffcb70),light=SceneFrame.Tint(0xfff4cc);
            var accent=face==Face.Risk?SceneFrame.Tint(0xff9692):face==Face.Keep?SceneFrame.Tint(0x88dece):
                face==Face.Later&&!hot?SceneFrame.Tint(0xcbbfeb):gold;
            Vector2 P(float x,float y)=>new Vector2(x,y);
            void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 color)
            {
                int i=v.currentVertCount;
                v.AddVert(a*scale,color,Vector2.zero);v.AddVert(b*scale,color,Vector2.zero);
                v.AddVert(c*scale,color,Vector2.zero);v.AddVert(d*scale,color,Vector2.zero);
                v.AddTriangle(i,i+1,i+2);v.AddTriangle(i,i+2,i+3);
            }
            void Line(Vector2 a,Vector2 b,float weight,Color32 color)
            {
                var n=(b-a).normalized*weight*.5f;
                var h=P(-n.y,n.x);
                Quad(a+h,b+h,b-h,a-h,color);
            }
            void Diamond(Vector2 p,float r,Color32 c)=>Quad(p+P(0,r),p+P(r,0),p-P(0,r),p-P(r,0),c);
            if(face==Face.Target)
            {
                if(from!=Vector2.zero)
                {
                    int count=Mathf.Clamp(Mathf.RoundToInt(from.magnitude/16f),3,90);
                    for(int i=1;i<count;i++)
                    {
                        float t=(float)i/count;
                        var p=from*t+P(0,Mathf.Min(180,from.magnitude*.3f)*t*(1-t));
                        Diamond(p,4.5f,edge);Diamond(p,2.8f,gold);
                    }
                }
                Diamond(Vector2.zero,17,edge);Diamond(Vector2.zero,14,gold);Diamond(Vector2.zero,10,paper);
                Diamond(Vector2.zero,5,light);
                for(int s=-1;s<=1;s+=2)Line(P(15*s,0),P(29*s,0),2,gold);
                return;
            }
            float half=(rectTransform.rect.width/scale-124)*.5f;
            if(half>36&&(primary||hot))
            {
                for(int s=-1;s<=1;s+=2)
                {
                    Vector2 a=P(24*s,-19),b=P((half+2)*s,-19),c=P((half+7)*s,-24),d=P((half+7)*s,-51);
                    Line(a,b,6,edge);Line(b,c,6,edge);Line(c,d,6,edge);
                    Line(a,b,2,accent);Line(b,c,2,accent);Line(c,d,2,accent);
                    Diamond(c,4,light);Diamond(d,3,accent);
                }
            }
            float r=primary?24:19;
            var o=P(0,primary?9:4);
            for(int s=-1;s<=1;s+=2)
            {
                Line(o,o+P(38*s,0),5,edge);Line(o,o+P(38*s,0),2,accent);
                Diamond(o+P(38*s,0),4,accent);
            }
            Diamond(o,r+4,edge);Diamond(o,r+1,accent);Diamond(o,r-2,paper);
            if(primary){Diamond(o,r-5,gold);Diamond(o+P(0,r+4),4,light);}
            Color32 pen=primary?edge:light;
            void Draw(float x,float y,float a,float b)=>Line(o+P(x,y),o+P(a,b),2.6f,pen);
            switch(number)
            {
                case 1:Draw(-4,4,1,8);Draw(1,8,1,-8);Draw(-4,-8,6,-8);break;
                case 2:Draw(-5,4,-2,7);Draw(-3,7,4,7);Draw(4,8,4,2);Draw(4,3,-4,-6);Draw(-5,-6,5,-6);break;
                case 3:Draw(-4,7,5,7);Draw(4,7,4,-7);Draw(-3,0,5,0);Draw(-4,-7,5,-7);break;
                default:
                    if(face==Face.Risk){Draw(0,8,0,-2);Diamond(o+P(0,-6),2,pen);}
                    else if(face==Face.Keep){Draw(-3,6,-3,-6);Draw(3,6,3,-6);}
                    else if(face==Face.Choose){Draw(-6,0,-1,-5);Draw(-2,-5,6,5);}
                    else Diamond(o,6,accent);
                    break;
            }
        }
    }
}
