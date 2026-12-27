#nullable enable
using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;
namespace Aura.Core.Presentation
{
    public sealed class WorldHover:MonoBehaviour,IPointerEnterHandler,IPointerExitHandler
    {
        public bool Inside{get;private set;}
        public bool Focus=>EventSystem.current!=null&&EventSystem.current.currentSelectedGameObject==gameObject;
        public void OnPointerEnter(PointerEventData e){Inside=true;}
        public void OnPointerExit(PointerEventData e){Inside=false;}
        void OnDisable(){Inside=false;}
    }
    public sealed partial class TravelWorldView
    {
        sealed class Place
        {
            public Vector2 At;
            public RectTransform Sign=null!,Gem=null!;
            public CanvasGroup Hint=null!;
            public WorldHover Region=null!,Button=null!;
            public HouseAura Beam=null!;
        }
        readonly List<Place> places=new List<Place>();
        TravelTrail? path;
        Vector2? lead;
        public Vector2? Highlighted
        {
            get
            {
                foreach(var place in places)if(place.Region.Inside||place.Button.Inside)return place.At;
                foreach(var place in places)if(place.Button.Focus)return place.At;
                return null;
            }
        }
        RawImage? lens,visitor;
        TravelDecor? touchRing;
        HouseAura? mirrorGlow;
        public const float AlignmentDuration=1.66f;
        float illuminate,reveal=1;
        RectTransform? halo,farGlow;
        TravelRefraction? refraction;
        Walker? operatorAtMirror;
        public void Mirror(Texture seal,bool aligned,string host="")
        {
            operatorAtMirror=host==""?hero:Walkers.TryGetValue(host,out var player)?player:null;
            illuminate=aligned?1:0;
            mirrorGlow=Glow(floor,"Focus",547,260,574,593,new Color(1,.74f,.35f,.38f));
            lens=ImageAt(floor,seal,548,261,448,448,true);
            if(aligned)Illuminate(3);
        }
        // A single ring catches the light from the witch, then returns it toward the mountain pass.
        public void Illuminate(float age)
        {
            if(lens==null||mirrorGlow==null)return;
            float p=Mathf.Clamp01(age/AlignmentDuration);
            illuminate=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.26f,.56f,p));
            float burst=p>=1?0:Mathf.Sin(Mathf.InverseLerp(.32f,1,p)*Mathf.PI);
            reveal=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.75f,.98f,p));
            if(p>=1&&halo==null)return;
            if(halo==null)
            {
                farGlow=Glow(floor,"Sunrise",-437,335,346,284,new Color(1,.72f,.26f,.65f)).rectTransform;
                halo=Glow(floor,"LensFlare",548,261,851,782,new Color(1,.76f,.34f,.51f)).rectTransform;
                refraction=Box(floor,"Prism",0,0,2300,1100).gameObject.AddComponent<TravelRefraction>();
                refraction.raycastTarget=false;
            }
            var center=lens.rectTransform.anchoredPosition;
            Vector2 focus=center;
            int Touch(float t)=>t<.092f?0:t<.218f?1:t<.334f?2:t<.58f?3:t<.67f?2:t<.75f?1:0;
            if(operatorAtMirror!=null)
            {
                var actor=operatorAtMirror;
                bool close=TravelMotor.Ground(actor.At-entrance).magnitude<108;
                actor.Reach(close&&p<.80f?Touch(p):-1,burst);
                if(visitor==null)
                {
                    visitor=Box(floor,"Looking glass",548,258,1,1).gameObject.AddComponent<RawImage>();
                    visitor.raycastTarget=false;
                    touchRing=Decor(floor,Style.Ripple,548,261,178,178,0xffedbc);
                    refraction!.transform.SetAsLastSibling();
                }
                // The image anticipates the hand, then lingers after the player has let go.
                float reflected=p+Mathf.Lerp(.062f,-.062f,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.27f,.54f,p)));
                Vector2 palm=actor.MirrorPose(visitor,4+Touch(reflected));
                if(close)focus=Vector2.Lerp(palm,center,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.32f,.41f,p)));
                touchRing!.rectTransform.anchoredPosition=focus;
                float visibility=close?Mathf.SmoothStep(0,1,p*9)*Mathf.InverseLerp(.92f,.59f,p):0;
                visitor.color=new Color(.86f,.95f,1,.76f*visibility);
                touchRing!.rectTransform.localScale=Vector3.one*Mathf.InverseLerp(.21f,.47f,p)*2.1f;
                touchRing.color=new Color(1,1,1,visibility*Mathf.InverseLerp(.58f,.25f,p));
            }
            var origin=operatorAtMirror!=null&&TravelMotor.Ground(operatorAtMirror.At-entrance).magnitude<108?
                operatorAtMirror.Hand:Stage(entrance)+Vector2.up*120;
            var spark=Vector2.Lerp(origin,focus,Mathf.SmoothStep(0,1,Mathf.InverseLerp(.16f,.27f,p)));
            float travel=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.41f,.76f,p));
            var head=Vector2.Lerp(center,farGlow!.anchoredPosition,travel);
            float glint=p<.5f?Mathf.InverseLerp(0,.13f,p):Mathf.InverseLerp(1,.82f,p);
            refraction!.Sample(p,origin,spark,center,head,travel,glint);
            farGlow.localScale=Vector3.one*travel*Mathf.InverseLerp(1,.82f,p);
            halo.localScale=new Vector3(burst*1.5f,burst*.63f,1);
            lens.rectTransform.localScale=Vector3.one*(1+.18f*burst);
        }
        public Button PointOfInterest(Vector2 point,string text,Action? act,string action="Approach")
        {
            var pos=Stage(point);
            var place=new Place{At=point};places.Add(place);
            if(places.Count==1)entrance=point;
            place.Beam=Glow(floor,"ThresholdLight",pos.x,pos.y+73,302,279,new Color(1,.84f,.49f,.21f));
            place.Gem=Box(floor,"Guide",pos.x,pos.y+123,71,71);
            Glow(place.Gem,"Glint",0,0,113,123,new Color(1,.79f,.24f,.81f));
            Decor(place.Gem,Style.Spark,0,0,30,39,0x3b2316);
            Decor(place.Gem,Style.Spark,0,0,23,30,0xfff7b2);
            var region=Box(floor,"Entrance",pos.x,pos.y+(ice?269:161),ice?458:251,ice?579:374);
            var hit=Cover(region,"Object",act!=null);
            place.Region=hit.gameObject.AddComponent<WorldHover>();
            if(act!=null)hit.gameObject.AddComponent<TravelPointer>().End=(_,dragged)=>{if(!dragged)act();};
            place.Sign=Box(Root,"Prompt",pos.x,pos.y+256,310,75);
            var button=Choice(place.Sign,text,0,0,309,71,act,true,27,Style.Prompt);
            button.name="WorldAction."+action;
            place.Hint=place.Sign.gameObject.AddComponent<CanvasGroup>();
            place.Button=button.gameObject.AddComponent<WorldHover>();
            return button;
        }
        public void Guide(Vector2? aim)
        {
            lead=aim;
            if(!aim.HasValue||path!=null)return;
            path=Box(floor,"Guiding light",0,0,2300,1100).gameObject.AddComponent<TravelTrail>();
            path.raycastTarget=false;
        }
        void Signs(float clock)
        {
            if(lens!=null&&mirrorGlow!=null)
            {
                float reach=hero==null?0:Mathf.Clamp01(1-TravelMotor.Ground(hero.At-entrance).magnitude/760);
                float power=Mathf.Max(illuminate,reach*.55f);
                lens.rectTransform.localEulerAngles=Vector3.forward*(clock*(illuminate>0?9:2));
                lens.color=new Color(1,.91f,.63f,.075f+power*.75f);
                mirrorGlow.color=new Color(1,.78f,.31f,.04f+power*(.61f+.14f*Mathf.Sin(clock*2.3f)));
            }
            foreach(var place in places)
            {
                var pos=Project(place.At);
                bool focus=lead.HasValue?lead==place.At:Highlighted==place.At;
                float distance=hero==null?9999:TravelMotor.Ground(place.At-hero.At).magnitude;
                float strength=focus?1:lead.HasValue||Highlighted.HasValue?0:Mathf.SmoothStep(1,0,Mathf.InverseLerp(214,307,distance));
                place.Gem.localScale=Vector3.one*(.77f+.21f*Mathf.Sin(clock*2.8f))*(1-.68f*strength);
                place.Beam.color=new Color(1,.8f,.37f,.1f+.36f*strength);
                // Move the hint away from the hero's face at the interaction point.
                float x=Mathf.Clamp(pos.x-(ice?302:0),-786,786);
                float y=pos.y+(ice?376:293)*zoom+4*Mathf.Sin(clock*2);
                if(depth.Count>1)y+=32;
                place.Sign.anchoredPosition=new Vector2(x,Mathf.Min(y,300));
                place.Hint.alpha=strength*reveal;
                place.Hint.blocksRaycasts=place.Hint.alpha>.55f;
            }
            if(path==null)return;
            if(hero==null||!lead.HasValue)path.Sample(clock,Vector2.zero,Vector2.zero);
            else path.Sample(clock,Stage(hero.At),Stage(lead.Value));
        }
    }
}
