#nullable disable
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Passive artwork only. None of these shapes represent a progress bar, volume or measured audio.
    [ExecuteAlways,RequireComponent(typeof(CanvasRenderer))]
    internal sealed class MediaSymbol:MaskableGraphic
    {
        string symbol;
        public MediaSymbol(){useLegacyMeshGeneration=false;}
        internal static void Place(Transform parent,string variant)
        {
            var go=new GameObject("MediaSymbol",typeof(RectTransform),typeof(LayoutElement));
            go.layer=parent.gameObject.layer;
            go.transform.SetParent(parent,false);
            go.GetComponent<LayoutElement>().ignoreLayout=true;
            var graphic=go.AddComponent<MediaSymbol>();
            graphic.symbol=variant;
            graphic.raycastTarget=false;
            DetailSurface.Anchor(graphic.rectTransform,0,0,1,1,0,0,0,0);
            graphic.SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper mesh)
        {
            mesh.Clear();
            var box=rectTransform.rect;
            float scale=Mathf.Min(box.width/400,box.height/284);
            if(scale<=0)return;
            Color32 gold=new(247,209,137,255),amber=new(195,144,84,255),bright=new(255,235,179,255);
            Color32 ink=new(18,16,47,255),violet=new(65,58,108,255),muted=new(168,147,209,115),dim=new(188,159,222,52);
            void Vertex(Vector2 point,Color32 paint)=>mesh.AddVert(box.center+point*scale,paint,Vector2.zero);
            void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 paint)
            {
                int i=mesh.currentVertCount;
                Vertex(a,paint);Vertex(b,paint);Vertex(c,paint);Vertex(d,paint);
                mesh.AddTriangle(i,i+1,i+2);mesh.AddTriangle(i,i+2,i+3);
            }
            void Line(float x,float y,float ex,float ey,float width,Color32 color)
            {
                Vector2 a=new(x,y),b=new(ex,ey),normal=Vector2.Perpendicular(b-a).normalized*(width/2);
                Quad(a-normal,a+normal,b+normal,b-normal,color);
            }
            Vector2 Radial(float angle)=>new(Mathf.Cos(angle*Mathf.Deg2Rad),Mathf.Sin(angle*Mathf.Deg2Rad));
            void Arc(float x,float y,float radius,float thickness,Color32 color,float start=0,float end=360)
            {
                Vector2 origin=new(x,y);
                int n=Mathf.Max(8,Mathf.CeilToInt((end-start)/Mathf.Max(3,270/radius)));
                Vector2 last=Radial(start);
                for(int i=1;i<=n;i++)
                {
                    Vector2 next=Radial(Mathf.Lerp(start,end,(float)i/n));
                    Quad(origin+last*radius,origin+next*radius,origin+next*(radius-thickness),origin+last*(radius-thickness),color);
                    last=next;
                }
            }
            void Star(float x,float y,float s,Color32 color)
            {
                for(int i=0;i<4;i++)
                    {
                    var center=new Vector2(x,y);
                    Quad(center,center+Radial(i*90)*s,center+Radial(i*90+45)*(.26f*s),center+Radial(i*90+90)*s,color);
                }
            }
            Arc(0,0,130,1,dim);Arc(0,0,121,1,muted,24,156);Arc(0,0,121,1,muted,204,336);
            for(int i=-1;i<=1;i+=2)
            {
                Line(112*i,0,171*i,0,1,muted);
                Star(148*i,0,7,gold);Star(124*i,52*i,5,muted);Star(107*i,-65*i,4,gold);
            }
            Arc(0,0,103,103,ink);Arc(0,0,103,2,amber);Arc(0,0,97,1,violet);
            switch(symbol)
            {
                case "Record":
                    for(int j=45;j<95;j+=5)
                    {
                        Arc(0,0,j,1.35f,violet);
                        Arc(0,0,j,2,muted,116,148);Arc(0,0,j,2,muted,306,335);
                    }
                    Arc(0,0,40,40,gold);Arc(0,0,35,1.5f,amber);Arc(0,0,9,9,ink);
                    Arc(101,84,13,13,amber);Arc(101,84,7,7,bright);
                    Line(101,84,101,-4,5,gold);Line(102,-3,68,-36,5,gold);
                    Line(78,-27,59,-45,12,bright);
                    break;
                case "Speaker":
                    Quad(new(-55,-18),new(-55,18),new(-32,18),new(-32,-18),gold);
                    Quad(new(-27,-18),new(-27,18),new(2,45),new(2,-45),bright);
                    for(int j=25;j<=61;j+=18)Arc(0,0,j,6,j==61?amber:gold,-43,43);
                    break;
                case "Microphone":
                    Arc(0,28,23,23,gold,0,180);Arc(0,0,23,23,gold,180,360);
                    Line(0,0,0,28,46,gold);
                    for(int j=8;j<=32;j+=8)Line(-23,j,-6,j,3,ink);
                    Arc(0,0,36,5,bright,180,360);Line(0,-34,0,-54,5,bright);Line(-21,-54,21,-54,5,bright);
                    break;
                default:
                    Arc(0,0,59,59,gold);Arc(0,0,55,55,amber);
                    for(int j=0;j<6;j++)
                    {
                        var point=Radial(j*60+30)*36;
                        Arc(point.x,point.y,14,14,ink);
                    }
                    Arc(0,0,13,13,ink);Arc(0,0,6,6,bright);
                    Line(0,-57,65,-57,4,gold);
                    break;
            }
        }
    }
}
