#nullable enable
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    // Mirrors the native summon order. Neither combat objects nor fate/buff scripts run in a panel.
    internal sealed class HolyJudgement
    {
        const string Root="AnimationLib/神圣审判机关/";
        internal const string Body=Root+"Idle";
        static readonly string[] Paths={Root+"十字/Idle",Root+"花纹/Idle",Root+"表盘/Idle",Root+"眼睛/Idle",Root+"指针/Idle"};
        static readonly string[] EyeStates={Root+"眼睛/Special",Root+"眼睛/Special1",Root+"眼睛/Special2"};
        static readonly float[] Targets={90,-90,0};
        static readonly float[] Steps={0,-.03f,-.02f,.02f,.14f,.39f,.73f,.95f,1.03f,1.02f,1};
        const int Cross=1,Pattern=2,Dial=3,Eye=4,Hand=5;
        internal readonly Sprite[][] Layers;
        readonly Sprite[][] transitions;

        HolyJudgement(Sprite[][] layers,Sprite[][] states){Layers=layers;transitions=states;}

        internal static PanelPose Resolve(Sprite[] body,bool animate,Func<string,Sprite[]> read)
        {
            var layers=Array.ConvertAll(Paths,path=>read(path));
            // Incomplete mechanisms fall through to the native dictionary portrait.
            if(Array.Exists(layers,frames=>frames.Length==0))return default;
            var states=animate?Array.ConvertAll(EyeStates,path=>read(path)):Array.Empty<Sprite[]>();
            return new PanelPose(body,Body,animate,new HolyJudgement(layers,states));
        }

        internal Rect Extent(Rect body,bool animate,Func<string,Sprite,bool,Rect> measure)
        {
            Vector2 min=body.min,max=body.max;
            for(int i=0;i<Layers.Length;i++)
            {
                var r=measure(Paths[i],Layers[i][0],animate);
                if(animate && i+1!=Eye)
                {
                    // A moving pointer can sweep outside the body on either axis. Reserve the full arc once.
                    var corner=Vector2.Max(Vector2.Max(r.max,-r.min),Vector2.zero);
                    var radius=Vector2.one*corner.magnitude;
                    min=Vector2.Min(min,-radius);max=Vector2.Max(max,radius);
                }
                else
                {
                    min=Vector2.Min(min,r.min);max=Vector2.Max(max,r.max);
                }
            }
            return Rect.MinMaxRect(min.x,min.y,max.x,max.y);
        }

        internal void Sample(List<Image> images,float elapsed)
        {
            float spin=360f*(elapsed%16f)/16f;
            images[Pattern].rectTransform.localRotation=Quaternion.Euler(0,0,spin);
            images[Dial].rectTransform.localRotation=Quaternion.Euler(0,0,-spin);
            // In combat the round event chooses a fate. Preview each visual once between full idle loops.
            var idle=Layers[Eye-1];
            int segment=idle.Length+16;
            float time=elapsed*10f;
            int phase=(int)(time/segment)%Targets.Length;
            float step=time%segment-idle.Length;
            float angle=Targets[(phase+Targets.Length-1)%Targets.Length];
            Sprite eye;
            if(step<0)eye=idle[(int)(time%segment)%idle.Length];
            else
            {
                int index=Math.Min((int)step,Steps.Length-2);
                float progress=Mathf.Lerp(Steps[index],Steps[index+1],step-index);
                angle+=Mathf.DeltaAngle(angle,Targets[phase])*progress;
                var state=transitions[phase];
                eye=step<state.Length?state[(int)step]:idle[(int)step%idle.Length];
            }
            images[Hand].rectTransform.localRotation=Quaternion.Euler(0,0,angle);
            images[Cross].rectTransform.localRotation=Quaternion.Euler(0,0,-angle);
            if(images[Eye].sprite!=eye)images[Eye].sprite=eye;
        }
    }
}
