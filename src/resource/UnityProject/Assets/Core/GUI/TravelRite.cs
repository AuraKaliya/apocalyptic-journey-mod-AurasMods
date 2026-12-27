#nullable enable
using System;
using System.Collections.Generic;
using TMPro;
using Aura.Core.Api.Adventure.Worlds;
using UnityEngine;
using UnityEngine.UI;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;
using Art=Aura.Core.Presentation.TravelPrints;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        static Color Tint(int rgb,float a=1)
        {
            Color c=SceneFrame.Tint(rgb);return new Color(c.r,c.g,c.b,a);
        }
        static RectTransform Bar(Transform parent,float x,float y,float w,float h,int rgb,float alpha=1)
        {
            var r=Box(parent,"Stroke",x,y,w,h);
            var image=r.gameObject.AddComponent<Image>();image.color=Tint(rgb,alpha);image.raycastTarget=false;
            return r;
        }
        static void Join(RectTransform r,Vector2 a,Vector2 b)
        {
            r.anchoredPosition=(a+b)*.5f;
            r.sizeDelta=new Vector2((b-a).magnitude,r.sizeDelta.y);
            r.localEulerAngles=new Vector3(0,0,Mathf.Atan2(b.y-a.y,b.x-a.x)*Mathf.Rad2Deg);
        }
        public void Veil(bool top=true)
        {
            Decor(Root,Style.Edge,0,-398,1920,284,0x080a1c);
            if(top)Decor(Root,Style.Edge,0,393,1920,294,0x080a1c).rectTransform.localEulerAngles=Vector3.forward*180;
        }
        public void Compass(string title,string clock,Texture ring)
        {
            var badge=Box(Root,"Compass",-722,452,420,103);
            Glow(badge,"Contrast",0,0,560,194,new Color(.02f,.01f,.09f,.85f));
            ImageAt(badge,ring,-149,0,99,99);
            Decor(badge,Style.Spark,-149,0,30,31);
            Text(badge,title,53,18,280,48,36,0xffefd0,TextAlignmentOptions.MidlineLeft);
            Text(badge,clock,53,-24,280,33,23,0xffd798,TextAlignmentOptions.MidlineLeft);
        }
        public void Companion(int slot,int count,Texture avatar,string name,string status,bool self)
        {
            var c=Identity(slot);
            var tab=Box(Root,"Companion",834-(count-1-slot)*202,463,191,72);
            Glow(tab,"Contrast",32,0,316,155,new Color(.02f,.01f,.09f,.96f));
            Decor(tab,Style.Ring,-56,0,67,67,c);
            ImageAt(tab,avatar,-56,0,60,60,true);
            Text(tab,name,41,15,115,34,23,0xfff6e6);
            Text(tab,status,41,-16,120,28,21,c);
            if(self)Decor(tab,Style.Spark,-56,-32,12,14,c);
        }
        public void Meter(Transform parent,float x,float y,float width,float fraction,int tone)
        {
            bool slim=width<200;
            float h=slim?6:8;
            Bar(parent,x,y,width+3,h+3,0x090922);
            float amount=width*Mathf.Clamp01(fraction);
            if(amount<=0)return;
            float start=x-width*.5f;
            Bar(parent,start+amount*.5f,y,amount,h,tone);
            if(controls==null){Decor(parent,Style.Spark,start+amount,y,11,14,0xffefd2);return;}
            Bar(parent,start+amount*.5f,y+h*.31f,amount,h*.33f,0xfffbe7,.46f);
            Print(parent,Art.Gleam,start+amount,y,slim?17:24,slim?17:24,0xfff4cc);
        }
        public void Vitals(Texture face,string name,int hp,int max,string subtitle)
        {
            var v=Box(Root,"Vitals",-738,-451,364,112);
            Decor(v,Style.Ring,-132,0,96,96,0xffd895);
            ImageAt(v,face,-132,0,88,88,true);
            Text(v,name,14,25,163,42,28,0xffefd2,TextAlignmentOptions.MidlineLeft);
            Text(v,hp+" / "+max,125,25,117,40,24,0xffecd9,TextAlignmentOptions.MidlineRight);
            Meter(v,58,0,250,(float)hp/max,0x77e4ca);
            Text(v,subtitle,58,-33,254,41,23,0xffe7b9,TextAlignmentOptions.MidlineLeft);
        }
        public void SpellArt(Transform parent,Texture cards,int index,float x,float y,float size)
        {
            if(controls!=null){Medallion(parent,cards,index,x,y,size);return;}
            ImageAt(parent,cards,x,y,size,size).uvRect=SpellCrop(index);
        }
        public Button SpellChoice(Transform parent,Texture cards,int card,float x,float y,string name,string detail,
            Action? action,bool chosen,string key,float width=255,bool locked=false)
        {
            if(controls!=null)return SpellButton(parent,cards,card,x,y,name,detail,action,chosen,key,width,locked);
            int hue=SpellTone(card);
            bool inBook=key=="";
            var plate=Decor(parent,inBook?Style.Ink:Style.Leaf,x,y,width,118,hue,true);
            plate.Primary=chosen;plate.Disabled=action==null&&!chosen;
            var b=Control(plate.transform);
            b.transition=Selectable.Transition.None;b.targetGraphic=plate;b.interactable=action!=null;
            if(action!=null){Buttons.Add(b);b.onClick.AddListener(()=>action());}
            SpellArt(plate.transform,cards,card,60-width*.5f,0,94);
            float right=width-130;
            Text(plate.transform,name,51,18,right,39,27,inBook?0x452139:0xffefce);
            Text(plate.transform,detail,51,-21,right,33,21,inBook?0x64364a:hue);
            if(key!="")
            {
                var k=Decor(plate.transform,Style.Ring,26-width*.5f,34,36,36,hue);
                Text(k.transform,key,0,0,31,30,19);
                shortcuts.Add(k.gameObject);
            }
            return b;
        }
        // The thumbnail and title share the same target, hover state and focus stop.
        public static void IncludePicture(Button title)
        {
            var hit=Box(title.transform,"PictureHit",-256,0,211,118).gameObject.AddComponent<Image>();
            hit.color=Color.clear;hit.raycastTarget=true;
        }
        public RectTransform OpenTome(Texture paper)
        {
            foreach(var b in Buttons)b.interactable=false;
            Buttons.Clear();Preferred=null;
            var overlay=Cover(Root,"Tome",true);Shade(overlay,.74f);
            Decor(overlay,Style.Edge,0,-441,1920,198,0x0a081a);
            Decor(overlay,Style.Edge,0,461,1920,158,0x0a081a).rectTransform.localEulerAngles=Vector3.forward*180;
            Glow(overlay,"Night",0,446,1805,222,new Color(.038f,.031f,.12f,.98f));
            ImageAt(overlay,paper,0,-64,1488,992);
            Filigree(overlay,0,-458,356);
            return overlay;
        }
        public void Illustration(Transform page,Texture painting,float x,float y,float w,float h)
        {
            Bar(page,x,y,w+10,h+10,0x7b532f);
            Bar(page,x,y,w+6,h+6,0xffdd8d);
            var art=ImageAt(page,painting,x,y,w,h);
            float ratio=w*painting.height/(h*painting.width);
            art.uvRect=ratio<1?new Rect((1-ratio)/2,0,ratio,1):new Rect(0,(1-1/ratio)/2,1,1/ratio);
        }
        CanvasGroup? forecast,echoFloor,planHint;
        public void PlanningHint(string message)
        {
            planHint=Box(Root,"Plan hint",0,-348,1270,43).gameObject.AddComponent<CanvasGroup>();
            Text(planHint.transform,message,0,0,1270,43,26,0xffefc7);
        }
        public void BossStrip(string title,int hp,int max,string danger,string phase)
        {
            var strip=Box(Root,"Threat",0,438,707,158);
            Text(strip,title,-79,50,448,51,37,0xffefd0,TextAlignmentOptions.MidlineLeft);
            Text(strip,hp+" / "+max,207,50,187,44,27,0xffedc5,TextAlignmentOptions.MidlineRight);
            Meter(strip,0,17,610,max==0?0:(float)hp/max,0xff826d);
            for(int sign=-1;sign<=1;sign+=2)
            {
                Decor(strip,Style.Diamond,sign*315,17,23,23,0xffdd96);
                Decor(strip,Style.Glint,sign*315,17,41,42,0xffffcb);
            }
            forecast=Box(strip,"Next pattern",0,-19,681,45).gameObject.AddComponent<CanvasGroup>();
            Text(forecast.transform,danger,0,0,681,45,29,0xffddaa);
            if(phase=="")return;
            var notice=Glow(strip,"Forecast",0,-77,668,89,new Color(.02f,.01f,.07f,.77f));
            Text(notice.transform,phase,0,0,514,43,25,0xffeed3);
        }
        public void Squad(int i,string name,string state,int hp,int max,int order=-1)
        {
            var row=Box(Root,"Squad",511+277*(i%2),468-82*(i/2),264,76);
            if(controls!=null){PartyStrip(row,i,name,state,hp,max,order);return;}
            int tone=Identity(i);
            Glow(row,"Contrast",0,4,410,125,new Color(.02f,.01f,.09f,.82f));
            Text(row,name,-48,13,132,36,23,tone,TextAlignmentOptions.MidlineLeft);
            Text(row,state,63,13,99,35,21,0xfff7de,TextAlignmentOptions.MidlineRight);
            Meter(row,0,-14,214,(float)hp/max,tone);
        }
        public RectTransform Countdown()
        {
            Bar(Root,0,-457,664,11,0x120d28);
            var fill=Bar(Root,0,-457,664,8,0xffcc76);
            fill.pivot=new Vector2(0,.5f);fill.anchoredPosition=new Vector2(-332,-457);
            return fill;
        }
        public void Sequence(Texture atlas,int index,int count,int art,string name,int color,bool mine=false)
        {
            var slot=Box(Root,"Sequence",210*(index-(count-1)*.5f),269,204,72);
            if(controls!=null){QueueItem(slot,atlas,art,name,color,index,mine);return;}
            var bg=Decor(slot,Style.Word,0,0,145,59,color);
            Glow(bg.transform,"Shade",0,0,197,87,new Color(.02f,.01f,.07f,.81f));
            SpellArt(bg.transform,atlas,art,-42,0,45);
            Text(bg.transform,name,27,0,78,35,20,color);
        }

        RectTransform? dial,foe,wave,impact;
        readonly List<EchoTag> claims=new List<EchoTag>();

        RectTransform? arch;
        const float MirrorX=615;
        readonly List<Cast> volleys=new List<Cast>();
        internal TravelLaunches Launches=new TravelLaunches();
        readonly Dictionary<int,Walker> singers=new Dictionary<int,Walker>();
        int seats,attacks;
        bool solar;
        sealed class Cast
        {
            internal Walker Actor=null!;
            internal RectTransform Palm=null!;
            internal bool Support;
            internal WorldArt Art,Effect;
            internal bool Released;
            internal RectTransform? Wheel;
            internal RectTransform[] Fragments=Array.Empty<RectTransform>();
            internal TravelSpell Light=null!;
            internal int Slot;
        }
        readonly List<Trace> echoes=new List<Trace>();

        float lane;
        int sweepBand;
        readonly Image[] borders=new Image[2];
        TravelDecor? danger;
        CanvasRenderer? sweepLine;

        public bool LiveCues=true;
        public Func<int,bool>? ClaimRelease;
        internal bool CounterStopped { get; private set; }
        RectTransform? suns;
        public void Arena(Texture enemy,Texture seal,Texture? fold,MirrorAttack attack,bool counter=true)
        {
            int band=attack.Band;
            pattern=attack;
            var staging=Box(Root,"CelestialMirror",0,0,1920,1080);
            staging.SetSiblingIndex(actors.GetSiblingIndex());
            Shade(staging,.23f);
            if(fold!=null)
            {
                arch=Box(staging,"Fold",-546,92,392,392);
                Glow(arch,"Glory",0,0,740,710,new Color(1,.76f,.38f,.34f));
                var iris=Decor(arch,Style.Ring,0,0,347,347,0xffed8a);
                iris.gameObject.AddComponent<Mask>().showMaskGraphic=false;
                var portal=ImageAt(iris.transform,fold,0,0,349,349);
                portal.color=new Color(.64f,.66f,.83f,.92f);
                float ratio=(float)fold.height/fold.width;
                portal.uvRect=new Rect((1-ratio)/2,0,ratio,1);
                ImageAt(arch,seal,0,0,441,441).color=new Color(.88f,.77f,.68f,.82f);
            }
            PrepareMirror(staging);
            float h=band==2?depthSpan:depthSpan*.5f;
            lane=FootLine+(band==1?depthSpan*.5f:0)+h*.5f;
            sweepBand=band;
            CounterStopped=!counter;
            danger=Decor(floor,Style.Threat,0,lane,2220,h,0xff2838);
            danger.SafeDirection=band==2?0:band==0?1:-1;
            for(int i=0;i<2;i++)borders[i]=Bar(floor,0,lane+(i-.5f)*h,2220,4,0xffd499,0).GetComponent<Image>();
            wave=Bar(floor,0,lane,2220,4,0xffca92,.6f);
            sweepLine=wave.GetComponent<CanvasRenderer>();
            danger.gameObject.SetActive(counter);
            wave.gameObject.SetActive(counter);

            Glow(staging,"Sunset",MirrorX,112,730,720,new Color(.94f,.34f,.12f,.39f));
            dial=ImageAt(staging,seal,MirrorX,112,438,438).rectTransform;
            dial.GetComponent<RawImage>().color=new Color(1,.75f,.42f,.69f);
            foe=ImageAt(staging,enemy,613,92,456,422,true).rectTransform;
            foe.name="Mirror";
            impact=Glow(staging,"Impact",0,0,356,356,new Color(1,.77f,.39f,.43f)).rectTransform;
            flash=Box(staging,"Refraction",0,0,1920,1080).gameObject.AddComponent<TravelImpact>();
            flash.raycastTarget=false;
        }
        sealed class Trace
        {
            internal Walker Shadow=null!;
            internal Vector2[] Points=null!;
            internal TravelTrail Trail=null!;
            internal CanvasGroup Mist=null!;
            internal float Opacity;
        }
        public void Echo(Sheets sheets,Texture seal,Vector2[] points,int index,int radius,string name="")
        {
            var end=points[points.Length-1];
            if(echoFloor==null)echoFloor=Box(floor,"Echo marks",0,0,2300,1100).gameObject.AddComponent<CanvasGroup>();
            var marks=echoFloor.transform;
            var ring=ImageAt(marks,seal,Stage(end).x,Stage(end).y,radius*2,radius*2*depthSpan/TravelMotor.Depth);
            ring.color=new Color(.46f,1,1,.98f);
            var rim=Decor(ring.rectTransform,Style.Foot,0,0,radius*2,radius*2*depthSpan/TravelMotor.Depth,0x96faff);
            var tag=new EchoTag(this,names,name,ring,rim);
            claims.Add(tag);
            int order=orderedTags.Count;
            while(order>0&&orderedTags[order-1].Origin.x>tag.Origin.x)order--;
            orderedTags.Insert(order,tag);
            lastEchoOffset=Vector2.positiveInfinity;
            Glow(marks,"Glyph",Stage(end).x,Stage(end).y,radius*1.9f,radius*1.8f*depthSpan/TravelMotor.Depth,new Color(.28f,.9f,1,.68f));
            var trail=Box(marks,"Echo path",0,0,2300,1100).gameObject.AddComponent<TravelTrail>();
            trail.raycastTarget=false;
            trail.Trace=Array.ConvertAll(points,Stage);
            var ghost=new Walker(this,sheets,"",false,index,points[0],Aura.Core.Api.Adventure.Worlds.WorldFacing.Front);
            ghost.Body.SetParent(floor,false);
            var haze=ghost.Body.gameObject.AddComponent<CanvasGroup>();
            haze.alpha=.43f;
            ghost.Caption.gameObject.SetActive(false);
            echoes.Add(new Trace{Shadow=ghost,Points=points,Mist=haze,Trail=trail});
        }
        public void Claim(int index,string name,bool local)
        {
            if(index>=claims.Count)return;
            int state=name==""?0:local?1:2;
            var tag=claims[index];
            if(tag.State==state&&tag.Occupant==name)return;
            if(LiveCues&&state==1&&tag.State!=1)Play(Aura.Core.Api.Adventure.Worlds.WorldCue.Chime,.45f,1.18f);
            int tone=state==1?0xffed86:state==2?0xffae93:0x99ffff;
            tag.Bind(name,state,tone);
        }
        // Use the host's complete score even when later participants have gone offline.
        // An absent actor must not change a neighbour's route or time of impact.
        public void LockChorus(IReadOnlyList<WorldArt> effects)
        {
            for(int i=0;i<effects.Count;i++)RegisterVoice(i,effects[i]);
        }
        void RegisterVoice(int slot,WorldArt effect)
        {
            seats=Math.Max(seats,slot+1);
            if(effect!=WorldArt.Ward&&effect!=WorldArt.Mend)attacks|=1<<slot;
            if(effect==WorldArt.Nova)solar=true;
        }
        public void Channel(Walker actor,int slot,int hue,WorldArt art,WorldArt effect)
        {
            // Draw order changes every time two people pass. The spell order stays fixed.
            RegisterVoice(slot,effect);
            singers[slot]=actor;
            bool support=effect==WorldArt.Ward||effect==WorldArt.Mend;
            var cast=new Cast{Actor=actor,Slot=slot,Support=support,Art=art,Effect=effect};
            cast.Palm=Glow(actor.Body,"Palm",0,0,129,117,Tint(hue,.77f)).rectTransform;
            Decor(cast.Palm,Style.Glint,0,0,46,56,0xffffee);
            var stage=foe!.parent;
            if(effect==WorldArt.Nova)
            {
                // The opaque eclipse must stay behind other players' moving projectiles,
                // regardless of who joined the party first.
                if(suns==null)
                {
                    suns=Box(stage,"Solar seals",0,0,1920,1080);
                    suns.SetSiblingIndex(flash!.transform.GetSiblingIndex()+1);
                }
                stage=suns;
                cast.Wheel=Box(stage,"Sunfall",0,0,1,1);
                Glow(cast.Wheel,"Coronal light",0,0,468,468,new Color(1,.41f,.09f,.48f));
                var solar=ImageAt(cast.Wheel,dial!.GetComponent<RawImage>().texture,0,0,258,258);
                solar.color=new Color(1,.85f,.48f,.92f);
            }
            cast.Light=Box(stage,"Spell",0,0,1920,1080).gameObject.AddComponent<TravelSpell>();
            cast.Light.raycastTarget=false;
            cast.Light.Effect=effect;cast.Light.Slot=slot;
            cast.Light.Reprise=art==WorldArt.Repeat;cast.Light.ColorKey=hue;
            if(effect==WorldArt.Mend)
            {
                cast.Fragments=new RectTransform[12];
                for(int i=0;i<cast.Fragments.Length;i++)
                {
                    float size=13+TravelInk.Seed(i+slot*17)*10;
                    var mark=Decor(stage,Style.Petal,0,0,size,size,i%3==1?0xfff7df:hue).rectTransform;
                    mark.localScale=Vector3.zero;cast.Fragments[i]=mark;
                }
            }
            volleys.Add(cast);
        }
        void SendPetals(Cast cast,Vector2 palm,float action)
        {
            // Sorting by foot height must never change the destination of an in-flight petal.
            var allies=cast.Light.Allies;
            for(int j=0;j<allies.Length;j++)
            {
                allies[j]=null;
                if(j>=seats||!singers.TryGetValue(j,out var ally)||!ally.Body.gameObject.activeSelf)continue;
                allies[j]=ally.Body.anchoredPosition+actors.anchoredPosition+Vector2.up*(116*ally.Body.localScale.y);
            }
            for(int i=0;i<cast.Fragments.Length;i++)
            {
                var mark=cast.Fragments[i];
                int j=i%seats;
                if(j>=allies.Length||!(allies[j] is Vector2 target))
                {
                    mark.localScale=Vector3.zero;
                    continue;
                }
                float t=i/(float)cast.Fragments.Length;
                float u=Mathf.InverseLerp(.34f+t*.2f,1,action);
                float angle=TravelInk.Turn*t+action*1.35f;
                float spin=Mathf.Cos(i+u*5);
                mark.anchoredPosition=Vector2.Lerp(palm,target,u)+TravelInk.Dir(angle)*69*u+
                    new Vector2(j%2==0?-46:46,113+cast.Slot*16)*(4*u*(1-u));
                mark.localEulerAngles=Vector3.forward*(i*171+194*u);
                mark.localScale=new Vector3(1,.26f+.74f*Mathf.Abs(spin),1)*TravelInk.Bell(u);
            }
        }
        void AnimateCast(Vector2 center,float progress)
        {
            float peak=0;
            float totalSun=0;
            sunAt=Vector2.zero;sunPower=0;
            foreach(var cast in volleys)
            {
                var actor=cast.Actor;
                if(progress<=0)cast.Released=false;
                int following=0;
                for(int i=cast.Slot+1;i<seats;i++)if((attacks&(1<<i))!=0)following++;
                var beat=new TravelCastBeat(progress,cast.Slot,seats,following,cast.Support);
                actor.Gesture(beat.Gesture,beat.Action,cast.Art,beat.Prepare);
                var point=actor.Body.anchoredPosition+actors.anchoredPosition;
                var from=actor.Hand+actors.anchoredPosition;
                cast.Palm.anchoredPosition=(actor.Hand-actor.Body.anchoredPosition)/actor.Body.localScale.y;
                float clarity=1;
                if(beat.Action>0)foreach(var other in depth)
                {
                    if(!other.Body.gameObject.activeSelf)continue;
                    var face=other.Body.anchoredPosition+Vector2.up*(201*other.Body.localScale.y);
                    float distance=Vector2.Distance(face,actor.Hand);
                    if(other==actor&&!cast.Support&&cast.Effect!=WorldArt.Nova)continue;
                    clarity=Mathf.Min(clarity,Mathf.Lerp(.28f,1,Mathf.InverseLerp(24,78,distance)));
                }
                cast.Palm.localScale=Vector3.one*(clarity*beat.Palm);
                Vector2 origin=from;
                if(cast.Wheel!=null)
                {
                    float up=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.14f,.59f,beat.Action));
                    float gap=MirrorX-point.x;
                    float side=Mathf.Sign(gap)*Mathf.InverseLerp(18,224,Mathf.Abs(gap));
                    var raised=point+new Vector2(side*101,427);
                    raised.y=Mathf.Min(raised.y,seats>2?211:248);
                    // Raise a seed from the actual hand. At full extension the disc detaches.
                    origin=Vector2.Lerp(from,raised,up);
                }
                if(!cast.Support&&beat.ReleaseAge>=0)
                    origin=Launches.Origin(cast.Slot,origin,actors.anchoredPosition,ref point.y,following==0,center.x);
                if(cast.Wheel!=null)
                {
                    float lift=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.16f,.62f,beat.Action));
                    float t=beat.Flight;
                    // The disc starts moving immediately with the downstroke and accelerates
                    // into the pupil. Keep its arc out of the health strip.
                    cast.Wheel.anchoredPosition=TravelSpell.SolarPath(origin,center,t,seats>2);
                    // Every visible sun contributes, regardless of roster iteration
                    // order. Luminance is bounded by the brightest, never summed.
                    float power=lift*(seats>2?.82f:1)*(1-.21f*t)*Mathf.InverseLerp(.15f,.01f,beat.Arrival);
                    sunAt+=cast.Wheel.anchoredPosition*power;totalSun+=power;
                    sunPower=Mathf.Max(sunPower,power);
                    cast.Wheel.localEulerAngles=Vector3.forward*(beat.Action*85+t*110);
                    float size=lift*(seats>2?.77f:1)*(1-.53f*t)*Mathf.InverseLerp(.042f,-.016f,beat.Arrival);
                    cast.Wheel.localScale=Vector3.one*size;
                }
                if(!cast.Released&&beat.ReleaseAge>=0&&beat.ReleaseAge<.16f&&
                    (LiveCues||ClaimRelease?.Invoke(cast.Slot)==true))
                {
                    cast.Released=true;
                    float gain=cast.Effect==WorldArt.Nova?.43f:.25f;
                    if(seats>2&&actor!=hero)gain*=.69f;
                    Play(cast.Effect==WorldArt.Nova?WorldCue.Gate:cast.Support?WorldCue.Bell:WorldCue.Chime,
                        gain,cast.Effect==WorldArt.Frost?1.47f:cast.Support?1.19f:.83f,Mathf.Clamp(from.x/1380,-.57f,.57f));
                }
                if(cast.Effect==WorldArt.Mend)SendPetals(cast,from,beat.Action);
                cast.Light.Sample(from,point,center,origin,beat,actor.Body.localScale.y,clarity,cast.Wheel,
                    seats,solar,hero==actor,actor.Hand.x<actor.Body.anchoredPosition.x);
                if(!cast.Support)peak=Mathf.Max(peak,beat.Contact);
            }
            if(totalSun>0)sunAt/=totalSun;
            impact!.anchoredPosition=center;
            impact.localScale=Vector3.one*peak;
            LightCasters();
        }

        void LightCasters()
        {
            // Only the nearest strong source lights a sleeve. Four overlapping white
            // lights would bleach the faces. Re-evaluate both halves of a running cast.
            foreach(var actor in depth)
            {
                if(!actor.Body.gameObject.activeSelf)continue;
                var pos=actor.Body.anchoredPosition+actors.anchoredPosition;
                var local=Vector2.zero;
                float brightest=0;
                int tone=0;
                foreach(var cast in volleys)
                {
                    var fx=cast.Light;
                    if(fx.Power<=0)continue;
                    var delta=(fx.Source-pos)/actor.Body.localScale.y;
                    float d=(delta-Vector2.up*153).magnitude;
                    float light=fx.Power*Mathf.InverseLerp(348,74,d);
                    if(light<=brightest)continue;
                    brightest=light;
                    local=Vector2.up*153+Vector2.ClampMagnitude(delta-Vector2.up*153,92);
                    tone=fx.Bounce;
                }
                actor.SpellLight(local,tone,brightest);
            }
        }
        bool ringing;
        public void AnimateRite(float clock,float dt,float progress,bool running)
        {
            if(foe==null||dial==null||wave==null||impact==null)return;
            // Neither an old session clock nor pausing the host should accelerate the warning.
            float rite=running?TravelCastBeat.Duration*progress:clock;
            float rise=10*Mathf.Sin(rite*1.8f);
            // The mirror rises above nearby characters. A change of perspective must never move a player.
            float lift=0;
            foreach(var unit in depth)
            {
                if(!unit.Body.gameObject.activeSelf)continue;
                var foot=unit.Body.anchoredPosition+actors.anchoredPosition;
                float close=Mathf.InverseLerp(308,127,Mathf.Abs(foot.x-MirrorX));
                lift=Mathf.Max(lift,Mathf.SmoothStep(0,1,close)*Mathf.Lerp(.65f,1,unit.At.y));
            }
            bool sweeping=running&&!CounterStopped;
            float lean=sweeping?Mathf.SmoothStep(0,1,Mathf.InverseLerp(.11f,.54f,progress))*
                Mathf.SmoothStep(1,0,Mathf.InverseLerp(.64f,1,progress)):0;
            float thrust=sweeping?TravelInk.Bell(Mathf.InverseLerp(.71f,1,progress)):0;
            float tilt=(sweepBand==0?-19:sweepBand==1?13:24)*lean+thrust*(sweepBand==0?10:-7);
            var center=new Vector2(MirrorX+lean*29-thrust*26,112+rise+92*lift+
                (sweepBand==0?-19:29)*lean*(1-lift)-thrust*8);
            MirrorPose=(center,1-.34f*lift);
            foreach(var actor in depth)actor.FaceMirror(center.x-actors.anchoredPosition.x);
            // The dark pupil of the painted mirror sits above and left of the center of its dial.
            var pupil=mirrorCenter=Pupil(center,1-.34f*lift);
            flash?.Aim(pupil,rite,sweeping?progress:0);
            foe.localScale=dial.localScale=Vector3.one*(1-.34f*lift);
            foe.localEulerAngles=Vector3.forward*tilt;
            var offset=center+new Vector2(-2,-20+10*lift)-pupil;
            foe.anchoredPosition=pupil+(Vector2)(foe.localRotation*(Vector3)offset);
            dial.anchoredPosition=center;
            dial.localEulerAngles=Vector3.forward*(rite*7+(running?progress:impactNumber!=null?1:0)*85-tilt*2.6f);
            if(arch!=null)
            {
                float recede=running?Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.24f,progress)):0;
                arch.anchoredPosition=new Vector2(-592-103*recede,107-rise*.48f+37*recede);
                arch.localScale=Vector3.one*(.81f-.26f*recede);
            }
            float charge=sweeping?Mathf.InverseLerp(.4f,1,progress):0;
            float half=danger!.rectTransform.sizeDelta.y*.47f;
            float urgent=sweeping?Mathf.InverseLerp(.7f,.87f,progress):0;
            danger.color=new Color(1,1,1,.76f+.08f*Mathf.Sin(rite*3+6.48f*charge*charge)+.15f*urgent);
            for(int i=0;i<2;i++)
            {
                borders[i].color=new Color(1,.87f,.54f,urgent*(.82f+.16f*Mathf.Cos(rite*8)));
                borders[i].rectTransform.localScale=new Vector3(1,1+.32f*urgent,1);
            }
            if(hero?.Boot is {} boot)
            {
                bool near=Mathf.RoundToInt(hero.At.y*1000)<500;
                bool exposed=!CounterStopped&&(sweepBand==2||(sweepBand==0)==near);
                bool claimed=claims.Exists(tag=>tag.State==1);
                Tell(exposed,claimed);
                int tone=PendingFooting?0xe2e2ff:claimed?0xffec6d:exposed&&!protectedBySpell?0xff674b:0x90f8dd;
                if(boot.Ink!=tone){boot.Ink=tone;boot.SetVerticesDirty();}
                boot.rectTransform.localScale=Vector3.one*(exposed?1+urgent*.10f:1);
            }
            wave.anchoredPosition=new Vector2(0,lane+Mathf.Sin(rite*3)*half);

            if(!running||progress<=0)ringing=false;
            if(LiveCues&&!ringing&&sweeping&&progress>=.49f)
            {
                ringing=true;
                if(progress<.65f)Play(WorldCue.Charge,.57f,MirrorAttack.ChargePitch(sweepBand));
            }
            if(!running&&volleys.Count!=0&&LiveCues)Launches.Reset();
            AnimateCast(pupil,running?progress:0);
            if(running||impactNumber==null)LightStage(sweeping?pattern:default,running?progress:0,-1);
            foreach(var trace in echoes)
            {
                var seq=trace.Points;
                trace.Trail.Sample(rite,Vector2.zero,Vector2.zero);
                float f=Mathf.Clamp01(progress)*(seq.Length-1);
                int ix=Mathf.Min((int)f,seq.Length-2);
                trace.Shadow.Pose(Vector2.Lerp(seq[ix],seq[ix+1],f-ix),dt,clock);
                trace.Shadow.Tint(new Color(.27f,.94f,1,1));
                float gap=hero==null?1:Mathf.InverseLerp(36,193,TravelMotor.Ground(trace.Shadow.At-hero.At).magnitude);
                float quiet=running&&seats>2?Mathf.InverseLerp(.61f,.79f,progress):0;
                trace.Mist.alpha=trace.Opacity=Mathf.Lerp(.10f,.48f,gap)*(1-.57f*quiet);
            }
            PlaceEchoes();
        }
    }
}
