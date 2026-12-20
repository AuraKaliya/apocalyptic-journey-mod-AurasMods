using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Mesh coordinates follow the editable Chart rect. Both series use the same scale.
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class PanelRadar : MaskableGraphic
    {
        int[] values=null!,baseline=null!;
        public void Set(int[] actual,int[] plain)
        {
            values=actual;baseline=plain;SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if(values==null)return;
            Rect r=rectTransform.rect;
            float max=Mathf.Max(20,5*Mathf.Ceil(values.Max()/5f));
            Vector2[] axes={Vector2.up,Vector2.right,Vector2.down,Vector2.left};
            Vector2 Point(int i,float ratio)=>r.center+Vector2.Scale(axes[i],r.size*.48f)*ratio;
            void Quad(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 shade)
            {
                int first=vh.currentVertCount;
                foreach(var p in new[]{a,b,c,d})vh.AddVert(p,shade,Vector2.zero);
                vh.AddTriangle(first,first+1,first+2);vh.AddTriangle(first,first+2,first+3);
            }
            void Line(Vector2 a,Vector2 b,float w,Color32 shade)
            {
                var n=Vector2.Perpendicular(b-a).normalized*w*.5f;
                Quad(a+n,b+n,b-n,a-n,shade);
            }
            var mint=new Color32(130,240,233,255);var gold=new Color32(255,217,140,255);
            for(int i=0;i<4;i++)
            {
                int j=(i+1)%4;
                for(int k=1;k<=4;k++)Line(Point(i,k*.25f),Point(j,k*.25f),1.5f,k==4?gold:new Color32(95,82,125,255));
                Line(r.center,Point(i,1),1,new Color32(147,136,164,130));
                var a=Point(i,values[i]/max);var b=Point(j,values[j]/max);
                Quad(r.center,a,b,r.center,new Color32(90,202,224,72));
                Line(a,b,3,mint);
                var c=Point(i,baseline[i]/max);var d=Point(j,baseline[j]/max);
                for(int k=0;k<9;k++)Line(Vector2.Lerp(c,d,k/9f),Vector2.Lerp(c,d,(k+.55f)/9),2,gold);
                Quad(a+Vector2.up*6,a+Vector2.right*6,a+Vector2.down*6,a+Vector2.left*6,gold);
            }
        }
    }
}
