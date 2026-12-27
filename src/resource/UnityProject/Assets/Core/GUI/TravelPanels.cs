#nullable enable
using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Aura.Core.Presentation
{
    public static partial class TravelSurface
    {
        public static void FitMerchant(RectTransform counter,RectTransform holder)
        {
            // The native full-bleed painting is shifted left at both 4:3 and ultrawide.
            // The independent portrait occupies the free space up to the first rack.
            bool compact=counter.rect.height>1100;
            float extra=Mathf.Max(0,-counter.anchoredPosition.x);
            if(holder.anchorMin!=Vector2.zero||holder.anchorMax!=Vector2.zero)holder.anchorMin=holder.anchorMax=Vector2.zero;
            var position=new Vector2(compact?226:228+extra*.68f,0);
            var scale=Vector3.one*(compact?.80f:Mathf.Min(1.34f,.96f+extra/980));
            if(holder.anchoredPosition!=position)holder.anchoredPosition=position;
            if(holder.localScale!=scale)holder.localScale=scale;
        }
        public static RectTransform Launcher(Transform parent,TMP_FontAsset? font,Action toggle)
        {
            var hit=ActionButton(parent,font,"Tactics","",0,0,54,54,toggle);
            Mark(hit.transform,"Pointer",0xffdf92,36);
            return (RectTransform)hit.transform;
        }
        public static Vector2 BadgeCenter(Rect area,Vector2 from,Vector2 target,float radius,int lane)
        {
            float dx=radius+78;
            float side=target.x>=from.x?-1:1;
            if(target.x+side*dx<area.xMin+74||target.x+side*dx>area.xMax-74)side=-side;
            return new Vector2(Mathf.Clamp(target.x+side*dx,area.xMin+74,area.xMax-74),
                Mathf.Clamp(target.y+26+lane*51,area.yMin+29,area.yMax-29));
        }
        public static RectTransform Palette(Transform layer,TMP_FontAsset? font)
        {
            var palette=Box(layer,"Commands",0,0,448,194);
            SceneSurface.Frame(palette,SceneFrame.Kind.Panel,true);
            Label(Box(palette,"Title",0,74,426,30),font,"战术表情   ·   点选或拖向目标",18);
            return palette;
        }
        public static Vector2 PalettePosition(Rect area,Vector2 point)=>
            new Vector2(Mathf.Clamp(point.x+166,area.xMin+232,area.xMax-232),
                Mathf.Clamp(point.y+(point.y>area.center.y?-139:139),area.yMin+103,area.yMax-103))-area.center;
        public static Button SignalButton(Transform palette,TMP_FontAsset? font,int i,string id,string title,int tone)
        {
            var button=ActionButton(palette,font,id,"",104*(i%4)-156,19-72*(i/4),98,66,null);
            var mark=Mark(button.transform,id,tone,29);mark.rectTransform.anchoredPosition=Vector2.up*12;
            Label(Box(button.transform,"Title",0,-17,96,27),font,title,18);
            return button;
        }
        public static RectTransform Badge(Transform canvas,TMP_FontAsset? font,string id,string title,int tone)
        {
            var plate=Box(canvas,"Badge",0,0,140,48);
            SceneSurface.Frame(plate,SceneFrame.Kind.Panel);
            Mark(plate,id,tone,35).rectTransform.anchoredPosition=Vector2.left*45;
            Label(Box(plate,"Title",19,0,97,42),font,title,20,tone);
            return plate;
        }
        public static RectTransform LayoutBar(RectTransform canvas,TMP_FontAsset? font,string title,Action<string> action)
        {
            var bar=Box(canvas,"Tools",0,-83,1030,148);
            bar.anchorMin=bar.anchorMax=new Vector2(.5f,1);
            bar.localScale=Vector3.one*Mathf.Min(1,canvas.rect.width/1050);
            SceneSurface.Frame(bar,SceneFrame.Kind.Panel,true);
            Label(Box(bar,"Name",-424,40,164,40),font,"场景工坊",26);
            ActionButton(bar,font,"Show","移到底部",439,40,122,42,()=>{
                bool top=bar.anchorMin.y>.5f;bar.anchorMin=bar.anchorMax=new Vector2(.5f,top?0:1);
                bar.anchoredPosition=new Vector2(0,top?83:-83);
                bar.Find("Show/Caption").GetComponent<TMP_Text>().text=top?"移到顶部":"移到底部";
            },18);
            void Control(string key,string label,float x,float width,float size=20)=>
                ActionButton(bar,font,key,label,x,-14,width,42,()=>action(key),size);
            Control("Native","原生",-453,92);
            if(!string.IsNullOrEmpty(title))Control("Template",title,-338,126);
            Control("Smaller","−",-238,54,26);
            Control("Larger","＋",-78,54,26);
            Control("Reset","重置组件",24,130);
            Control("Undo","还原草稿",169,140);
            Control("Cancel","取消",315,130);
            Control("Save","保存",445,112);
            Label(Box(bar,"Scale",-158,-14,94,38),font,"100%",19);
            Label(Box(bar,"Status",0,-54,980,31),font,"",19,0xb1e5dc);
            return bar;
        }
        public static Button LayerTab(Transform bar,TMP_FontAsset? font,int i,string key,string title,Action select)=>
            ActionButton(bar,font,key,title,-284+i*122,40,116,42,select);
    }
}
