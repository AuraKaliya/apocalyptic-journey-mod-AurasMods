#nullable enable
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        public sealed partial class Walker
        {
            // Presentation only. Nothing below can change a footprint, an order or an arrival time.
            float clock,moving,rest,speed,runTime,flight,returnLight,wind,drift,brake,breath,arrival;
            bool tired;
            public void BattleStance(float entrance,bool exhausted)
            {
                arrival=Mathf.Clamp(entrance,0,.46f);tired=exhausted;
                DrawPose();
            }
            bool running,wasMoving;
            int touch=-1,idle=-1;
            TravelLitSprite? upper;
            TravelProjection? upperShadow;
            TravelDecor? corona,landing,star;
            HouseAura? glimmer;
            Vector2 hand;
            public bool InFlight=>flight>.1f;
            public bool MobileCast=>upper!=null&&upper.gameObject.activeSelf;
            public Vector2 Hand=>Body.anchoredPosition+hand*Body.localScale.y;

            void Wardrobe()
            {
                corona=Decor(Body,Style.Sun,0,207,97,97,0xffdc85);
                corona.transform.SetSiblingIndex(Figure.transform.GetSiblingIndex());
                star=Decor(Body,Style.Glint,0,0,28,28,0xfff2b9);
                glimmer=Glow(Body,"Finger light",0,0,55,55,new Color(1,.68f,.2f,.85f));
                landing=Decor(scene.floor,Style.Ripple,0,0,140,26,0xffcf75);
                landing.name="Touchdown";
                if(!scene.arena)return;
                upper=Box(Body,"Casting arm and mantle",0,0,1,1).gameObject.AddComponent<TravelLitSprite>();
                upper.raycastTarget=false;upper.gameObject.SetActive(false);
                upperShadow=Box(scene.floor,"Mantle shadow",0,0,1,1).gameObject.AddComponent<TravelProjection>();
                upperShadow.raycastTarget=false;upperShadow.gameObject.SetActive(false);
            }
            void UpdateMotion(float distance,WorldFacing previous,float dt,float time)
            {
                clock=time;arrival=Mathf.Max(0,arrival-dt);
                bool movingNow=distance>.03f;
                if(movingNow)
                {
                    if(previous!=Facing&&wasMoving&&Vector2.Dot(TravelMotor.Axis(previous),TravelMotor.Axis(Facing))<-.7f
                        &&own&&speed>260)scene.Play(WorldCue.Page,.074f,1.36f);
                    brake=0;
                    moving+=dt;rest=0;
                }
                else
                {
                    rest+=dt;moving=0;
                    if(wasMoving)brake=Mathf.Clamp01(speed/TravelMotor.Speed);
                }
                speed=Mathf.Lerp(speed,distance/Mathf.Max(.0001f,dt),1-Mathf.Exp(-dt*19));
                running=!scene.arena&&movingNow&&speed>(running?413:457);
                BalanceHeading(dt);
                if(running)runTime+=dt;else runTime=0;
                float lift=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.74f,1.02f,runTime));
                float prior=flight;
                flight=Mathf.MoveTowards(flight,lift,dt*(lift>prior?4:6.5f));
                returnLight=Mathf.Max(0,returnLight-dt);
                if(real&&flight>.36f)wasAloft=true;
                landingNow=wasAloft&&flight<=.02f;
                if(landingNow)
                {
                    returnLight=.48f;wasAloft=false;
                }
                compression=returnLight>0?7*Mathf.Sin(Mathf.PI*Mathf.Clamp01((.48f-returnLight)/.175f)):0;
                float t=time+phase;
                float gust=(scene.indoor?.35f:scene.ice?1.9f:1)*Mathf.Sin(t*1.81f)+.33f*Mathf.Cos(4.3f*t);
                wind=Mathf.Lerp(wind,gust*2.1f-TravelMotor.Axis(Facing).x*speed*.016f,1-Mathf.Exp(-dt*7));
                drift=Mathf.Lerp(drift,wind,1-Mathf.Exp(-dt*4.8f));
                breath=Mathf.Sin(t*(scene.arena?3.15f:2.5f))*(scene.arena?1.7f:1.23f);
                brake=Mathf.MoveTowards(brake,0,dt*4.1f);
                wasMoving=movingNow;
                idle=-1;
                if(!real||movingNow||scene.arena||touch>=0||rest<4.4f+phase)return;
                float since=rest-4.4f-phase;
                int serial=(int)(since/8.7f);
                int choice=(serial*5+Mathf.RoundToInt(phase*3.7f))%8;
                if(Facing==WorldFacing.Back||Facing==WorldFacing.BackLeft||Facing==WorldFacing.BackRight)
                {
                    if(since-serial*8.7f<1.54f)idle=8;
                    return;
                }
                if(!scene.dusk&&choice==7)choice=4;
                if(scene.indoor&&serial==0)choice=2;
                float moment=since-serial*8.7f;
                float duration=choice==2?3.1f:1.62f;
                if(moment<duration)idle=moment<.14f||moment>duration-.15f?6:choice;
            }
            // The interaction owns only the local pose. Walking away cancels it immediately.
            internal void Reach(int frame,float power)
            {
                touch=wasMoving?-1:frame;
                lit=touch<0?0:power;
                if(touch>=0){idle=-1;rest=0;}
                DrawPose();
            }
            public void Door(float progress)=>Reach(progress<0?-1:progress<.35f?0:progress<.7f?1:2,.36f);
            internal Vector2 MirrorPose(RawImage image,int index)
            {
                var f=sheets.Gait.Clips[WorldClip.Touch].Frames[index];
                var texture=image.texture=sheets.For(WorldClip.Touch);
                image.uvRect=new Rect((f.Left+.5f)/texture.width,1-(f.Top+f.Height-.5f)/texture.height,
                    (f.Width-1f)/texture.width,(f.Height-1f)/texture.height);
                image.rectTransform.sizeDelta=new Vector2(f.Width,f.Height)*(223f/f.Height);
                image.rectTransform.pivot=new Vector2(f.Center/(float)f.Width,.5f);
                return image.rectTransform.anchoredPosition+
                    new Vector2(f.HandX-f.Center,f.Height*.5f-f.HandY)*(223f/f.Height);
            }

            void Attire(float lift)
            {
                if(corona==null)return;
                float light=Mathf.Max(Mathf.Max(lit,flight*.47f),.59f*Mathf.Sin(arrival*Mathf.PI/.46f));
                var ring=corona.rectTransform;
                ring.localEulerAngles=Vector3.forward*(-clock*5+light*33);
                ring.localScale=Vector3.one*(1+light*.32f);
                ring.anchoredPosition=new Vector2(TravelMotor.Axis(look).x*(6+21*runWeight),207+lift+breath-9*runWeight);
                corona.color=new Color(1,1,1,.11f+light*.42f);
                bool play=idle==3&&gesture<0&&touch<0;
                Vector2 point=play?hand+new Vector2(0,8+5*Mathf.Sin(clock*4)):ring.anchoredPosition;
                star!.rectTransform.anchoredPosition=glimmer!.rectTransform.anchoredPosition=point;
                star.rectTransform.localScale=Vector3.one*(play?1:0);
                glimmer.rectTransform.localScale=Vector3.one*(play?1:light*.65f);
                float pulse=Mathf.Clamp01(returnLight/.48f);
                if(landingNow)
                {
                    landingPoint=Body.anchoredPosition+Vector2.right*(shoeX*Body.localScale.x);
                    landingScale=Body.localScale.y;
                }
                if(pulse>0)
                {
                    landing!.rectTransform.anchoredPosition=landingPoint;
                    landing.rectTransform.sizeDelta=new Vector2(140,26)*landingScale;
                }
                landing!.rectTransform.localScale=Vector3.one*(pulse<=0?0:1.8f-pulse);
                landing.color=new Color(1,1,1,pulse);
            }
        }
    }
}
