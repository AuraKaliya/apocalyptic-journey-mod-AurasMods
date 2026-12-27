#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;

namespace Aura.Core.Presentation
{
    // A moving key light on the backdrop, parapet and paving. No camera,
    // render texture, shader copy or full-screen overlay above gameplay.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TravelBattleLight:MaskableGraphic
    {
        TravelWorldView.MirrorAttack spell;
        Vector2 pupil,sun;
        float pressure,heat,clock,age,floor;
        internal void Sample(TravelWorldView.MirrorAttack attack,Vector2 origin,float charge,Vector2 orb,
            float glow,float time,float elapsed,float center)
        {
            if(pressure<=0&&heat<=0&&charge<=0&&glow<=0)return;
            spell=attack;pupil=origin;pressure=charge;sun=orb;heat=glow;clock=time;age=elapsed;floor=center;
            SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if(pressure<=0&&heat<=0)return;
            var ink=new TravelInk(vh);
            bool eclipse=spell.Band==2;
            float dusk=Mathf.Max(pressure*(eclipse?.74f:.41f),heat*.65f);
            float horizon=floor+257;
            // Keep floor texture in the penumbra. Retain the violet sky above the parapet.
            ink.Wash(new Vector2(-990,565),new Vector2(990,565),new Vector2(-990,horizon),
                new Vector2(990,horizon),0x090822,dusk,dusk*.67f);
            ink.Wash(new Vector2(-990,horizon),new Vector2(990,horizon),new Vector2(-990,-550),
                new Vector2(990,-550),0x090822,dusk*.67f,dusk*.38f);
            if(pressure>0)
            {
                var focus=eclipse?TravelCounter.Eclipse:pupil;
                float visible=pressure*(1-.63f*heat);
                ink.Light(focus,1060,525,spell.Tint,.42f*visible);
                ink.Light(new Vector2(-603,horizon),729,185,spell.Tint,.22f*visible);
                if(eclipse)Rays(ink,focus,spell.Split&&age>=0?0x70cdff:0xf24356,visible*.90f);
                else if(spell.Band==1)
                    for(int i=0;i<6;i++)
                        ink.Light(new Vector2(-803+i*314,horizon+64),120,367,0xb856ff,.25f*visible);
                Ground(ink,focus,spell.Tint,visible*(age>=0?1:.65f));
            }
            if(heat>0)
            {
                ink.Light(sun,1100,577,0xfd5319,heat*.64f);
                ink.Light(sun+Vector2.up*28,518,333,0xffb443,heat*.44f);
                Rays(ink,sun,0xffb33e,heat);
                for(int side=-1;side<=1;side+=2)
                {
                    float edge=Mathf.InverseLerp(455,-455,side*sun.x);
                    ink.Light(new Vector2(842*side,horizon+75),620,179,0xfa6530,heat*.22f*edge);
                }
                Ground(ink,sun,0xff9334,heat);
            }
        }
        void Rays(TravelInk ink,Vector2 origin,int key,float energy)
        {
            for(int j=0;j<26;j++)
            {
                int k=j*19;
                var dir=Dir(Turn*(j+Seed(k+2)*.8f)/26+clock*(.028f+.018f*Seed(k+8)));
                float size=312+Seed(k+7)*940;
                float width=26+Seed(k+37)*99;
                float a=(.08f+.19f*Seed(k+3))*energy;
                ink.Knot(true,origin,dir,3,key,0);
                ink.Knot(false,origin+dir*size*.28f,dir,width*.58f,key,a);
                ink.Knot(false,origin+dir*size,dir,width,key,0);
                if(j%3==0)ink.Line(origin,origin+dir*size,3.5f,0xffcf89,.24f*energy,.2f);
            }
        }
        void Ground(TravelInk ink,Vector2 source,int color,float power)
        {
            float x=source.x;
            var ledge=new Vector2(x,floor+272);
            ink.Light(ledge,891,59,color,.46f*power);
            ink.Line(ledge-Vector2.right*890,ledge+Vector2.right*890,5,0xffd796,.56f*power);
            var basePoint=new Vector2(x,floor-40);
            ink.Light(basePoint,484,179,color,power*.48f);
            ink.Light(basePoint+Vector2.up*89,243,33,color,power*.53f);
            // Small separate pools follow the grout, broadening towards the viewer.
            for(int i=0;i<51;i++)
            {
                int k=i*13;
                float d=Seed(k+33),spread=95+181*d;
                float offset=Seed(k+86)*2-1;
                float alpha=power*(.14f+.29f*Seed(k+77))*(1-offset*offset);
                var p=basePoint+new Vector2(spread*offset+x*d*.12f,124-330*d*d);
                float span=14+55*Seed(k+3);
                ink.Line(p-Vector2.right*span,p+Vector2.right*span,1.7f+d*3,color,alpha);
                if(i%4==0)ink.Light(p,span,5+4*d,0xffd796,alpha*.77f);
            }
            for(int j=0;j<64;j++)
            {
                int k=j*31;
                float t=Mathf.Repeat(Seed(k+64)+clock*(.21f+.34f*Seed(k+307)),1);
                float dx=Seed(k+25)*2110-1055;
                float weight=Mathf.InverseLerp(1200,100,Mathf.Abs(dx-source.x));
                var p=new Vector2(dx+37*Mathf.Sin(j+3*t),floor-125+546*t);
                ink.Grain(p,1.5f+Seed(k+9)*3.4f,j%3==1?0xffefcc:color,weight*Bell(t)*power);
            }
        }
    }
}
