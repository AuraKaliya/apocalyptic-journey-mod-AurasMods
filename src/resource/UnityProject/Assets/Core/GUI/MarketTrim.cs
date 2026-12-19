#nullable enable
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Local geometry. Empty wells, focus, selection and the arrival cue can coexist.
    [ExecuteAlways,RequireComponent(typeof(CanvasRenderer))]
    public sealed class MarketTrim : MaskableGraphic
    {
        public MarketTrim(){useLegacyMeshGeneration=false;}
        bool socket,selected,focus,fresh;
        internal bool Outline;
        int tier;
        public void Paint(bool equipment,bool locked,bool hot,bool recent,int rank)
        {
            if(socket==equipment&&selected==locked&&focus==hot&&fresh==recent&&tier==rank)return;
            socket=equipment;selected=locked;focus=hot;fresh=recent;tier=rank;
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var r=rectTransform.rect;
            float w=r.width,h=r.height;
            void Box(float x,float y,float width,float height,int rgb,int lower=-1)
            {
                var top=SceneFrame.Tint(rgb);var bottom=lower<0?top:SceneFrame.Tint(lower);
                int i=vh.currentVertCount;
                float l=r.xMin+x,t=r.yMax-y;
                vh.AddVert(new Vector3(l,t),top,Vector2.zero);
                vh.AddVert(new Vector3(l+width,t),top,Vector2.zero);
                vh.AddVert(new Vector3(l+width,t-height),bottom,Vector2.zero);
                vh.AddVert(new Vector3(l,t-height),bottom,Vector2.zero);
                vh.AddTriangle(i,i+1,i+2);vh.AddTriangle(i,i+2,i+3);
            }
            void Diamond(float x,float y,int n,int rgb)
            {
                for(int j=-n;j<=n;j++){float m=n-Mathf.Abs(j);Box(x-m,y+j,2*m+1,1,j<0?0xfff4d1:rgb);}
            }
            if(Outline)
            {
                for(int j=0;j<4;j++)
                {
                    Box(j%2==0?-4:w-10,j<2?-4:h+1,14,3,0xffeda9);
                    Box(j%2==0?-4:w+1,j<2?-4:h-10,3,14,0xffeda9);
                }
                return;
            }
            const int gold=0xffdf97;
            int edge=selected?gold:socket?0xaa8850:0x565174;
            Box(3,0,w-6,2,edge);Box(3,h-2,w-6,2,edge);
            Box(0,3,socket||selected?2:3,h-6,selected||!socket?0xd8b873:edge);
            Box(w-2,3,2,h-6,edge);
            if(socket)
            {
                if(tier<0)
                {
                    Box(0,0,w,h,0x51465d);Box(2,2,w-4,h-4,0x141230);
                    for(int j=-7;j<=7;j++)
                    {
                        float m=7-Mathf.Abs(j);
                        Box(w/2-m-1,h/2+j,2,2,0x5c5274);
                        Box(w/2+m-1,h/2+j,2,2,0x5c5274);
                    }
                    Box(w/2-1,h/2-1,3,3,0x5c5274);
                }
                else
                {
                    Box(5,4,w-10,1,gold);Box(5,h-5,w-10,1,0xa58251);
                    Box(4,5,1,h-10,0xcc9e5b);Box(w-5,5,1,h-10,gold);
                }
            }
            else
            {
                int gem=tier==4?0x8ae5fd:tier==3?0xd797fe:tier==2?0xf2c259:0xd69b70;
                for(int i=0;i<Mathf.Min(4,tier);i++)Diamond(121+i*12,h-18,4,gem);
            }
            if(selected)Diamond(socket?w*.5f:3,socket?h-3:h*.5f,5,gold);
            if(focus)
                for(int j=0;j<4;j++)
                {
                    Box(j%2==0?0:w-13,j<2?0:h-3,13,3,0xfff5cf);
                    Box(j%2==0?0:w-3,j<2?0:h-13,3,13,0xfff5cf);
                }
            if(fresh){Diamond(w-10,10,7,0x68f7f2);Box(w-11,4,2,12,0xa2ffff);}
        }
    }
}
