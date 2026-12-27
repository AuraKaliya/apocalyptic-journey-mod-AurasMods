#nullable enable
using System;
using UnityEngine;
using UnityEngine.UI;
using TMPro;
using static Aura.Core.Presentation.TravelSurface;
using Style=Aura.Core.Presentation.TravelDecor.Style;
namespace Aura.Core.Presentation
{
    public sealed partial class TravelWorldView
    {
        RectTransform? gateLight,gateTitle;
        CanvasGroup? startLight;
        public void SkyGate(Texture gate)
        {
            Backdrop(gate);
            Atmosphere(TravelLight.Weather.Gate);
            gateLight=Glow(Root,"Dawn",-454,106,894,830,new Color(1,.74f,.34f,.33f)).rectTransform;
        }
        public void Prelude(string title,string story)
        {
            gateTitle=Box(Root,"Prelude",461,0,904,620);
            startLight=gateTitle.gameObject.AddComponent<CanvasGroup>();
            var label=Text(gateTitle,title,0,84,816,131,83,0xffe4ae);
            label.characterSpacing=10;
            Filigree(gateTitle,0,-9,626);
            Text(gateTitle,story,0,-135,753,197,30,0xf7ebda);
        }
        public void GateTime(float clock,float progress)
        {
            Climate(clock);
            float t=Mathf.SmoothStep(0,1,progress);
            if(gateLight!=null)
            {
                float pulse=.975f+Mathf.Sin(clock*1.8f)*.055f;
                gateLight.localScale=Vector3.one*(pulse+.39f*(1-t));
                gateLight.GetComponent<HouseAura>().color=new Color(1,.75f,.43f,.24f+.38f*(1-t));
            }
            if(gateTitle!=null&&startLight!=null)
            {
                gateTitle.anchoredPosition=new Vector2(461,14-29*(1-t));
                startLight.alpha=Mathf.SmoothStep(0,1,Mathf.Clamp01(progress*3.2f));
            }
        }
        public static CanvasGroup Notice(RectTransform host,TMP_FontAsset? font,string text)
        {
            var line=Box(host,"Moment",0,0,764,81);
            var fade=line.gameObject.AddComponent<CanvasGroup>();
            fade.blocksRaycasts=false;fade.interactable=false;
            Glow(line,"Ink",0,0,1040,142,new Color(.019f,.017f,.069f,.97f));
            Glow(line,"Ink",0,0,814,112,new Color(.024f,.01f,.046f,.72f));
            Decor(line,Style.Spark,0,-28,11,17,0xffdb98);
            for(int sign=-1;sign<=1;sign+=2)Bar(line,sign*83,-28,136,1,0xffdb98,.75f);
            Label(Box(line,"Words",0,5,723,69),font,text,30,0xffefcc);
            fade.alpha=0;
            return fade;
        }
        public static void NoticeTime(CanvasGroup notice,float age,float scale)
        {
            float appear=Mathf.SmoothStep(0,1,Mathf.InverseLerp(0,.22f,age));
            notice.alpha=appear*Mathf.InverseLerp(3.6f,3.12f,age);
            var line=(RectTransform)notice.transform;
            line.localScale=Vector3.one*scale;
            line.anchoredPosition=new Vector2(0,(403-18*(1-appear))*scale);
        }
        public void Waymark(string place,string time,Texture sun)
        {
            var at=Box(Root,"Time",-735,454,365,98);
            Glow(at,"Shadow",-2,8,567,162,new Color(.014f,.01f,.05f,.93f));
            ImageAt(at,sun,-132,0,76,76);
            Decor(at,Style.Glint,-132,0,48,48,0xffecbc);
            Bar(at,22,-5,217,1,0xfbdd94,.65f);
            Decor(at,Style.Spark,134,-5,11,12,0xffdf93);
            Text(at,place,54,18,285,47,32,0xffeed6,TextAlignmentOptions.MidlineLeft);
            Text(at,time,54,-22,285,34,22,0xffdaa2,TextAlignmentOptions.MidlineLeft);
        }
    }
}
