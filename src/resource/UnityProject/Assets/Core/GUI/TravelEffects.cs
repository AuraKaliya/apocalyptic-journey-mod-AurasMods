#nullable enable
using UnityEngine;
using UnityEngine.UI;
using Aura.Core.Api.Adventure.Worlds;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        TravelLight? air;
        HouseAura? sunbeam,reflection;
        TravelWater? water;
        int step;
        bool ice,indoor;
        public void Atmosphere(TravelLight.Weather kind)
        {
            air=Box(Root,"Weather",0,0,1920,1080).gameObject.AddComponent<TravelLight>();
            air.raycastTarget=false;air.Kind=kind;
            if(kind==TravelLight.Weather.Gate)return;
            ice=kind==TravelLight.Weather.Frost;indoor=kind==TravelLight.Weather.Interior;
            if(layered||ice)
            {
                sunbeam=Glow(floor,"Wet stone",ice?-553:579,-265,660,253,new Color(1,.75f,.33f,.12f));
                reflection=Glow(floor,"Door reflection",-740,-109,204,347,new Color(1,.68f,.24f,.27f));
                if(ice)
                {
                    reflection.rectTransform.anchoredPosition=new Vector2(555,-131);
                    reflection.color=new Color(.31f,.61f,1,.18f);
                }
            }
            if(layered)
            {
                water=Box(floor,"Footfalls",0,0,2300,1100).gameObject.AddComponent<TravelWater>();
                water.raycastTarget=false;
            }
        }
        static bool Ellipse(Vector2 at,float x,float y,float w,float h)
        {
            float u=(at.x-x)/w,v=(at.y-y)/h;
            return u*u+v*v<1;
        }
        public static bool Puddle(Vector2 p)=>Ellipse(p,.29f,.37f,.093f,.105f)||
            Ellipse(p,.27f,.81f,.12f,.085f)||Ellipse(p,.866f,.62f,.061f,.09f)||Ellipse(p,.768f,.056f,.11f,.135f);
        void Tread(Vector2 at,float clock,bool left,bool self,float shoeOffset)
        {
            var footprint=at+Vector2.right*(shoeOffset/TravelMotor.Width);
            bool wet=layered&&Puddle(footprint);
            float pan=Mathf.Clamp(Project(footprint).x/1240,-.74f,.74f);
            if(wet)water?.Touch(Stage(footprint),clock,ScaleAt(footprint.y),left);
            float near=self?1:hero==null?.16f:.28f*Mathf.Clamp01(1-TravelMotor.Ground(hero.At-at).magnitude/730);
            if(near<.025f)return;
            WorldCue cue=wet?(left?WorldCue.WaterA:WorldCue.WaterB):WorldCue.StoneA+(step++%3);
            Play(cue,near*(wet?.32f:.235f),1.08f+(left?.038f:-.042f)+(ice?.09f:0),pan);
        }
        public void Climate(float time)
        {
            air?.Render(time,floor==null?Vector2.zero:floor.anchoredPosition);
            if(sunbeam!=null)
            {
                sunbeam.color=new Color(1,.78f,.42f,.16f+Mathf.Sin(time*1.7f)*.035f);
                if(!ice&&reflection!=null)reflection.color=new Color(1,.66f,.27f,.24f+.041f*Mathf.Sin(time*4));
            }
            water?.Tick(time);
        }
        RectTransform? impactNumber,healthNumber;
        HouseAura? strikeLight;
        RawImage? lastMirror;
        bool defeated,showHit;
        float resultOffset;
        Blow resultStyle;
        public void Finale(Texture image,bool won,string text,Blow result=default)
        {
            defeated=!won;
            var (center,size)=MirrorPose??(new Vector2(MirrorX,112),1f);
            mirrorCenter=Pupil(center,size);
            lastMirror=ImageAt(Root,image,613,92,456,422,true);
            lastMirror.transform.SetSiblingIndex(actors.GetSiblingIndex());
            lastMirror.rectTransform.localScale=Vector3.one*size;
            flash=Box(Root,"Final light",0,0,1920,1080).gameObject.AddComponent<TravelImpact>();
            flash.raycastTarget=false;
            flash.transform.SetSiblingIndex(actors.GetSiblingIndex());
            flash.Aim(mirrorCenter,0,0);
            PrepareMirror();
            Impact(text,"",false,result);
        }
        public void Impact(string amount,string result,bool healed,Blow style=default,string cost="")
        {
            if(impactNumber!=null)return;
            showHit=amount!="";
            resultStyle=style;
            resultOffset=cost!=""?177:102;
            if(flash!=null)flash.Result=style;
            strikeLight=Glow(Root,"Afterglow",MirrorX,112,540,512,new Color(1,.82f,.49f,.49f));
            RectTransform Number(string value,int tone)
            {
                var rect=Box(Root,"Result",0,0,268,80);
                Glow(rect,"Shadow",0,0,252,104,new Color(.08f,.01f,.049f,.82f));
                Text(rect,value,0,0,251,75,47,tone);
                return rect;
            }
            impactNumber=Number(amount,0xffe7a4);
            if(result!="")healthNumber=cost!=""?Number(cost+"  "+result,0xffd485):
                Number(result,healed?0x94ffe1:0xffa596);
        }
        public void Settle(float age)
        {
            if(lastMirror!=null&&!arena)
            {
                // The outcome page is already a street. Retain the combat floor
                // until the strike is over, then lower it with the actors.
                float y=ArenaOffset*Mathf.SmoothStep(1,0,Mathf.InverseLerp(.43f,.97f,age));
                if(y!=offsetY){offsetY=y;Pan(cameraAim);}
            }
            foreach(var walker in depth)walker.Recover(age);
            foreach(var trace in echoes)trace.Mist.alpha=trace.Opacity*Mathf.InverseLerp(.36f,.7f,age);
            if(impactNumber==null||strikeLight==null)return;
            LightStage(resultStyle.Reply,0,Mathf.Max(0,age));
            if(danger!=null&&sweepLine!=null)
            {
                // HP and the next hand update at once. Separate the next warning,
                // foot marker and echoes from the resolving attack.
                float warning=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.25f,.48f,age));
                danger.canvasRenderer.SetAlpha(warning);
                sweepLine.SetAlpha(warning);
                if(forecast!=null)forecast.alpha=warning;
                if(planHint!=null)planHint.alpha=warning;
                if(hero?.Boot!=null)hero.Boot.canvasRenderer.SetAlpha(warning);
                if(echoFloor!=null)echoFloor.alpha=warning;
                foreach(var tag in claims)tag.Reveal(warning);
            }
            if(lastMirror!=null)
            {
                float t=Mathf.InverseLerp(0,.74f,age);
                var r=lastMirror.rectTransform;
                var (center,scale)=MirrorPose??(new Vector2(MirrorX,112),1f);
                r.anchoredPosition=center+new Vector2(-2+Mathf.Sin(22*t)*(1-t)*12,-20+10*(1-scale)/.34f+(defeated?24:-73)*t*t);
                r.localEulerAngles=Vector3.forward*((defeated?6:-31)*t);
                lastMirror.color=new Color(1,1,1,1-Mathf.SmoothStep(0,1,t));
                if(t>=1&&lastMirror.gameObject.activeSelf)lastMirror.gameObject.SetActive(false);
            }
            if(showHit)flash?.Hit(age);
            var fade=Mathf.Clamp01(1-age/1.45f);
            float pulse=showHit?Mathf.InverseLerp(.43f,0,age):0;
            float appear=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.024f,.087f,age));
            float pop=TravelInk.Bell(Mathf.InverseLerp(.034f,.224f,age));
            var size=Vector3.one*((1+.29f*pop)*Mathf.SmoothStep(0,1,5*fade));
            if(foe!=null&&showHit&&MirrorPose is {} pose)
            {
                // Compress on contact, drive the target back, then let it overshoot once.
                // Absolute poses keep repeated samples from accumulating displacement.
                float squeeze=TravelInk.Bell(Mathf.InverseLerp(0,.075f,age));
                float away=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.025f,.113f,age))*
                    Mathf.SmoothStep(1,0,Mathf.InverseLerp(.107f,.294f,age));
                float rebound=TravelInk.Bell(Mathf.InverseLerp(.294f,.446f,age));
                float kick=(away-.17f*rebound)*(resultStyle.Heavy?1.26f:1);
                float dx=kick*resultStyle.Direction;
                var basePosition=pose.Center+new Vector2(-2,-20+10*(1-pose.Scale)/.34f);
                foe.anchoredPosition=basePosition+new Vector2(45*dx,kick*(resultStyle.Heavy?-26:17));
                foe.localEulerAngles=Vector3.forward*(-11*dx);
                foe.localScale=new Vector3(1-.074f*squeeze,1+.052f*squeeze,1)*pose.Scale;
            }
            strikeLight.rectTransform.anchoredPosition=mirrorCenter;
            strikeLight.color=Tint(resultStyle.Light,pulse*.26f);
            strikeLight.rectTransform.localScale=new Vector3(2-pulse,.9f,1);
            impactNumber.localScale=showHit?size*appear:Vector3.zero;
            impactNumber.anchoredPosition=new Vector2(524,Mathf.Min(291,mirrorCenter.y+42+38*appear+51*(1-fade)));
            if(healthNumber!=null&&hero!=null)
            {
                float contact=hero.Hurt?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.001f,.046f,age-hero.ContactDelay)):1;
                healthNumber.localScale=size*(.73f*contact);
                var local=hero.Body.anchoredPosition+actors.anchoredPosition;
                healthNumber.anchoredPosition=new Vector2(Mathf.Clamp(local.x+(local.x>0?-resultOffset:resultOffset),-850,850),
                    local.y+147+85*(1-fade));
            }
        }
    }
}
