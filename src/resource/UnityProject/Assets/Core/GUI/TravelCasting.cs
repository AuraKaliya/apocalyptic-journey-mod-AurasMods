#nullable enable
using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using Aura.Core.Api.Adventure.Worlds;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        public readonly struct CastingCard
        {
            public readonly Texture Paper,Portrait;
            public readonly string Name,Latin;
            public CastingCard(Texture paper,Texture portrait,string name,string latin)
            {Paper=paper;Portrait=portrait;Name=name;Latin=latin;}
        }

        public sealed class Carousel
        {
            sealed class Lane
            {
                public RectTransform Body=null!,Flare=null!,Mark=null!;
                public CanvasGroup Ink=null!,Portrait=null!;
                public RawImage Art=null!,Rim=null!;
                public TravelCardHit Hit=null!;
                public TravelDecor? Lock;
                public float Hover,Alpha;
            }
            readonly TravelWorldView view;
            readonly Lane[] lanes=new Lane[4];
            readonly RectTransform sky,starlight,rays,light,progress;
            readonly GameObject pauseIcon,playIcon;
            readonly string enterText,returnText;
            readonly Action<string> actionText;
            readonly Action confirm;
            readonly int playable;
            readonly Button button;
            readonly Func<bool> active;
            float elapsed,travel,origin,clock;
            int aim;
            const float Period=6.2f;
            public int Current=>(aim%4+4)%4;
            public bool Playing {get;private set;}=true;
            public bool Moving=>Mathf.Abs(travel-aim)>.001f;
            public Carousel(TravelWorldView v,Func<string,Texture> layer,CastingCard[] lineup,int enabled,
                string title,string enter,string preview,string returnTo,Action join,Action back,Action help,Func<bool> interactive)
            {
                view=v;confirm=join;active=interactive;
                if(lineup.Length!=4||enabled<0||enabled>=4)throw new ArgumentException(nameof(lineup));
                playable=aim=enabled;origin=travel=aim;
                var root=v.Root;
                sky=ImageAt(root,layer("Sky"),0,0,2022,1138).rectTransform;
                rays=ImageAt(root,layer("Rays"),0,0,2092,1190).rectTransform;
                starlight=ImageAt(root,layer("Orbit"),480,29,1020,1020).rectTransform;
                var faces=Box(root,"Portraits",0,0,1920,1080);
                v.Atmosphere(TravelLight.Weather.Gate);
                v.lettering=root.gameObject.AddComponent<TravelLettering>();v.lettering.Prepare();
                v.Heading(root,title,-455,452,810,49);
                v.Type(root,"CHARACTER  SELECT",-455,401,525,33,16,0xffdf9f,true,true);
                Glow(root,"Crown",-516,321,441,242,new Color(1,.72f,.37f,.28f));
                light=Glow(root,"Spotlight",-550,61,620,984,new Color(1,.61f,.19f,.31f)).rectTransform;
                var deck=Box(root,"Carousel",0,0,1920,1080);
                var trim=layer("Crest");
                Bar(root,-487,-324,304,1,0xffda90,.49f);
                for(int n=0;n<4;n++)
                {
                    int id=n;
                    var entry=lineup[n];
                    var lane=lanes[n]=new Lane();
                    var face=Box(faces,"Reveal",0,0,1920,1080);
                    lane.Portrait=face.gameObject.AddComponent<CanvasGroup>();
                    lane.Portrait.blocksRaycasts=false;
                    ImageAt(face,entry.Portrait,320,0,1280,1080);
                    v.Filigree(face,480,-317,520);
                    v.Type(face,entry.Name,480,-402,825,109,68,0xfff6e0,spaced:true);
                    if(!entry.Name.Equals(entry.Latin,StringComparison.OrdinalIgnoreCase))
                        v.Type(face,entry.Latin,480,-471,514,41,22,0xffdf9e,true,true);
                    if(n!=enabled)
                    {
                        Glow(face,"Shade",480,-256,433,90,new Color(.025f,.025f,.11f,.88f));
                        v.Text(face,preview,480,-256,536,51,26,0xffe9c1);
                    }
                    var card=lane.Body=Box(deck,"ActorCard",0,0,424,706);
                    lane.Ink=card.gameObject.AddComponent<CanvasGroup>();
                    lane.Art=ImageAt(card,entry.Paper,0,0,424,706);
                    lane.Art.raycastTarget=true;
                    lane.Hit=card.gameObject.AddComponent<TravelCardHit>();
                    lane.Hit.Pick=()=>Pick(id);
                    lane.Hit.Step=Step;
                    lane.Rim=ImageAt(card,trim,0,0,424,706);
                    lane.Flare=Decor(card,Style.Glint,42,301,103,103,0xffe091).rectTransform;
                    if(n!=playable)
                    {
                        // Remove the confirmation tick from the ornamental layer for preview-only entries.
                        lane.Rim.uvRect=new Rect(0,.111f,1,.889f);
                        lane.Rim.rectTransform.sizeDelta=new Vector2(424,706*.889f);
                        lane.Rim.rectTransform.anchoredPosition=Vector2.up*(353*.111f);
                        lane.Lock=Decor(card,Style.Lock,130,259,37,37,0xffe2b1);
                    }
                    v.Type(card,entry.Name,-33,-214,222,60,35,0xfff8e9);
                    if(!entry.Name.Equals(entry.Latin,StringComparison.OrdinalIgnoreCase))
                        v.Type(card,entry.Latin,-39,-254,196,31,16,0xffe4b6,true,true);
                    var point=Touch(-559+n*48,-324,46,52,()=>Pick(id));
                    lane.Mark=Decor(point,Style.Diamond,0,0,21,21,0xffdf9b).rectTransform;
                }
                for(int i=-1;i<=1;i+=2)
                {
                    int dir=i;
                    var arrow=Touch(-487+i*145,-324,86,69,()=>Step(dir));
                    Decor(arrow,Style.Down,0,0,30,23,0xffedba).rectTransform.localEulerAngles=Vector3.forward*(90*i);
                }
                var toggle=Touch(-275,-324,61,61,Toggle);
                Decor(toggle,Style.Ring,0,0,54,54,0xf6dfb4);
                var pause=Box(toggle,"Pause",0,0,32,32);
                Bar(pause,-5,0,3,13,0xffe2b0);Bar(pause,5,0,3,13,0xffe2b0);
                pauseIcon=pause.gameObject;
                var play=Decor(toggle,Style.Down,1,0,15,11,0xffe2b0);
                play.rectTransform.localEulerAngles=Vector3.forward*90;playIcon=play.gameObject;
                progress=Box(toggle,"Timer",0,0,1,1);
                Decor(progress,Style.Spark,0,22,8,10,0xfff5cb);
                button=v.Gold(root,enter,-455,-439,422,Confirm,31);
                actionText=v.changeCaption??throw new InvalidOperationException("Missing gallery action");
                enterText=enter;returnText=returnTo;
                v.Preferred=button;
                var guide=Touch(786,467,74,74,help);
                Decor(guide,Style.Ring,0,0,68,68,0xffe0b6);
                v.Text(guide,"?",0,0,44,47,32,0xfff4dc);
                var exit=Touch(867,467,74,74,back);
                Decor(exit,Style.Ring,0,0,68,68,0xffe0b6);
                for(int i=-1;i<=1;i+=2)Bar(exit,0,0,25,2,0xfff4dc).localEulerAngles=Vector3.forward*45*i;
                SetActiveCard();Tick(0);
            }
            RectTransform Touch(float x,float y,float w,float h,Action action)
            {
                var rect=Box(view.Root,"Browse",x,y,w,h);
                var hit=rect.gameObject.AddComponent<Image>();hit.color=Color.clear;
                var key=view.Control(rect);
                key.targetGraphic=hit;key.navigation=new Navigation{mode=Navigation.Mode.None};
                key.onClick.AddListener(()=>{if(active())action();});
                return rect;
            }
            void SetActiveCard()
            {
                lanes[Current].Body.SetAsLastSibling();
                bool allowed=Current==playable;
                actionText(allowed?enterText:returnText);
                pauseIcon.SetActive(Playing);playIcon.SetActive(!Playing);
                progress.gameObject.SetActive(Playing);
            }
            public void Waiting(string label)
            {
                actionText(label!=""?label:Current==playable?enterText:returnText);
            }
            public void Toggle()
            {
                if(!active())return;
                Playing=!Playing;elapsed=0;SetActiveCard();button.Select();
            }
            public void Pick(int index)
            {
                if(index<0||index>=4)return;
                int delta=index-Current;
                Step(delta>2?delta-4:delta< -2?delta+4:delta);
            }
            public void Step(int direction)
            {
                if(!active())return;
                Playing=false;button.Select();
                Shift(direction);
            }
            void Shift(int direction)
            {
                elapsed=0;origin=travel;aim+=direction;
                SetActiveCard();
                if(direction!=0)view.Play(WorldCue.Page,.38f,1.07f);
            }
            public void Confirm()
            {
                if(!active())return;
                if(Current!=playable){Pick(playable);return;}
                if(Moving)return;
                Playing=false;SetActiveCard();confirm();
            }
            // Positions are measured in the design's 1920x1080 space. A wrapping card fades
            // out at one edge before reappearing, with no duplicate raycast target.
            static float X(float slot)
            {
                if(slot<0)return -789+slot*207;
                if(slot<2)return -789+239*slot;
                return -311+208*(slot-2);
            }
            public void Tick(float dt)
            {
                clock+=dt;
                if(Playing&&!Moving&&(elapsed+=dt)>=Period)Shift(1);
                if(Moving)
                {
                    float t=Mathf.Clamp01(elapsed/.69f);
                    travel=Mathf.Lerp(origin,aim,1-Mathf.Pow(1-t,3.4f));
                    if(!Moving){travel=aim;elapsed=0;}else elapsed+=dt;
                }
                sky.anchoredPosition=new Vector2(39*Mathf.Sin(clock*.089f),19*Mathf.Cos(clock*.12f));
                rays.anchoredPosition=new Vector2(76*Mathf.Sin(clock*.15f),47*Mathf.Cos(clock*.19f));
                starlight.localEulerAngles=Vector3.forward*(clock*-2.17f);
                light.localScale=Vector3.one*(.97f+.055f*Mathf.Sin(clock*2.1f));
                progress.localEulerAngles=Vector3.forward*(-360*elapsed/Period);
                view.Climate(clock);
                for(int n=0;n<4;n++)
                {
                    var lane=lanes[n];
                    // Keep the seam half a slot outside the normal row.
                    float slot=Mathf.Repeat(n-travel+1.5f,4)-.5f;
                    float weight=Mathf.SmoothStep(0,1,Mathf.Clamp01(1-Mathf.Abs(slot-1)));
                    lane.Hover=Mathf.MoveTowards(lane.Hover,lane.Hit.Hover&&!Moving?1:0,dt*7);
                    float edge=Mathf.Clamp01((.5f-Mathf.Max(-slot,slot-3)) * 2);
                    lane.Body.anchoredPosition=new Vector2(X(slot),36+9*weight+lane.Hover*10);
                    lane.Body.localScale=new Vector3(.76f+.24f*weight,.81f+.19f*weight,1)*(1+.012f*lane.Hover);
                    lane.Ink.alpha=edge;
                    lane.Ink.blocksRaycasts=edge>.68f;
                    float tone=.82f+.18f*weight+.13f*lane.Hover;
                    lane.Art.color=new Color(tone,tone,tone,1);
                    lane.Rim.color=new Color(1,1,1,weight);
                    if(lane.Lock!=null)
                    {
                        bool focused=weight>.5f;
                        lane.Lock.rectTransform.anchoredPosition=focused?new Vector2(-47,-301):new Vector2(126,259);
                        lane.Lock.rectTransform.localScale=Vector3.one*(focused?1.4f:1);
                    }
                    lane.Flare.localScale=Vector3.one*weight*(.87f+.22f*Mathf.Sin(clock*3.1f));
                    var mark=lane.Mark.GetComponent<TravelDecor>();bool selected=n==Current;
                    if(mark.Primary!=selected){mark.Primary=selected;mark.SetVerticesDirty();}
                    lane.Mark.localScale=Vector3.one*(.79f+.48f*weight);
                    lane.Alpha=dt==0?(selected?1:0):Mathf.MoveTowards(lane.Alpha,selected?1:0,dt*2.65f);
                    lane.Portrait.alpha=lane.Alpha;
                    ((RectTransform)lane.Portrait.transform).anchoredPosition=Vector2.left*26*(1-lane.Alpha);
                }
            }
        }
    }
}
