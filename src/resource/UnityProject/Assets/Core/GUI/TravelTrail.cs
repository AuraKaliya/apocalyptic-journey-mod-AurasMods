#nullable enable
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelInk;

namespace Aura.Core.Presentation
{
    // Draw in floor space so the trail and the end of a replay stay attached during camera pans.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class TravelTrail:MaskableGraphic
    {
        internal Vector2[]? Trace;
        Vector2 a,b;
        float clock;
        internal void Sample(float time,Vector2 from,Vector2 to)
        {
            if(Trace==null&&a==b&&from==to)return;
            a=from;b=to;clock=time;SetVerticesDirty();
        }
        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var ink=new TravelInk(vh);
            if(Trace!=null)
            {
                for(int i=1;i<Trace.Length;i++)
                {
                    var start=Trace[i-1];var end=Trace[i];
                    var delta=end-start;
                    if(delta.sqrMagnitude<2)continue;
                    float pulse=Mathf.Repeat(clock*.89f-i*.073f,1);
                    float opacity=.44f+.51f*Mathf.Pow(Bell(pulse),6);
                    ink.Line(start,end,6,0x00daff,.4f*opacity);
                    ink.Line(start,end,2.6f,0x96ffff,opacity);
                    ink.Grain(start,4,0xcdffff,opacity);
                    if(i%4==0)ink.Gleam(start,12,Mathf.Atan2(delta.y,delta.x),0x6fffff,opacity);
                }
                return;
            }
            float distance=(b-a).magnitude;
            float alpha=Mathf.InverseLerp(14,118,distance);
            if(alpha<.01f)return;
            float peak=Mathf.Min(89,distance*.29f);
            var startPoint=a+Vector2.up*11;
            var endPoint=b+Vector2.up*13;
            var control=(a+b)*.5f+Vector2.up*(peak+14+6*Mathf.Sin(clock*3.2f));
            ink.Curve(startPoint,control,endPoint,11,0xffaf3d,.38f*alpha,30);
            ink.Curve(startPoint,control,endPoint,2.4f,0xffe9a7,.79f*alpha,30);
            int count=Mathf.Clamp(Mathf.CeilToInt(distance*.062f),12,86);
            for(int i=0;i<count;i++)
            {
                float u=Mathf.Repeat(clock*(.43f+.14f*Seed(i+37))+Seed(i+1),1);
                var mid=Vector2.Lerp(startPoint,control,u);
                var tip=Vector2.Lerp(control,endPoint,u);
                float scatter=Bell(u)*Seed(i+271);
                var p=Vector2.Lerp(mid,tip,u)+Dir(i+clock*3)*scatter*15;
                float opacity=Bell(u)*alpha;
                if(i%13==0)ink.Gleam(p,13+6*scatter,.18f,0xffbe56,opacity);
                else
                {
                    ink.Grain(p,1.9f+2.6f*Seed(i+23),i%3==1?0xffc13d:0xfffce0,opacity);
                    if(i%5==2)ink.Line(p-(tip-mid).normalized*28,p,2.1f,0xffde72,opacity,.8f);
                }
            }
        }
    }
}
