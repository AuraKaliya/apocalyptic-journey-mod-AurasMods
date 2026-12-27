using UnityEngine;

namespace Aura.Core.Presentation
{
    // Bind space in actor pixels with the supporting sole at zero. Each hinge follows its parent.
    // The same skin is sampled for colour, hand contacts, reflected light and ground shadow.
    internal readonly struct TravelRig
    {
        readonly struct Hinge
        {
            readonly Vector2 origin;
            readonly float sin,cos;
            internal Hinge(float x,float y,float radians)
            {
                origin=new Vector2(x,y);sin=Mathf.Sin(radians);cos=Mathf.Cos(radians)-1;
            }
            internal Vector2 Delta(Vector2 p)
            {
                var d=p-origin;
                return new Vector2(cos*d.x-sin*d.y,sin*d.x+cos*d.y);
            }
        }
        readonly Hinge spine,hair,ends,skirt,cuff;
        readonly float rise;
        readonly TravelBalance balance;
        readonly int layer;
        internal TravelRig(float breath,float wind,float drag,float braking,float foot,float magic,int part,TravelBalance balance)
        {
            layer=part;this.balance=balance;
            spine=new Hinge(0,115,-.043f*braking+.007f*breath);
            hair=new Hinge(0,206,wind*.008f);
            ends=new Hinge(0,140,drag*.014f);
            skirt=new Hinge(0,125,(drag-wind*.32f)*.009f+.034f*foot);
            cuff=new Hinge(0,176,.021f*breath+.034f*foot-.046f*magic);
            rise=breath+1.65f*foot-3*braking*braking;
        }
        // The belt has an opaque backing. Two complementary translucent edges would leak the scene.
        internal float Opacity(float y)=>layer>0?Mathf.InverseLerp(105,119,y):layer<0?Mathf.InverseLerp(133,121,y):1;
        internal Vector2 Point(Vector2 p)
        {
            float x=Mathf.Abs(p.x),y=p.y;
            float outside=Mathf.InverseLerp(20,65,x);
            float torso=Mathf.InverseLerp(87,170,y);
            float lockFeet=Mathf.InverseLerp(14,49,y);
            float mantle=outside*lockFeet*Mathf.InverseLerp(210,158,y);
            float lengths=mantle*Mathf.InverseLerp(67,113,y);
            float sleeves=Mathf.InverseLerp(18,46,x)*Mathf.InverseLerp(91,60,x)*
                Mathf.InverseLerp(93,119,y)*Mathf.InverseLerp(180,147,y);
            var chest=p+balance.Offset(p)+torso*(spine.Delta(p)+Vector2.up*rise);
            var strand=chest+lengths*hair.Delta(chest);
            strand+=lengths*Mathf.InverseLerp(160,100,y)*ends.Delta(strand);
            return strand+(mantle-lengths)*skirt.Delta(p)+sleeves*cuff.Delta(chest);
        }
    }
}
