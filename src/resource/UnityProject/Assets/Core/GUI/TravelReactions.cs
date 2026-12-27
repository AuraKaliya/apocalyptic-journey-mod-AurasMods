#nullable enable
using UnityEngine;
using UnityEngine.UI;
using Aura.Core.Api.Adventure.Worlds;
using static Aura.Core.Presentation.TravelSurface;

namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        public sealed partial class Walker
        {
            WorldReaction reaction;
            int releasePose;
            float recoil;
            internal bool Hurt=>reaction==WorldReaction.Stagger||reaction==WorldReaction.Flinch||reaction==WorldReaction.Down;
            internal float ContactDelay=>scene.resultStyle.Reply.ContactTime(Body.anchoredPosition.x+scene.actors.anchoredPosition.x);
            int response=-1;
            WorldClip responseSheet;
            bool hideAfter;
            RectTransform? contact;
            RawImage? echo;
            TravelContact? pulse;
            public bool ReceivingEcho=>echo!=null&&contact!=null&&contact.gameObject.activeSelf;

            // Called only for the host's final result. A gold preview ring grants no animation.
            public void React(WorldReaction result,int source,bool hide=false)
            {
                reaction=result;hideAfter=hide;
                if(source<0&&result==WorldReaction.None)return;
                releasePose=released;
                released=gesture=-1;preparation=recoil=0;
                contact=Box(Body,"Aftermath",0,0,1,1);
                int tone=source>=0?Identity(source):
                    result==WorldReaction.Heal?0x83f5af:result==WorldReaction.Guard?0xffdc74:0xff9981;
                pulse=Box(contact,"Resonance",0,0,540,680).gameObject.AddComponent<TravelContact>();
                pulse.raycastTarget=false;pulse.Hue=tone;
                if(source<0)return;
                var f=sheets.Gait.Cast.Frames[3];
                var texture=sheets.Casting;
                echo=Box(contact,"Yesterday",0,0,f.Width*276f/f.Height,276).gameObject.AddComponent<RawImage>();
                echo.raycastTarget=false;echo.texture=texture;
                echo.uvRect=new Rect((f.Left+.5f)/texture.width,1-(f.Top+f.Height-.5f)/texture.height,
                    (f.Width-1f)/texture.width,(f.Height-1f)/texture.height);
                echo.rectTransform.pivot=new Vector2(f.Center/(float)f.Width,1-f.Sole/(float)f.Height);
                echo.rectTransform.localScale=new Vector3(-1,1,1);
                echo.color=TravelWorldView.Tint(tone,0);
                pulse.transform.SetAsLastSibling();
            }
            void EndReaction()
            {
                if(contact!=null)contact.gameObject.SetActive(false);
                contact=null;echo=null;pulse=null;
                response=gesture=releasePose=released=-1;
                preparation=lit=recoil=0;reaction=WorldReaction.None;
                if(hideAfter){hideAfter=false;Hide();}
            }
            bool ReactAt(float t)
            {
                if(contact==null)return false;
                bool bond=echo!=null;
                if(t>=1.02f||wasMoving||hideAfter&&t>=.72f)
                {
                    EndReaction();DrawPose();return true;
                }
                if(!bond&&(Hurt||reaction==WorldReaction.Guard))
                {
                    // Preserve the actual release pose for the handful of frames
                    // between confirmation and the weapon reaching this character.
                    t-=ContactDelay;
                    if(t<0)
                    {
                        if(releasePose>0)Gesture(releasePose,1,spell);
                        return true;
                    }
                    gesture=-1;
                    if(Hurt)recoil=TravelInk.Bell(Mathf.InverseLerp(0,.19f,t))*(reaction==WorldReaction.Flinch?.62f:1);
                }
                responseSheet=WorldClip.Solstice;
                if(bond&&t<.63f)
                {
                    responseSheet=WorldClip.Spells;
                    response=t<.09f?0:t<.46f?5:3;
                }
                else switch(reaction)
                {
                    case WorldReaction.Down:response=t<.105f?5:t<.25f?7:t<.75f?6:7;break;
                    case WorldReaction.Stagger:response=t<.19f?5:t<.43f?4:t<.67f?7:-1;break;
                    case WorldReaction.Flinch:response=t<.29f?4:-1;break;
                    case WorldReaction.Guard:
                        responseSheet=WorldClip.Spells;response=t<.16f?4:t<.32f?3:-1;break;
                    case WorldReaction.Heal:response=t<.5f?0:-1;break;
                    case WorldReaction.Victory:response=t<.75f?0:-1;break;
                    default:response=-1;break;
                }
                lit=Mathf.InverseLerp(.72f,0,t);
                DrawPose();
                if(!bond)
                {
                    var center=Hurt?new Vector2(castLeft?-27:27,137):Vector2.up*130;
                    pulse!.Sample(t,center,false,Hurt?scene.resultStyle.Reply.Band:-1);
                    return true;
                }
                var f=sheets.Gait.Cast.Frames[3];
                var grip=new Vector2(f.Center-f.HandX,f.Sole-f.HandY)*276f/f.Height;
                var joined=new Vector2(f.HandX-f.Center,f.Sole-f.HandY)*276f/f.Height;
                var palm=t>=.09f&&t<.46f?hand:joined;
                float join=Mathf.SmoothStep(0,1,t/.17f);
                echo!.rectTransform.anchoredPosition=palm-grip+new Vector2(64*(1-join),0);
                var c=echo.color;
                c.a=.65f*Mathf.SmoothStep(0,1,t/.12f)*Mathf.InverseLerp(.51f,.24f,t);
                echo.color=c;
                pulse!.Sample(t,palm,true);
                return true;
            }
        }
    }
}
