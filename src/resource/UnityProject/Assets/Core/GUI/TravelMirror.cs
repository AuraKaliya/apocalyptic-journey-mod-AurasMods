#nullable enable
using System;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        // Forecast and verdict have independent lifetimes. Only the latter can
        // start a strike, even if the animation clock has already reached 100%.
        public readonly struct MirrorAttack
        {
            internal readonly bool Active,Mist,Split,Cover;
            internal readonly int Band;
            public MirrorAttack(int band,bool mist=false,bool shatter=false,bool shield=false)
            {
                Band=band;Active=true;Mist=mist;
                Split=band==2&&shatter&&!mist;
                Cover=band==2&&shield&&!mist&&!shatter;
            }
            internal int Tint=>Mist?0x79e0df:Band==0?0xff5233:Band==1?0xd152ff:0xf72b4f;
            public static float ChargePitch(int band)=>band==0?.94f:band==1?1.21f:.74f;
            internal const float BladeStart=625,BladeTravel=1840,BladeSeconds=.174f;
            internal float ContactTime(float x)
            {
                if(!Active)return 0;
                if(Band==1)return .067f;
                if(Band==2)return .061f;
                // Invert the blade's quadratic travel to find the contact at this foot.
                float d=Mathf.Clamp01((BladeStart-x)/BladeTravel);
                return BladeSeconds*(1-Mathf.Sqrt(1-d));
            }
            public void Sound(Action<WorldCue,float,float,float>? play)
            {
                if(!Active||play==null)return;
                if(Mist){play(WorldCue.Page,.35f,.67f,0);return;}
                if(Band==0)play(WorldCue.Page,.58f,.84f,-.25f);
                else if(Band==1)play(WorldCue.Chime,.33f,.69f,-.15f);
                else
                {
                    play(WorldCue.Gate,.49f,.68f,-.1f);
                    if(Split)play(WorldCue.Chime,.42f,1.68f,.1f);
                    if(Cover)play(WorldCue.Bell,.28f,1.23f,.13f);
                }
            }
        }
        MirrorAttack pattern;
        TravelCounter? weapons;
        TravelBattleLight? skyLight;
        Vector2 sunAt;
        float sunPower;

        void PrepareMirror(Transform? stage=null)
        {
            // Both passes are inside the journey's clip. The sky sits below every
            // warning. Weapons sit behind the party and in front of the landscape.
            skyLight=Box(Root,"Battle light",0,0,1920,1080).gameObject.AddComponent<TravelBattleLight>();
            skyLight.raycastTarget=false;
            skyLight.transform.SetSiblingIndex(floor.GetSiblingIndex());
            weapons=Box(stage??Root,"Mirror weapons",0,0,1920,1080).gameObject.AddComponent<TravelCounter>();
            weapons.raycastTarget=false;
            if(stage==null)weapons.transform.SetSiblingIndex(actors.GetSiblingIndex());
        }
        void LightStage(MirrorAttack attack,float progress,float age)
        {
            if(skyLight==null||weapons==null)return;
            // A reported counter belongs to the OLD band. Never substitute the new
            // hand's warning lane, even after a redraw or on the defeat page.
            bool fired=age>=0;
            float energy=attack.Active?(fired?Mathf.InverseLerp(.46f,.04f,age):
                Mathf.SmoothStep(0,1,Mathf.InverseLerp(.24f,.74f,progress))):0;
            float solarPower=fired?(resultStyle.Heavy?Mathf.InverseLerp(.43f,0,age):0):sunPower;
            float center=FootLine+floor.anchoredPosition.y+depthSpan*.5f;
            float height=center+depthSpan*(attack.Band==2?0:attack.Band==0?-.25f:.25f);
            float half=depthSpan*(attack.Band==2?.5f:.25f);
            float time=fired?TravelCastBeat.Duration+age:progress*TravelCastBeat.Duration;
            var source=fired?mirrorCenter:sunAt;
            weapons.Sample(attack,mirrorCenter,height,half,progress,age);
            skyLight.Sample(attack,mirrorCenter,energy,source,solarPower,time,age,center);
            var key=solarPower>.04f?source:attack.Band==2?TravelCounter.Eclipse:mirrorCenter;
            float brightness=Mathf.Max(energy*.72f,solarPower);
            int hue=solarPower>.04f?0xffb353:attack.Tint;
            foreach(var unit in depth)
            {
                if(!unit.Body.gameObject.activeSelf)continue;
                var foot=unit.Body.anchoredPosition+actors.anchoredPosition;
                float side=Mathf.Clamp((foot.x-key.x)/400,-1,1);
                float exposure=attack.Active&&Mathf.Abs(foot.y-height)<=half?energy:0;
                unit.StageLight(hue,brightness,side,exposure*(fired?1:.32f));
            }
        }

        public sealed partial class Walker
        {
            float rim,throwDirection,underlight;
            Color rimColor;
            internal void StageLight(int hue,float strength,float side,float spill)
            {
                if(rim<=0&&strength<=0)return;
                rim=strength;throwDirection=side;underlight=spill;
                rimColor=SceneFrame.Tint(hue);
                LightAtFeet(At,clock);
            }
        }
    }
}
